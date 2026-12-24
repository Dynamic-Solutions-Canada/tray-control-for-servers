using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Storage;

namespace TrayControlForServers.Controls;

/// <summary>Every partition of a server or this PC on its page, by path: its path, a bar, and what is left.</summary>
/// <param name="panel">Filled by <see cref="Refresh"/>.</param>
public sealed class StorageList(StackPanel panel)
{
    /// <summary>The most of the width the paths may take; a longer one wraps, so the bars stay long enough to compare.</summary>
    private const double WidestPath = 0.45;

    /// <summary>The order people know their disks in: hdd2 before hdd10.</summary>
    private static readonly StringComparer ByPath = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.NumericOrdering | CompareOptions.IgnoreCase);

    public void Refresh(Server server)
    {
        panel.Children.Clear();

        // One grid for all of them: the path column is as wide as the longest path, and the bars get the rest.
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = panel.Spacing };
        var paths = new ColumnDefinition { Width = GridLength.Auto };
        grid.ColumnDefinitions.Add(paths);
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (panel.ActualWidth > 0)
        {
            paths.MaxWidth = panel.ActualWidth * WidestPath;
        }

        grid.SizeChanged += (_, e) => paths.MaxWidth = e.NewSize.Width * WidestPath;
        foreach (var partition in server.Partitions.OrderBy(p => p.Path, ByPath))
        {
            AddRow(grid, partition, server.DiskLimits.IsNearlyFull(partition));
        }

        panel.Children.Add(grid);
    }

    private void AddRow(Grid grid, Partition partition, bool isNearlyFull)
    {
        string space = UiText.Format("disk.free-of", ("free", ServerVisuals.Size(partition.FreeBytes)), ("total", ServerVisuals.Size(partition.TotalBytes)));

        // The path speaks for the whole line, so a screen reader doesn't read four loose parts.
        var path = Text(partition.Path, "BodyTextBlockStyle", "TextFillColorPrimaryBrush");
        AutomationProperties.SetName(path, $"{AttentionVisuals.FullText(partition)}, {space}");
        var name = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        if (isNearlyFull)
        {
            name.ColumnSpacing = 6;
            name.Children.Add(AttentionVisuals.Icon(isProblem: true, 14));
        }

        Grid.SetColumn(path, 1);
        name.Children.Add(path);

        FrameworkElement[] figures =
        [
            new ProgressBar { Value = partition.Percent, VerticalAlignment = VerticalAlignment.Center, Foreground = LevelColours.Brush(partition.Percent, panel.ActualTheme) },
            Text(ServerVisuals.Percent(partition.Percent), "BodyStrongTextBlockStyle", "TextFillColorPrimaryBrush"),
            Text(space, "CaptionTextBlockStyle", "TextFillColorSecondaryBrush"),
        ];

        int row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Place(grid, name, row, 0);
        for (int i = 0; i < figures.Length; i++)
        {
            AutomationProperties.SetAccessibilityView(figures[i], AccessibilityView.Raw);
            Place(grid, figures[i], row, i + 1);
        }
    }

    private static TextBlock Text(string text, string style, string brush) => new()
    {
        Text = text,
        Style = ServerVisuals.Style(style),
        Foreground = ServerVisuals.Brush(brush),
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static void Place(Grid grid, FrameworkElement part, int row, int column)
    {
        Grid.SetRow(part, row);
        Grid.SetColumn(part, column);
        grid.Children.Add(part);
    }
}
