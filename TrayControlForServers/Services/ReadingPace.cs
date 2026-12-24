namespace TrayControlForServers.Services;

/// <summary>
/// When to take the next reading: often while the user looks, and just often enough otherwise that the graphs
/// have a minute to show when a window opens. The same for the servers and this PC. Used on the UI thread.
/// </summary>
internal sealed class ReadingPace(TimeProvider time, bool watched)
{
    /// <summary>Between readings while a window shows them.</summary>
    private static readonly TimeSpan Watched = TimeSpan.FromSeconds(1);

    /// <summary>Between readings while no window is open. Longer costs less and makes a coarser graph.</summary>
    private static readonly TimeSpan Background = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The least time between two readings, as rates over less would jump about. Also the wait before the second
    /// one: rates need two, so a server that has just connected shows its figures at once.
    /// </summary>
    private static readonly TimeSpan Shortest = TimeSpan.FromMilliseconds(400);

    private TaskCompletionSource _opened = NewSignal();
    private bool _watched = watched;

    /// <summary>A window opened or the last one closed. Opening one takes the next reading at once.</summary>
    public void SetWatched(bool watched)
    {
        _watched = watched;
        if (watched)
        {
            var signal = _opened;
            _opened = NewSignal();
            signal.TrySetResult();
        }
    }

    /// <summary>Wait until the next reading is due.</summary>
    /// <param name="started">When the last one was asked for, a timestamp of the same clock.</param>
    /// <param name="isFirst">True when that was the first one.</param>
    /// <param name="ended">Ends the wait early, for a connection that is gone.</param>
    /// <exception cref="OperationCanceledException"><paramref name="stop"/> was cancelled.</exception>
    public async Task WaitAsync(long started, bool isFirst, Task ended, CancellationToken stop)
    {
        var interval = isFirst ? Shortest : _watched ? Watched : Background;
        await Task.WhenAny(ended, _opened.Task, Until(interval));
        await Task.WhenAny(ended, Until(Shortest));
        stop.ThrowIfCancellationRequested();

        Task Until(TimeSpan due)
        {
            var left = due - time.GetElapsedTime(started);
            return left > TimeSpan.Zero ? Task.Delay(left, time, stop) : Task.CompletedTask;
        }
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
