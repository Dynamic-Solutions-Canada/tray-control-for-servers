using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Presentation;
using TrayControlForServers.Services.Storage;

namespace TrayControlForServers.Controls;

/// <summary>Every partition of a server or this PC on its page, by path: its path, a bar, and what is left.</summary>
/// <param name="panel">Filled by <see cref="Refresh"/>.</param>
public sealed class StorageList(StackPanel panel)
{
    public void Refresh(Server server)
    {
        panel.Children.Clear();
        var grid = new LineGrid(panel.ActualWidth, panel.Spacing, new ColumnDefinition { Width = new GridLength(44) }, new ColumnDefinition { Width = GridLength.Auto });
        foreach (var partition in server.Partitions.OrderBy(p => p.Path, PathOrder.Instance))
        {
            AddLine(grid, partition, server.DiskLimits.IsNearlyFull(partition));
        }

        panel.Children.Add(grid);
    }

    private void AddLine(LineGrid grid, Partition partition, bool isNearlyFull)
    {
        string space = UiText.Format("disk.free-of", ("free", ServerText.Size(partition.FreeBytes)), ("total", ServerText.Size(partition.TotalBytes)));
        var path = LineGrid.Text(partition.Path, "BodyTextBlockStyle", "TextFillColorPrimaryBrush");
        AutomationProperties.SetName(path, $"{AttentionItem.FullText(partition)}, {space}");
        FrameworkElement[] parts = isNearlyFull ? [path, AttentionVisuals.Icon(isProblem: true, 14)] : [path];   // after the path, so all paths line up

        grid.AddLine(LineGrid.Title(partition.IsFolder ? ServerVisuals.FolderGlyph : ServerVisuals.DiskGlyph, wide: 0, parts),
            new ProgressBar { Value = partition.Percent, VerticalAlignment = VerticalAlignment.Center, Foreground = LevelColours.Brush(partition.Percent, panel.ActualTheme) },
            LineGrid.Text(ServerText.Percent(partition.Percent), "BodyStrongTextBlockStyle", "TextFillColorPrimaryBrush"),
            LineGrid.Text(space, "CaptionTextBlockStyle", "TextFillColorSecondaryBrush"));
    }
}
