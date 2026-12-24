// Portable harness for the monitoring rules: what connects, when readings are taken, what is tried again
// and what waits for the user. ssh is FakeSsh; time runs a hundred times faster.
using TrayControlForServers.Connection.Tests;
using TrayControlForServers.Models;
using TrayControlForServers.Services;
using TrayControlForServers.Services.Config;
using TrayControlForServers.Services.Ssh;
using static TrayControlForServers.Tests.Harness;

return Run(
    ("nothing connects until the user adds a server", NothingByDefault),
    ("an added server goes from connecting to online", GoesOnline),
    ("readings are frequent while a window is open, and rare but kept otherwise", ReadsOftenWhileWatched),
    ("an unreachable server is tried again by itself", RetriesUnreachable),
    ("a lost connection shows and comes back", LostConnection),
    ("a refused sign-in is never repeated until asked", RefusedWaits),
    ("identity problems, setup problems and unreadable servers wait too", OthersWait),
    ("ssh's own words are understood", Sync(Classifies)),
    ("opening a window tries unreachable servers at once, but not refused ones", OpeningRetries),
    ("a server that isn't Linux counts as answered, not as a problem", NotLinux),
    ("no ssh.exe is reported as such", SshMissing),
    ("adding from the config connects, and taking off the list disconnects", AddsAndRemoves),
    ("new, renamed and deleted servers keep the list and the config in step", EditsKeepList),
    ("a display name is the app's own", DisplayNames),
    ("the user's order is kept through edits, leaves the config alone, and resets", KeepsOrder),
    ("an outside edit reconnects only the server it changed", OutsideEdit),
    ("confirming an identity in a terminal reconnects the server", KnownHostsChange),
    ("an unreadable config keeps the last list", Unreadable),
    ("this PC comes first, is read at the same pace, and never through ssh", ThisPc));

// ── Helpers ─────────────────────────────────────────────────────────────
static async Task Until(Func<bool> condition, string what)
{
    for (int i = 0; i < 400; i++)
    {
        if (condition())
        {
            return;
        }

        await Task.Delay(10);
    }

    throw new Exception("Never happened: " + what);
}

static bool Is(Rig rig, string alias, ServerState state) => rig.Service.Find(alias)?.State == state;

static bool Failed(Rig rig, string alias, FailureKind kind) => rig.Service.Find(alias)?.Failure?.Kind == kind;

// ── Scenarios ───────────────────────────────────────────────────────────
static async Task ThisPc()
{
    using var rig = new Rig("a") { ShowThisPc = true };
    rig.Service.Start();
    Equal("this pc,a", string.Join(',', rig.Service.Listed.Select(s => s.Alias)), "listed");
    Equal("a", rig.Names, "servers");

    var pc = rig.Service.ThisPc!;
    var watched = new List<bool>();
    rig.Service.WatchedChanged += watched.Add;
    await Until(() => pc.Reading != null, "a figure without any window");
    Equal(50.0, pc.Reading!.CpuPercent, "CPU");

    rig.Service.SetViewerActive(rig, true);
    int before = rig.Machine.Samples;
    await Task.Delay(500);
    Check(rig.Machine.Samples - before > 10, "frequent while open");
    rig.Service.SetViewerActive(rig, false);
    before = rig.Machine.Samples;
    await Task.Delay(500);
    Check(rig.Machine.Samples - before is >= 2 and <= 7, "rare while closed");
    Equal("True,False", string.Join(',', watched), "told when a window opens and the last one closes");

    rig.Service.SetViewerActive(rig, true);
    rig.ShowThisPc = false;
    rig.Service.SettingsChanged();
    Check(rig.Service.ThisPc == null && rig.Service.Find(Server.ThisPcAlias) == null, "hidden");
    await Task.Delay(50);   // one look may still be under way
    before = rig.Machine.Samples;
    await Task.Delay(200);
    Equal(before, rig.Machine.Samples, "readings while hidden");
    rig.ShowThisPc = true;
    rig.Service.SettingsChanged();
    await Until(() => rig.Service.ThisPc?.Reading != null, "readings after it is shown again");
    Check(rig.Ssh.Attempts.All(alias => alias == "a"), "ssh was never asked for it");
}

static async Task NothingByDefault()
{
    using var rig = new Rig();
    rig.Service.Start();
    await Task.Delay(100);
    Equal(0, rig.Service.Servers.Count, "servers");
    Equal("a,b,c", string.Join(',', rig.Service.Available.Select(h => h.Alias)), "to choose from");
    Equal(0, rig.Ssh.Attempts.Count, "attempts");
}

static async Task GoesOnline()
{
    using var rig = new Rig("a");
    rig.Service.Start();
    Check(Is(rig, "a", ServerState.Connecting), "connecting first");
    await Until(() => Is(rig, "a", ServerState.Online), "online");
    Equal("Test", rig.Service.Find("a")!.Info!.OsName, "facts");
    Equal(1, rig.Ssh.Attempts.Count, "attempts");
}

static async Task ReadsOftenWhileWatched()
{
    using var rig = new Rig("a");
    rig.Service.Start();
    await Until(() => Is(rig, "a", ServerState.Online), "online");
    var server = rig.Service.Find("a")!;
    await Until(() => server.Reading != null, "a figure without any window");
    Near(50, server.Reading!.CpuPercent, "CPU");

    // Ten seconds apart is 100 ms here, and one second is 10 ms.
    int before = rig.Ssh.Open["a"].Samples;
    await Task.Delay(500);
    int closed = rig.Ssh.Open["a"].Samples - before;
    Check(closed is >= 2 and <= 6, $"a reading now and then while closed ({closed})");

    var window = new object();
    int history = server.History.Readings.Count;
    before = rig.Ssh.Open["a"].Samples;
    rig.Service.SetViewerActive(window, true);
    Check(server.History.Readings.Count == history, "opening keeps the history");
    await Task.Delay(500);
    int open = rig.Ssh.Open["a"].Samples - before;
    Check(open > 2 * closed, $"many more while open ({open})");

    rig.Service.SetViewerActive(window, false);
    Check(server.Reading != null && server.History.Readings.Count > history, "closing keeps it too");
    Equal(1, rig.Ssh.Attempts.Count, "still the same connection");
}

static async Task RetriesUnreachable()
{
    using var rig = new Rig("a");
    rig.Ssh.Errors["a"] = "ssh: connect to host a port 22: Connection refused";
    int changes = 0;
    rig.Service.Start();
    await Until(() => Is(rig, "a", ServerState.Failed), "failed");
    Equal("failure.refused", rig.Service.Find("a")!.Failure!.Message.Key, "reason");
    Check(rig.Service.Find("a")!.NeedsAttention, "needs attention");

    rig.Service.Changed += () => changes++;
    await Until(() => rig.Ssh.Attempts.Count >= 3, "more attempts");
    Equal(0, changes, "repeated failures redraw nothing");

    rig.Ssh.Errors.Clear();
    await Until(() => Is(rig, "a", ServerState.Online), "online");
}

static async Task LostConnection()
{
    using var rig = new Rig("a");
    rig.Service.SetViewerActive(rig, true);
    rig.Service.Start();
    var server = rig.Service.Find("a")!;
    await Until(() => server.Reading != null, "a reading");

    rig.Ssh.Errors["a"] = "ssh: connect to host a port 22: Connection timed out";
    rig.Ssh.Open["a"].End(SshExit.ConnectionFailed, "Timeout, server a not responding.");
    await Until(() => server.State == ServerState.Failed, "failed");
    Check(server.Reading == null && server.History.Readings.Count == 0, "no stale figures");
    rig.Ssh.Errors.Clear();
    await Until(() => server.State == ServerState.Online, "back online");
}

static async Task RefusedWaits()
{
    using var rig = new Rig("a");
    rig.Ssh.Errors["a"] = "me@a: Permission denied (publickey).";
    rig.Service.Start();
    await Until(() => Failed(rig, "a", FailureKind.SignInRefused), "refused");
    await Task.Delay(1000);   // a hundred seconds of the app's time: longer than any retry delay
    Equal(1, rig.Ssh.Attempts.Count, "attempts");

    rig.Ssh.Errors.Clear();
    rig.Service.Retry("a");
    await Until(() => Is(rig, "a", ServerState.Online), "online after Retry");
}

static async Task OthersWait()
{
    using var rig = new Rig("a", "b", "c");
    rig.Ssh.Errors["a"] = "@@@ WARNING: REMOTE HOST IDENTIFICATION HAS CHANGED! @@@\nHost key verification failed.";
    rig.Ssh.Errors["b"] = "No ED25519 host key is known for b and you have requested strict checking.\nHost key verification failed.";
    rig.Ssh.Errors["c"] = "config line 3: Bad configuration option: usr";
    rig.Service.Start();
    await Until(() => Failed(rig, "a", FailureKind.IdentityChanged), "changed identity");
    await Until(() => Failed(rig, "b", FailureKind.IdentityUnknown), "unknown identity");
    await Until(() => Failed(rig, "c", FailureKind.Setup), "setup");
    await Task.Delay(1000);
    Equal(3, rig.Ssh.Attempts.Count, "attempts");
}

static void Classifies()
{
    static string Key(int code, string text, bool wasConnected = false) => ConnectionFailure.From(new SshExit(code, text), wasConnected).Message.Key;
    Equal("failure.name", Key(255, "ssh: Could not resolve hostname x: No such host is known."), "name");
    Equal("failure.timeout", Key(255, "ssh: connect to host x port 22: Connection timed out"), "timeout");
    Equal("failure.sign-in", Key(255, "Received disconnect from 1.2.3.4: Too many authentication failures"), "too many keys");
    Equal("failure.config-permissions", Key(255, "Bad owner or permissions on C:\\Users\\x/.ssh/config"), "permissions");
    Equal("failure.unreachable", Key(255, "kex_exchange_identification: Connection reset"), "anything else from ssh");
    Equal("failure.no-readings", Key(1, "'exec' is not recognized as an internal or external command"), "a Windows server");
    Equal("failure.lost", Key(255, "Timeout, server x not responding.", true), "a lost connection");
    Equal("failure.lost", Key(0, "", true), "a server shutting down");
}

static async Task OpeningRetries()
{
    using var rig = new Rig("a", "b");
    rig.Ssh.Errors["a"] = "Connection refused";
    rig.Ssh.Errors["b"] = "Permission denied (publickey).";
    rig.Service.Start();

    // Past the short first delays, so an immediate attempt can only come from opening the window.
    await Until(() => rig.Ssh.Attempts.Count(x => x == "a") >= 4, "a is in its longer delays");
    rig.Ssh.Errors.Clear();
    rig.Service.SetViewerActive(rig, true);
    Check(Is(rig, "a", ServerState.Failed) || Is(rig, "a", ServerState.Connecting), "a was waiting");
    await Until(() => Is(rig, "a", ServerState.Online), "a online");
    await Task.Delay(100);
    Check(Failed(rig, "b", FailureKind.SignInRefused), "b still waits");
}

static async Task NotLinux()
{
    using var rig = new Rig("a");
    rig.Ssh.System = "Darwin";
    rig.Service.Start();
    await Until(() => Failed(rig, "a", FailureKind.NoReadings), "no readings");
    Check(!rig.Service.Find("a")!.NeedsAttention, "not a warning");
    await Task.Delay(500);
    Equal(1, rig.Ssh.Attempts.Count, "attempts");
    Check(rig.Ssh.Open["a"].IsDisposed, "the connection is closed");
}

static async Task SshMissing()
{
    using var rig = new Rig("a");
    rig.Ssh.IsMissing = true;
    rig.Service.Start();
    await Until(() => Is(rig, "a", ServerState.Failed), "failed");
    Equal("failure.ssh-missing", rig.Service.Find("a")!.Failure!.Message.Key, "reason");
}

static async Task AddsAndRemoves()
{
    using var rig = new Rig();
    rig.Service.Start();
    rig.Service.SetViewerActive(rig, true);
    rig.Service.AddFromConfig("b");
    rig.Service.AddFromConfig("a");
    rig.Service.AddFromConfig("a");
    Equal("b,a", rig.Names, "in the order they were added, once each");
    Equal("c", string.Join(',', rig.Service.Available.Select(h => h.Alias)), "left to add");
    var server = rig.Service.Find("a")!;
    await Until(() => server.Reading != null, "a reading");

    string config = File.ReadAllText(rig.Store.ConfigPath);
    rig.Service.RemoveFromList("a");
    await Until(() => rig.Ssh.Open["a"].IsDisposed, "closed");
    Equal("b", rig.Names, "servers");
    Check(server.Reading == null, "figures cleared");
    Equal(config, File.ReadAllText(rig.Store.ConfigPath), "the config keeps it");
    Check(rig.Service.Available.Any(h => h.Alias == "a"), "it can be added again");
}

static async Task EditsKeepList()
{
    using var rig = new Rig("a", "b");
    rig.Service.Start();
    await Until(() => Is(rig, "b", ServerState.Online), "online");

    rig.Service.AddNew(new SshHostSettings("new", "n"), null);
    Check(rig.Service.Update("a", new SshHostSettings("renamed", "1"), null, null), "renamed");
    rig.Service.Delete("b");
    Equal("renamed,new", rig.Names, "servers");
    Equal("renamed,new", string.Join(',', rig.Added.Select(s => s.Name)), "the saved list");
    Equal("c", string.Join(',', rig.Service.Available.Select(h => h.Alias)), "a deleted one can't be added");
    await Until(() => Is(rig, "renamed", ServerState.Online) && Is(rig, "new", ServerState.Online), "both online");
    Check(!rig.Service.Update("b", new SshHostSettings("b", "x"), null, null), "a deleted server can't be changed");
}

static async Task DisplayNames()
{
    using var rig = new Rig("a");
    rig.Service.Start();
    await Until(() => Is(rig, "a", ServerState.Online), "online");
    Equal("a", rig.Service.Find("a")!.Name, "without one, the SSH name");

    string config = File.ReadAllText(rig.Store.ConfigPath);
    var settings = rig.Service.Find("a")!.Host!.Settings;
    Check(rig.Service.Update("a", settings, "Web server", null), "saved");
    Equal("Web server", rig.Service.Find("a")!.Name, "shown");
    Equal(config, File.ReadAllText(rig.Store.ConfigPath), "the config is left alone");
    Equal(1, rig.Ssh.Attempts.Count, "attempts: a name reconnects nothing");

    Check(rig.Service.Update("a", settings with { Alias = "z" }, "Web server", null), "renamed for SSH");
    Equal("Web server", rig.Service.Find("z")!.Name, "kept under a new SSH name");
    rig.Service.Update("z", rig.Service.Find("z")!.Host!.Settings, "Web server", 2500);
    Equal(2500, rig.Service.Find("z")!.LinkMegabits, "an entered link speed is kept");
    int attempts = rig.Ssh.Attempts.Count;
    rig.Service.Update("z", rig.Service.Find("z")!.Host!.Settings, null, null);
    Equal(null, rig.Service.Find("z")!.LinkMegabits, "and cleared");
    Equal(attempts, rig.Ssh.Attempts.Count, "neither reconnects");
    Equal("z", rig.Service.Find("z")!.Name, "cleared");
}

static async Task KeepsOrder()
{
    using var rig = new Rig("a", "gone", "b", "c");
    rig.Service.Start();
    await Until(() => rig.Service.Servers.All(s => s.State == ServerState.Online), "online");
    string config = File.ReadAllText(rig.Store.ConfigPath);
    int changes = 0;
    rig.Service.Changed += () => changes++;

    rig.Service.Move("c", "a", after: false);
    Equal("c,a,b", rig.Names, "dragged to the top");
    rig.Service.Move("c", "a", after: true);
    Equal("a,c,b", rig.Names, "one down");
    Equal((2, 2), (changes, rig.Saves), "each move is shown and saved");
    rig.Service.Move("a", "a", after: true);
    rig.Service.Move("a", "nowhere", after: true);
    rig.Service.Move("nowhere", "a", after: true);
    Equal((2, "a,c,b"), (changes, rig.Names), "a move that makes no sense does nothing");
    Equal(config, File.ReadAllText(rig.Store.ConfigPath), "the config");
    Equal(3, rig.Ssh.Attempts.Count, "attempts: moving reconnects nothing");
    Check(rig.Added.Any(s => s.Name == "gone"), "one missing from the config stays saved");

    rig.Service.AddNew(new SshHostSettings("d", "d.example"), null);
    rig.Service.Update("c", rig.Service.Find("c")!.Host!.Settings with { Alias = "z" }, null, null);
    Equal("a,z,b,d", rig.Names, "a new server comes last, a renamed one keeps its place");

    rig.Added.Clear();
    rig.Service.SettingsChanged();
    Equal("", rig.Names, "Reset settings empties the list");
    await Until(() => rig.Ssh.Open.Values.All(c => c.IsDisposed), "every connection closed");
}

static async Task OutsideEdit()
{
    using var rig = new Rig("a", "b");
    rig.Service.Start();
    await Until(() => Is(rig, "a", ServerState.Online) && Is(rig, "b", ServerState.Online), "online");

    File.WriteAllText(rig.Store.ConfigPath, File.ReadAllText(rig.Store.ConfigPath).Replace("HostName 2", "HostName 22"));
    await Until(() => rig.Ssh.Attempts.Count == 3, "one more attempt");
    await Until(() => Is(rig, "b", ServerState.Online), "b online again");
    Equal("b", rig.Ssh.Attempts[^1], "the changed server");
}

static async Task KnownHostsChange()
{
    using var rig = new Rig("a");
    rig.Ssh.Errors["a"] = "Host key verification failed.";
    rig.Service.Start();
    await Until(() => Failed(rig, "a", FailureKind.IdentityUnknown), "unknown identity");
    rig.Ssh.Errors.Clear();
    File.WriteAllText(Path.Combine(rig.Store.SshDirectory, "known_hosts"), "a ssh-ed25519 AAAA\n");
    await Until(() => Is(rig, "a", ServerState.Online), "online");
}

static async Task Unreadable()
{
    using var rig = new Rig("a");
    rig.Service.Start();
    await Until(() => Is(rig, "a", ServerState.Online), "online");
    using (File.Open(rig.Store.ConfigPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    {
        rig.Service.Reload();
        Check(rig.Service is { ConfigUnreadable: true, Servers.Count: 1 }, "the last list");
        Check(Is(rig, "a", ServerState.Online), "still connected");
    }

    rig.Service.Reload();
    Check(!rig.Service.ConfigUnreadable, "readable again");
}

/// <summary>A service over a temporary SSH folder with the servers a, b and c.</summary>
/// <summary>A pretend PC whose counters advance with every look.</summary>
internal sealed class FakeMachine : TrayControlForServers.Services.ThisPc.IMachine
{
    private int _samples;

    public int Samples => _samples;

    public TrayControlForServers.Services.Metrics.ServerInfo Info() => new("Windows", "Test", 1, false, []);

    public TrayControlForServers.Services.Metrics.ServerSample Sample()
    {
        int n = Interlocked.Increment(ref _samples);
        return new(n, n * 0.5, 1, 50, 100, 0, 0, 0, 0);
    }
}

internal sealed class Rig : IDisposable
{
    public Rig(params string[] added)
    {
        Added = [.. added.Select(name => new AddedServer(name))];
        Store = new SshConfigStore(Directory.CreateTempSubdirectory("connection-test").FullName);
        File.WriteAllText(Store.ConfigPath, "Host a\n  HostName 1\nHost b\n  HostName 2\nHost c\n  HostName 3\n");
        Service = new ServerMonitorService(Store, Ssh, () => Added, () => Saves++, Machine, () => ShowThisPc, new FastTime());
    }

    public FakeSsh Ssh { get; } = new();

    public FakeMachine Machine { get; } = new();

    /// <summary>Hidden unless a scenario is about it.</summary>
    public bool ShowThisPc { get; set; }

    public List<AddedServer> Added { get; }

    /// <summary>The names of the servers in the list.</summary>
    public string Names => string.Join(',', Service.Servers.Select(s => s.Alias));

    public int Saves { get; private set; }

    public SshConfigStore Store { get; }

    public ServerMonitorService Service { get; }

    public void Dispose()
    {
        Service.Dispose();
        Directory.Delete(Store.SshDirectory, recursive: true);
    }
}
