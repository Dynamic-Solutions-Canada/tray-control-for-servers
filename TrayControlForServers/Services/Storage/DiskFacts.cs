namespace TrayControlForServers.Services.Storage;

/// <summary>What is known about a disk besides what it does.</summary>
/// <param name="Name">As in the readings (<see cref="Metrics.DiskUse"/>).</param>
/// <param name="Model">What its maker calls it, or empty; most virtual disks don't say.</param>
/// <param name="Bytes">Its size, or 0 when unknown.</param>
/// <param name="Folders">
/// Where what is stored on it is mounted, or this PC's drives. Only what is on this disk alone: a RAID set, a pool or a
/// volume across several disks belongs to none of them.
/// </param>
public sealed record DiskFacts(string Name, string Model, long Bytes, IReadOnlyList<string> Folders)
{
    public static bool AreSame(IReadOnlyList<DiskFacts> a, IReadOnlyList<DiskFacts> b) =>
        a.Count == b.Count && a.Zip(b).All(pair =>
            pair.First with { Folders = [] } == pair.Second with { Folders = [] } && pair.First.Folders.SequenceEqual(pair.Second.Folders));
}

/// <summary>What a look at a server's or this PC's storage found.</summary>
/// <param name="Partitions">Fullest first.</param>
/// <param name="Disks">In no particular order.</param>
public sealed record StorageLook(IReadOnlyList<Partition> Partitions, IReadOnlyList<DiskFacts> Disks)
{
    public static readonly StorageLook Nothing = new([], []);
}
