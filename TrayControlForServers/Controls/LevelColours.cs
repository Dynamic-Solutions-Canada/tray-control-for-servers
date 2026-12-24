using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using global::Windows.UI;
using global::Windows.UI.ViewManagement;

namespace TrayControlForServers.Controls;

/// <summary>
/// The colour for how full something is, the same in every bar and graph: it blends from green through amber to
/// red as it fills.
/// </summary>
public static class LevelColours
{
    /// <summary>
    /// Where the blend has its pure colours, in percent: green up to the first, amber at the second, red from the
    /// third. Colour starts only where little is left to spare; anything below is ordinary use. A disk is well past
    /// amber at the usual warning (90%), and red where it turns the tray icon amber (95%).
    /// </summary>
    private const double Green = 75, Amber = 85, Red = 95;

    // Darker on light backgrounds, so each colour keeps enough contrast with the card.
    private static readonly Color[] DarkTheme = [Rgb(0x4C, 0xC2, 0x6A), Rgb(0xF7, 0xB0, 0x2C), Rgb(0xF2, 0x4E, 0x4E)];
    private static readonly Color[] LightTheme = [Rgb(0x1F, 0x8F, 0x45), Rgb(0xC2, 0x74, 0x00), Rgb(0xC9, 0x2A, 0x2A)];

    private static readonly AccessibilitySettings Accessibility = new();

    /// <param name="percent">How full, or null for something without a limit, which is drawn in a quiet grey.</param>
    /// <param name="theme">The theme of the control it is drawn in.</param>
    public static Brush Brush(double? percent, ElementTheme theme)
    {
        // A high contrast theme allows only its own colours; the height still tells.
        if (percent is not { } level || Accessibility.HighContrast)
        {
            return ServerVisuals.Brush(Accessibility.HighContrast ? "TextFillColorPrimaryBrush" : "TextFillColorTertiaryBrush");
        }

        var colours = theme == ElementTheme.Light ? LightTheme : DarkTheme;
        return new SolidColorBrush(level < Amber
            ? Mix(colours[0], colours[1], (level - Green) / (Amber - Green))
            : Mix(colours[1], colours[2], (level - Amber) / (Red - Amber)));
    }

    /// <param name="share">How far towards <paramref name="to"/>; held between 0 and 1.</param>
    private static Color Mix(Color from, Color to, double share)
    {
        share = Math.Clamp(share, 0, 1);
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * share);
        return Rgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }

    private static Color Rgb(byte r, byte g, byte b) => Color.FromArgb(255, r, g, b);
}
