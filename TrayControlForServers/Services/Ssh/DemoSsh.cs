using System.Globalization;
using System.Threading.Channels;
using TrayControlForServers.Services.Metrics;

namespace TrayControlForServers.Services.Ssh;

/// <summary>A pretend server for Store screenshots, from the capture script's fixture file.</summary>
/// <param name="Os">What the server calls its system, or null for one that can't be reached.</param>
/// <param name="Cpu">Average processor use in percent; it varies around this. The rates below do too.</param>
/// <param name="DiskBusy">How much of the time its disk works, in percent.</param>
/// <param name="LinkMegabits">Its network card's speed; -1, as on Linux, for one that doesn't say.</param>
/// <param name="ReadMb">Megabytes read from disk per second.</param>
public sealed record DemoServer(string? Os, int Cores, double MemoryGb, double Cpu, double Memory, double DiskBusy, double ReadMb, double WriteMb, double ReceivedMb, double SentMb, int LinkMegabits = 1000);

/// <summary>The fixture: servers by their name in the SSH config.</summary>
public sealed record DemoFixture(Dictionary<string, DemoServer> Servers);

/// <summary>
/// Stands in for ssh in Store captures (the kit's CaptureDemo, which only development-signed builds may
/// use). It answers in the real script's words, so everything above the connection is the real app.
/// </summary>
public sealed class DemoSshLauncher(DemoFixture fixture) : ISshLauncher
{
    public ISshChannel Open(string alias, string remoteCommand) =>
        new DemoChannel(fixture.Servers.GetValueOrDefault(alias), alias);

    /// <summary>One pretend connection, whose counters advance with real time.</summary>
    private sealed class DemoChannel : ISshChannel
    {
        private const double Megabyte = 1024 * 1024;

        private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
        private readonly TaskCompletionSource<SshExit> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly DemoServer _server;
        private readonly Random _random;
        private readonly long _started = Environment.TickCount64;

        private double _seconds, _busy, _diskBusy, _read, _written, _received, _sent;

        public DemoChannel(DemoServer? server, string alias)
        {
            _server = server ?? new DemoServer(null, 1, 1, 0, 0, 0, 0, 0, 0, 0);

            // The same server draws a similar graph in every language's capture.
            _random = new Random(alias.Sum(c => c));
            if (_server.Os == null)
            {
                End(SshExit.ConnectionFailed, "Connection timed out");
            }
            else
            {
                _lines.Writer.TryWrite(ProbeScript.Hello);
            }
        }

        public Task<SshExit> Ended => _ended.Task;

        public Task SendLineAsync(string line, CancellationToken cancel)
        {
            string[] answer = line == ProbeScript.InfoRequest
                ? ["@system", "Linux", "@os", $"PRETTY_NAME=\"{_server.Os}\"", "@cores", _server.Cores.ToString(CultureInfo.InvariantCulture), "@container", "@nics", $"eth0 up {_server.LinkMegabits}"]
                : Sample();
            foreach (string part in answer.Append(ProbeScript.EndOfAnswer))
            {
                _lines.Writer.TryWrite(part);
            }

            return Task.CompletedTask;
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
            _diskBusy += elapsed * 1000 * Math.Min(1, Vary(_server.DiskBusy) / 100);
            _read += elapsed * Vary(_server.ReadMb) * Megabyte;
            _written += elapsed * Vary(_server.WriteMb) * Megabyte;
            _received += elapsed * Vary(_server.ReceivedMb) * Megabyte;
            _sent += elapsed * Vary(_server.SentMb) * Megabyte;

            double totalKb = _server.MemoryGb * 1024 * 1024;
            return
            [
                "@uptime", Invariant($"{now:0.00} 0"),
                "@cpu", Invariant($"cpu {_busy * 100:0} 0 0 0 0 0 0 0"),
                "@memory", Invariant($"MemTotal: {totalKb:0}"), Invariant($"MemAvailable: {totalKb * (1 - _server.Memory / 100):0}"),
                "@io", Invariant($"8 0 sda 1 0 {_read / 512:0} 1 1 0 {_written / 512:0} 1 0 {_diskBusy:0} 1"),
                Invariant($"eth0: {_received:0} 1 0 0 0 0 0 0 {_sent:0} 1 0 0 0 0 0 0"),
            ];
        }

        /// <summary>A value that wanders between roughly half and one and a half times the average.</summary>
        private double Vary(double average) =>
            average * (1 + 0.25 * Math.Sin(_seconds / 4 + _server.Cores) + 0.5 * (_random.NextDouble() - 0.5));

        private static string Invariant(FormattableString text) => FormattableString.Invariant(text);
    }
}
