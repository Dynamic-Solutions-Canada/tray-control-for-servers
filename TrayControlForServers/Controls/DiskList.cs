using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Presentation;

namespace TrayControlForServers.Controls;

/// <summary>
/// Each disk of a server or this PC on its page: its name and what is on it, how busy it was in the last minute, and what
/// it reads and writes. Of many, only the first few until the user asks for all.
/// </summary>
/// <param name="panel">Filled by <see cref="Refresh"/>.</param>
public sealed class DiskList(StackPanel panel)
{
    private const double GraphHeight = 20, GraphFill = 0.18;

    /// <summary>Wide enough for any rate, so the graphs keep their width as the figures change.</summary>
    private const double RateWidth = 72;

    private readonly List<Line> _lines = [];
    private bool _showsAll;

    /// <summary>The parts of a line that change with every reading.</summary>
    private sealed record Line(string Id, TextBlock Name, HistoryGraph Graph, TextBlock Percent, TextBlock Read, TextBlock Write)
    {
        public void Show(DiskLine disk)
        {
            AutomationProperties.SetName(Name, disk.Summary);
            Graph.Show(disk.Values, disk.Percent);
            Percent.Text = disk.PercentText;
            Read.Text = disk.Read;
            Write.Text = disk.Write;
        }
    }

    /// <summary>Build the list again.</summary>
    /// <returns>False when there is nothing to list.</returns>
    public bool Refresh(Server server)
    {
        panel.Children.Clear();
        _lines.Clear();
        var disks = DiskLine.AllOf(server);
        if (disks.Count == 0)
        {
            return false;
        }

        var grid = new LineGrid(panel.ActualWidth, panel.Spacing,
            new ColumnDefinition { Width = new GridLength(44) },
            new ColumnDefinition { Width = GridLength.Auto, MinWidth = RateWidth },
            new ColumnDefinition { Width = GridLength.Auto, MinWidth = RateWidth });
        grid.AddLine(new Border(), Heading("disks.busy"), new Border(), Heading("disks.read"), Heading("disks.write"));
        foreach (var disk in Shown(disks))
        {
            AddLine(grid, disk);
        }

        panel.Children.Add(grid);
        if (disks.Count > DiskLine.ShownAtFirst)
        {
            AddMoreButton(server, disks.Count);
        }

        return true;
    }

    /// <summary>Show a new reading in place.</summary>
    /// <returns>False when a disk came or went, so the list has to be built again.</returns>
    public bool ShowReading(Server server)
    {
        var disks = Shown(DiskLine.AllOf(server)).ToList();
        if (!disks.Select(d => d.Id).SequenceEqual(_lines.Select(l => l.Id)))
        {
            return false;
        }

        foreach (var (line, disk) in _lines.Zip(disks))
        {
            line.Show(disk);
        }

        return true;
    }

    /// <summary>The page shows another server.</summary>
    public void Reset() => _showsAll = false;

    private IEnumerable<DiskLine> Shown(IReadOnlyList<DiskLine> disks) => _showsAll ? disks : disks.Take(DiskLine.ShownAtFirst);

    private void AddLine(LineGrid grid, DiskLine disk)
    {
        var name = LineGrid.Text(disk.Name, "BodyTextBlockStyle", "TextFillColorPrimaryBrush");
        var detail = LineGrid.Text(disk.Detail, "CaptionTextBlockStyle", "TextFillColorSecondaryBrush");
        AutomationProperties.SetAccessibilityView(detail, AccessibilityView.Raw);
        var title = LineGrid.Title(ServerVisuals.DiskGlyph, wide: 1, name, detail);
        ToolTipService.SetToolTip(title, disk.Tip);

        var line = new Line(disk.Id, name, new HistoryGraph(GraphFill) { Height = GraphHeight },
            LineGrid.Text("", "BodyStrongTextBlockStyle", "TextFillColorPrimaryBrush"),
            LineGrid.Text("", "CaptionTextBlockStyle", "TextFillColorSecondaryBrush"),
            LineGrid.Text("", "CaptionTextBlockStyle", "TextFillColorSecondaryBrush"));
        line.Show(disk);
        _lines.Add(line);
        grid.AddLine(title, line.Graph, line.Percent, line.Read, line.Write);
    }

    private void AddMoreButton(Server server, int count)
    {
        var button = new Button
        {
            Content = _showsAll ? UiText.Get("disks.show-fewer") : UiText.Format("disks.show-all", ("count", count)),
        };
        AutomationProperties.SetAutomationId(button, "ShowAllDisksButton");
        button.Click += (_, _) =>
        {
            _showsAll = !_showsAll;
            Refresh(server);
            (panel.Children[^1] as Control)?.Focus(FocusState.Programmatic);   // it is a new button, which the keyboard would lose
        };
        panel.Children.Add(button);
    }

    private static TextBlock Heading(string key) => LineGrid.Text(UiText.Get(key), "CaptionTextBlockStyle", "TextFillColorSecondaryBrush");
}
