namespace TrayControlForServers.Services.Docker;

/// <summary>The order of a server's stacks on its page. Saved as a number, so never reorder these.</summary>
public enum StackSort
{
    /// <summary>Under a heading per <see cref="StackStatus"/>, the most pressing first, then by name.</summary>
    Status,

    Name,

    /// <summary>The most image updates first, then by name.</summary>
    Updates,
}
