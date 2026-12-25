using TrayControlForServers.Core.Protocol;
using TrayControlForServers.Models;
using TrayControlForServers.Services;
using TrayControlForServers.Services.Presentation;
using TrayControlForServers.ViewModels;
using WinUIAppKit.Localization;

namespace TrayControlForServers.Core.Views;

/// <summary>What the popup and Overview show, from the service's servers.</summary>
public static class ListView
{
    /// <summary>How many bars stand for a figure's last minute, as on Windows.</summary>
    private const int BarCount = 10;

    /// <param name="layout">Decides whether the figures come as a line or as bars.</param>
    public static ListMessage Of(ServerMonitorService service, ServerListLayout layout) => new(
        Name(OverallStatus.Of(service)),
        OverallStatus.Line(service),
        service.Servers.Count,
        service.ConfigUnreadable,
        [.. service.Listed.Select(s => Row(s, layout))],
        [.. AttentionItem.AllOf(service.Listed).Select(Attention)],
        [.. service.Available.Select(h => new AvailableServer(h.Alias, h.Settings.HostName ?? h.Alias))],
        service.ConfigNames);

    public static IReadOnlyList<Figure> Figures(Server server, ServerListLayout layout) =>
        [.. ServerFigure.AllOf(server).Select(f => new Figure(Rounded(f.Percent), f.PercentText, f.Rate, f.Details,
            Rounded(layout == ServerListLayout.Bars ? server.History.Bars(f.Values, BarCount) : f.Values)))];

    /// <summary>One decimal is finer than any graph can show.</summary>
    public static IReadOnlyList<double> Rounded(IReadOnlyList<double> values) => [.. values.Select(v => Math.Round(v, 1))];

    /// <summary>An enum's value as the messages write it.</summary>
    public static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    private static double? Rounded(double? value) => value is { } v ? Math.Round(v, 1) : null;

    private static ServerRow Row(Server server, ServerListLayout layout)
    {
        bool isOnline = server.State == ServerState.Online;
        return new ServerRow(server.Alias, server.IsThisPc, ServerText.Name(server), Name(server.State), ServerText.StateText(server), server.NeedsAttention,
            isOnline ? null : ServerText.StateLine(server),
            AttentionItem.Summary(server), Marks(AttentionMark.Note(server)), Marks(AttentionMark.Badges(server)),
            isOnline ? Figures(server, layout) : null, Edit(server));
    }

    private static IReadOnlyList<Mark> Marks(IReadOnlyList<AttentionMark> marks) => [.. marks.Select(m => new Mark(Name(m.Icon), m.Text, m.CanShorten))];

    private static AttentionRow Attention(AttentionItem item)
    {
        var only = item.Servers is [var one] ? one : null;
        return new AttentionRow(item.Id, item.Title, item.Detail, only?.Alias, item.Container?.Name,
            only != null && item.Container is { } container ? DockerView.Actions(only, container) : []);
    }

    private static EditStart? Edit(Server server) => server.Host is not { } host ? null : new EditStart(host.Settings, host.CanEdit,
        server.DisplayName, server.LinkMegabits, server.HasUnknownLinkSpeed || server.LinkMegabits != null, server.ShowsDocker, server.StackFolders,
        !host.CanEdit ? UiText.Get("server.read-only")
        : host.OtherOptions > 0 ? UiText.Plural("editor.kept", host.OtherOptions)
        : null);
}
