namespace TrayControlForServers.Services.Storage;

/// <summary>Storage that fills up by itself: a mounted partition, a ZFS pool, or a drive of this PC.</summary>
/// <param name="Path">Where it is mounted, or a pool's or drive's name.</param>
/// <param name="FreeBytes">What ordinary programs can still use; a file system may keep more for the administrator.</param>
public sealed record Partition(string Path, long UsedBytes, long FreeBytes)
{
    /// <summary>True for a folder on a server; a pool and a drive of this PC have a name instead.</summary>
    public bool IsFolder => Path.StartsWith('/');

    public long TotalBytes => UsedBytes + FreeBytes;

    /// <summary>How full it is, rounded up like the servers' own <c>df</c>.</summary>
    public int Percent => TotalBytes == 0 ? 0 : (int)Math.Ceiling(100.0 * UsedBytes / TotalBytes);

    /// <summary>True when two readings look the same to the user, so views needn't be rebuilt for a few written bytes.</summary>
    public static bool LookSame(IReadOnlyList<Partition> a, IReadOnlyList<Partition> b)
    {
        const double SmallestShown = 0.1 * DiskLimits.Gigabyte;
        return a.Count == b.Count && a.Zip(b).All(pair =>
            pair.First.Path == pair.Second.Path
            && pair.First.Percent == pair.Second.Percent
            && Math.Abs(pair.First.FreeBytes - pair.Second.FreeBytes) < SmallestShown
            && Math.Abs(pair.First.TotalBytes - pair.Second.TotalBytes) < SmallestShown);
    }
}

/// <summary>When a partition counts as nearly full: both limits must be passed. The user sets them.</summary>
/// <param name="Percent">At least this full.</param>
/// <param name="FreeGigabytes">Less than this left, so a very large drive isn't reported with plenty to spare.</param>
public readonly record struct DiskLimits(int Percent, int FreeGigabytes)
{
    public const long Gigabyte = 1024 * 1024 * 1024;

    /// <summary>From here a nearly full partition also turns the tray icon amber.</summary>
    public const int UrgentPercent = 95;

    public static readonly DiskLimits Default = new(90, 50);

    public bool IsNearlyFull(Partition partition) =>
        partition.Percent >= Percent && partition.FreeBytes < FreeGigabytes * Gigabyte;

    public bool IsUrgent(Partition partition) => IsNearlyFull(partition) && partition.Percent >= UrgentPercent;
}
