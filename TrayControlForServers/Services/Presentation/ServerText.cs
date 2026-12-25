using System.Globalization;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Metrics;

namespace TrayControlForServers.Services.Presentation;

/// <summary>How servers and their figures read everywhere, in the current interface language.</summary>
public static class ServerText
{
    /// <summary>What the user sees as its name: this PC is called that in the current interface language.</summary>
    public static string Name(Server s) => s.IsThisPc ? UiText.Get("this-pc.name") : s.Name;

    /// <summary>Short state label in the current interface language.</summary>
    public static string StateText(Server s) => UiText.Get(s.State switch
    {
        ServerState.Connecting => "state.connecting",
        ServerState.Online => "state.online",
        _ => s.NeedsAttention ? "state.offline" : "state.no-readings",
    });

    /// <summary>What a list says in place of the figures: the reason the server can't be read, or its state and address.</summary>
    public static string StateLine(Server s) => s.Failure?.Message.Text
        ?? (s.Host?.Settings.HostName is { } address ? $"{StateText(s)}  ·  {address}" : StateText(s));

    // ── Figures ─────────────────────────────────────────────────────────
    /// <summary>A whole percentage in the current interface language ("12%", "12 %").</summary>
    public static string Percent(double percent) =>
        UiText.Format("unit.percent", ("percent", Math.Round(percent).ToString("0", CultureInfo.CurrentCulture)));

    /// <summary>An amount of memory or storage in gigabytes, megabytes below one or terabytes from a thousand, in powers of 1024 like the servers' own tools.</summary>
    public static string Size(long bytes)
    {
        double megabytes = bytes / (1024.0 * 1024);
        double gigabytes = megabytes / 1024;
        if (gigabytes < 1)
        {
            return UiText.Format("unit.mb", ("value", megabytes.ToString("0", CultureInfo.CurrentCulture)));
        }

        return gigabytes < 999.5
            ? UiText.Format("unit.gb", ("value", Short(gigabytes)))
            : UiText.Format("unit.tb", ("value", Short(gigabytes / 1024)));
    }

    /// <summary>
    /// A transfer rate: KB/s up to a thousand, then MB/s and GB/s. Never plain bytes, so an idle server
    /// reads "0 KB/s" instead of flickering between small numbers.
    /// </summary>
    public static string Rate(double bytesPerSecond)
    {
        double kilobytes = bytesPerSecond / 1024;
        if (kilobytes < 999.5)
        {
            return UiText.Format("unit.kb-s", ("value", kilobytes.ToString("0", CultureInfo.CurrentCulture)));
        }

        double megabytes = kilobytes / 1024;
        return megabytes < 999.5
            ? UiText.Format("unit.mb-s", ("value", Short(megabytes)))
            : UiText.Format("unit.gb-s", ("value", Short(megabytes / 1024)));
    }

    /// <summary>How busy the disks are ("37% busy"), or null when the server doesn't say.</summary>
    public static string? DiskLevel(ServerReading reading) =>
        reading.DiskBusyPercent is { } busy ? UiText.Format("usage.busy", ("percent", Percent(busy))) : null;

    /// <summary>How full the network link is ("12% of 1 Gbit/s"), or null when its speed is unknown.</summary>
    /// <param name="enteredMegabits">See <see cref="ServerReading.BusiestLink"/>.</param>
    public static string? NetworkLevel(ServerReading reading, int? enteredMegabits) =>
        reading.BusiestLink(enteredMegabits) is { } link ? UiText.Format("usage.of", ("used", Percent(link.Percent)), ("total", LinkSpeed(link.LinkMegabits))) : null;

    /// <summary>A link speed in bits, in powers of 1000, as network equipment is sold.</summary>
    private static string LinkSpeed(int megabits) => megabits < 1000
        ? UiText.Format("unit.mbit-s", ("value", megabits.ToString("0", CultureInfo.CurrentCulture)))
        : UiText.Format("unit.gbit-s", ("value", Short(megabits / 1000.0)));

    /// <summary>One decimal under 10 and none above, so a figure stays short as it changes.</summary>
    private static string Short(double value) => value.ToString(value < 9.95 ? "0.#" : "0", CultureInfo.CurrentCulture);
}
