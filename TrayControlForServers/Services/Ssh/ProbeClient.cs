using System.Globalization;
using TrayControlForServers.Services.Metrics;

namespace TrayControlForServers.Services.Ssh;

/// <summary>
/// Talks to <see cref="ProbeScript"/> over a channel. Reading runs on the thread pool, so an answer of a
/// few hundred lines never touches the UI thread. Requests take turns; jobs run beside them.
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

    /// <summary>One request and its answer at a time.</summary>
    private readonly SemaphoreSlim _turn = new(1, 1);

    /// <summary>
    /// True from sending a request until its whole answer was read. Still true at the next request, it means that one
    /// was given up on: its answer would be taken for the next one's, so the connection is of no more use.
    /// </summary>
    private bool _isAnswerDue;

    /// <summary>The jobs under way, by number. Locked, as answers are read on the thread pool.</summary>
    private readonly Dictionary<string, Job> _jobs = [];
    private int _lastJob;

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
        await _turn.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await SendAndReadAsync(request, token).ConfigureAwait(false);
        }
        finally
        {
            _turn.Release();
        }
    });

    private async Task<IReadOnlyList<string>?> SendAndReadAsync(string request, CancellationToken token)
    {
        if (_isAnswerDue)
        {
            throw new TimeoutException();
        }

        _isAnswerDue = true;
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
                _isAnswerDue = false;
                return lines;
            }

            if (line.StartsWith(ProbeScript.JobMark, StringComparison.Ordinal))
            {
                TakeJobLine(line[ProbeScript.JobMark.Length..]);
            }
            else
            {
                lines.Add(line);
            }
        }

        return null;
    }

    // ── Jobs ────────────────────────────────────────────────────────────
    /// <param name="onLine">Takes each line as it comes, on the thread pool; null to collect them.</param>
    private sealed class Job(Action<string>? onLine)
    {
        public Action<string>? OnLine { get; } = onLine;

        public List<string> Lines { get; } = [];

        public TaskCompletionSource<IReadOnlyList<string>?> Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>
    /// Run a script on the server beside the readings (<see cref="ProbeScript.Job"/>). Its answer arrives between
    /// theirs, so this ends only while something else keeps asking.
    /// </summary>
    /// <param name="limit">How long it may take, or <see cref="Timeout.InfiniteTimeSpan"/>.</param>
    /// <param name="onLine">Takes each line as it arrives, on the thread pool; the answer is empty then.</param>
    /// <returns>What it wrote, or null when it didn't end in time, wrote far too much, or the connection ended.</returns>
    public async Task<IReadOnlyList<string>?> RunJobAsync(string script, TimeSpan limit, CancellationToken cancel, Action<string>? onLine = null)
    {
        var job = new Job(onLine);
        int number = Interlocked.Increment(ref _lastJob);
        string key = number.ToString(CultureInfo.InvariantCulture);
        lock (_jobs)
        {
            _jobs[key] = job;
        }

        try
        {
            return await AskAsync(ProbeScript.Job(number, script), cancel) == null ? null : await job.Ended.Task.WaitAsync(limit, time, cancel);
        }
        catch (TimeoutException)
        {
            return null;
        }
        finally
        {
            lock (_jobs)
            {
                _jobs.Remove(key);   // anything it still sends is ignored
            }
        }
    }

    /// <param name="line">The job's number, then a space and what it wrote, or a full stop when it ended.</param>
    private void TakeJobLine(string line)
    {
        int end = line.IndexOfAny([' ', '.']);
        lock (_jobs)
        {
            if (end < 0 || !_jobs.TryGetValue(line[..end], out var job))
            {
                return;
            }

            if (line[end] == '.')
            {
                job.Ended.TrySetResult(job.Lines);
            }
            else if (job.OnLine is { } take)
            {
                take(line[(end + 1)..]);
            }
            else if (job.Lines.Count < MaxLines)
            {
                job.Lines.Add(line[(end + 1)..]);
            }
            else
            {
                job.Ended.TrySetResult(null);
            }
        }
    }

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
