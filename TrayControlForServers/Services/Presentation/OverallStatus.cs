using WinUIAppKit.Localization;
using TrayControlForServers.Models;

namespace TrayControlForServers.Services.Presentation;

/// <summary>What the tray icon should say at a glance.</summary>
public enum TrayStatus
{
    /// <summary>The list is empty, or the first answers aren't in yet.</summary>
    Idle,

    /// <summary>Every server answers.</summary>
    Online,

    /// <summary>At least one server can't be reached or read.</summary>
    Attention,
}

/// <summary>All servers at a glance: the tray icon's colour, and the line that explains it.</summary>
public static class OverallStatus
{
    /// <summary>Amber when a server or one of its containers needs attention or a partition is all but full, green when all are online, plain otherwise.</summary>
    public static TrayStatus Of(ServerMonitorService service)
    {
        var servers = service.Servers;
        if (servers.Any(s => s.NeedsAttention || s.HasFailingContainers || s.UrgentlyFull.Any()))
        {
            return TrayStatus.Attention;
        }

        return servers.Count > 0 && servers.All(s => s.State != ServerState.Connecting) ? TrayStatus.Online : TrayStatus.Idle;
    }

    /// <summary>
    /// One line about all servers, shared by the flyout footer and the tray tooltip. This PC is never offline,
    /// so it isn't part of it.
    /// </summary>
    public static string Line(ServerMonitorService service)
    {
        var servers = service.Servers;
        if (servers.Count == 0)
        {
            return UiText.Get("status.no-servers");
        }

        var offline = servers.Where(s => s.NeedsAttention).ToList();
        if (offline is [var only])
        {
            return UiText.Format("status.one-offline", ("name", only.Name));
        }

        if (offline.Count > 1)
        {
            return UiText.Format("status.some-offline", ("offline", offline.Count), ("total", servers.Count));
        }

        var failing = servers.Where(s => s.HasFailingContainers).ToList();
        if (failing.Count > 0)
        {
            int count = failing.Sum(s => s.Docker!.Failing.Count());
            return failing is [var one] ? UiText.Plural("status.failing-on", count, ("name", one.Name)) : UiText.Plural("status.failing", count);
        }

        // Only what also turns the tray icon amber, so the words explain the colour.
        var full = servers.SelectMany(s => s.UrgentlyFull.Select(p => (Server: s, Partition: p))).ToList();
        if (full is [var fullest])
        {
            return UiText.Format("status.disk-full", ("name", fullest.Server.Name), ("path", fullest.Partition.Path), ("percent", ServerText.Percent(fullest.Partition.Percent)));
        }

        if (full.Count > 1)
        {
            return UiText.Plural("status.disks-full", full.Count);
        }

        return servers.Any(s => s.State == ServerState.Connecting)
            ? UiText.Get("state.connecting")
            : UiText.Get("status.all-online");
    }
}
