using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace TrayControlForServers.Controls;

/// <summary>
/// An upright bar that fills from the bottom, like a gauge of how much of something is used, in the colour of
/// its level (<see cref="LevelColours"/>). It is decoration for a figure written beside it or in its tooltip, so
/// screen readers skip it. It takes the size it is given.
/// </summary>
public sealed partial class CapacityBar : UserControl
{
    private readonly RowDefinition _free = new() { Height = new GridLength(100, GridUnitType.Star) };
    private readonly RowDefinition _used = new() { Height = new GridLength(0, GridUnitType.Star) };
    private readonly Rectangle _track = new() { Opacity = 0.22 };
    private readonly Border _fill = new() { CornerRadius = new CornerRadius(2) };
    private double _percent;

    public CapacityBar()
    {
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);

        Grid.SetRowSpan(_track, 2);
        Grid.SetRow(_fill, 1);
        Content = new Grid
        {
            CornerRadius = new CornerRadius(2),
            RowDefinitions = { _free, _used },
            Children = { _track, _fill },
        };

        ActualThemeChanged += (_, _) => Paint();
        Loaded += (_, _) => Paint();
    }

    /// <param name="percent">How full, 0 to 100.</param>
    public void Set(double percent)
    {
        _percent = Math.Clamp(percent, 0, 100);
        _used.Height = new GridLength(_percent, GridUnitType.Star);
        _free.Height = new GridLength(100 - _percent, GridUnitType.Star);
        Paint();
    }

    private void Paint() => _track.Fill = _fill.Background = LevelColours.Brush(_percent, ActualTheme);
}
