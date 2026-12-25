using System.Globalization;
using TrayControlForServers.Services.Metrics;

namespace TrayControlForServers.Services.Storage;

/// <summary>
/// Asks a server how full its storage is and which disks it is on, as a script that <see cref="Ssh.ProbeClient.RunJobAsync"/> runs beside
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
    /// First each disk (<c>d|name|size|model</c>, the size in units of 512 bytes; a memory card has a name in place of a
    /// model). In what follows, <c>w</c> names the disks under a device: a partition is on the one it is a folder of, and
    /// an encrypted, LVM or RAID volume lists what it is made of. A btrfs with several disks shows only one of them as its
    /// device, so the others are looked up.
    /// </summary>
    private const string Disks =
        "for b in /sys/block/*; do [ -e \"$b/device\" ] || continue; m=; read -r m <\"$b/device/model\" || read -r m <\"$b/device/name\"; "
        + "s=0; read -r s <\"$b/size\"; printf '%s\\n' \"d|${b##*/}|$s|$m\"; done; "
        + "w() ( b=/sys/class/block/$1; if [ -e \"$b/partition\" ]; then p=$(cd -P \"$b/..\" && pwd -P); w \"${p##*/}\"; exit; fi; "
        + "s=; for q in \"$b\"/slaves/*; do [ -e \"$q\" ] && s=1 && w \"${q##*/}\"; done; [ \"$s\" ] || echo \"$1\" ); "
        + "o() { n=$(readlink -f \"$1\"); n=${n##*/}; [ \"$n\" ] || return; for u in /sys/fs/btrfs/*/devices; do [ -e \"$u/$n\" ] && n=$(ls \"$u\") && break; done; "
        + "for u in $n; do w \"$u\"; done | sort -u | tr '\\n' ' '; }; ";

    /// <summary>
    /// After the disks, each ZFS pool, whose datasets share its space (<c>z|name|used|free</c>, in bytes). Then each device
    /// once, however often it is mounted (<c>m|type|device|used|free|path</c>, in kilobytes). Left out are read-only
    /// mounts, which never fill up, the small partition the machine starts from, and single files mounted into a container.
    /// After each comes which disks it is on (<c>o|disks|path</c>).
    /// </summary>
    public const string Read =
        "PATH=$PATH:/usr/sbin:/sbin:/usr/local/sbin; "
        + "t() { if " + ProbeScript.CanLimit + "; then timeout 20 \"$@\"; else \"$@\"; fi; }; "
        + Disks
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
        + "[ $type = bcachefs ] || printf '%s\\n' \"o|$(o \"$dev\")|$path\"; "
        + "done </proc/mounts";

    /// <summary>The answer to <see cref="Read"/>. Lines that make no sense are skipped.</summary>
    public static StorageLook Parse(IReadOnlyList<string> answer) => new(Partitions(answer), DisksIn(answer));

    private static List<DiskFacts> DisksIn(IReadOnlyList<string> answer)
    {
        const int UnitBytes = 512;
        var folders = new List<(string Disk, string Path)>();
        foreach (string line in answer)
        {
            // What is spread over several disks is on none of them in particular.
            if (line.Split('|', 3) is ["o", var on, var path] && on.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var disk])
            {
                folders.Add((disk, path));
            }
        }

        var disks = new List<DiskFacts>();
        foreach (string line in answer)
        {
            if (line.Split('|', 4) is ["d", var name, var size, var model])
            {
                _ = long.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out long units);
                disks.Add(new DiskFacts(name, model.Trim(), units * UnitBytes,
                    [.. folders.Where(f => f.Disk == name).Select(f => f.Path).Order(PathOrder.Instance)]));
            }
        }

        return disks;
    }

    private static IReadOnlyList<Partition> Partitions(IReadOnlyList<string> answer)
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
