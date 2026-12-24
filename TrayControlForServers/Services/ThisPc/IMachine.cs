using TrayControlForServers.Services.Metrics;

namespace TrayControlForServers.Services.ThisPc;

/// <summary>The computer the app runs on, as something to take readings from. Calls may take a few milliseconds.</summary>
public interface IMachine
{
    /// <summary>What it is; doesn't change while the app runs.</summary>
    ServerInfo Info();

    /// <summary>Its counters now.</summary>
    ServerSample Sample();
}
