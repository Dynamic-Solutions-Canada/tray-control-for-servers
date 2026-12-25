using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace TrayControlForServers.Controls;

/// <summary>
/// One grid for a list of things on a server's page, so their parts line up: what each is called, a picture that takes
/// the room that is left, and its figures. The first column is as wide as its longest text, up to a limit.
/// </summary>
internal sealed partial class LineGrid : Grid
{
    /// <summary>The most of the width the names may take, so the pictures stay long enough to compare.</summary>
    private const double WidestName = 0.45;

    /// <param name="width">What there is now, or 0 when that isn't known yet.</param>
    /// <param name="figures">The columns after the picture.</param>
    public LineGrid(double width, double rowSpacing, params ColumnDefinition[] figures)
    {
        ColumnSpacing = 12;
        RowSpacing = rowSpacing;
        var names = new ColumnDefinition { Width = GridLength.Auto };
        ColumnDefinitions.Add(names);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (var figure in figures)
        {
            ColumnDefinitions.Add(figure);
        }

        if (width > 0)
        {
            names.MaxWidth = width * WidestName;
        }

        SizeChanged += (_, e) => names.MaxWidth = e.NewSize.Width * WidestName;
    }

    /// <summary>Add a line. Its name speaks for all of it, so a screen reader doesn't read loose parts.</summary>
    public void AddLine(FrameworkElement name, params FrameworkElement[] parts)
    {
        int row = RowDefinitions.Count;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Place(name, row, 0);
        for (int i = 0; i < parts.Length; i++)
        {
            AutomationProperties.SetAccessibilityView(parts[i], AccessibilityView.Raw);
            Place(parts[i], row, i + 1);
        }
    }

    /// <summary>What a line starts with: an icon, then its parts beside each other, one of which takes the room that is left.</summary>
    /// <param name="wide">Which of the parts that is.</param>
    public static Grid Title(string glyph, int wide, params FrameworkElement[] parts)
    {
        // The background makes the tooltip show over the gaps as well.
        var title = new Grid { ColumnSpacing = 8, Background = ServerVisuals.Brush("SubtleFillColorTransparentBrush") };
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        title.Children.Add(ServerVisuals.QuietIcon(glyph));
        for (int i = 0; i < parts.Length; i++)
        {
            title.ColumnDefinitions.Add(new ColumnDefinition { Width = i == wide ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            SetColumn(parts[i], i + 1);
            title.Children.Add(parts[i]);
        }

        return title;
    }

    public static TextBlock Text(string text, string style, string brush) => new()
    {
        Text = text,
        Style = ServerVisuals.Style(style),
        Foreground = ServerVisuals.Brush(brush),
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private void Place(FrameworkElement part, int row, int column)
    {
        SetRow(part, row);
        SetColumn(part, column);
        Children.Add(part);
    }
}
