using TrayControlForServers.Services.Config;
using TrayControlForServers.Services.Metrics;
using TrayControlForServers.Services.Ssh;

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

    /// <summary>What the user sees, except for this PC, whose name depends on the language (<c>ServerVisuals.Name</c>).</summary>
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

    /// <summary>Forget the readings, so old figures are never shown as current ones.</summary>
    public void ClearReadings()
    {
        Reading = null;
        History.Clear();
    }
}
