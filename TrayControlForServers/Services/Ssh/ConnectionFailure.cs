using WinUIAppKit.Localization;

namespace TrayControlForServers.Services.Ssh;

/// <summary>Why a server isn't being read, which decides what the app does next.</summary>
public enum FailureKind
{
    /// <summary>No answer. Usually passes by itself, so the app keeps trying.</summary>
    Unreachable,

    /// <summary>The server refused the sign-in. Trying again on a timer could get this PC blocked.</summary>
    SignInRefused,

    /// <summary>First contact: nobody has confirmed the server's identity yet.</summary>
    IdentityUnknown,

    /// <summary>The server's identity isn't the one confirmed before: a reinstall, or someone in between.</summary>
    IdentityChanged,

    /// <summary>ssh can't use the config, or isn't installed.</summary>
    Setup,

    /// <summary>Signed in, but there is nothing to read (not Linux, or commands aren't allowed).</summary>
    NoReadings,
}

/// <summary>One failed or ended connection.</summary>
/// <param name="Message">What to tell the user.</param>
public sealed record ConnectionFailure(FailureKind Kind, LocalizedMessage Message)
{
    /// <summary>
    /// True when trying again on a timer makes sense. Everything else needs the user, and waits for Retry
    /// or a change to the SSH files.
    /// </summary>
    public bool RetriesItself => Kind == FailureKind.Unreachable;

    public static ConnectionFailure Of(FailureKind kind, string key) => new(kind, new LocalizedMessage(key));

    public static ConnectionFailure SshMissing { get; } = Of(FailureKind.Setup, "failure.ssh-missing");

    public static ConnectionFailure NotAnswering { get; } = Of(FailureKind.Unreachable, "failure.lost");

    public static ConnectionFailure Unreadable { get; } = Of(FailureKind.NoReadings, "failure.no-readings");

    /// <summary>
    /// Work out what happened from ssh's own words. They are always English, whatever the PC's language.
    /// The order matters: a changed identity also prints the line for an unknown one.
    /// </summary>
    /// <param name="wasConnected">True when the server had been answering, so an ending is a lost connection.</param>
    public static ConnectionFailure From(SshExit exit, bool wasConnected)
    {
        foreach (var (text, kind, key) in KnownErrors)
        {
            if (exit.ErrorText.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                return Of(kind, key);
            }
        }

        if (wasConnected)
        {
            return NotAnswering;
        }

        // Any code but ssh's own means the sign-in worked and the remote side ended the command.
        return exit.ExitCode == SshExit.ConnectionFailed ? Of(FailureKind.Unreachable, "failure.unreachable") : Unreadable;
    }

    private static readonly (string Text, FailureKind Kind, string Key)[] KnownErrors =
    [
        ("REMOTE HOST IDENTIFICATION HAS CHANGED", FailureKind.IdentityChanged, "failure.identity-changed"),
        ("host key is known for", FailureKind.IdentityUnknown, "failure.identity-unknown"),
        ("Host key verification failed", FailureKind.IdentityUnknown, "failure.identity-unknown"),
        ("Bad configuration option", FailureKind.Setup, "failure.config"),
        ("Bad owner or permissions", FailureKind.Setup, "failure.config-permissions"),
        ("bad configuration options", FailureKind.Setup, "failure.config"),
        ("Permission denied", FailureKind.SignInRefused, "failure.sign-in"),
        ("Too many authentication failures", FailureKind.SignInRefused, "failure.sign-in"),
        ("Could not resolve hostname", FailureKind.Unreachable, "failure.name"),
        ("Connection refused", FailureKind.Unreachable, "failure.refused"),
        ("timed out", FailureKind.Unreachable, "failure.timeout"),
    ];
}
