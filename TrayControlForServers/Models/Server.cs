using TrayControlForServers.Services.Config;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Metrics;
using TrayControlForServers.Services.Ssh;
using TrayControlForServers.Services.Storage;

namespace TrayControlForServers.Models;

/// <summary>What the app knows about a server right now.</summary>
public enum ServerState
{
    /// <summary>First attempt since it was added or the user asked again.</summary>
    Connecting,

    /// <summary>Signed in and being read.</summary>
    Online,

    /// <summary>Not being read; <see cref="Server.Failure"/> says why.</summary>
    Failed,
}

/// <summary>
/// One server the user added, or the PC the app runs on, with its live state. Owned and changed by
/// <see cref="Services.ServerMonitorService"/> on the UI thread only.
/// </summary>
/// <param name="host">The server's entry in the SSH config, or null for this PC.</param>
public sealed class Server(SshHost? host)
{
    /// <summary>What <see cref="Alias"/> says for this PC. No server can have it: names in an SSH config have no spaces.</summary>
    public const string ThisPcAlias = "this pc";

    /// <summary>The server as the SSH config describes it; replaced when the file changes. Null for this PC.</summary>
    public SshHost? Host { get; set; } = host;

    /// <summary>True for the PC the app runs on: read directly, never through ssh, and not in the SSH config.</summary>
    public bool IsThisPc => Host == null;

    /// <summary>The name in the SSH config, which identifies it everywhere and is what ssh is given.</summary>
    public string Alias => Host?.Alias ?? ThisPcAlias;

    /// <summary>The user's own name for it, or null.</summary>
    public string? DisplayName { get; set; }

    /// <summary>What the user sees, except for this PC, whose name depends on the language (<c>ServerText.Name</c>).</summary>
    public string Name => DisplayName ?? Alias;

    /// <summary>The network link speed the user entered, in Mbit/s, or null. A speed the server reports itself comes first.</summary>
    public int? LinkMegabits { get; set; }

    /// <summary>True when the server reports no speed for a link it uses. Always false for this PC, whose Wi-Fi speed keeps changing.</summary>
    public bool HasUnknownLinkSpeed => !IsThisPc && Reading?.HasUnknownLinkSpeed == true;

    public ServerState State { get; set; }

    /// <summary>Why it isn't being read; set exactly while <see cref="State"/> is Failed.</summary>
    public ConnectionFailure? Failure { get; set; }

    /// <summary>Facts from the last successful connection; kept while it is offline.</summary>
    public ServerInfo? Info { get; set; }

    /// <summary>The latest reading, or null until there is one since it connected.</summary>
    public ServerReading? Reading { get; set; }

    public ReadingHistory History { get; } = new();

    /// <summary>
    /// True when the server isn't being read and should be. One with nothing to read did answer, so it
    /// is no reason for a warning colour.
    /// </summary>
    public bool NeedsAttention => State == ServerState.Failed && Failure?.Kind != FailureKind.NoReadings;

    /// <summary>False when the user doesn't want to see this server's containers.</summary>
    public bool ShowsDocker { get; set; } = true;

    /// <summary>Where the user said its compose stacks are (<see cref="Services.Docker.StackFolders"/>), or null.</summary>
    public string? StackFolders { get; set; }

    /// <summary>Its containers, or null when it has no Docker, isn't connected, or the user doesn't want to see them.</summary>
    public DockerStatus? Docker { get; set; }

    /// <summary>What the user had done to its containers, by stack (empty for those without one): under way, or its result until they close it.</summary>
    public Dictionary<string, DockerOperation> DockerOperations { get; } = new(StringComparer.Ordinal);

    public bool HasFailingContainers => Docker?.Failing.Any() == true;

    /// <summary>What registries said about its images; kept while it is offline.</summary>
    public ImageUpdates ImageUpdates { get; } = new();

    /// <summary>Its storage, fullest first; empty until it is known.</summary>
    public IReadOnlyList<Partition> Partitions { get; set; } = [];

    /// <summary>What is known about its disks besides their readings; empty until it is known.</summary>
    public IReadOnlyList<DiskFacts> Disks { get; set; } = [];

    /// <summary>When the user wants to hear about a partition.</summary>
    public DiskLimits DiskLimits { get; set; } = DiskLimits.Default;

    public IEnumerable<Partition> NearlyFull => Partitions.Where(DiskLimits.IsNearlyFull);

    /// <summary>The nearly full partitions that also turn the tray icon amber.</summary>
    public IEnumerable<Partition> UrgentlyFull => Partitions.Where(DiskLimits.IsUrgent);

    /// <summary>Forget the readings, containers and storage, so old ones are never shown as current.</summary>
    public void ClearReadings()
    {
        Docker = null;
        Partitions = [];
        Disks = [];
        Reading = null;
        History.Clear();
    }
}
