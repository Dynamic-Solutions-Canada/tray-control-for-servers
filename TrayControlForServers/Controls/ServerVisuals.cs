using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using WinUIAppKit.Theming;
using global::Windows.UI;
using global::Windows.UI.ViewManagement;
using TrayControlForServers.Models;

namespace TrayControlForServers.Controls;

/// <summary>How servers look everywhere, so no two views can drift apart. What they say is in <see cref="Services.Presentation.ServerText"/>.</summary>
public static class ServerVisuals
{
    /// <summary>Segoe Fluent's computer tower for a server, and its monitor for this PC.</summary>
    private const string ServerGlyph = "\uE977", ThisPcGlyph = "\uE7F4";

    /// <summary>Segoe Fluent's command prompt, for opening a terminal.</summary>
    public const string TerminalGlyph = "\uE756";

    public const string DiskGlyph = "\uEDA2", FolderGlyph = "\uE8B7";

    public const string CpuGlyph = "\uEEA1", MemoryGlyph = "\uEEA0", NetworkGlyph = "\uEDA3";

    public static string GlyphOf(Server s) => s.IsThisPc ? ThisPcGlyph : ServerGlyph;

    /// <summary>What stands before a thing's name on a server's page, so that it reads as a thing. It never carries a state.</summary>
    public static FontIcon QuietIcon(string glyph)
    {
        var icon = new FontIcon { Glyph = glyph, FontSize = 16, Foreground = Brush("TextFillColorSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);   // the name beside it is enough
        return icon;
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
}
