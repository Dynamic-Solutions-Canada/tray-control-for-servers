using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace TrayControlForServers.Controls;

/// <summary>
/// A figure with its last minute as a graph, on a server's page. It shows only what it is given and is
/// updated in place. The newest reading is at the right edge, so the line grows leftwards after opening.
/// </summary>
public sealed partial class UsageCard : UserControl
{
    private IReadOnlyList<double> _first = [];
    private IReadOnlyList<double> _second = [];
    private double _top = 1;

    public UsageCard() => InitializeComponent();

    /// <summary>Set what stands before the label, like the other icons on the page (<see cref="ServerVisuals.QuietIcon"/>).</summary>
    public void SetIcon(string glyph) => LabelIcon.Glyph = glyph;

    /// <summary>Set the parts that change only with the language.</summary>
    public void SetText(string label, string tip)
    {
        LabelText.Text = label;
        ToolTipService.SetToolTip(Card, tip);
    }

    /// <summary>Say how full it is before the figure, or nothing when null.</summary>
    public void ShowLevel(string? level) => LevelText.Text = level == null ? "" : level + "  ·";

    /// <summary>Show a figure with a filled line, and a dashed one when there are two; the captions then name them.</summary>
    /// <param name="first">The filled line, oldest first.</param>
    /// <param name="secondCaption">The dashed line's caption, or null when there is only one line.</param>
    /// <param name="top">The value at the top of the graph.</param>
    public void Show(string value, string caption, IReadOnlyList<double> first, string? secondCaption, IReadOnlyList<double> second, double top)
    {
        ValueText.Text = value;
        CaptionText.Text = caption;
        SecondCaptionText.Text = secondCaption ?? "";
        FirstKey.Visibility = SecondKey.Visibility = secondCaption == null ? Visibility.Collapsed : Visibility.Visible;
        (_first, _second, _top) = (first, second, top);
        Draw();
    }

    private void Chart_SizeChanged(object sender, SizeChangedEventArgs e) => Draw();

    private void Draw()
    {
        var first = HistoryGraph.Line(_first, _top, Chart.ActualWidth, Chart.ActualHeight, FirstLine.StrokeThickness);
        FirstLine.Points = first;
        Area.Points = HistoryGraph.AreaUnder(first, Chart.ActualHeight);
        SecondLine.Points = HistoryGraph.Line(_second, _top, Chart.ActualWidth, Chart.ActualHeight, SecondLine.StrokeThickness);
    }
}
