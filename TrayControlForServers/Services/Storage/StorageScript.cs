using System.Globalization;
using TrayControlForServers.Services.Metrics;

namespace TrayControlForServers.Services.Storage;

/// <summary>
/// Asks a server how full its storage is, as a script that <see cref="Ssh.ProbeClient.RunJobAsync"/> runs beside
/// the readings. It only looks.
/// </summary>
public static class StorageScript
{
    /// <summary>
    /// File systems on the server's own disks. Everything else is made up by the system, read-only by nature, or on
    /// another machine: a network share belongs to the server that has it, and asking about one that is gone hangs.
    /// </summary>
    private const string OwnDisks = "ext[234]|xfs|btrfs|f2fs|jfs|reiserfs|bcachefs|vfat|exfat|ntfs|ntfs3|fuseblk|hfsplus";

    /// <summary>
    /// First each ZFS pool, whose datasets share its space (<c>z|name|used|free</c>, in bytes). Then each device
    /// once, however often it is mounted (<c>m|type|device|used|free|path</c>, in kilobytes). Left out are read-only
    /// mounts, which never fill up, the small partition the machine starts from, and single files mounted into a container.
    /// </summary>
    public const string Read =
        "PATH=$PATH:/usr/sbin:/sbin:/usr/local/sbin; "
        + "t() { if " + ProbeScript.CanLimit + "; then timeout 20 \"$@\"; else \"$@\"; fi; }; "
        + "z=$(t zfs list -Hp -d 0 -o name,used,avail | tr '\\t' '|'); [ \"$z\" ] && printf '%s\\n' \"$z\" | sed 's/^/z|/'; "
        + "seen=' '; while read -r dev path type options rest; do "
        + "case $type in " + OwnDisks + ") ;; zfs) [ \"$z\" ] && continue;; overlay) [ \"$path\" = / ] || continue;; *) continue;; esac; "
        + "case ,$options, in *,ro,*) continue;; esac; "
        + "case $type$path in vfat/boot*|vfat/efi*) continue;; esac; "
        + "case $seen in *\" $dev \"*) continue;; esac; "

        // Spaces in a path are written as \040 in this file.
        + "path=$(printf %b \"$path\"); [ -d \"$path\" ] || continue; "
        + "f=$(t df -Pk \"$path\" | sed -n '$s/.* \\([0-9][0-9]*\\)  *\\([0-9][0-9]*\\)  *\\([0-9][0-9]*\\)  *[0-9]*%.*/\\2|\\3/p'); "
        + "[ \"$f\" ] || continue; seen=\"$seen$dev \"; printf '%s\\n' \"m|$type|$dev|$f|$path\"; "
        + "done </proc/mounts";

    /// <summary>The answer to <see cref="Read"/>, fullest first. Lines that make no sense are skipped.</summary>
    public static IReadOnlyList<Partition> Parse(IEnumerable<string> answer)
    {
        var found = new List<Partition>();
        var datasets = new List<(string Pool, Partition Part)>();
        foreach (string line in answer)
        {
            string[] parts = line.Split('|', 6);
            if (parts is ["z", var pool, var used, var free] && Sizes(used, free, 1) is { } space)
            {
                found.Add(new Partition(pool, space.Used, space.Free));
            }
            else if (parts is ["m", var type, var device, var usedKb, var freeKb, var path] && Sizes(usedKb, freeKb, 1024) is { } size)
            {
                var part = new Partition(path, size.Used, size.Free);
                if (type == "zfs")
                {
                    datasets.Add((device.Split('/')[0], part));
                }
                else
                {
                    found.Add(part);
                }
            }
        }

        return Sorted([.. found, .. Combined(datasets)]);
    }

    /// <summary>Fullest first, for the views that name only the most pressing. The full list sorts by path.</summary>
    public static IReadOnlyList<Partition> Sorted(IEnumerable<Partition> partitions) =>
        [.. partitions.Where(p => p.TotalBytes > 0).OrderByDescending(p => p.Percent).ThenBy(p => p.Path, StringComparer.Ordinal)];

    /// <summary>
    /// Where the pools couldn't be asked (in a container, for one), datasets with the same space left share it, so
    /// they are one: what they use together, under the shortest path. One with a limit of its own stands alone.
    /// </summary>
    private static IEnumerable<Partition> Combined(List<(string Pool, Partition Part)> datasets)
    {
        const double SameShare = 0.001;   // something may be written between two answers
        var groups = new List<(string Pool, List<Partition> Parts)>();
        foreach (var (pool, part) in datasets)
        {
            var group = groups.FirstOrDefault(g => g.Pool == pool && Math.Abs(g.Parts[0].FreeBytes - part.FreeBytes) <= g.Parts[0].FreeBytes * SameShare);
            if (group.Parts == null)
            {
                groups.Add((pool, [part]));
            }
            else
            {
                group.Parts.Add(part);
            }
        }

        return groups.Select(g => new Partition(g.Parts.MinBy(p => p.Path.Length)!.Path, g.Parts.Sum(p => p.UsedBytes), g.Parts[0].FreeBytes));
    }

    private static (long Used, long Free)? Sizes(string used, string free, long unit) =>
        long.TryParse(used, NumberStyles.None, CultureInfo.InvariantCulture, out long u) && long.TryParse(free, NumberStyles.None, CultureInfo.InvariantCulture, out long f)
            ? (u * unit, f * unit)
            : null;
}
