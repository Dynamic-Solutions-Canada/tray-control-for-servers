using System.Diagnostics;
using System.IO;
using TrayControlForServers.Models;

namespace TrayControlForServers.Services.Ssh;

/// <summary>
/// Starts Windows' own SSH client: hidden for readings, or in a terminal for the user. Using it rather than
/// an SSH library means the user's config, keys, agent and jump servers work exactly as they do in a terminal,
/// and the app never sees a key or a password.
/// </summary>
public sealed class SshLauncher : ISshLauncher
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>
    /// Options for a connection nobody is sitting at. They come before the user's config, so they win over it.
    /// </summary>
    private static readonly string[] BackgroundOptions =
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

    /// <summary>Windows' ssh.exe, or another one on PATH, or null.</summary>
    private static string? FindSsh()
    {
        string windows = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
        if (File.Exists(windows))
        {
            return windows;
        }

        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, "ssh.exe"))
            .FirstOrDefault(File.Exists);
    }

    public ISshChannel Open(string alias, string remoteCommand)
    {
        string ssh = FindSsh() ?? throw new SshMissingException();
        string options = string.Join(' ', BackgroundOptions.Select(o => "-o " + o));

        // The script holds no quotes or backslashes (ProbeScript), and "--" keeps the name from being an option.
        return new SshProcess(ssh, $"\"{ssh}\" -T {options} -- {Quote(alias)} \"{remoteCommand}\"");
    }

    /// <summary>
    /// Open a terminal: on a server through ssh, or an ordinary one on this PC. Returns false if it couldn't
    /// be started.
    /// </summary>
    public static bool OpenTerminal(Server server) => server.IsThisPc

        // Windows Terminal opens the user's own default shell; PowerShell is there without it.
        ? Launch("wt.exe", "") || Launch("powershell.exe", "")
        : OpenTerminal(server.Alias);

    /// <summary>
    /// Open a terminal on a server, in the user's default terminal app. It stays open after a failed
    /// connection, so ssh's message can be read. Returns false if it couldn't be started.
    /// </summary>
    private static bool OpenTerminal(string alias)
    {
        if (FindSsh() is not { } ssh)
        {
            return false;
        }

        return IsPlain(alias)
            ? Launch("cmd.exe", $"/d /s /c \"title {alias} & \"{ssh}\" -- {alias} & if errorlevel {SshExit.ConnectionFailed} pause\"")
            : Launch(ssh, "-- " + Quote(alias));
    }

    /// <summary>
    /// Follow a container's log in a terminal, from its last lines on. The window waits for a key at the end,
    /// because the log of a container that stopped ends at once. Returns false if it couldn't be started.
    /// </summary>
    public static bool OpenContainerLogs(string alias, string container)
    {
        // Docker allows only these in a name; checked because it becomes part of a command here and there.
        if (FindSsh() is not { } ssh || !container.All(c => char.IsAsciiLetterOrDigit(c) || "_.-".Contains(c)))
        {
            return false;
        }

        string logs = $"sh -c 'PATH=$PATH:/usr/local/bin:/snap/bin; docker logs --tail {LogLines} -f {container}";
        return IsPlain(alias)
            ? Launch("cmd.exe", $"/d /s /c \"title {alias} - {container} & \"{ssh}\" -t -- {alias} \"{logs}'\" & pause\"")
            : Launch(ssh, $"-t -- {Quote(alias)} \"{logs}; read -r end'\"");
    }

    /// <summary>How much of a log to show from before now.</summary>
    private const int LogLines = 200;

    /// <summary>True for a name that can go through cmd, where characters such as "&amp;" would mean something.</summary>
    private static bool IsPlain(string alias) => alias.All(c => char.IsAsciiLetterOrDigit(c) || "._-@:+".Contains(c));

    /// <summary>Open a file in Notepad: SSH config files have no extension, so no app is registered for them.</summary>
    public static bool OpenInEditor(string path) => Launch("notepad.exe", Quote(path));

    /// <summary>Quote one argument. Names and paths here never hold a quote or end in a backslash.</summary>
    private static string Quote(string argument) => "\"" + argument.Replace("\"", "") + "\"";

    private static bool Launch(string file, string arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = true,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            })?.Dispose();
            return true;
        }
        catch (Exception e)
        {
            Logger.Warn(e, "Couldn't start {File}", file);
            return false;
        }
    }
}
