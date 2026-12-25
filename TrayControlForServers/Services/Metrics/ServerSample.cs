using System.Globalization;
using System.Text.RegularExpressions;

namespace TrayControlForServers.Services.Metrics;

/// <summary>One network link's counters, with the speed they are measured against, or null when the machine doesn't know it.</summary>
public sealed record LinkCounters(string Name, int? LinkMegabits, long ReceivedBytes, long SentBytes);

/// <summary>One disk's counters.</summary>
/// <param name="Name">What the system calls it ("sda"); only its number on this PC.</param>
/// <param name="BusyMilliseconds">How long it has been working.</param>
public sealed record DiskCounters(string Name, long ReadBytes, long WrittenBytes, double BusyMilliseconds);

/// <summary>
/// The counters from one reading. All but memory only ever count up, so a rate comes from two samples
/// (<see cref="ServerReading.Between"/>).
/// </summary>
/// <param name="UptimeSeconds">The server's own clock, so network delays never distort a rate.</param>
/// <param name="CpuBusySeconds">Processor time used so far, summed over all processors.</param>
/// <param name="CpuCapacity">How many processors' worth of time it may use (a container can be limited to fewer).</param>
public sealed record ServerSample(
    double UptimeSeconds,
    double CpuBusySeconds,
    double CpuCapacity,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    long DiskReadBytes,
    long DiskWriteBytes,
    long NetworkReceivedBytes,
    long NetworkSentBytes)
{
    /// <summary>
    /// Each disk by itself. A container sees its whole machine's disks: Linux doesn't say how busy a container
    /// keeps them.
    /// </summary>
    public IReadOnlyList<DiskCounters> Disks { get; init; } = [];

    /// <summary>The network links in use.</summary>
    public IReadOnlyList<LinkCounters> Links { get; init; } = [];

    /// <summary>/proc/stat counts in ticks of 1/100 s on every Linux platform.</summary>
    private const double TicksPerSecond = 100;

    /// <summary>/proc/diskstats counts 512-byte sectors, whatever the disk's real sector size.</summary>
    private const long SectorBytes = 512;

    /// <summary>
    /// Parse the script's answer to <see cref="ProbeScript.SampleRequest"/>.
    /// </summary>
    /// <exception cref="FormatException">A counter every Linux server has is missing or unreadable.</exception>
    public static ServerSample Parse(IReadOnlyList<string> answer, ServerInfo info)
    {
        var sections = ProbeSections.Split(answer);
        var io = sections.Lines("io");
        var disks = DiskTable.Parse(io);
        var traffic = NetworkTraffic(io, info);

        double cpuBusy = info.IsContainer ? ContainerCpuSeconds(sections) : HostCpuSeconds(sections.First("cpu"));
        double capacity = info.IsContainer ? ContainerCapacity(sections.First("cgroup-cpu-max"), info.Cores) : info.Cores;
        var (used, total) = Memory(sections, info.IsContainer);
        var (read, written) = info.IsContainer ? disks.ContainerTotals(sections.Lines("cgroup-io")) : disks.HostTotals();

        return new ServerSample(Number(Fields(sections.First("uptime")), 0), cpuBusy, capacity, used, total, read, written,
            traffic.Values.Sum(t => t.Received), traffic.Values.Sum(t => t.Sent))
        {
            Disks = disks.Counters(),
            Links = LinksInUse(traffic, info),
        };
    }

    // ── CPU ─────────────────────────────────────────────────────────────
    /// <summary>
    /// Everything except idle and waiting for disks. The two guest columns are left out because the
    /// kernel already counts them in user and nice.
    /// </summary>
    private static double HostCpuSeconds(string line)
    {
        var fields = Fields(line);   // cpu user nice system idle iowait irq softirq steal guest guest_nice
        double ticks = Number(fields, 1) + Number(fields, 2) + Number(fields, 3);
        for (int i = 6; i <= 8 && i < fields.Length; i++)
        {
            ticks += Number(fields, i);
        }

        return ticks / TicksPerSecond;
    }

    private static double ContainerCpuSeconds(ProbeSections sections)
    {
        string line = sections.Lines("cgroup-cpu").FirstOrDefault(l => l.StartsWith("usage_usec ", StringComparison.Ordinal))
            ?? throw new FormatException("cpu.stat has no usage_usec");
        return Number(Fields(line), 1) / 1_000_000;
    }

    /// <summary>cpu.max is "quota period" in microseconds, or "max period" for no limit.</summary>
    private static double ContainerCapacity(string line, int cores)
    {
        var fields = Fields(line);
        if (fields.Length == 2 && TryNumber(fields[0], out double quota) && TryNumber(fields[1], out double period) && period > 0)
        {
            return Math.Clamp(quota / period, 0.01, cores);
        }

        return cores;
    }

    // ── Memory ──────────────────────────────────────────────────────────
    /// <summary>
    /// Memory in use, not counting what the kernel would give back at once. A container whose limit is
    /// below what /proc/meminfo says is read from its control group; where the container host already
    /// adjusts /proc/meminfo (LXC does), that figure is the better one.
    /// </summary>
    private static (long Used, long Total) Memory(ProbeSections sections, bool isContainer)
    {
        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (string line in sections.Lines("memory"))
        {
            var fields = Fields(line);
            if (fields.Length >= 2 && TryNumber(fields[1], out double kilobytes))
            {
                values[fields[0].TrimEnd(':')] = (long)kilobytes * 1024;
            }
        }

        if (!values.TryGetValue("MemTotal", out long total) || total <= 0)
        {
            throw new FormatException("meminfo has no MemTotal");
        }

        // MemAvailable arrived in Linux 3.14; before that, free plus the caches is the usual estimate.
        if (!values.TryGetValue("MemAvailable", out long available))
        {
            available = values.GetValueOrDefault("MemFree") + values.GetValueOrDefault("Buffers") + values.GetValueOrDefault("Cached");
        }

        var group = sections.Lines("cgroup-memory");
        if (isContainer && group.Count >= 2 && TryNumber(group[1], out double limit) && limit < total && TryNumber(group[0], out double current))
        {
            double reclaimable = group.Count >= 3 ? Number(Fields(group[2]), 1) : 0;
            return ((long)Math.Clamp(current - reclaimable, 0, limit), (long)limit);
        }

        return (Math.Clamp(total - available, 0, total), total);
    }

    // ── Network ─────────────────────────────────────────────────────────
    /// <summary>
    /// Interfaces that only carry traffic another one also counts (bridges, container links, tunnels).
    /// Used only when the server reports no real network cards, as in a container.
    /// </summary>
    private static readonly Regex VirtualInterface = new(
        "^(lo|veth|docker|br-|virbr|vnet|vmbr|tap|tun|wg|fwbr|fwpr|fwln|cni|flannel|cali|kube|dummy|ifb|sit|bond|team|incusbr|lxcbr|lxdbr|tailscale|zt)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>What each counted interface has carried, by name.</summary>
    private static Dictionary<string, (long Received, long Sent)> NetworkTraffic(IReadOnlyList<string> lines, ServerInfo info)
    {
        var traffic = new Dictionary<string, (long Received, long Sent)>(StringComparer.Ordinal);
        foreach (string line in lines)
        {
            // "  eth0: 123 ..." (old kernels print no space after the colon).
            int colon = line.LastIndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            string name = line[..colon].Trim();
            bool counts = info.NetworkCards.Count > 0 ? info.NetworkCards.Any(c => c.Name == name) : !VirtualInterface.IsMatch(name);
            var fields = Fields(line[(colon + 1)..]);
            if (counts && fields.Length >= 16)
            {
                traffic[name] = ((long)Number(fields, 0), (long)Number(fields, 8));
            }
        }

        return traffic;
    }

    /// <summary>
    /// The real cards that have a link. A server without any, such as a container, has only virtual interfaces;
    /// those count instead, and never have a speed of their own.
    /// </summary>
    private static List<LinkCounters> LinksInUse(Dictionary<string, (long Received, long Sent)> traffic, ServerInfo info)
    {
        var cards = info.NetworkCards.Count > 0
            ? info.NetworkCards.Where(card => card.IsUp && traffic.ContainsKey(card.Name))
            : traffic.Keys.Select(name => new NetworkCard(name, IsUp: true, LinkMegabits: null));
        return [.. cards.Select(card => new LinkCounters(card.Name, card.LinkMegabits, traffic[card.Name].Received, traffic[card.Name].Sent))];
    }

    // ── Disks ───────────────────────────────────────────────────────────
    /// <summary>The disks in /proc/diskstats, and which of them to count.</summary>
    private sealed class DiskTable
    {
        private sealed record Disk(string Number, string Name, long Read, long Written, double BusyMilliseconds);

        /// <summary>Among them the small start-up areas of built-in flash storage, which look like disks of their own.</summary>
        private static readonly Regex NotADisk = new(@"^(loop|ram|zram|sr|fd|nbd|mmcblk\d+(boot|rpmb))", RegexOptions.CultureInvariant | RegexOptions.Compiled);
        private static readonly Regex Layered = new(@"^(dm-|md|drbd|bcache|zd\d)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private readonly List<Disk> _counted = [];

        /// <summary>
        /// Keep whole disks only: a partition, an encrypted, LVM or ZFS volume and a RAID set repeat the
        /// traffic of the disks under them. When a server shows nothing but layered devices, those count.
        /// </summary>
        public static DiskTable Parse(IEnumerable<string> lines)
        {
            var all = new List<Disk>();
            foreach (string line in lines)
            {
                // major minor name reads merged sectors-read ms writes merged sectors-written ms in-flight busy-ms ...
                var fields = Fields(line);
                if (fields.Length >= 14 && !line.Contains(':') && int.TryParse(fields[0], out _) && !NotADisk.IsMatch(fields[2]))
                {
                    all.Add(new Disk(fields[0] + ":" + fields[1], fields[2], (long)Number(fields, 5) * SectorBytes, (long)Number(fields, 9) * SectorBytes, Number(fields, 12)));
                }
            }

            var names = all.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
            var whole = all.Where(d => !Layered.IsMatch(d.Name) && !IsPartition(d.Name, names)).ToList();

            var result = new DiskTable();
            result._counted.AddRange(whole.Count > 0 ? whole : all);
            return result;
        }

        public (long Read, long Written) HostTotals() => (_counted.Sum(d => d.Read), _counted.Sum(d => d.Written));

        public IReadOnlyList<DiskCounters> Counters() => [.. _counted.Select(d => new DiskCounters(d.Name, d.Read, d.Written, d.BusyMilliseconds))];

        /// <summary>The container's own share of the same disks, from io.stat ("8:0 rbytes=1 wbytes=2 ...").</summary>
        public (long Read, long Written) ContainerTotals(IEnumerable<string> ioStat)
        {
            var numbers = _counted.Select(d => d.Number).ToHashSet(StringComparer.Ordinal);
            long read = 0, written = 0;
            foreach (string line in ioStat)
            {
                var fields = Fields(line);
                if (fields.Length == 0 || !numbers.Contains(fields[0]))
                {
                    continue;
                }

                read += Value(fields, "rbytes=");
                written += Value(fields, "wbytes=");
            }

            return (read, written);
        }

        private static long Value(string[] fields, string key)
        {
            string? field = fields.FirstOrDefault(f => f.StartsWith(key, StringComparison.Ordinal));
            return field != null && TryNumber(field[key.Length..], out double value) ? (long)value : 0;
        }

        /// <summary>sda1 of sda, nvme0n1p2 of nvme0n1: digits (after a "p" when the disk ends in a digit) on a listed disk.</summary>
        private static bool IsPartition(string name, HashSet<string> names)
        {
            string parent = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            if (parent.Length == name.Length)
            {
                return false;
            }

            return names.Contains(parent) || (parent.EndsWith('p') && names.Contains(parent[..^1]));
        }
    }

    // ── Parsing ─────────────────────────────────────────────────────────
    private static string[] Fields(string line) => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static double Number(string[] fields, int index) =>
        index < fields.Length && TryNumber(fields[index], out double value)
            ? value
            : throw new FormatException($"Expected a number in field {index} of \"{string.Join(' ', fields)}\"");
}
