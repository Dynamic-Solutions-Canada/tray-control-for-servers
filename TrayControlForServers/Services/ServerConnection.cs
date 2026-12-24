using TrayControlForServers.Models;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Metrics;
using TrayControlForServers.Services.Ssh;
using TrayControlForServers.Services.Storage;

namespace TrayControlForServers.Services;

/// <summary>
/// Keeps one server connected and read. One SSH connection stays open for as long as the server
/// is in the list; ssh's own keep-alive tells between readings whether the server is still there.
/// <para>Runs on the UI thread between awaits, so it may change its <see cref="Server"/> freely.</para>
/// </summary>
internal sealed class ServerConnection : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>Waits before each new attempt at an unreachable server; the last one repeats.</summary>
    private static readonly TimeSpan[] RetryDelays =
        [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1)];

    /// <summary>How long a server may take to look at its storage; a sleeping disk needs a while to start.</summary>
    private static readonly TimeSpan StorageLimit = TimeSpan.FromSeconds(90);

    private readonly Server _server;
    private readonly ISshLauncher _launcher;
    private readonly TimeProvider _time;
    private readonly ReadingPace _pace;
    private readonly Action _stateChanged;
    private readonly Action _readingChanged;
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Completed and replaced to wake the loop when a retry is asked for or monitoring stops.</summary>
    private TaskCompletionSource _wake = NewSignal();
    private bool _retryNow;

    private DockerChoice _dockerChoice;

    /// <summary>Follows the containers while connected.</summary>
    private DockerMonitor? _docker;

    /// <param name="docker">What the user wants to see of the server's containers.</param>
    /// <param name="stateChanged">Runs after the server's state, failure or facts changed.</param>
    /// <param name="readingChanged">Runs after a new reading.</param>
    public ServerConnection(Server server, ISshLauncher launcher, TimeProvider time, bool watched, DockerChoice docker, Action stateChanged, Action readingChanged)
    {
        _server = server;
        _launcher = launcher;
        _time = time;
        _pace = new ReadingPace(time, watched);
        _dockerChoice = docker;
        _stateChanged = stateChanged;
        _readingChanged = readingChanged;

        server.State = ServerState.Connecting;
        server.Failure = null;
        server.Info = null;
        server.ClearReadings();
        _ = RunAsync();
    }

    /// <summary>A window opened or the last one closed, which decides how often readings are taken.</summary>
    public void SetWatched(bool watched) => _pace.SetWatched(watched);

    /// <summary>The settings about Docker may have changed.</summary>
    public void SetDocker(DockerChoice choice)
    {
        _dockerChoice = choice;
        _docker?.SetChoice(choice);
    }

    /// <summary>Ask the registries for newer images now. Does nothing while not connected.</summary>
    public void CheckImages() => _docker?.CheckNow();

    /// <summary>Do something to the containers. Does nothing while not connected.</summary>
    public void Act(DockerAction action) => _docker?.Act(action);

    /// <summary>Update several stacks, one after another. Does nothing while not connected.</summary>
    public void Update(IReadOnlyList<DockerAction> actions) => _docker?.Update(actions);

    /// <summary>Try again now instead of waiting. Does nothing while connected or already trying.</summary>
    public void Retry()
    {
        if (_server.State != ServerState.Failed)
        {
            return;
        }

        _retryNow = true;
        Wake();
    }

    public void Dispose()
    {
        _stop.Cancel();
        Wake();
    }

    // ── Connecting ──────────────────────────────────────────────────────
    private async Task RunAsync()
    {
        int attempt = 0;
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var (failure, wasOnline) = await ConnectAndReadAsync();
                if (_stop.IsCancellationRequested)
                {
                    return;
                }

                attempt = wasOnline ? 0 : attempt;
                ShowFailure(failure);
                bool asked = await WaitToRetryAsync(failure.RetriesItself ? RetryDelays[Math.Min(attempt, RetryDelays.Length - 1)] : null);
                attempt = asked ? 0 : attempt + 1;
            }
        }
        catch (OperationCanceledException)
        {
            // Monitoring stopped.
        }
        catch (Exception e)
        {
            Logger.Error(e, "Monitoring {Server} stopped unexpectedly", _server.Alias);
        }
    }

    /// <summary>One connection from start to end. Returns why it ended and whether it had been working.</summary>
    private async Task<(ConnectionFailure Failure, bool WasOnline)> ConnectAndReadAsync()
    {
        ISshChannel channel;
        try
        {
            // Starting a process takes long enough to notice when several servers connect at once.
            channel = await Task.Run(() => _launcher.Open(_server.Alias, ProbeScript.Command));
        }
        catch (SshMissingException)
        {
            return (ConnectionFailure.SshMissing, false);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or System.IO.IOException)
        {
            Logger.Warn(e, "Couldn't start ssh for {Server}", _server.Alias);
            return (ConnectionFailure.Of(FailureKind.Unreachable, "failure.unreachable"), false);
        }

        using (channel)
        {
            bool online = false;
            try
            {
                var probe = new ProbeClient(channel, _time);
                if (await probe.WaitForHelloAsync(_stop.Token) && await probe.AskAsync(ProbeScript.InfoRequest, _stop.Token) is { } answer)
                {
                    // Monitoring may have stopped while the answer was on its way; the server is not ours to change then.
                    _stop.Token.ThrowIfCancellationRequested();
                    var info = ServerInfo.Parse(answer);
                    _server.Info = info;
                    if (!info.HasReadings)
                    {
                        return (ConnectionFailure.Unreadable, true);
                    }

                    online = true;
                    ShowOnline(info);
                    await WatchAsync(channel, probe, info);
                }
            }
            catch (TimeoutException)
            {
                return (online ? ConnectionFailure.NotAnswering : ConnectionFailure.Of(FailureKind.Unreachable, "failure.timeout"), online);
            }
            catch (FormatException e)
            {
                Logger.Warn(e, "Unexpected counters from {Server}", _server.Alias);
                return (ConnectionFailure.Unreadable, online);
            }

            var exit = await channel.Ended.WaitAsync(_stop.Token);
            Logger.Info("{Server}: ssh ended with {Code}: {Error}", _server.Alias, exit.ExitCode, exit.ErrorText.Trim());
            return (ConnectionFailure.From(exit, online), online);
        }
    }

    // ── Reading ─────────────────────────────────────────────────────────
    /// <summary>Take readings, and follow the containers and storage beside them, until the connection ends.</summary>
    private async Task WatchAsync(ISshChannel channel, ProbeClient probe, ServerInfo info)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _docker = new DockerMonitor(_server, probe, _time, _dockerChoice, _stateChanged, ended.Token);
        _ = StorageMonitor.WatchAsync(_server, async () =>
            await probe.RunJobAsync(StorageScript.Read, StorageLimit, ended.Token) is { } lines ? StorageScript.Parse(lines) : null,
            _time, _stateChanged, ended.Token);
        try
        {
            await ReadUntilEndedAsync(channel, probe, info);
        }
        finally
        {
            _docker = null;
            await ended.CancelAsync();
        }
    }

    /// <summary>Take readings, at the pace's intervals, until the connection ends.</summary>
    private async Task ReadUntilEndedAsync(ISshChannel channel, ProbeClient probe, ServerInfo info)
    {
        ServerSample? previous = null;
        while (!channel.Ended.IsCompleted)
        {
            long started = _time.GetTimestamp();
            if (await probe.AskAsync(ProbeScript.SampleRequest, _stop.Token) is not { } answer)
            {
                return;
            }

            _stop.Token.ThrowIfCancellationRequested();
            var sample = ServerSample.Parse(answer, info);
            if (previous != null && ServerReading.Between(previous, sample) is { } reading)
            {
                _server.Reading = reading;
                _server.History.Add(reading);
                _docker?.ReadProgress();
                _readingChanged();
            }

            bool isFirst = previous == null;
            previous = sample;
            await _pace.WaitAsync(started, isFirst, channel.Ended, _stop.Token);
        }
    }

    // ── Waiting ─────────────────────────────────────────────────────────
    /// <summary>
    /// Wait before the next attempt: for <paramref name="delay"/>, or without limit when null, and in both
    /// cases until <see cref="Retry"/>.
    /// </summary>
    /// <returns>True when the user or a file change asked for the attempt.</returns>
    private async Task<bool> WaitToRetryAsync(TimeSpan? delay)
    {
        using var cancelDelay = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var timer = delay is { } d ? Task.Delay(d, _time, cancelDelay.Token) : Task.Delay(Timeout.InfiniteTimeSpan, cancelDelay.Token);
        while (!_retryNow && !timer.IsCompleted)
        {
            await Task.WhenAny(timer, WakeSignal());
            _stop.Token.ThrowIfCancellationRequested();
        }

        await cancelDelay.CancelAsync();
        if (!_retryNow)
        {
            return false;
        }

        // An attempt somebody asked for shows as one; the automatic ones stay quietly "offline".
        _retryNow = false;
        _server.State = ServerState.Connecting;
        _server.Failure = null;
        _stateChanged();
        return true;
    }

    private Task WakeSignal() => _wake.Task;

    private void Wake()
    {
        var signal = _wake;
        _wake = NewSignal();
        signal.TrySetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    // ── Showing ─────────────────────────────────────────────────────────
    private void ShowOnline(ServerInfo info)
    {
        Logger.Info("{Server}: connected ({Os}, {Cores} processors, container={Container})", _server.Alias, info.OsName, info.Cores, info.IsContainer);
        _server.State = ServerState.Online;
        _server.Failure = null;
        _stateChanged();
    }

    /// <summary>Show why the server isn't being read. Repeating the same failure changes nothing on screen.</summary>
    private void ShowFailure(ConnectionFailure failure)
    {
        bool same = _server.State == ServerState.Failed && _server.Failure?.Message.Key == failure.Message.Key;
        _server.ClearReadings();
        _server.State = ServerState.Failed;
        _server.Failure = failure;
        if (!same)
        {
            _stateChanged();
        }
    }
}
