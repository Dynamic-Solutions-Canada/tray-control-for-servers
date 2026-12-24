using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using WinUIAppKit.Localization;
using WinUIAppKit.Theming;
using global::Windows.UI;
using global::Windows.UI.ViewManagement;
using TrayControlForServers.Models;
using TrayControlForServers.Services;
using TrayControlForServers.Services.Metrics;

namespace TrayControlForServers.Controls;

/// <summary>How servers and their figures look and read everywhere, so no two views can drift apart.</summary>
public static class ServerVisuals
{
    /// <summary>Segoe Fluent's computer tower for a server, and its monitor for this PC.</summary>
    private const string ServerGlyph = "\uE977", ThisPcGlyph = "\uE7F4";

    /// <summary>Segoe Fluent's command prompt, for opening a terminal.</summary>
    public const string TerminalGlyph = "\uE756";

    public static string GlyphOf(Server s) => s.IsThisPc ? ThisPcGlyph : ServerGlyph;

    /// <summary>What the user sees as its name: this PC is called that in the current interface language.</summary>
    public static string Name(Server s) => s.IsThisPc ? UiText.Get("this-pc.name") : s.Name;

    /// <summary>Short state label in the current interface language.</summary>
    public static string StateText(Server s) => UiText.Get(s.State switch
    {
        ServerState.Connecting => "state.connecting",
        ServerState.Online => "state.online",
        _ => s.NeedsAttention ? "state.offline" : "state.no-readings",
    });

    /// <summary>
    /// One line about all servers, shared by the flyout footer and the tray tooltip. This PC is never offline,
    /// so it isn't part of it.
    /// </summary>
    public static string StatusLine(ServerMonitorService service)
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
            return UiText.Format("status.disk-full", ("name", fullest.Server.Name), ("path", fullest.Partition.Path), ("percent", Percent(fullest.Partition.Percent)));
        }

        if (full.Count > 1)
        {
            return UiText.Plural("status.disks-full", full.Count);
        }

        return servers.Any(s => s.State == ServerState.Connecting)
            ? UiText.Get("state.connecting")
            : UiText.Get("status.all-online");
    }

    /// <summary>
    /// Round icon badge: accent-filled when the server is online, amber when it should be and isn't,
    /// subtle otherwise.
    /// </summary>
    public static Border Badge(Server s, double size = 40)
    {
        string background = "SubtleFillColorSecondaryBrush", foreground = "TextFillColorPrimaryBrush";
        if (s.State == ServerState.Online)
        {
            (background, foreground) = ("AccentFillColorDefaultBrush", "TextOnAccentFillColorPrimaryBrush");
        }
        else if (s.NeedsAttention)
        {
            (background, foreground) = ("SystemFillColorCautionBackgroundBrush", "SystemFillColorCautionBrush");
        }

        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = Brush(background),
            Child = new FontIcon { Glyph = GlyphOf(s), FontSize = size * 0.45, Foreground = Brush(foreground) },
        };
    }

    /// <summary>
    /// The badge's meaning as a small dot beside a name: green online, amber when the server should be and
    /// isn't, a grey ring otherwise. The row says the same in words when a server isn't online.
    /// </summary>
    public static Ellipse StatusDot(Server s)
    {
        var dot = new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
        if (s.State == ServerState.Online || s.NeedsAttention)
        {
            dot.Fill = Brush(s.NeedsAttention ? "SystemFillColorCautionBrush" : "SystemFillColorSuccessBrush");
        }
        else
        {
            dot.Stroke = Brush("TextFillColorTertiaryBrush");
            dot.StrokeThickness = 1.5;
        }

        return dot;
    }

    /// <summary>
    /// A theme brush for controls built in code, in the theme the app shows now. Code must ask for it by
    /// theme: the app's own resources always answer for Windows' theme, so with the app set to light on a
    /// dark Windows they would give white text on white. Rebuild on ActualThemeChanged to follow a change.
    /// </summary>
    public static Brush Brush(string key)
    {
        var resources = Application.Current.Resources;
        bool isWindowsTheme = AppTheme.IsDark() == (Application.Current.RequestedTheme == ApplicationTheme.Dark);
        if (isWindowsTheme || Accessibility.HighContrast)
        {
            return (Brush)resources[key];
        }

        // Prefer the plain colour ("...Brush" without its ending): a brush taken from the other theme can
        // still look its own colour up in Windows' theme. Accent brushes have no such colour.
        string theme = AppTheme.IsDark() ? "Default" : "Light";
        return FindInTheme(resources, theme, key[..^"Brush".Length]) is Color colour
            ? new SolidColorBrush(colour)
            : FindInTheme(resources, theme, key) as Brush ?? (Brush)resources[key];
    }

    private static readonly AccessibilitySettings Accessibility = new();

    /// <summary>Look a resource up in one theme's dictionaries, the last merged first as XAML does.</summary>
    private static object? FindInTheme(ResourceDictionary resources, string theme, string key)
    {
        if (resources.ThemeDictionaries.TryGetValue(theme, out object? themed)
            && themed is ResourceDictionary dictionary
            && dictionary.TryGetValue(key, out object? found))
        {
            return found;
        }

        return resources.MergedDictionaries.Reverse().Select(merged => FindInTheme(merged, theme, key)).FirstOrDefault(match => match != null);
    }

    public static Style Style(string key) => (Style)Application.Current.Resources[key];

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
