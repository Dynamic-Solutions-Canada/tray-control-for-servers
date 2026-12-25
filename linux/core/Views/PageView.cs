using System.Globalization;
using TrayControlForServers.Core.Protocol;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Config;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Presentation;
using TrayControlForServers.Services.Storage;
using WinUIAppKit.Localization;

namespace TrayControlForServers.Core.Views;

/// <summary>What a server's own page shows.</summary>
public static class PageView
{
    /// <param name="filter">What the user is looking for among its stacks.</param>
    /// <param name="checksImages">Whether the user wants registries asked for newer images.</param>
    public static PageMessage Of(Server server, StackFilter filter, StackSort sort, bool checksImages) => new(
        server.Alias, server.IsThisPc, ServerText.Name(server), ListView.Name(server.State), ServerText.StateText(server), server.NeedsAttention,
        server.Failure?.Message.Text ?? (server.State == ServerState.Online ? server.Info?.OsName ?? "" : ""),
        Cards(server), Disks(server),
        server.HasUnknownLinkSpeed && server.LinkMegabits == null,
        [.. server.Partitions.OrderBy(p => p.Path, PathOrder.Instance).Select(p => Storage(p, server.DiskLimits.IsNearlyFull(p)))],
        DockerView.Of(server, filter, sort, checksImages),
        server.Host is { } host ? Connection(host) : null);

    public static IReadOnlyList<Card> Cards(Server server) =>
        [.. UsageDetail.AllOf(server).Select(d => new Card(d.Value, d.Level, d.Caption, ListView.Rounded(d.Values), d.SecondCaption, ListView.Rounded(d.SecondValues), d.Top))];

    public static IReadOnlyList<DiskRow> Disks(Server server) =>
        [.. DiskLine.AllOf(server).Select(d => new DiskRow(d.Id, d.Name, d.Detail, d.Tip, Math.Round(d.Percent, 1), d.PercentText, d.Read, d.Write, ListView.Rounded(d.Values), d.Summary))];

    private static StorageRow Storage(Partition partition, bool isNearlyFull)
    {
        string space = UiText.Format("disk.free-of", ("free", ServerText.Size(partition.FreeBytes)), ("total", ServerText.Size(partition.TotalBytes)));
        return new StorageRow(partition.IsFolder ? "folder" : "disk", partition.Path, partition.Percent, ServerText.Percent(partition.Percent), space, isNearlyFull,
            $"{AttentionItem.FullText(partition)}, {space}");
    }

    private static ConnectionSection Connection(SshHost host)
    {
        var settings = host.Settings;
        (string Key, string? Value)[] details =
        [
            ("editor.name", settings.Alias),
            ("editor.address", settings.HostName ?? settings.Alias),
            ("editor.user", settings.User),
            ("editor.port", settings.Port?.ToString(CultureInfo.InvariantCulture)),
            ("editor.key", settings.IdentityFile),
            ("editor.jump", settings.ProxyJump),
            ("server.file", host.FilePath),
        ];
        return new ConnectionSection([.. details.Where(d => !string.IsNullOrEmpty(d.Value)).Select(d => new Detail(UiText.Get(d.Key), d.Value!))],
            host.FilePath, host.CanEdit, host.CanEdit ? null : UiText.Get("server.read-only"));
    }
}
