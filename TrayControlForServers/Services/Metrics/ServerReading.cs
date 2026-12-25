namespace TrayControlForServers.Services.Metrics;

/// <summary>What the interface shows for one moment: shares and rates rather than counters.</summary>
/// <param name="CpuPercent">0 to 100, where 100 means every processor the server may use is busy.</param>
/// <param name="Processors">How many processors that is; a container can be limited to fewer than its machine has.</param>
public sealed record ServerReading(
    double CpuPercent,
    double Processors,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    double DiskReadPerSecond,
    double DiskWritePerSecond,
    double NetworkReceivedPerSecond,
    double NetworkSentPerSecond)
{
    /// <summary>How long it covers: rates are averages over this time.</summary>
    public double Seconds { get; init; } = 1;

    /// <summary>
    /// How much of the time the busiest disk was working, 0 to 100, or null when no disk says. Servers don't
    /// report a disk's highest speed, so this is what stands for "full"; an SSD does several things at once
    /// and can have room left at 100.
    /// </summary>
    public double? DiskBusyPercent => BusiestDisk?.BusyPercent;

    public DiskUse? BusiestDisk => Disks.MaxBy(disk => disk.BusyPercent);

    /// <summary>What each disk did. In a container, these are its whole machine's.</summary>
    public IReadOnlyList<DiskUse> Disks { get; init; } = [];

    /// <summary>What each network link in use carried.</summary>
    public IReadOnlyList<LinkTraffic> Links { get; init; } = [];

    /// <summary>True when a link in use doesn't know its speed, so only the user can say it.</summary>
    public bool HasUnknownLinkSpeed => Links.Any(link => link.LinkMegabits == null);

    /// <summary>Memory in use, 0 to 100.</summary>
    public double MemoryPercent => MemoryTotalBytes > 0 ? Math.Clamp(MemoryUsedBytes * 100.0 / MemoryTotalBytes, 0, 100) : 0;

    /// <summary>
    /// What happened between two samples, or null when they can't be compared: no time passed, or the
    /// server's clock went back because it restarted.
    /// </summary>
    public static ServerReading? Between(ServerSample previous, ServerSample next)
    {
        double seconds = next.UptimeSeconds - previous.UptimeSeconds;
        if (seconds <= 0)
        {
            return null;
        }

        double cpu = (next.CpuBusySeconds - previous.CpuBusySeconds) / (seconds * next.CpuCapacity) * 100;
        return new ServerReading(
            Math.Clamp(cpu, 0, 100),
            next.CpuCapacity,
            next.MemoryUsedBytes,
            next.MemoryTotalBytes,
            Rate(previous.DiskReadBytes, next.DiskReadBytes, seconds),
            Rate(previous.DiskWriteBytes, next.DiskWriteBytes, seconds),
            Rate(previous.NetworkReceivedBytes, next.NetworkReceivedBytes, seconds),
            Rate(previous.NetworkSentBytes, next.NetworkSentBytes, seconds))
        {
            Seconds = seconds,
            Disks = DisksOf(previous, next, seconds),
            Links = TrafficOf(previous, next, seconds),
        };
    }

    private static List<DiskUse> DisksOf(ServerSample previous, ServerSample next, double seconds)
    {
        var disks = new List<DiskUse>();
        foreach (var disk in next.Disks)
        {
            // A disk that was just plugged in has nothing to compare with yet.
            if (previous.Disks.FirstOrDefault(d => d.Name == disk.Name) is { } before)
            {
                double percent = Math.Clamp((disk.BusyMilliseconds - before.BusyMilliseconds) / (seconds * 1000) * 100, 0, 100);
                disks.Add(new DiskUse(disk.Name, percent, Rate(before.ReadBytes, disk.ReadBytes, seconds), Rate(before.WrittenBytes, disk.WrittenBytes, seconds)));
            }
        }

        return disks;
    }

    /// <summary>A link carries its full speed in each direction at once, so its fuller direction counts.</summary>
    private static List<LinkTraffic> TrafficOf(ServerSample previous, ServerSample next, double seconds)
    {
        var links = new List<LinkTraffic>();
        foreach (var link in next.Links)
        {
            // A card that was just plugged in has nothing to compare with yet.
            if (previous.Links.FirstOrDefault(l => l.Name == link.Name) is { } before)
            {
                double bytes = Math.Max(Rate(before.ReceivedBytes, link.ReceivedBytes, seconds), Rate(before.SentBytes, link.SentBytes, seconds));
                links.Add(new LinkTraffic(bytes, link.LinkMegabits));
            }
        }

        return links;
    }

    /// <summary>
    /// The fullest network link, or null when a speed is missing: a share of only some of the links would look
    /// like spare capacity that may not exist.
    /// </summary>
    /// <param name="enteredMegabits">
    /// The speed the user entered, for links that don't know their own, or null. Applied here rather than when the
    /// reading is taken, so a speed entered later also counts for the readings already in the graphs.
    /// </param>
    public LinkUse? BusiestLink(int? enteredMegabits)
    {
        LinkUse? busiest = null;
        foreach (var link in Links)
        {
            if ((link.LinkMegabits ?? enteredMegabits) is not { } megabits)
            {
                return null;
            }

            double percent = Math.Clamp(link.BytesPerSecond * 8 / (megabits * 1_000_000.0) * 100, 0, 100);
            if (busiest == null || percent > busiest.Percent)
            {
                busiest = new LinkUse(percent, megabits);
            }
        }

        return busiest;
    }

    /// <summary>Bytes per second; 0 when a counter went back (a disk or network card was removed, or wrapped).</summary>
    private static double Rate(long previous, long next, double seconds) => Math.Max(0, next - previous) / seconds;
}

/// <summary>What a disk did, and how much of the time it was working, 0 to 100.</summary>
/// <param name="Name">See <see cref="DiskCounters"/>.</param>
public sealed record DiskUse(string Name, double BusyPercent, double ReadPerSecond, double WritePerSecond);

/// <summary>What a network link carried in its fuller direction, and its speed, or null when the machine doesn't know it.</summary>
public sealed record LinkTraffic(double BytesPerSecond, int? LinkMegabits);

/// <summary>How full a network link is, 0 to 100, and its speed.</summary>
public sealed record LinkUse(double Percent, int LinkMegabits);

/// <summary>The last minute of readings for a server's graphs, oldest first.</summary>
public sealed class ReadingHistory
{
    /// <summary>A minute, in seconds.</summary>
    public const int Length = 60;

    private readonly List<ServerReading> _readings = new(Length);

    /// <summary>How many seconds there have been since it was cleared, kept or not.</summary>
    private int _seen;

    /// <summary>One for each second; a reading that covers several is there as often.</summary>
    public IReadOnlyList<ServerReading> Readings => _readings;

    /// <summary>
    /// Add a reading for each second it covers, so the graphs keep an even time scale when readings come less
    /// often. After a longer gap than the graphs show (the PC slept), the history starts again.
    /// </summary>
    public void Add(ServerReading reading)
    {
        int seconds = (int)Math.Max(1, Math.Round(Math.Min(reading.Seconds, Length + 1)));
        if (seconds > Length)
        {
            Clear();
            seconds = 1;
        }

        for (int i = 0; i < seconds; i++)
        {
            if (_readings.Count == Length)
            {
                _readings.RemoveAt(0);
            }

            _readings.Add(reading);
            _seen++;
        }
    }

    public void Clear()
    {
        _readings.Clear();
        _seen = 0;
    }

    /// <summary>
    /// The minute as a few bars, oldest first: the latest value, after averages of equally long stretches before
    /// it. A stretch counts once it is complete, so a bar keeps its height as it moves along.
    /// </summary>
    /// <param name="values">One value for each of <see cref="Readings"/>.</param>
    /// <param name="count">How many bars at most; fewer until there are enough readings.</param>
    public IReadOnlyList<double> Bars(IReadOnlyList<double> values, int count)
    {
        if (values.Count == 0)
        {
            return [];
        }

        int stretch = Length / count;
        int forgotten = _seen - values.Count;
        var bars = new List<double> { values[^1] };
        for (int end = _seen / stretch * stretch; bars.Count < count && end - stretch >= forgotten; end -= stretch)
        {
            bars.Add(values.Skip(end - stretch - forgotten).Take(stretch).Average());
        }

        bars.Reverse();
        return bars;
    }
}
