namespace TrayControlForServers.Services.Metrics;

/// <summary>An answer from <see cref="ProbeScript"/> split into its <c>@name</c> sections.</summary>
internal sealed class ProbeSections
{
    private readonly Dictionary<string, List<string>> _sections = new(StringComparer.Ordinal);

    /// <summary>Split the answer's lines. Lines before the first section are ignored.</summary>
    public static ProbeSections Split(IEnumerable<string> lines)
    {
        var result = new ProbeSections();
        List<string>? current = null;

        foreach (string line in lines)
        {
            if (line.StartsWith('@'))
            {
                result._sections[line[1..].Trim()] = current = [];
            }
            else
            {
                current?.Add(line);
            }
        }

        return result;
    }

    /// <summary>A section's lines; empty when the server didn't send it.</summary>
    public IReadOnlyList<string> Lines(string name) => _sections.TryGetValue(name, out var lines) ? lines : [];

    /// <summary>A section's first line, trimmed, or empty.</summary>
    public string First(string name) => Lines(name) is [var first, ..] ? first.Trim() : "";
}
