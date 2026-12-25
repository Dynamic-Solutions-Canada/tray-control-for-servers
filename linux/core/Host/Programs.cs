namespace TrayControlForServers.Core.Host;

/// <summary>Finding the computer's own programs.</summary>
internal static class Programs
{
    /// <summary>
    /// The full path of a program in PATH, or null. Always start programs by this path: given only a name, .NET looks in
    /// the current folder first, which can be one with files the user downloaded.
    /// </summary>
    public static string? Find(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(':', StringSplitOptions.RemoveEmptyEntries)
        .Where(Path.IsPathFullyQualified)
        .Select(folder => Path.Combine(folder, name))
        .FirstOrDefault(File.Exists);
}
