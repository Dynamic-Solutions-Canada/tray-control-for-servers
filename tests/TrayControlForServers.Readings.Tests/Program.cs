// Portable harness for what the app runs on a server and how it reads the answers. The last scenario runs
// the real script with this machine's shell.
using System.Diagnostics;
using TrayControlForServers.Services.Metrics;
using static TrayControlForServers.Tests.Harness;

return Run(
    ("the script survives every shell and Windows quoting it passes through", Sync(ScriptCharacters)),
    ("facts are read, with safe values when a server leaves some out", Sync(Info)),
    ("CPU, disk and network rates come from the server's own clock", Sync(HostRates)),
    ("only whole disks count, or layered ones when there is nothing else", Sync(Disks)),
    ("without network cards, bridges and tunnels are left out by name", Sync(NetworkByName)),
    ("a disk's busy time and a network card's link say how full they are, when known", Sync(Limits)),
    ("a container is read from its own control group, not its host's counters", Sync(Container)),
    ("a limited container is measured against its limits", Sync(LimitedContainer)),
    ("old kernels without MemAvailable are estimated", Sync(OldMemory)),
    ("a restart or a counter that went back gives no false spike", Sync(CountersGoingBack)),
    ("an answer that isn't Linux counters is an error, not zeros", Sync(Unreadable)),
    ("history keeps the last minute", Sync(History)),
    ("a reading over several seconds fills them, and a long gap starts afresh", Sync(HistoryGaps)),
    ("history as bars: complete stretches, then now", Sync(HistoryBars)),
    ("the real script answers in sh, dash and bash here, and ends when its input closes", RealScript));

static ServerInfo Host(params string[] cards) => new("Linux", "", 4, false, [.. cards.Select(NetworkCard.Parse)]);

static string[] Sample(double uptime, string cpu = "cpu 0 0 0 0 0 0 0 0 0 0", string[]? io = null, string[]? memory = null, params string[] more) =>
    ["@uptime", $"{uptime} 1", "@cpu", cpu, "@memory", .. memory ?? ["MemTotal: 1000", "MemFree: 1", "MemAvailable: 400"], "@io", .. io ?? [], .. more];

static string Disk(string number, string name, long read, long written, long busy = 1) => $" {number} {name} 1 0 {read} 1 1 0 {written} 1 0 {busy} 1";

static string Card(string name, long received, long sent) => $"  {name}: {received} 1 0 0 0 0 0 0 {sent} 1 0 0 0 0 0 0";

static void ScriptCharacters()
{
    string script = ProbeScript.Command;
    Check(script.IndexOfAny(['"', '\\', '!', '\n', '\r']) < 0, "no character that a shell or Windows would change");
    Check(script.StartsWith("exec sh -c '") && script.EndsWith('\'') && script.Count(c => c == '\'') == 2, "one single-quoted argument");
    Check(script.Length < 4000, "well within the command line limit");
}

static void Info()
{
    var info = ServerInfo.Parse(["@system", "Linux", "@os", "NAME=x", "PRETTY_NAME=\"Ubuntu 26.04.1 LTS\"", "@cores", "12", "@container", "", "@nics", "enp4s0 up 2500", "wlp3s0 down", "eth1 up -1", "eth2"]);
    Equal("Ubuntu 26.04.1 LTS", info.OsName, "name");
    Check(info is { Cores: 12, IsContainer: false, HasReadings: true, NetworkCards.Count: 4 }, "facts");
    Equal(new NetworkCard("enp4s0", true, 2500), info.NetworkCards[0], "a card with a link");
    Equal(new NetworkCard("wlp3s0", false, null), info.NetworkCards[1], "a card without one");
    Equal(new NetworkCard("eth1", true, null), info.NetworkCards[2], "a virtual machine's card that doesn't know its speed");
    Equal(new NetworkCard("eth2", true, null), info.NetworkCards[3], "a card that says nothing");

    var mac = ServerInfo.Parse(["@system", "Darwin", "@os", "@cores", "", "@container", "", "@nics"]);
    Check(mac is { HasReadings: false, Cores: 1, OsName: "" }, "not Linux");
}

static void HostRates()
{
    var info = Host("eth0");
    var a = ServerSample.Parse(Sample(100, "cpu 100 0 100 1000 50 0 0 0 40 0", [Disk("8 0", "sda", 0, 100), Card("eth0", 1000, 0)]), info);
    // Two seconds later: 200 user + 100 system + 50 irq + 50 steal ticks = 4 s of 4 processors x 2 s.
    var b = ServerSample.Parse(Sample(102, "cpu 300 0 200 1300 150 50 0 50 90 0", [Disk("8 0", "sda", 4, 104), Card("eth0", 5000, 600)]), info);
    var r = ServerReading.Between(a, b)!;

    Near(50, r.CpuPercent, "CPU, without idle, disk waits or guest time counted twice");
    Near(1024, r.DiskReadPerSecond, "disk read");
    Near(1024, r.DiskWritePerSecond, "disk write");
    Near(2000, r.NetworkReceivedPerSecond, "received");
    Near(300, r.NetworkSentPerSecond, "sent");
    Near(60, r.MemoryPercent, "memory");
    Equal(1000 * 1024L, r.MemoryTotalBytes, "memory total");
}

static void Disks()
{
    static long Read(params string[] io) => ServerSample.Parse(Sample(1, io: io), Host()).DiskReadBytes / 512;

    Equal(1101L, Read(
        Disk("259 0", "nvme0n1", 1000, 0), Disk("259 1", "nvme0n1p1", 900, 0), Disk("8 0", "sda", 100, 0), Disk("8 1", "sda1", 90, 0),
        Disk("8 16", "sdb", 1, 0), Disk("7 0", "loop0", 5000, 0), Disk("253 0", "dm-0", 900, 0), Disk("9 0", "md0", 5000, 0), Disk("252 0", "zram0", 5000, 0),
        Disk("230 0", "zd0", 900, 0), Disk("230 1", "zd0p1", 900, 0), Disk("179 8", "mmcblk0boot0", 5000, 0)),
        "whole disks");
    Equal(7L, Read(Disk("202 1", "xvda1", 7, 0)), "a cloud server whose disk only shows as a partition");
    Equal(8L, Read(Disk("253 0", "dm-0", 8, 0)), "only layered devices");
}

static void NetworkByName()
{
    string[] io = [Card("lo", 1, 1), Card("eth0", 10, 20), Card("docker0", 100, 100), Card("br-1b76", 100, 100), Card("veth88c", 100, 100), Card("wg0", 100, 100)];
    var s = ServerSample.Parse(Sample(1, io: io), Host());
    Equal((10L, 20L), (s.NetworkReceivedBytes, s.NetworkSentBytes), "only eth0");

    s = ServerSample.Parse(Sample(1, io: [.. io, Card("enp4s0", 5, 5)]), Host("enp4s0"));
    Equal(5L, s.NetworkReceivedBytes, "with a real card, only that one");
}

static void Limits()
{
    static ServerReading Read(ServerInfo info, string[] before, string[] after) =>
        ServerReading.Between(ServerSample.Parse(Sample(10, io: before), info), ServerSample.Parse(Sample(12, io: after), info))!;

    var r = Read(Host("eth0 up 1000", "eth1 up 100", "wlan0 down"),
        [Disk("8 0", "sda", 0, 0, 1000), Disk("8 16", "sdb", 0, 0, 5000), Card("eth0", 0, 0), Card("eth1", 0, 0), Card("wlan0", 9, 9)],
        [Disk("8 0", "sda", 0, 0, 2500), Disk("8 16", "sdb", 0, 0, 5100), Card("eth0", 25_000_000, 50_000_000), Card("eth1", 12_500_000, 0), Card("wlan0", 9, 9)]);
    Near(75, r.DiskBusyPercent!.Value, "the busiest disk, 1.5 s of 2");
    Equal("sda", r.BusiestDisk!.Name, "which one that is");
    Equal(new DiskUse("sdb", 5, 0, 0), r.Disks[1], "the other by itself");
    Equal(new LinkUse(50, 100), r.BusiestLink(null), "the fuller link, by its fuller direction");

    r = Read(Host("eth0 up 1000", "eth1 up -1"), [Card("eth0", 0, 0), Card("eth1", 0, 0)], [Card("eth0", 5000, 0), Card("eth1", 9000, 0)]);
    Equal(null, r.BusiestLink(null), "no share while a link in use has no known speed");
    Equal(new LinkUse(0.36, 10), r.BusiestLink(10), "with a speed the user entered for it");
    Check(r.HasUnknownLinkSpeed, "asks for the speed");
    Equal(null, r.DiskBusyPercent, "no disk, no share");

    r = Read(Host(), [Card("eth0", 0, 0), Card("docker0", 0, 0)], [Card("eth0", 25_000_000, 0), Card("docker0", 90_000_000, 0)]);
    Equal(null, r.BusiestLink(null), "a container's virtual card has no speed");
    Equal(new LinkUse(10, 1000), r.BusiestLink(1000), "a container with an entered speed, without its own containers' traffic");
    r = Read(Host("eth0 up 1000"), [Card("eth0", 0, 0)], [Card("eth0", 25_000_000, 0)]);
    Equal(new LinkUse(10, 1000), r.BusiestLink(100), "the server's own speed wins over an entered one");
    Check(!r.HasUnknownLinkSpeed, "nothing to ask");

    r = Read(Host(), [Disk("8 0", "sda", 0, 0, 5000)], [Disk("8 0", "sda", 0, 0, 10), Disk("8 16", "sdb", 0, 0, 99999)]);
    Near(0, r.DiskBusyPercent!.Value, "a counter that went back, and a disk just plugged in");
}

static ServerSample ContainerSample(double uptime, long cpuMicroseconds, string max, long written, string memoryMax) => ServerSample.Parse(
    Sample(uptime, "cpu 99999999 0 0 0 0 0 0 0 0 0", [Disk("259 0", "nvme0n1", 5000000, 5000000)], null,
        "@cgroup-cpu", "usage_usec " + cpuMicroseconds, "user_usec 1", "@cgroup-cpu-max", max,
        "@cgroup-io", $"259:0 rbytes=0 wbytes={written} rios=1", $"253:0 rbytes=0 wbytes={written} rios=1", "@cgroup-memory", "500000", memoryMax, "inactive_file 100000"),
    new ServerInfo("Linux", "", 4, true, []));

static void Container()
{
    var r = ServerReading.Between(ContainerSample(1, 0, "max 100000", 0, "max"), ContainerSample(3, 2_000_000, "max 100000", 4096, "max"))!;
    Near(25, r.CpuPercent, "one of four processors busy");
    Near(2048, r.DiskWritePerSecond, "its own writes, counted once");
    Equal(600 * 1024L, r.MemoryUsedBytes, "memory from the adjusted meminfo");
}

static void LimitedContainer()
{
    var r = ServerReading.Between(ContainerSample(1, 0, "200000 100000", 0, "800000"), ContainerSample(3, 2_000_000, "200000 100000", 0, "800000"))!;
    Near(50, r.CpuPercent, "one of its two processors busy");
    Near(2, r.Processors, "processors it may use");
    Equal((400_000L, 800_000L), (r.MemoryUsedBytes, r.MemoryTotalBytes), "memory against its limit, without droppable cache");
}

static void OldMemory()
{
    var s = ServerSample.Parse(Sample(1, memory: ["MemTotal: 1000", "MemFree: 100", "Buffers: 50", "Cached: 250"]), Host());
    Equal(600 * 1024L, s.MemoryUsedBytes, "used");
}

static void CountersGoingBack()
{
    var info = Host();
    var before = ServerSample.Parse(Sample(500, "cpu 500 0 0 0 0 0 0 0", [Disk("8 0", "sda", 900, 0)]), info);
    Equal(null, ServerReading.Between(before, ServerSample.Parse(Sample(5), info)), "after a restart");
    Equal(null, ServerReading.Between(before, before), "no time passed");
    var r = ServerReading.Between(before, ServerSample.Parse(Sample(501, "cpu 510 0 0 0 0 0 0 0", []), info))!;
    Near(0, r.DiskReadPerSecond, "a disk that was removed");
}

static void Unreadable()
{
    foreach (string[] answer in new[] { [], Sample(1, "cpu x"), Sample(1, memory: ["nothing"]) })
    {
        bool threw = false;
        try
        {
            ServerSample.Parse(answer, Host());
        }
        catch (FormatException)
        {
            threw = true;
        }

        Check(threw, "a FormatException");
    }
}

static void History()
{
    var history = new ReadingHistory();
    for (int i = 0; i < 70; i++)
    {
        history.Add(new ServerReading(i, 1, 0, 1, 0, 0, 0, 0));
    }

    Equal((60, 10.0, 69.0), (history.Readings.Count, history.Readings[0].CpuPercent, history.Readings[^1].CpuPercent), "history");
}

static void HistoryGaps()
{
    var history = new ReadingHistory();
    ServerReading Reading(double cpu, double seconds) => new(cpu, 1, 0, 1, 0, 0, 0, 0) { Seconds = seconds };
    history.Add(Reading(1, 0.4));
    history.Add(Reading(2, 10.02));
    history.Add(Reading(3, 1.01));
    Equal("1 2 2 2 2 2 2 2 2 2 2 3", string.Join(' ', history.Readings.Select(r => r.CpuPercent)), "one value a second");
    history.Add(Reading(4, 3600));
    Equal("4", string.Join(' ', history.Readings.Select(r => r.CpuPercent)), "after the PC slept");
    history.Add(Reading(5, 60));
    Equal(60, history.Readings.Count, "never more than a minute");

    var before = ServerSample.Parse(Sample(100), Host());
    var after = ServerSample.Parse(Sample(110), Host());
    Equal(10.0, ServerReading.Between(before, after)!.Seconds, "how long a reading covers");
}

static void HistoryBars()
{
    var history = new ReadingHistory();
    string Bars(int readings)
    {
        history.Clear();
        for (int i = 1; i <= readings; i++)
        {
            history.Add(new ServerReading(i, 1, 0, 1, 0, 0, 0, 0));
        }

        return string.Join(' ', history.Bars([.. history.Readings.Select(r => r.CpuPercent)], 10));
    }

    Equal("", Bars(0), "nothing yet");
    Equal("1", Bars(1), "only now");
    Equal("3.5 7", Bars(7), "one complete stretch of six, then now");
    Equal("3.5 11", Bars(11), "an incomplete stretch waits");
    Equal("15.5 21.5 27.5 33.5 39.5 45.5 51.5 57.5 63.5 70", Bars(70), "a stretch keeps its average once older readings are forgotten");
}

static async Task RealScript()
{
    foreach (string shell in new[] { "sh", "dash", "bash" })
    {
        if (!File.Exists("/bin/" + shell))
        {
            Console.WriteLine($"  ({shell} is not installed here; skipped)");
            continue;
        }

        using var process = Process.Start(new ProcessStartInfo("/bin/" + shell) { ArgumentList = { "-c", ProbeScript.Command }, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        Equal(ProbeScript.Hello, await process.StandardOutput.ReadLineAsync(), shell + " hello");

        async Task<List<string>> Ask(string request)
        {
            await process.StandardInput.WriteAsync(request + "\n");
            await process.StandardInput.FlushAsync();
            var lines = new List<string>();
            while (await process.StandardOutput.ReadLineAsync() is { } line && line != ProbeScript.EndOfAnswer)
            {
                lines.Add(line);
            }

            return lines;
        }

        var info = ServerInfo.Parse(await Ask(ProbeScript.InfoRequest));
        Check(info.HasReadings && info.Cores > 0 && info.OsName.Length > 0, "facts about this machine");
        var first = ServerSample.Parse(await Ask(ProbeScript.SampleRequest), info);
        await Task.Delay(300);
        var second = ServerSample.Parse(await Ask(ProbeScript.SampleRequest), info);
        var reading = ServerReading.Between(first, second)!;
        Check(reading.MemoryUsedBytes > 0 && reading.MemoryPercent is > 0 and < 100, "memory");
        Console.WriteLine($"  {shell}: container={info.IsContainer}, {info.Cores} processors, CPU {reading.CpuPercent:0.0}%, memory {reading.MemoryPercent:0}%, disk busy {reading.DiskBusyPercent:0}%, link {reading.BusiestLink(1000)}");

        process.StandardInput.Close();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Equal("", await process.StandardError.ReadToEndAsync(), shell + " errors");
    }
}
