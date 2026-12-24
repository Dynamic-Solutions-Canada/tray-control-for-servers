namespace TrayControlForServers.Services.Config;

/// <summary>The settings the editor offers for a server. Null means "not set", so ssh's own default applies.</summary>
public sealed record SshHostSettings(
    string Alias,
    string? HostName = null,
    string? User = null,
    int? Port = null,
    string? IdentityFile = null,
    string? ProxyJump = null);

/// <summary>A server listed in the SSH config.</summary>
/// <param name="OtherOptions">How many further options its section has, which the editor leaves alone.</param>
/// <param name="FilePath">The file it is written in: the config itself, or one it includes.</param>
/// <param name="CanEdit">
/// False when a simple edit could surprise: it is in an included file, or shares its section with other names.
/// </param>
public sealed record SshHost(SshHostSettings Settings, int OtherOptions, string FilePath, bool CanEdit)
{
    public string Alias => Settings.Alias;
}
