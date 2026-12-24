using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using global::Windows.Foundation;
using TrayControlForServers.Services.Metrics;

namespace TrayControlForServers.Controls;

/// <summary>
/// The last minute of a figure as a small filled line, in the colour of its latest level. The newest reading is
/// at the right edge, so the line grows leftwards after opening. Decoration for a figure written beside it, so
/// screen readers skip it. It takes the size it is given.
/// </summary>
public sealed partial class HistoryGraph : UserControl
{
    private const double Thickness = 1.5;

    private readonly Polygon _area;
    private readonly Polyline _line = new() { StrokeThickness = Thickness, StrokeLineJoin = PenLineJoin.Round };
    private readonly Grid _chart;
    private IReadOnlyList<double> _values = [];
    private double? _level;

    /// <param name="fill">How solid the area under the line is, 0 to 1.</param>
    public HistoryGraph(double fill)
    {
        _area = new Polygon { Opacity = fill };
        _chart = new Grid
        {
            Children =
            {
                // Something to stand on, so a graph with no readings yet doesn't look like a hole.
                new Rectangle { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Fill = ServerVisuals.Brush("DividerStrokeColorDefaultBrush") },
                _area,
                _line,
            },
        };
        Content = _chart;
        IsHitTestVisible = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        _chart.SizeChanged += (_, _) => Draw();
        ActualThemeChanged += (_, _) => Draw();
        Loaded += (_, _) => Draw();
    }

    /// <param name="values">The line, oldest first, 0 to 100.</param>
    /// <param name="level">How full it is now, for the colour, or null when that is unknown.</param>
    public void Show(IReadOnlyList<double> values, double? level)
    {
        (_values, _level) = (values, level);
        Draw();
    }

    private void Draw()
    {
        var line = Line(_values, top: 100, _chart.ActualWidth, _chart.ActualHeight, Thickness);
        _line.Points = line;
        _area.Points = AreaUnder(line, _chart.ActualHeight);
        _line.Stroke = _area.Fill = LevelColours.Brush(_level, ActualTheme);
    }

    // ── Shared with the larger graphs ───────────────────────────────────
    /// <summary>A minute of readings as a line across the given size.</summary>
    /// <param name="top">The value at the top.</param>
    /// <param name="thickness">The stroke; half of it is kept clear at the top and bottom, so the line isn't cut off.</param>
    public static PointCollection Line(IReadOnlyList<double> values, double top, double width, double height, double thickness)
    {
        var points = new PointCollection();
        if (values.Count < 2 || width <= 0 || height <= 0)
        {
            return points;
        }

        double inset = thickness / 2;
        double step = width / (ReadingHistory.Length - 1);
        double left = width - (values.Count - 1) * step;
        for (int i = 0; i < values.Count; i++)
        {
            double share = Math.Clamp(values[i] / top, 0, 1);
            points.Add(new Point(left + i * step, inset + (height - 2 * inset) * (1 - share)));
        }

        return points;
    }

    /// <summary>The line itself, closed along the bottom.</summary>
    public static PointCollection AreaUnder(PointCollection line, double height)
    {
        var area = new PointCollection();
        if (line.Count == 0)
        {
            return area;
        }

        area.Add(new Point(line[0].X, height));
        foreach (var point in line)
        {
            area.Add(point);
        }

        area.Add(new Point(line[^1].X, height));
        return area;
    }
}
