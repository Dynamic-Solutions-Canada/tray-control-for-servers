using TrayControlForServers.Services.Metrics;
using TrayControlForServers.Services.Storage;

namespace TrayControlForServers.Services.ThisPc;

/// <summary>The computer the app runs on, as something to take readings from. Calls may take a few milliseconds.</summary>
public interface IMachine
{
    /// <summary>What it is; doesn't change while the app runs.</summary>
    ServerInfo Info();

    /// <summary>Its counters now.</summary>
    ServerSample Sample();

    /// <summary>Its built-in drives and how full they are, fullest first.</summary>
    IReadOnlyList<Partition> Partitions();
}
