using TrayControlForServers.Models;
using TrayControlForServers.Services.Ssh;

namespace TrayControlForServers.Services.Docker;

/// <summary>What the user wants to see of Docker.</summary>
/// <param name="Show">Look at the containers at all.</param>
/// <param name="CheckUpdates">Also have the server ask registries for newer images.</param>
/// <param name="StackFolders">Where to look for stacks that are down (<see cref="Docker.StackFolders"/>), or null for nowhere.</param>
public readonly record struct DockerChoice(bool Show, bool CheckUpdates, string? StackFolders = null);

/// <summary>
/// Keeps a connected server's containers up to date, over the same connection as the readings and without
/// holding them up. Used on the UI thread; lives as long as the connection.
/// </summary>
internal sealed class DockerMonitor
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>Between two looks at the containers. Docker takes a noticeable moment to list them, so not every second.</summary>
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(30);

    /// <summary>Longer than the script's own limits, and the wait for the next reading that brings the answer.</summary>
    private static readonly TimeSpan JobLimit = TimeSpan.FromSeconds(90);

    private readonly Server _server;
    private readonly ProbeClient _probe;
    private readonly TimeProvider _time;
    private readonly Action _changed;
    private readonly CancellationToken _stop;

    private DockerChoice _choice;
    private IReadOnlyList<string> _lastAnswer = [];
    private bool _hasAnswer;

    /// <summary>The updates whose turn hasn't come, and whether something works through them.</summary>
    private readonly Queue<DockerOperation> _queue = new();
    private bool _isUpdating;
    private TaskCompletionSource _wake = NewSignal();

    /// <param name="changed">Runs after what the server shows about Docker changed.</param>
    /// <param name="stop">Cancelled when the connection ends.</param>
    public DockerMonitor(Server server, ProbeClient probe, TimeProvider time, DockerChoice choice, Action changed, CancellationToken stop)
    {
        _server = server;
        _probe = probe;
        _time = time;
        _choice = choice;
        _changed = changed;
        _stop = stop;
        _ = RunAsync(LookAsync);
        _ = RunAsync(CheckAsync);
    }

    /// <summary>The settings changed.</summary>
    public void SetChoice(DockerChoice choice)
    {
        if (choice != _choice)
        {
            _choice = choice;
            Show();
            Wake();
        }
    }

    /// <summary>Ask the registries about every image again.</summary>
    public void CheckNow()
    {
        _server.ImageUpdates.CheckAgain();
        Wake();
    }

    // ── Acting ──────────────────────────────────────────────────────────
    /// <summary>Do what the user asked. Does nothing while the same stack is still busy with something else.</summary>
    public void Act(DockerAction action)
    {
        var operations = _server.DockerOperations;
        if (operations.TryGetValue(action.Stack, out var last) && last.IsUnderWay)
        {
            return;
        }

        Logger.Info("{Server}: {Verb} {Target}", _server.Alias, action.Verb, action.Target);
        var operation = operations[action.Stack] = new DockerOperation(action);
        _changed();
        _ = RunAsync(() => ActAsync(operation));
    }

    /// <summary>
    /// Update several stacks, one after another: together they would compete for the line and the disk. Leaves out
    /// a stack that is busy with something else.
    /// </summary>
    public void Update(IReadOnlyList<DockerAction> actions)
    {
        var operations = _server.DockerOperations;
        foreach (var action in actions.Where(a => !(operations.TryGetValue(a.Stack, out var last) && last.IsUnderWay)))
        {
            _queue.Enqueue(operations[action.Stack] = new DockerOperation(action, isBatch: true));
        }

        _changed();
        if (!_isUpdating)
        {
            _ = RunAsync(WorkThroughQueueAsync);
        }
    }

    /// <summary>Do what waits, one at a time. One that fails doesn't hold up the rest, which has nothing to do with it.</summary>
    private async Task WorkThroughQueueAsync()
    {
        _isUpdating = true;
        try
        {
            while (!_stop.IsCancellationRequested && _queue.TryDequeue(out var operation))
            {
                if (_server.DockerOperations.GetValueOrDefault(operation.Action.Stack) != operation)
                {
                    continue;   // the user took it off the list
                }

                Logger.Info("{Server}: {Verb} {Target} in {Stack}", _server.Alias, operation.Action.Verb, operation.Action.Target, operation.Action.Stack);
                operation.Begin();
                _changed();
                await ActAsync(operation);
            }
        }
        finally
        {
            _isUpdating = false;
            foreach (var operation in _queue)
            {
                operation.GiveUp();
            }

            _queue.Clear();
            _changed();
        }
    }

    /// <summary>Bring the progress of what is under way up to date.</summary>
    public void ReadProgress()
    {
        foreach (var operation in _server.DockerOperations.Values)
        {
            operation.Refresh();
        }
    }

    /// <summary>
    /// Run an action to its end, however long that takes: a large image on a slow line needs its time, and
    /// giving up here wouldn't stop it there.
    /// </summary>
    private async Task ActAsync(DockerOperation operation)
    {
        try
        {
            bool ended = await _probe.RunJobAsync(DockerActionScript.For(operation.Action), Timeout.InfiniteTimeSpan, _stop, operation.Add) != null;
            _stop.ThrowIfCancellationRequested();
            await LookOnceAsync();   // so the containers below the result are the new ones
            operation.End(wasLost: !ended);
        }
        catch (OperationCanceledException)
        {
            operation.End(wasLost: true);   // unless it had already said how it went
        }

        Logger.Info("{Server}: {Verb} {Target} ended: {State}", _server.Alias, operation.Action.Verb, operation.Action.Target, operation.State);

        if (operation is { State: OperationState.Done, Action.Verb: DockerVerb.Recreate })
        {
            // The pull may have brought a newer build than the registry named at the last check.
            _server.ImageUpdates.Forget(operation.Action.Containers.Select(c => c.Image));
            if (!_stop.IsCancellationRequested)
            {
                Show();
                Wake();
            }
        }

        // The containers show for themselves that they started, stopped or went; only what they don't tell stays. Of
        // several updates only the failed ones do, or there would be a result to close for each.
        if (operation.State == OperationState.Done && (operation.IsBatch || !operation.HasMoreToTell))
        {
            _server.DockerOperations.Remove(operation.Action.Stack);
        }

        _changed();
    }

    // ── Loops ───────────────────────────────────────────────────────────
    private async Task RunAsync(Func<Task> loop)
    {
        try
        {
            await loop();
        }
        catch (OperationCanceledException)
        {
            // The connection ended.
        }
        catch (Exception e)
        {
            Logger.Error(e, "Watching Docker on {Server} stopped unexpectedly", _server.Alias);
        }
    }

    /// <summary>List the containers now and then.</summary>
    private async Task LookAsync()
    {
        while (true)
        {
            if (_choice.Show)
            {
                bool isFirst = !_hasAnswer;
                await LookOnceAsync();
                if (isFirst)
                {
                    Wake();   // now there are images to check
                }
            }

            await WaitAsync(LookEvery);
        }
    }

    private async Task LookOnceAsync()
    {
        var answer = await _probe.RunJobAsync(DockerScript.Status(StackFolders.Split(_choice.StackFolders)), JobLimit, _stop);
        _stop.ThrowIfCancellationRequested();
        _lastAnswer = answer ?? [];
        _hasAnswer = true;
        Show();
    }

    /// <summary>Ask the registries, one image at a time, about those that weren't checked for a day.</summary>
    private async Task CheckAsync()
    {
        var updates = _server.ImageUpdates;
        updates.IsChecking = false;   // a check that was under way when the last connection broke
        while (true)
        {
            while (_choice is { Show: true, CheckUpdates: true } && updates.NextDue(Images(), _time.GetUtcNow()) is { } image)
            {
                if (!updates.IsChecking)
                {
                    updates.IsChecking = true;
                    _changed();
                }

                var answer = await _probe.RunJobAsync(DockerScript.RemoteDigest(image), JobLimit, _stop);
                _stop.ThrowIfCancellationRequested();
                updates.Add(image, answer?.FirstOrDefault(l => l.StartsWith("sha256:", StringComparison.Ordinal)), _time.GetUtcNow());
            }

            if (updates.IsChecking)
            {
                updates.IsChecking = false;
                Show();
                _changed();
            }

            await WaitAsync(LookEvery);
        }
    }

    /// <summary>Each image the server's containers use, once.</summary>
    private IEnumerable<string> Images() => _server.Docker?.Containers.Select(c => c.Image).Distinct() ?? [];

    /// <summary>Work out what to show from the last answer, and tell when it changed.</summary>
    private void Show()
    {
        var status = _choice.Show && _hasAnswer
            ? DockerStatus.Parse(_lastAnswer, image => _choice.CheckUpdates ? _server.ImageUpdates.DigestOf(image) : null)
            : null;
        if (!DockerStatus.Same(status, _server.Docker))
        {
            _server.Docker = status;
            _changed();
        }
    }

    // ── Waiting ─────────────────────────────────────────────────────────
    private async Task WaitAsync(TimeSpan time)
    {
        await Task.WhenAny(Task.Delay(time, _time, _stop), _wake.Task);
        _stop.ThrowIfCancellationRequested();
    }

    private void Wake()
    {
        var signal = _wake;
        _wake = NewSignal();
        signal.TrySetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
