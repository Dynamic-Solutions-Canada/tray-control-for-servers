using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Metrics;
using TrayControlForServers.Services.Storage;

namespace TrayControlForServers.Services.Presentation;

/// <summary>One of a server's disks, as its page lists them.</summary>
/// <param name="Id">What the system calls it, which stays the same in every language.</param>
/// <param name="Detail">What is stored on it, or its model and size when that isn't clear; may be empty.</param>
/// <param name="Tip">All that is known about it, a line each.</param>
/// <param name="Values">How busy it was in the last minute, 0 to 100, oldest first.</param>
/// <param name="Summary">The whole line in words, for a screen reader.</param>
public sealed record DiskLine(string Id, string Name, string Detail, string Tip, double Percent, string PercentText, string Read, string Write,
    IReadOnlyList<double> Values, string Summary)
{
    /// <summary>How many are listed until the user asks for all.</summary>
    public const int ShownAtFirst = 6;

    /// <summary>
    /// The server's disks by name, so none moves as they get busier. Empty for one disk, which the disk graph covers, and
    /// for a container, which has none of its own.
    /// </summary>
    public static IReadOnlyList<DiskLine> AllOf(Server server) => HasSeveral(server)
        ? [.. server.Reading!.Disks.OrderBy(d => d.Name, PathOrder.Instance).Select(d => Of(server, d))]
        : [];

    /// <summary>How busy the busiest disk is, with its name where there are several, or null when the server doesn't say.</summary>
    public static string? BusiestLevel(Server server) =>
        HasSeveral(server) && server.Reading!.BusiestDisk is { } disk && Math.Round(disk.BusyPercent) > 0
            ? UiText.Format("usage.busiest", ("disk", NameOf(server, disk)), ("percent", ServerText.Percent(disk.BusyPercent)))
            : server.Reading is { } reading ? ServerText.DiskLevel(reading) : null;

    private static bool HasSeveral(Server server) => server.Reading?.Disks.Count > 1 && server.Info?.IsContainer != true;

    /// <summary>Windows only numbers its disks.</summary>
    private static string NameOf(Server server, DiskUse disk) =>
        server.IsThisPc && disk.Name.All(char.IsAsciiDigit) ? UiText.Format("disks.number", ("number", disk.Name)) : disk.Name;

    private static DiskLine Of(Server server, DiskUse disk)
    {
        var facts = server.Disks.FirstOrDefault(f => f.Name == disk.Name);
        string name = NameOf(server, disk);
        string folders = string.Join(", ", facts?.Folders ?? []);
        string[] parts = [facts?.Model ?? "", facts?.Bytes > 0 ? ServerText.Size(facts.Bytes) : ""];
        string model = string.Join("  ·  ", parts.Where(p => p.Length > 0));
        string detail = folders.Length > 0 ? folders : model;
        string busy = ServerText.Percent(disk.BusyPercent), read = ServerText.Rate(disk.ReadPerSecond), write = ServerText.Rate(disk.WritePerSecond);
        string[] summary =
        [
            name, detail, UiText.Format("usage.busy", ("percent", busy)), UiText.Format("usage.read", ("rate", read)), UiText.Format("usage.write", ("rate", write)),
        ];

        return new DiskLine(disk.Name, name, detail, string.Join('\n', new[] { name, folders, model }.Where(p => p.Length > 0)),
            disk.BusyPercent, busy, read, write,
            [.. server.History.Readings.Select(r => r.Disks.FirstOrDefault(d => d.Name == disk.Name)).OfType<DiskUse>().Select(d => d.BusyPercent)],
            string.Join(", ", summary.Where(p => p.Length > 0)));
    }
}
