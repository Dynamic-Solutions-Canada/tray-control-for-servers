using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Metrics;

namespace TrayControlForServers.Services.Presentation;

/// <summary>One of a server's figures, as a list shows it: its texts, and the last minute for its picture.</summary>
/// <param name="Percent">How full it is, 0 to 100, or null when unknown.</param>
/// <param name="PercentText">The same in words, or null when unknown.</param>
/// <param name="Rate">Its rate, or null for a figure that is only a percentage.</param>
/// <param name="Details">What a tooltip adds above the explanation, or null.</param>
/// <param name="Values">The figure in each of the last minute's readings, 0 to 100, oldest first.</param>
public sealed record ServerFigure(double? Percent, string? PercentText, string? Rate, string? Details, IReadOnlyList<double> Values)
{
    /// <summary>
    /// The least a graph of a rate spans, in bytes per second. A rate has no natural maximum, so its graph spans
    /// the minute's peak; this keeps an idle server's trickle from filling it.
    /// </summary>
    public const double MinimumRateScale = 1024 * 1024;

    /// <summary>Shown until there is a reading.</summary>
    private const string PendingText = "…";

    /// <summary>The figures' labels, in the order of <see cref="AllOf"/>. The table shows them once, above all rows.</summary>
    public static IReadOnlyList<string> LabelKeys { get; } = ["usage.cpu-short", "usage.memory-short", "usage.disk", "usage.network"];

    /// <summary>The same for a tile's narrow gauges, where a long word would be cut off.</summary>
    public static IReadOnlyList<string> NarrowLabelKeys { get; } = ["usage.cpu-short", "usage.memory-short", "usage.disk-short", "usage.network-short"];

    /// <summary>What each figure means, in the same order.</summary>
    public static IReadOnlyList<string> TipKeys { get; } = ["usage.cpu-tip", "usage.memory-tip", "usage.disk-tip", "usage.network-tip"];

    /// <summary>The server's CPU, memory, disk and network now. Empty pictures until there is a reading, so nothing moves when the first one comes.</summary>
    public static IReadOnlyList<ServerFigure> AllOf(Server server)
    {
        if (server.Reading is not { } now)
        {
            return [.. LabelKeys.Select(_ => new ServerFigure(0, PendingText, null, null, []))];
        }

        var history = server.History;
        return
        [
            OfPercent(history, r => r.CpuPercent),
            OfPercent(history, r => r.MemoryPercent),
            OfRates(history, r => r.DiskBusyPercent, r => r.DiskReadPerSecond, r => r.DiskWritePerSecond,
                ServerText.DiskLevel(now), "usage.read-short", "usage.write-short"),
            OfRates(history, r => r.BusiestLink(server.LinkMegabits)?.Percent, r => r.NetworkReceivedPerSecond, r => r.NetworkSentPerSecond,
                ServerText.NetworkLevel(now, server.LinkMegabits), "usage.received-short", "usage.sent-short"),
        ];
    }

    private static ServerFigure OfPercent(ReadingHistory history, Func<ServerReading, double> percent)
    {
        double now = percent(history.Readings[^1]);
        return new ServerFigure(now, ServerText.Percent(now), null, null, ValuesOf(history, percent));
    }

    /// <summary>
    /// Two rates as their sum; the details have each of them. The picture is of how full it is, or of the sum
    /// itself when that is unknown.
    /// </summary>
    /// <param name="percent">How full it is in a reading, or null when unknown.</param>
    /// <param name="level">The same for the latest one, in words.</param>
    private static ServerFigure OfRates(ReadingHistory history, Func<ServerReading, double?> percent,
        Func<ServerReading, double> first, Func<ServerReading, double> second, string? level, string firstKey, string secondKey)
    {
        var now = history.Readings[^1];
        string rates = UiText.Format(firstKey, ("rate", ServerText.Rate(first(now)))) + "   " + UiText.Format(secondKey, ("rate", ServerText.Rate(second(now))));

        IReadOnlyList<double> values;
        if (percent(now) != null)
        {
            values = ValuesOf(history, r => percent(r) ?? 0);
        }
        else
        {
            var sums = ValuesOf(history, r => first(r) + second(r));
            double top = Math.Max(sums.Max(), MinimumRateScale);
            values = [.. sums.Select(sum => sum / top * 100)];
        }

        return new ServerFigure(percent(now), percent(now) is { } p ? ServerText.Percent(p) : null, ServerText.Rate(first(now) + second(now)),
            level == null ? rates : level + "   " + rates, values);
    }

    private static List<double> ValuesOf(ReadingHistory history, Func<ServerReading, double> value) => [.. history.Readings.Select(value)];
}
