using System.Text;

namespace TrayControlForServers.Services.Config;

/// <summary>
/// One line of an SSH config file, split so its value can change while everything around it (indent,
/// the keyword's own spelling, the separator, a comment at the end) stays as the user wrote it.
/// </summary>
/// <param name="Keyword">The option's name as written, or empty for a blank or comment line.</param>
internal sealed record SshConfigLine(string Indent, string Keyword, string Separator, string RawValue, string Trailing)
{
    public bool Is(string keyword) => string.Equals(Keyword, keyword, StringComparison.OrdinalIgnoreCase);

    /// <summary>The value's words, with quotes removed ("Host a b" gives two).</summary>
    public IReadOnlyList<string> Words => SplitWords(RawValue);

    /// <summary>The whole value as one string, with quotes removed.</summary>
    public string Value => string.Join(' ', Words);

    /// <summary>The line with another value, quoted if it needs it.</summary>
    public string WithValue(string value) => Indent + Keyword + Separator + Quote(value) + Trailing;

    public static SshConfigLine Parse(string text)
    {
        int start = 0;
        while (start < text.Length && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        if (start == text.Length || text[start] == '#')
        {
            return new SshConfigLine(text[..start], "", "", "", text[start..]);
        }

        int keywordEnd = start;
        while (keywordEnd < text.Length && !char.IsWhiteSpace(text[keywordEnd]) && text[keywordEnd] != '=')
        {
            keywordEnd++;
        }

        // The separator is white space, with at most one "=".
        int valueStart = keywordEnd;
        bool equals = false;
        while (valueStart < text.Length && (char.IsWhiteSpace(text[valueStart]) || (text[valueStart] == '=' && !equals)))
        {
            equals |= text[valueStart] == '=';
            valueStart++;
        }

        int valueEnd = EndOfValue(text, valueStart);
        return new SshConfigLine(text[..start], text[start..keywordEnd], text[keywordEnd..valueStart], text[valueStart..valueEnd], text[valueEnd..]);
    }

    /// <summary>Where the value stops: before trailing white space, or before an unquoted "#" that starts a word.</summary>
    private static int EndOfValue(string text, int start)
    {
        bool quoted = false;
        int end = start;
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                quoted = !quoted;
            }

            if (c == '#' && !quoted && (i == start || char.IsWhiteSpace(text[i - 1])))
            {
                break;
            }

            if (quoted || !char.IsWhiteSpace(c))
            {
                end = i + 1;
            }
        }

        return end;
    }

    private static List<string> SplitWords(string value)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        bool quoted = false, any = false;
        foreach (char c in value)
        {
            if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any)
                {
                    words.Add(word.ToString());
                }

                word.Clear();
                any = false;
            }
            else
            {
                word.Append(c);
                any = true;
            }
        }

        if (any)
        {
            words.Add(word.ToString());
        }

        return words;
    }

    /// <summary>Quote a value ssh would otherwise split or cut short. Values holding a quote are refused before this.</summary>
    public static string Quote(string value) =>
        value.Any(char.IsWhiteSpace) || value.Contains('#') ? $"\"{value}\"" : value;
}
