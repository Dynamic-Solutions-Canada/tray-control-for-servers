namespace TrayControlForServers.Models;

/// <summary>A server the user put in the app's list. Everything else about it is in the SSH config.</summary>
/// <param name="Name">Its name in the SSH config.</param>
/// <param name="DisplayName">What the app calls it instead, or null for the same name.</param>
/// <param name="LinkMegabits">Its network link speed as the user entered it, or null; used only where the server reports none.</param>
/// <param name="ShowDocker">False when the user doesn't want to see its containers.</param>
/// <param name="StackFolders">Where its compose stacks are, as the user typed it, or null; see <see cref="Services.Docker.StackFolders"/>.</param>
public sealed record AddedServer(string Name, string? DisplayName = null, int? LinkMegabits = null, bool ShowDocker = true, string? StackFolders = null);
