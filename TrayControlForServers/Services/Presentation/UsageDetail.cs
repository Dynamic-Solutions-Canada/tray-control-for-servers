using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Metrics;

namespace TrayControlForServers.Services.Presentation;

/// <summary>One of a server's figures as its page shows it: with its details, and a graph of one or two lines.</summary>
/// <param name="Level">How full it is, for beside the figure, or null.</param>
/// <param name="Caption">What the first line is.</param>
/// <param name="SecondCaption">What the second line is, or null when there is only one.</param>
/// <param name="Top">The value at the top of the graph.</param>
public sealed record UsageDetail(string Value, string? Level, string Caption, IReadOnlyList<double> Values, string? SecondCaption, IReadOnlyList<double> SecondValues, double Top)
{
    /// <summary>The cards' labels, in the order of <see cref="AllOf"/>. Their explanations are <see cref="ServerFigure.TipKeys"/>.</summary>
    public static IReadOnlyList<string> LabelKeys { get; } = ["usage.cpu", "usage.memory", "usage.disk", "usage.network"];

    private static readonly UsageDetail Pending = new("…", null, "", [], null, [], 1);

    /// <summary>The server's CPU, memory, disk and network now.</summary>
    public static IReadOnlyList<UsageDetail> AllOf(Server server)
    {
        if (server.Reading is not { } now)
        {
            return [.. LabelKeys.Select(_ => Pending)];
        }

        var history = server.History.Readings;
        return
        [
            new(ServerText.Percent(now.CpuPercent), null, UiText.Plural("usage.processors", (long)Math.Ceiling(now.Processors)),
                ValuesOf(history, r => r.CpuPercent), null, [], 100),
            new(ServerText.Percent(now.MemoryPercent), null,
                UiText.Format("usage.of", ("used", ServerText.Size(now.MemoryUsedBytes)), ("total", ServerText.Size(now.MemoryTotalBytes))),
                ValuesOf(history, r => r.MemoryPercent), null, [], 100),
            OfRates(history, "usage.read", "usage.write", r => r.DiskReadPerSecond, r => r.DiskWritePerSecond, DiskLine.BusiestLevel(server)),
            OfRates(history, "usage.received", "usage.sent", r => r.NetworkReceivedPerSecond, r => r.NetworkSentPerSecond, ServerText.NetworkLevel(now, server.LinkMegabits)),
        ];
    }

    /// <summary>Two rates have no natural maximum, so their graph spans the minute's peak, with a floor.</summary>
    private static UsageDetail OfRates(IReadOnlyList<ServerReading> history, string firstKey, string secondKey,
        Func<ServerReading, double> first, Func<ServerReading, double> second, string? level)
    {
        var (firsts, seconds) = (ValuesOf(history, first), ValuesOf(history, second));
        return new UsageDetail(ServerText.Rate(firsts[^1] + seconds[^1]), level,
            UiText.Format(firstKey, ("rate", ServerText.Rate(firsts[^1]))), firsts,
            UiText.Format(secondKey, ("rate", ServerText.Rate(seconds[^1]))), seconds,
            Math.Max(Math.Max(firsts.Max(), seconds.Max()), ServerFigure.MinimumRateScale));
    }

    private static List<double> ValuesOf(IReadOnlyList<ServerReading> history, Func<ServerReading, double> value) => [.. history.Select(value)];
}
