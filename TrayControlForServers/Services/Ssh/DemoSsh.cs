using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Metrics;
using TrayControlForServers.Services.Storage;

namespace TrayControlForServers.Services.Ssh;

/// <summary>A pretend server for Store screenshots, from the capture script's fixture file.</summary>
/// <param name="Os">What the server calls its system, or null for one that can't be reached.</param>
/// <param name="Cpu">Average processor use in percent; it varies around this. The rates below do too.</param>
/// <param name="DiskBusy">How much of the time its disk works, in percent.</param>
/// <param name="LinkMegabits">Its network card's speed; -1, as on Linux, for one that doesn't say.</param>
/// <param name="ReadMb">Megabytes read from disk per second.</param>
public sealed record DemoServer(string? Os, int Cores, double MemoryGb, double Cpu, double Memory, double DiskBusy, double ReadMb, double WriteMb, double ReceivedMb, double SentMb, int LinkMegabits = 1000)
{
    /// <summary>Its containers, or null for a server without Docker.</summary>
    public IReadOnlyList<DemoContainer>? Containers { get; init; }

    /// <summary>Where its stacks are, for the app to find once the user enters that; null for nowhere.</summary>
    public string? StackFolder { get; init; }

    public IReadOnlyList<DemoPartition> Partitions { get; init; } = [];

    /// <summary>Its disks, in place of the figures for its one disk; empty for one.</summary>
    public IReadOnlyList<DemoDisk> Disks { get; init; } = [];

    /// <summary>What ssh would write for a server that can't be reached.</summary>
    public string Error { get; init; } = "Connection timed out";
}

/// <summary>A pretend partition.</summary>
public sealed record DemoPartition(string Path, long UsedGb, long FreeGb);

/// <summary>A pretend disk.</summary>
/// <param name="Folder">The partition that is on it, or null for one that shares its storage with others.</param>
public sealed record DemoDisk(string Name, double Busy, double ReadMb, double WriteMb, string Model = "", long SizeGb = 0, string? Folder = null);

/// <summary>A pretend container.</summary>
/// <param name="Stack">Its compose project, or empty for one that was started by itself.</param>
/// <param name="Flags">"o" when it ran out of memory, "e" when Docker couldn't start it.</param>
public sealed record DemoContainer(string Stack, string Service, string Image, string State = "running", string Health = "", int Restarts = 0, bool HasUpdate = false, string Flags = "")
{
    public string Name => Stack.Length == 0 ? Service : $"{Stack}-{Service}-1";
}

/// <summary>The fixture: servers by their name in the SSH config.</summary>
public sealed record DemoFixture(Dictionary<string, DemoServer> Servers);

/// <summary>
/// Stands in for ssh in Store captures (the kit's CaptureDemo, which only development-signed builds may
/// use). It answers in the real script's words, so everything above the connection is the real app.
/// </summary>
public sealed partial class DemoSshLauncher(DemoFixture fixture) : ISshLauncher
{
    public ISshChannel Open(string alias, string remoteCommand) =>
        new DemoChannel(fixture.Servers.GetValueOrDefault(alias), alias);

    /// <summary>One pretend connection, whose counters advance with real time.</summary>
    private sealed partial class DemoChannel : ISshChannel
    {
        private const double Megabyte = 1024 * 1024;

        private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
        private readonly TaskCompletionSource<SshExit> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly DemoServer _server;
        private readonly Random _random;
        private readonly long _started = Environment.TickCount64;

        /// <summary>What an action still has to say, a few lines with every reading.</summary>
        private readonly Queue<string> _action = new();

        /// <summary>The containers that were updated.</summary>
        private readonly HashSet<string> _updated = [];

        /// <summary>The containers that were started or stopped, and whether they run now.</summary>
        private readonly Dictionary<string, bool> _runs = [];

        /// <summary>The containers that were removed. One of a stack comes back when that is started from its folder.</summary>
        private readonly HashSet<string> _removed = [];

        private double _seconds, _busy, _received, _sent;

        /// <summary>What each disk has done so far.</summary>
        private readonly (DemoDisk Disk, double Busy, double Read, double Written)[] _disks;

        public DemoChannel(DemoServer? server, string alias)
        {
            _server = server ?? new DemoServer(null, 1, 1, 0, 0, 0, 0, 0, 0, 0);

            _disks = [.. (_server.Disks.Count > 0 ? _server.Disks : [new DemoDisk("sda", _server.DiskBusy, _server.ReadMb, _server.WriteMb)]).Select(d => (d, 0.0, 0.0, 0.0))];

            // The same server draws a similar graph in every language's capture.
            _random = new Random(alias.Sum(c => c));
            if (_server.Os == null)
            {
                End(SshExit.ConnectionFailed, _server.Error);
            }
            else
            {
                _lines.Writer.TryWrite(ProbeScript.Hello);
            }
        }

        public Task<SshExit> Ended => _ended.Task;

        public Task SendLineAsync(string line, CancellationToken cancel)
        {
            if (line.StartsWith(ProbeScript.JobRequest, StringComparison.Ordinal) && line.Contains(DockerActionScript.Done))
            {
                string job = line[line.LastIndexOf(ProbeScript.JobMark, StringComparison.Ordinal)..^1];
                StartOrStop(line);
                RemoveOrBringBack(line);
                foreach (string progress in ActionProgress(line))
                {
                    _action.Enqueue($"{job} {progress}");
                }

                _action.Enqueue(job + ".");
                Say(ProbeScript.EndOfAnswer);
                return Task.CompletedTask;
            }

            if (line.StartsWith(ProbeScript.JobRequest, StringComparison.Ordinal))
            {
                // Its lines come before the empty answer, as a very quick job's could.
                string mark = line[line.LastIndexOf(ProbeScript.JobMark, StringComparison.Ordinal)..^1];
                Say([.. (line.Contains(StorageScript.Read) ? StorageAnswer() : DockerAnswer(line)).Select(l => $"{mark} {l}"), mark + ".", ProbeScript.EndOfAnswer]);
                return Task.CompletedTask;
            }

            string[] answer = line == ProbeScript.InfoRequest
                ? ["@system", "Linux", "@os", $"PRETTY_NAME=\"{_server.Os}\"", "@cores", _server.Cores.ToString(CultureInfo.InvariantCulture), "@container", "@nics", $"eth0 up {_server.LinkMegabits}"]
                : Sample();
            for (int i = 0; i < 4 && _action.TryDequeue(out string? progress); i++)
            {
                Say(progress);
                foreach (var container in (_server.Containers ?? []).Where(c => progress.Contains($"\"Container {c.Name}\"") && progress.Contains("Started")))
                {
                    _updated.Add(container.Name);
                    _runs[container.Name] = true;
                }
            }

            Say([.. answer, ProbeScript.EndOfAnswer]);
            return Task.CompletedTask;
        }

        private void Say(params string[] lines)
        {
            foreach (string line in lines)
            {
                _lines.Writer.TryWrite(line);
            }
        }

        /// <summary>Do what the script of a quick action asks. It names its containers in what it does without compose.</summary>
        private void StartOrStop(string job)
        {
            if (QuickAction().Match(job) is { Success: true } action)
            {
                foreach (string name in action.Groups["names"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    _runs[name] = action.Groups["verb"].Value != "stop";
                }
            }
        }

        /// <summary>The same for what takes containers away, and for a stack that is started from its folder.</summary>
        private void RemoveOrBringBack(string job)
        {
            foreach (var container in _server.Containers ?? [])
            {
                if (job.Contains($"docker rm {container.Name} ") || (container.Stack.Length > 0 && job.Contains($"-p {container.Stack} down ")))
                {
                    _removed.Add(container.Name);
                }
                else if (job.Contains($"cd '{_server.StackFolder}/{container.Stack}' "))
                {
                    _removed.Remove(container.Name);
                    _runs[container.Name] = true;
                }
            }
        }

        [GeneratedRegex("docker (?<verb>start|stop|restart) (?<names>[A-Za-z0-9_. -]+) 2>&1 >/dev/null")]
        private static partial Regex QuickAction();

        /// <summary>What compose would write while it pulls and recreates a stack; nothing for the quick actions.</summary>
        private IEnumerable<string> ActionProgress(string job)
        {
            var about = job.Contains(" pull ") ? _server.Containers?.Where(c => job.Contains($"-p {c.Stack} ")).ToList() ?? [] : [];
            int only = job.IndexOf(" --no-deps ", StringComparison.Ordinal);
            if (only >= 0)
            {
                string[] services = job[(only + " --no-deps ".Length)..job.IndexOf(" 2>&1", only, StringComparison.Ordinal)].Split(' ');
                about.RemoveAll(c => !services.Contains(c.Service));
            }

            static string Json(string id, string text, string status = "Working") => $$"""{"id":"{{id}}","status":"{{status}}","text":"{{text}}"}""";
            var images = about.Select(c => "Image " + c.Image).Distinct().ToList();
            foreach (string image in images)
            {
                yield return Json(image, "Pulling");
            }

            for (int part = 1; part <= 16; part++)
            {
                foreach (string image in images)
                {
                    // Eight parts of downloading, eight of extracting; the later images are larger.
                    bool downloads = part <= 8;
                    int size = (images.IndexOf(image) + 1) * 64_000_000, current = size / 8 * (downloads ? part : part - 8);
                    yield return $$"""{"id":"a","parent_id":"{{image}}","status":"Working","text":"{{(downloads ? "Downloading" : "Extracting")}}","current":{{current}},"total":{{size}}}""";
                }
            }

            foreach (string image in images)
            {
                yield return Json(image, "Pulled", "Done");
            }

            foreach (string text in new[] { "Recreate", "Starting" })
            {
                foreach (var container in about)
                {
                    yield return Json("Container " + container.Name, text);
                }
            }

            foreach (var container in about)
            {
                yield return Json("Container " + container.Name, "Started", "Done");
            }

            yield return DockerActionScript.Done;
        }

        /// <summary>An updated container has another image than those that still use the old one under the same name.</summary>
        private string ImageId(DemoContainer c) => _updated.Contains(c.Name) ? c.Image + "-newer" : c.Image;

        /// <summary>A container's line. One that was started since runs without a problem.</summary>
        private string Describe(DemoContainer c)
        {
            var now = !_runs.TryGetValue(c.Name, out bool runs) ? c
                : runs ? c with { State = "running", Restarts = 0, Flags = "", Health = c.Health.Length > 0 ? "healthy" : "" }
                : c with { State = "exited", Flags = "" };
            int exitCode = now.Flags switch { "o" => 137, "e" => 127, _ => 0 };
            return $"c|{ImageId(c)}|/{c.Name}|{now.State}|{exitCode}|{now.Restarts}|1970-01-01T00:00:00Z|{now.Health}|unless-stopped|{now.Flags}|{c.Stack}|{c.Service}|False|{c.Image}";
        }

        private string[] StorageAnswer() =>
        [
            .. _server.Disks.Select(d => Invariant($"d|{d.Name}|{d.SizeGb * 1024 * 1024 * 2}|{d.Model}")),
            .. _server.Partitions.Select(p => Invariant($"m|ext4|{p.Path}|{p.UsedGb * 1024 * 1024}|{p.FreeGb * 1024 * 1024}|{p.Path}")),
            .. _server.Disks.Where(d => d.Folder != null).Select(d => $"o|{d.Name}|{d.Folder}"),
        ];

        /// <summary>What the scripts in <see cref="DockerScript"/> would answer. An image's name stands in for its digest.</summary>
        private string[] DockerAnswer(string job)
        {
            if (_server.Containers is not { } containers)
            {
                return [DockerScript.NotInstalled];
            }

            if (containers.FirstOrDefault(c => job.Contains($"/distribution/{c.Image}/json")) is { } asked)
            {
                return ["sha256:" + (asked.HasUpdate ? "newer" : asked.Image)];
            }

            var present = containers.Where(c => !_removed.Contains(c.Name)).ToList();
            var stacks = containers.Select(c => c.Stack).Where(s => s.Length > 0).Distinct();
            return
            [
                "now|1000000",
                .. present.Select(Describe),
                .. _server.StackFolder == null ? [] : stacks.Select(s => $"w|{s}|{_server.StackFolder}/{s}"),
                .. _server.StackFolder == null || !job.Contains($"'{_server.StackFolder}'") ? [] : stacks.Select(s => $"s|{_server.StackFolder}/{s}/compose.yaml"),
                .. present.Select(c => $"r|{c.Stack}").Distinct(),
                .. present.SelectMany(c => new[] { $"i|{ImageId(c)}|", $"g|{c.Image}@sha256:{(_updated.Contains(c.Name) ? "newer" : c.Image)}" }),
            ];
        }

        public async Task<string?> ReadLineAsync(CancellationToken cancel) =>
            await _lines.Reader.WaitToReadAsync(cancel) && _lines.Reader.TryRead(out string? line) ? line : null;

        public void Dispose() => End(0, "");

        private void End(int code, string error)
        {
            _lines.Writer.TryComplete();
            _ended.TrySetResult(new SshExit(code, error));
        }

        private string[] Sample()
        {
            double now = 1000 + (Environment.TickCount64 - _started) / 1000.0;
            double elapsed = _seconds == 0 ? 0 : now - _seconds;
            _seconds = now;

            _busy += elapsed * _server.Cores * Math.Min(1, Vary(_server.Cpu) / 100);
            for (int i = 0; i < _disks.Length; i++)
            {
                var (disk, busy, read, written) = _disks[i];
                _disks[i] = (disk, busy + elapsed * 1000 * Math.Min(1, Vary(disk.Busy) / 100),
                    read + elapsed * Vary(disk.ReadMb) * Megabyte, written + elapsed * Vary(disk.WriteMb) * Megabyte);
            }

            _received += elapsed * Vary(_server.ReceivedMb) * Megabyte;
            _sent += elapsed * Vary(_server.SentMb) * Megabyte;

            double totalKb = _server.MemoryGb * 1024 * 1024;
            return
            [
                "@uptime", Invariant($"{now:0.00} 0"),
                "@cpu", Invariant($"cpu {_busy * 100:0} 0 0 0 0 0 0 0"),
                "@memory", Invariant($"MemTotal: {totalKb:0}"), Invariant($"MemAvailable: {totalKb * (1 - _server.Memory / 100):0}"),
                "@io", .. _disks.Select((d, i) => Invariant($"8 {i * 16} {d.Disk.Name} 1 0 {d.Read / 512:0} 1 1 0 {d.Written / 512:0} 1 0 {d.Busy:0} 1")),
                Invariant($"eth0: {_received:0} 1 0 0 0 0 0 0 {_sent:0} 1 0 0 0 0 0 0"),
            ];
        }

        /// <summary>A value that wanders between roughly half and one and a half times the average.</summary>
        private double Vary(double average) =>
            average * (1 + 0.25 * Math.Sin(_seconds / 4 + _server.Cores) + 0.5 * (_random.NextDouble() - 0.5));

        private static string Invariant(FormattableString text) => FormattableString.Invariant(text);
    }
}
