using TrayControlForServers.Models;

namespace TrayControlForServers.Services.Storage;

/// <summary>Keeps what is known about a server's or this PC's storage up to date. Used on the UI thread.</summary>
internal static class StorageMonitor
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>Storage fills slowly, so it is looked at far less often than the other figures.</summary>
    private static readonly TimeSpan LookEvery = TimeSpan.FromMinutes(1);

    /// <summary>Look now and then until <paramref name="stop"/>.</summary>
    /// <param name="read">
    /// What is there now, or null when there was no answer in time. A disk that hangs would hold up every later
    /// look as well, so that is the last one until the next connection.
    /// </param>
    /// <param name="changed">Runs after what the user sees of it changed.</param>
    public static async Task WatchAsync(Server server, Func<Task<StorageLook?>> read, TimeProvider time, Action changed, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                var found = await read();
                stop.ThrowIfCancellationRequested();
                var (partitions, disks) = found ?? StorageLook.Nothing;
                if (!Partition.LookSame(server.Partitions, partitions) || !DiskFacts.AreSame(server.Disks, disks))
                {
                    server.Partitions = partitions;
                    server.Disks = disks;
                    changed();
                }

                if (found == null)
                {
                    Logger.Info("{Server} didn't say how full its storage is", server.Alias);
                    return;
                }

                await Task.Delay(LookEvery, time, stop);
            }
        }
        catch (OperationCanceledException)
        {
            // The connection ended, or this PC was hidden.
        }
        catch (Exception e)
        {
            Logger.Error(e, "Watching the storage of {Server} stopped unexpectedly", server.Alias);
        }
    }
}
