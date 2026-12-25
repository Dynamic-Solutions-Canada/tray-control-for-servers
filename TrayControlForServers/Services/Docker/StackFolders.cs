using System.Text.RegularExpressions;

namespace TrayControlForServers.Services.Docker;

/// <summary>
/// The folders on a server that hold a folder per compose stack, such as /servers. Docker forgets a stack that is down,
/// so these are how the app still knows of it. Kept as the user typed them, with a comma between several.
/// </summary>
public static partial class StackFolders
{
    /// <summary>The folders by themselves, without the slash some end in.</summary>
    public static IReadOnlyList<string> Split(string? text) =>
        [.. (text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(f => f.TrimEnd('/')).Distinct()];

    /// <summary>The text key of what is wrong with them, or null.</summary>
    public static string? Problem(string? text) => Split(text).All(f => FullPath().IsMatch(f)) ? null : "editor.stack-folders-invalid";

    /// <summary>A full path, or one in the account's home folder. No control characters: a script is one line.</summary>
    [GeneratedRegex(@"^~?/[^\p{Cc}]+\z")]
    private static partial Regex FullPath();
}
