using System.Text.RegularExpressions;

namespace TrayControlForServers.Services.Docker;

/// <summary>A compose stack in one of the user's <see cref="StackFolders"/>, whether it has containers or not.</summary>
/// <param name="Name">The project name compose gives it when it is started there.</param>
/// <param name="Folder">The folder with its compose file.</param>
internal sealed partial record FoundStack(string Name, string Folder)
{
    /// <summary>Read the "s" and "n" lines of <see cref="DockerScript.Status"/>.</summary>
    public static IReadOnlyList<FoundStack> Read(IReadOnlyList<string> lines)
    {
        // The compose file each stack uses, and the names that files give, by file.
        var files = new List<string>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in lines)
        {
            if (line.StartsWith("s|", StringComparison.Ordinal))
            {
                files.Add(line[2..]);
            }
            else if (NameLine().Match(line) is { Success: true } name)
            {
                names.TryAdd(name.Groups["file"].Value, name.Groups["name"].Value);
            }
        }

        return [.. files.Select(file => Of(file, names)).Where(stack => stack.Name.Length > 0)];
    }

    private static FoundStack Of(string file, Dictionary<string, string> names)
    {
        string folder = file[..file.LastIndexOf('/')];
        string name = names.GetValueOrDefault(folder + "/.env") ?? names.GetValueOrDefault(file) ?? FromFolder(folder);
        return new FoundStack(name, folder);
    }

    /// <summary>Compose's own rule for a stack that isn't given a name.</summary>
    private static string FromFolder(string folder) =>
        NotInName().Replace(folder[(folder.LastIndexOf('/') + 1)..].ToLowerInvariant(), "").TrimStart('_', '-');

    /// <summary>
    /// A line of a compose file (name: shop) or of its .env (COMPOSE_PROJECT_NAME=shop), after the file it is in. One
    /// that is put together from variables isn't taken: only compose can work that out.
    /// </summary>
    [GeneratedRegex("""^n\|(?<file>/.*?/(\.env(?=:C)|[a-z-]+\.ya?ml(?=:n))):(COMPOSE_PROJECT_NAME=|name:)\s*["']?(?<name>[a-z0-9][a-z0-9_-]*)["']?\s*(#.*)?\z""")]
    private static partial Regex NameLine();

    [GeneratedRegex("[^a-z0-9_-]")]
    private static partial Regex NotInName();
}
