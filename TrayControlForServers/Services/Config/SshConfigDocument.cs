namespace TrayControlForServers.Services.Config;

/// <summary>
/// An SSH config file that can be edited without disturbing it: every line the user didn't change through
/// the app comes back exactly as it was, comments, order, spacing and unknown options included.
/// </summary>
public sealed class SshConfigDocument
{
    private const string DefaultIndent = "    ";

    private readonly List<string> _lines;
    private readonly string _newLine;

    private SshConfigDocument(List<string> lines, string newLine)
    {
        _lines = lines;
        _newLine = newLine;
    }

    /// <summary>Read a file's text. Mixed line endings are kept line by line; new lines use the first one found.</summary>
    public static SshConfigDocument Parse(string text)
    {
        int first = text.IndexOf('\n');
        string newLine = first < 0 ? Environment.NewLine : first > 0 && text[first - 1] == '\r' ? "\r\n" : "\n";
        return new SshConfigDocument([.. text.Split('\n')], newLine);
    }

    /// <summary>The file's text. Unedited, it equals what was parsed.</summary>
    public override string ToString() => string.Join('\n', _lines);

    // ── Reading ─────────────────────────────────────────────────────────
    /// <summary>One Host or Match section: its first line, and the line after its last one.</summary>
    private readonly record struct Section(int Start, int End);

    /// <summary>
    /// The servers in this file, in order. Patterns (<c>Host *</c>) are rules rather than servers, and a
    /// name that appears again only adds options to the first one, so neither is listed.
    /// </summary>
    /// <param name="filePath">Recorded on each server.</param>
    /// <param name="editable">False for a file the app only reads.</param>
    public IReadOnlyList<SshHost> Hosts(string filePath, bool editable)
    {
        var hosts = new List<SshHost>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in Sections())
        {
            var header = LineAt(section.Start);
            if (!header.Is("Host"))
            {
                continue;
            }

            foreach (string alias in header.Words.Where(IsServerName))
            {
                if (seen.Add(alias))
                {
                    hosts.Add(ReadHost(section, alias, filePath, editable && header.Words.Count == 1));
                }
            }
        }

        return hosts;
    }

    /// <summary>The files named by Include lines, as written.</summary>
    public IReadOnlyList<string> Includes() =>
        [.. Enumerable.Range(0, _lines.Count).Select(LineAt).Where(l => l.Is("Include")).SelectMany(l => l.Words)];

    /// <summary>
    /// A name for one server rather than a pattern. One starting with "-" is skipped too: ssh would take
    /// it for an option.
    /// </summary>
    private static bool IsServerName(string word) => word.Length > 0 && word[0] != '-' && word.IndexOfAny(['*', '?', '!']) < 0;

    private SshHost ReadHost(Section section, string alias, string filePath, bool canEdit)
    {
        string? First(string keyword)
        {
            int index = FindOption(section, keyword);
            return index < 0 ? null : LineAt(index).Value;
        }

        int options = Enumerable.Range(section.Start + 1, section.End - section.Start - 1).Count(i => LineAt(i).Keyword.Length > 0);
        int known = EditorOptions.Count(keyword => FindOption(section, keyword) >= 0);
        int? port = int.TryParse(First("Port"), out int number) ? number : null;

        var settings = new SshHostSettings(alias, First("HostName"), First("User"), port, First("IdentityFile"), First("ProxyJump"));
        return new SshHost(settings, options - known, filePath, canEdit);
    }

    private static readonly string[] EditorOptions = ["HostName", "User", "Port", "IdentityFile", "ProxyJump"];

    private IEnumerable<Section> Sections()
    {
        int start = -1;
        for (int i = 0; i < _lines.Count; i++)
        {
            if (IsSectionStart(i))
            {
                if (start >= 0)
                {
                    yield return new Section(start, i);
                }

                start = i;
            }
        }

        if (start >= 0)
        {
            yield return new Section(start, _lines.Count);
        }
    }

    private bool IsSectionStart(int index) => LineAt(index) is var line && (line.Is("Host") || line.Is("Match"));

    private SshConfigLine LineAt(int index) => SshConfigLine.Parse(_lines[index].TrimEnd('\r'));

    /// <summary>The first line in the section setting this option (ssh uses the first), or -1.</summary>
    private int FindOption(Section section, string keyword)
    {
        for (int i = section.Start + 1; i < section.End; i++)
        {
            if (LineAt(i).Is(keyword))
            {
                return i;
            }
        }

        return -1;
    }

    private Section? FindServer(string alias)
    {
        foreach (var section in Sections())
        {
            var header = LineAt(section.Start);
            if (header.Is("Host") && header.Words is [var only] && only == alias)
            {
                return section;
            }
        }

        return null;
    }

    // ── Editing ─────────────────────────────────────────────────────────
    /// <summary>
    /// Add a server. It goes before the first pattern or Match section, because ssh uses the first value
    /// it finds: after a <c>Host *</c>, that section's user or key would win over the new server's own.
    /// </summary>
    public void Add(SshHostSettings settings)
    {
        var block = new List<string> { "Host " + SshConfigLine.Quote(settings.Alias) };
        foreach (var (keyword, value) in Options(settings))
        {
            if (value != null)
            {
                block.Add(DefaultIndent + keyword + " " + SshConfigLine.Quote(value));
            }
        }

        int at = FirstRuleSection();
        if (at < 0)
        {
            AppendBlock(block);
        }
        else
        {
            block.Add("");
            InsertLines(at, block);
        }
    }

    /// <summary>
    /// Change a server's settings and name. Only the lines whose value differs are touched. A new name is
    /// also carried into other servers' ProxyJump, so a jump through this one keeps working.
    /// </summary>
    /// <returns>False when the server is no longer in the file.</returns>
    public bool Update(string alias, SshHostSettings settings)
    {
        if (FindServer(alias) is not { } section)
        {
            return false;
        }

        if (alias != settings.Alias)
        {
            SetValue(section.Start, settings.Alias);
            RenameJumps(alias, settings.Alias);
        }

        foreach (var (keyword, value) in Options(settings))
        {
            // Line numbers shift as options come and go, so the section is found again each time.
            SetOption(FindServer(settings.Alias)!.Value, keyword, value);
        }

        return true;
    }

    /// <summary>
    /// Remove a server's section. Comments and blank lines at its end stay: they usually introduce what
    /// follows.
    /// </summary>
    /// <returns>False when the server is not in the file.</returns>
    public bool Remove(string alias)
    {
        if (FindServer(alias) is not { } section)
        {
            return false;
        }

        int end = EndOfOptions(section);
        _lines.RemoveRange(section.Start, end - section.Start);

        // The blank line that separated it from the next section would now double up with the one before.
        bool blankBefore = section.Start == 0 || IsBlank(section.Start - 1);
        if (blankBefore && section.Start < _lines.Count - 1 && IsBlank(section.Start))
        {
            _lines.RemoveAt(section.Start);
        }

        return true;
    }

    private static IEnumerable<(string Keyword, string? Value)> Options(SshHostSettings s) =>
    [
        ("HostName", s.HostName),
        ("User", s.User),
        ("Port", s.Port?.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        ("IdentityFile", s.IdentityFile),
        ("ProxyJump", s.ProxyJump),
    ];

    private void SetOption(Section section, string keyword, string? value)
    {
        int index = FindOption(section, keyword);
        if (index >= 0)
        {
            if (value == null)
            {
                _lines.RemoveAt(index);
            }
            else if (LineAt(index).Value != value)
            {
                SetValue(index, value);
            }
        }
        else if (value != null)
        {
            string indent = section.Start + 1 < section.End && LineAt(section.Start + 1) is { Keyword.Length: > 0 } sibling ? sibling.Indent : DefaultIndent;
            InsertLines(EndOfOptions(section), [indent + keyword + " " + SshConfigLine.Quote(value)]);
        }
    }

    private void SetValue(int index, string value)
    {
        string end = _lines[index].EndsWith('\r') ? "\r" : "";
        _lines[index] = LineAt(index).WithValue(value) + end;
    }

    private void RenameJumps(string from, string to)
    {
        for (int i = 0; i < _lines.Count; i++)
        {
            var line = LineAt(i);
            if (!line.Is("ProxyJump"))
            {
                continue;
            }

            var jumps = line.Value.Split(',');
            if (jumps.Contains(from))
            {
                SetValue(i, string.Join(',', jumps.Select(j => j == from ? to : j)));
            }
        }
    }

    /// <summary>The line after the section's last option.</summary>
    private int EndOfOptions(Section section)
    {
        int end = section.End;
        while (end > section.Start + 1 && LineAt(end - 1).Keyword.Length == 0)
        {
            end--;
        }

        return end;
    }

    /// <summary>
    /// Where to put something that must come before the first Match or pattern section: above the comment
    /// lines that introduce it. -1 when there is none.
    /// </summary>
    private int FirstRuleSection()
    {
        foreach (var section in Sections())
        {
            var header = LineAt(section.Start);
            if (header.Is("Host") && header.Words.Any(IsServerName))
            {
                continue;
            }

            int at = section.Start;
            while (at > 0 && LineAt(at - 1) is { Keyword.Length: 0, Trailing.Length: > 0 })
            {
                at--;
            }

            return at;
        }

        return -1;
    }

    private bool IsBlank(int index) => string.IsNullOrWhiteSpace(_lines[index]);

    /// <summary>Insert lines before <paramref name="index"/>, which must not be past the last line break.</summary>
    private void InsertLines(int index, IEnumerable<string> lines)
    {
        string end = _newLine == "\r\n" ? "\r" : "";

        // Inserting after a last line that has no line break: give it one, and leave the new last line without.
        if (index == _lines.Count)
        {
            _lines[^1] += end;
            _lines.AddRange(lines.Select(l => l + end));
            _lines[^1] = _lines[^1].TrimEnd('\r');
            return;
        }

        _lines.InsertRange(index, lines.Select(l => l + end));
    }

    /// <summary>Add a section at the end, one blank line after what is there, ending the file with a line break.</summary>
    private void AppendBlock(List<string> block)
    {
        while (_lines.Count > 0 && IsBlank(_lines.Count - 1))
        {
            _lines.RemoveAt(_lines.Count - 1);
        }

        string end = _newLine == "\r\n" ? "\r" : "";
        if (_lines.Count > 0)
        {
            _lines[^1] = _lines[^1].TrimEnd('\r') + end;
            _lines.Add(end);
        }

        _lines.AddRange(block.Select(l => l + end));
        _lines.Add("");
    }
}
