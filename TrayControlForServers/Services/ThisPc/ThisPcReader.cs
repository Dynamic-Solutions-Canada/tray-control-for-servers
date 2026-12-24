using TrayControlForServers.Models;
using TrayControlForServers.Services.Metrics;
using TrayControlForServers.Services.Storage;

namespace TrayControlForServers.Services.ThisPc;

/// <summary>
/// Takes this PC's readings at the servers' pace. There is no connection, so there is nothing to retry. Used on
/// the UI thread, where the callback runs too; the counters are read on another one.
/// </summary>
public sealed class ThisPcReader : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private readonly Server _pc;
    private readonly IMachine _machine;
    private readonly TimeProvider _time;
    private readonly ReadingPace _pace;
    private readonly Action _readingChanged;
    private readonly CancellationTokenSource _stop = new();

    /// <summary>There is no connection that could end, so the pace gets one that never does.</summary>
    private readonly TaskCompletionSource _never = new();

    /// <param name="readingChanged">Runs after a new reading.</param>
    /// <param name="storageChanged">Runs after what is known about its storage changed.</param>
    public ThisPcReader(Server pc, IMachine machine, TimeProvider time, bool watched, Action readingChanged, Action storageChanged)
    {
        _pc = pc;
        _machine = machine;
        _time = time;
        _pace = new ReadingPace(time, watched);
        _readingChanged = readingChanged;

        pc.Info = machine.Info();
        pc.State = ServerState.Online;
        _ = ReadAsync();
        _ = StorageMonitor.WatchAsync(pc, async () => await Task.Run(machine.Partitions, _stop.Token), time, storageChanged, _stop.Token);
    }

    /// <summary>A window opened or the last one closed, which decides how often readings are taken.</summary>
    public void SetWatched(bool watched) => _pace.SetWatched(watched);

    public void Dispose() => _stop.Cancel();

    private async Task ReadAsync()
    {
        try
        {
            ServerSample? previous = null;
            while (true)
            {
                long started = _time.GetTimestamp();
                var sample = await Task.Run(_machine.Sample, _stop.Token);
                _stop.Token.ThrowIfCancellationRequested();   // it may have been stopped while the counters were read

                if (previous != null && ServerReading.Between(previous, sample) is { } reading)
                {
                    _pc.Reading = reading;
                    _pc.History.Add(reading);
                    _readingChanged();
                }

                bool isFirst = previous == null;
                previous = sample;
                await _pace.WaitAsync(started, isFirst, _never.Task, _stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Hidden, or the app is closing.
        }
        catch (Exception e)
        {
            // No old figures passing for current ones: its row goes back to the "no reading yet" dots.
            _pc.ClearReadings();
            Logger.Error(e, "Reading this PC stopped unexpectedly");
        }
    }
}
