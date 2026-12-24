using TrayControlForServers.Services.Metrics;

namespace TrayControlForServers.Services.Ssh;

/// <summary>
/// Talks to <see cref="ProbeScript"/> over a channel. Reading runs on the thread pool, so an answer of a
/// few hundred lines never touches the UI thread.
/// </summary>
/// <remarks>Every method throws <see cref="TimeoutException"/> when the server stops answering.</remarks>
public sealed class ProbeClient(ISshChannel channel, TimeProvider time)
{
    /// <summary>Connecting (10 s at most, see SshLauncher), signing in, and a slow server's login scripts.</summary>
    private static readonly TimeSpan HelloLimit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// ssh notices a dead connection by itself after 15 s; this only covers a server that is alive but stuck.
    /// </summary>
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(20);

    /// <summary>An answer is a few hundred lines at most. More means this isn't the script talking.</summary>
    private const int MaxLines = 20_000;

    /// <summary>Wait for the script to start. False when the connection ended first.</summary>
    public Task<bool> WaitForHelloAsync(CancellationToken cancel) => WithLimit(HelloLimit, cancel, async token =>
    {
        for (int i = 0; i < MaxLines; i++)
        {
            string? line = await channel.ReadLineAsync(token).ConfigureAwait(false);
            if (line == null)
            {
                return false;
            }

            if (line.Trim() == ProbeScript.Hello)
            {
                return true;
            }
        }

        return false;
    });

    /// <summary>Ask for something and collect the answer's lines. Null when the connection ended.</summary>
    public Task<IReadOnlyList<string>?> AskAsync(string request, CancellationToken cancel) => WithLimit(AnswerLimit, cancel, async token =>
    {
        await channel.SendLineAsync(request, token).ConfigureAwait(false);

        var lines = new List<string>();
        while (lines.Count < MaxLines)
        {
            string? line = await channel.ReadLineAsync(token).ConfigureAwait(false);
            if (line == null)
            {
                return null;
            }

            if (line == ProbeScript.EndOfAnswer)
            {
                return (IReadOnlyList<string>?)lines;
            }

            lines.Add(line);
        }

        return null;
    });

    private async Task<T> WithLimit<T>(TimeSpan limit, CancellationToken cancel, Func<CancellationToken, Task<T>> work)
    {
        using var timer = new CancellationTokenSource(limit, time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(cancel, timer.Token);
        try
        {
            return await Task.Run(() => work(both.Token), both.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timer.IsCancellationRequested && !cancel.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }
}
