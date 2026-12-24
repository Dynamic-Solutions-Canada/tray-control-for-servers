using System.Drawing;
using System.Drawing.Drawing2D;
using WinUIAppKit.Tray;

namespace TrayControlForServers.Classes;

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

/// <summary>
/// The tray icon's artwork: two stacked servers, outlined in the taskbar's text colour, plus a
/// status dot (green all online, amber when one needs attention, none when idle). The kit's <see cref="TrayIconRasterizer"/>
/// turns it into PNG bytes at exactly the pixel size the tray uses, for <see cref="TrayIcon.Update"/>.
/// </summary>
internal static class TrayIconRenderer
{
    private static readonly Color Green = Color.FromArgb(34, 197, 94);
    private static readonly Color Amber = Color.FromArgb(245, 158, 11);

    /// <summary>Renders the icon as PNG bytes.</summary>
    /// <param name="status">What the icon shows at a glance.</param>
    /// <param name="darkTaskbar">From <see cref="TrayIcon.TaskbarIsDark"/>; picks the outline and ring colours.</param>
    /// <param name="size">The icon's pixel size, normally <see cref="TrayIcon.IconPixelSize"/>.</param>
    public static byte[] Render(TrayStatus status, bool darkTaskbar, int size)
    {
        var ink = TrayIconRasterizer.Ink(darkTaskbar);
        var outline = Color.FromArgb(status == TrayStatus.Idle ? 150 : 255, ink);

        return TrayIconRasterizer.Render(size, (g, side) =>
        {
            DrawServers(g, side, outline);
            if (status != TrayStatus.Idle)
            {
                DrawDot(g, side, status == TrayStatus.Online ? Green : Amber, darkTaskbar);
            }
        });
    }

    /// <summary>Two rounded outlines, one above the other, each with a light and a drive slot, on a canvas <paramref name="m"/> pixels square.</summary>
    private static void DrawServers(Graphics g, float m, Color ink)
    {
        using var outline = new Pen(ink, m * 0.085f);
        using var slot = new Pen(ink, m * 0.09f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var light = new SolidBrush(ink);

        foreach (float top in new[] { m * 0.10f, m * 0.54f })
        {
            using var path = TrayIconRasterizer.RoundedRectangle(new RectangleF(m * 0.06f, top, m * 0.88f, m * 0.36f), m * 0.10f);
            g.DrawPath(outline, path);

            float middle = top + m * 0.18f, r = m * 0.06f;
            g.FillEllipse(light, m * 0.25f - r, middle - r, 2 * r, 2 * r);
            g.DrawLine(slot, m * 0.44f, middle, m * 0.62f, middle);
        }
    }

    /// <summary>Status dot in the bottom-right corner, ringed in the taskbar colour so it reads on the outline.</summary>
    private static void DrawDot(Graphics g, float m, Color color, bool darkTaskbar)
    {
        float r = m * 0.20f, cx = m * 0.80f, cy = m * 0.78f;
        using (var b = new SolidBrush(TrayIconRasterizer.Surface(darkTaskbar)))
        {
            g.FillEllipse(b, cx - r - m * 0.05f, cy - r - m * 0.05f, 2 * r + m * 0.1f, 2 * r + m * 0.1f);
        }

        using (var b = new SolidBrush(color))
        {
            g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
        }
    }
}
