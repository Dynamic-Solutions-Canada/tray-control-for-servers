namespace TrayControlForServers.Services.Ssh;

/// <summary>How the app runs ssh by itself, the same on every system.</summary>
public static class SshOptions
{
    /// <summary>
    /// Options for a connection nobody is sitting at. They come before the user's config, so they win over it.
    /// </summary>
    public static IReadOnlyList<string> Background { get; } =
    [
        // Fail instead of asking for a password, and never accept a server's identity by itself.
        "BatchMode=yes",
        "StrictHostKeyChecking=yes",
        "UpdateHostKeys=no",

        // Give up on a silent server: 10 s to connect, then after three unanswered checks 5 s apart.
        "ConnectTimeout=10",
        "ServerAliveInterval=5",
        "ServerAliveCountMax=3",

        // Readings repeat almost entirely, so this cuts them to about a tenth.
        "Compression=yes",

        // Whatever the config sets up for the user's own sessions must not happen in the background too.
        "ClearAllForwardings=yes",
        "ForwardAgent=no",
        "ForwardX11=no",
        "PermitLocalCommand=no",
        "RemoteCommand=none",
        "RequestTTY=no",
        "SessionType=default",
        "StdinNull=no",
        "ForkAfterAuthentication=no",
        "ControlMaster=no",
        "ControlPath=none",
        "LogLevel=ERROR",
    ];
}
