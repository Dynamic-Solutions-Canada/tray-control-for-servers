using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace TrayControlForServers.Controls;

/// <summary>
/// The last minute of a figure as upright bars, each in its own level's colour. The one at the right is now, and
/// the fainter ones before it are averages. Decoration for a figure written beside it, so screen readers skip it.
/// It takes the width it is given.
/// </summary>
public sealed partial class HistoryBars : UserControl
{
    public const int Count = 10;

    /// <summary>The least a bar with a reading stands, so an idle minute differs from one not seen yet.</summary>
    private const double MinimumHeight = 1.5;

    private const double PastOpacity = 0.55;

    private readonly double _height;
    private readonly Rectangle[] _bars;
    private IReadOnlyList<double> _values = [];
    private bool _isLevel;

    public HistoryBars(double height)
    {
        _height = Height = height;
        var grid = new Grid { ColumnSpacing = 1 };
        _bars = new Rectangle[Count];
        for (int i = 0; i < Count; i++)
        {
            _bars[i] = new Rectangle { VerticalAlignment = VerticalAlignment.Bottom, Height = 0, RadiusX = 0.5, RadiusY = 0.5, Opacity = i == Count - 1 ? 1 : PastOpacity };
            Grid.SetColumn(_bars[i], i);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(_bars[i]);
        }

        Content = grid;
        IsHitTestVisible = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        ActualThemeChanged += (_, _) => Draw();
        Loaded += (_, _) => Draw();
    }

    /// <param name="values">Up to <see cref="Count"/> bars, the current one last, 0 to 100.</param>
    /// <param name="isLevel">False when they aren't a share of any limit, which takes their colour away.</param>
    public void Show(IReadOnlyList<double> values, bool isLevel)
    {
        (_values, _isLevel) = (values, isLevel);
        Draw();
    }

    private void Draw()
    {
        int empty = Count - _values.Count;
        for (int i = 0; i < Count; i++)
        {
            if (i < empty)
            {
                _bars[i].Height = 0;
                continue;
            }

            double value = Math.Clamp(_values[i - empty], 0, 100);
            _bars[i].Height = Math.Max(MinimumHeight, _height * value / 100);
            _bars[i].Fill = LevelColours.Brush(_isLevel ? value : null, ActualTheme);
        }
    }
}
