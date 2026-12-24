namespace TrayControlForServers.Services.Ssh;

/// <summary>How an ssh connection ended.</summary>
/// <param name="ExitCode">255 when ssh itself failed; otherwise the remote command's own code.</param>
/// <param name="ErrorText">What ssh wrote to its error output, in English.</param>
public readonly record struct SshExit(int ExitCode, string ErrorText)
{
    /// <summary>ssh's own exit code for "couldn't connect or sign in, or the connection broke".</summary>
    public const int ConnectionFailed = 255;
}

/// <summary>
/// A running remote command, as lines of text in both directions. Disposing it ends the connection.
/// </summary>
public interface ISshChannel : IDisposable
{
    /// <summary>Completes when the connection has ended, for whatever reason. Never faults.</summary>
    Task<SshExit> Ended { get; }

    /// <summary>Send one line. A connection that is already gone is reported by <see cref="ReadLineAsync"/>, not here.</summary>
    Task SendLineAsync(string line, CancellationToken cancel);

    /// <summary>The next line from the server, or null when there will be no more.</summary>
    Task<string?> ReadLineAsync(CancellationToken cancel);
}

/// <summary>Opens connections to servers in the user's SSH config.</summary>
public interface ISshLauncher
{
    /// <summary>Start connecting. Failing to connect shows as the channel ending, not as an exception here.</summary>
    /// <param name="alias">The server's name in the SSH config.</param>
    /// <exception cref="SshMissingException">Windows' SSH client isn't installed.</exception>
    ISshChannel Open(string alias, string remoteCommand);
}

/// <summary>There is no ssh.exe on this PC.</summary>
public sealed class SshMissingException() : Exception("ssh.exe was not found");
