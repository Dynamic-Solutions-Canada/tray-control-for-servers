using System.Diagnostics;
using TrayControlForServers.Services.Ssh;

namespace TrayControlForServers.Core.Host;

/// <summary>
/// A running program as lines of text in both directions: ssh, or a shell on this computer. Ordinary pipes do here;
/// only Windows' ssh needs more.
/// </summary>
public sealed class ProcessChannel : ISshChannel
{
    /// <summary>As much of the error output as the log and <see cref="ConnectionFailure"/> can use.</summary>
    private const int MostErrorText = 16 * 1024;

    private readonly Process _process;

    /// <param name="program">The program's full path and its arguments, passed on as they are.</param>
    /// <exception cref="System.ComponentModel.Win32Exception">It couldn't be started.</exception>
    public ProcessChannel(IReadOnlyList<string> program)
    {
        // nice makes way for everything else on the computer; it then becomes the program itself, so there is still
        // one process to end.
        string[] command = Programs.Find("nice") is { } nice ? [nice, "-n", "10", .. program] : [.. program];
        var start = new ProcessStartInfo(command[0], command[1..])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        _process = Process.Start(start)!;
        Ended = WaitAsync();
    }

    public Task<SshExit> Ended { get; }

    public async Task SendLineAsync(string line, CancellationToken cancel)
    {
        try
        {
            await _process.StandardInput.WriteAsync((line + "\n").AsMemory(), cancel).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // It has ended; whoever reads the answer finds out.
        }
    }

    public async Task<string?> ReadLineAsync(CancellationToken cancel)
    {
        try
        {
            return await _process.StandardOutput.ReadLineAsync(cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        try
        {
            _process.Kill();
        }
        catch (InvalidOperationException)
        {
            // Ended already.
        }
    }

    private async Task<SshExit> WaitAsync()
    {
        string errors = await ReadErrorsAsync().ConfigureAwait(false);
        await _process.WaitForExitAsync().ConfigureAwait(false);
        return new SshExit(_process.ExitCode, errors);
    }

    /// <summary>Read all of the error output, so the program never waits for room in the pipe, and keep its beginning.</summary>
    private async Task<string> ReadErrorsAsync()
    {
        var kept = new System.Text.StringBuilder();
        char[] buffer = new char[1024];
        try
        {
            while (await _process.StandardError.ReadAsync(buffer).ConfigureAwait(false) is > 0 and var read)
            {
                kept.Append(buffer, 0, Math.Min(read, MostErrorText - kept.Length));
            }
        }
        catch (IOException)
        {
            // What was read until now has to do.
        }

        return kept.ToString();
    }
}
