namespace TrayControlForServers.Core.Host;

/// <summary>
/// The one thread the monitoring service lives on, as it does on the Windows app's interface thread: what is posted here,
/// which includes everything after an await, runs in order.
/// </summary>
public sealed class MainLoop : SynchronizationContext
{
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();
    private bool _isEnding;

    /// <summary>Safe on any thread.</summary>
    public override void Post(SendOrPostCallback d, object? state)
    {
        lock (_queue)
        {
            _queue.Enqueue((d, state));
            Monitor.Pulse(_queue);
        }
    }

    public override void Send(SendOrPostCallback d, object? state) =>
        throw new NotSupportedException("Nothing here may wait for the main thread.");

    /// <summary>Leave <see cref="Run"/> once what is already posted is done. Safe on any thread.</summary>
    public void End() => Post(_ => _isEnding = true, null);

    /// <summary>Run <paramref name="start"/>, then what is posted, on this thread until <see cref="End"/>.</summary>
    public void Run(Action start)
    {
        var before = Current;
        SetSynchronizationContext(this);
        try
        {
            start();
            while (!_isEnding)
            {
                (SendOrPostCallback Callback, object? State) item;
                lock (_queue)
                {
                    while (_queue.Count == 0)
                    {
                        Monitor.Wait(_queue);
                    }

                    item = _queue.Dequeue();
                }

                item.Callback(item.State);
            }
        }
        finally
        {
            SetSynchronizationContext(before);
        }
    }
}
