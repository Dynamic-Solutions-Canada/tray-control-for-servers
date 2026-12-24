using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Metrics;
using TrayControlForServers.ViewModels;

namespace TrayControlForServers.Controls;

/// <summary>
/// A server's CPU, memory, disk and network side by side, each with how full it is. The user's chosen
/// layout decides how a figure is drawn. Built once per row; <see cref="Show"/> then changes it in place,
/// so nothing flickers and an open tooltip stays open.
/// </summary>
public sealed partial class ServerFigures : UserControl
{
    /// <summary>Shown until there is a reading.</summary>
    private const string Pending = "…";

    /// <summary>
    /// The least a graph of a rate spans, in bytes per second. A rate has no natural maximum, so its graph spans
    /// the minute's peak; this keeps an idle server's trickle from filling it.
    /// </summary>
    public const double MinimumRateScale = 1024 * 1024;

    /// <summary>Between the table's figures, and so between the labels in its heading.</summary>
    public const double TableSpacing = 12;

    /// <summary>The figures' labels, in order. The table shows them once, above all rows.</summary>
    public static IReadOnlyList<string> LabelKeys { get; } = ["usage.cpu-short", "usage.memory-short", "usage.disk", "usage.network"];

    /// <summary>The same for a tile's narrow gauges, where a long word would be cut off.</summary>
    private static readonly string[] NarrowLabelKeys = ["usage.cpu-short", "usage.memory-short", "usage.disk-short", "usage.network-short"];

    private static readonly string[] TipKeys = ["usage.cpu-tip", "usage.memory-tip", "usage.disk-tip", "usage.network-tip"];

    private readonly FigureCell[] _cells;

    public ServerFigures(Server server, ServerListLayout layout)
    {
        var grid = new Grid { ColumnSpacing = layout is ServerListLayout.Graphs or ServerListLayout.Bars ? TableSpacing : 6 };
        var labels = layout == ServerListLayout.Tiles ? NarrowLabelKeys : LabelKeys;
        _cells = [.. labels.Select((label, i) => CreateCell(layout, UiText.Get(label), UiText.Get(TipKeys[i])))];
        foreach (var cell in _cells)
        {
            Grid.SetColumn(cell.Element, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(cell.Element);
        }

        // UI automation finds a figure by the server's name.
        AutomationProperties.SetAutomationId(_cells[0].Percent, "Cpu_" + server.Alias);
        AutomationProperties.SetAutomationId(_cells[1].Percent, "Memory_" + server.Alias);

        Content = grid;
        Show(server);
    }

    /// <summary>Show the server's latest reading.</summary>
    public void Show(Server server)
    {
        if (server.Reading is not { } now)
        {
            // Empty bars and graphs, so nothing moves when the first reading comes.
            foreach (var cell in _cells)
            {
                cell.Show(0, Pending, null, null, server.History, []);
            }

            return;
        }

        var history = server.History;
        _cells[0].Show(now.CpuPercent, ServerVisuals.Percent(now.CpuPercent), null, null, history, Values(history, r => r.CpuPercent));
        _cells[1].Show(now.MemoryPercent, ServerVisuals.Percent(now.MemoryPercent), null, null, history, Values(history, r => r.MemoryPercent));
        ShowRates(_cells[2], history, r => r.DiskBusyPercent, r => r.DiskReadPerSecond, r => r.DiskWritePerSecond,
            ServerVisuals.DiskLevel(now), "usage.read-short", "usage.write-short");
        ShowRates(_cells[3], history, r => r.BusiestLink(server.LinkMegabits)?.Percent, r => r.NetworkReceivedPerSecond, r => r.NetworkSentPerSecond,
            ServerVisuals.NetworkLevel(now, server.LinkMegabits), "usage.received-short", "usage.sent-short");
    }

    /// <summary>
    /// Show two rates as their sum; the tooltip has each of them. The graph is of how full it is, or of the sum
    /// itself when that is unknown.
    /// </summary>
    /// <param name="percent">How full it is in a reading, or null when unknown.</param>
    /// <param name="level">The same for the latest one, in words.</param>
    private static void ShowRates(FigureCell cell, ReadingHistory history, Func<ServerReading, double?> percent,
        Func<ServerReading, double> first, Func<ServerReading, double> second, string? level, string firstKey, string secondKey)
    {
        var now = history.Readings[^1];
        string rates = UiText.Format(firstKey, ("rate", ServerVisuals.Rate(first(now)))) + "   " + UiText.Format(secondKey, ("rate", ServerVisuals.Rate(second(now))));

        List<double> values;
        if (percent(now) != null)
        {
            values = Values(history, r => percent(r) ?? 0);
        }
        else
        {
            var sums = Values(history, r => first(r) + second(r));
            double top = Math.Max(sums.Max(), MinimumRateScale);
            values = [.. sums.Select(sum => sum / top * 100)];
        }

        cell.Show(percent(now), percent(now) is { } p ? ServerVisuals.Percent(p) : null, ServerVisuals.Rate(first(now) + second(now)),
            level == null ? rates : level + "   " + rates, history, values);
    }

    private static List<double> Values(ReadingHistory history, Func<ServerReading, double> value) => [.. history.Readings.Select(value)];

    private static FigureCell CreateCell(ServerListLayout layout, string label, string explanation) => layout switch
    {
        ServerListLayout.Bars => new BarsCell(label, explanation),
        ServerListLayout.Boxes => new BoxCell(label, explanation),
        ServerListLayout.Tiles => new GaugeCell(label, explanation),
        _ => new GraphCell(label, explanation),
    };

    /// <summary>One figure's texts, and a picture of it; each layout draws and arranges them in its own way.</summary>
    private abstract class FigureCell
    {
        private readonly TextBlock _tip = new() { TextWrapping = TextWrapping.Wrap };
        private readonly string _label;
        private readonly string _explanation;

        protected FigureCell(string label, string explanation)
        {
            _label = label;
            _explanation = explanation;
            Label = Text("CaptionTextBlockStyle", label);
            Label.Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush");

            // Transparent rather than unset, so the gaps between the texts show the tooltip too.
            Element.Background = ServerVisuals.Brush("SubtleFillColorTransparentBrush");
            ToolTipService.SetToolTip(Element, new ToolTip { Content = _tip });
        }

        public Grid Element { get; } = new();

        public TextBlock Percent { get; } = Text("BodyStrongTextBlockStyle");

        protected TextBlock Rate { get; } = Text("CaptionTextBlockStyle");

        protected TextBlock Label { get; }

        /// <param name="percent">How full it is, or null when unknown.</param>
        /// <param name="rate">Its rate, or null for a figure that is only a percentage.</param>
        /// <param name="details">What the tooltip adds above the explanation, or null.</param>
        /// <param name="history">The readings <paramref name="values"/> came from.</param>
        /// <param name="values">The figure in each of them, 0 to 100.</param>
        public void Show(double? percent, string? percentText, string? rate, string? details, ReadingHistory history, IReadOnlyList<double> values)
        {
            Draw(percent, history, values);
            Percent.Text = percentText ?? "";
            Percent.Visibility = percentText == null ? Visibility.Collapsed : Visibility.Visible;
            Rate.Text = rate ?? "";

            // There is room for one text, so the rate only stands in for a percentage that isn't known; the
            // tooltip always has it.
            Rate.Visibility = rate != null && percentText == null ? Visibility.Visible : Visibility.Collapsed;
            _tip.Text = details == null ? _explanation : details + "\n" + _explanation;

            // Not every layout shows the label beside its value, so the value carries it for screen readers.
            AutomationProperties.SetName(Percent, $"{_label} {percentText}");
            AutomationProperties.SetName(Rate, percentText == null ? $"{_label} {rate}" : rate ?? "");
        }

        /// <summary>Draw the picture; the parameters are those of <see cref="Show"/>.</summary>
        protected abstract void Draw(double? percent, ReadingHistory history, IReadOnlyList<double> values);

        private static TextBlock Text(string style, string text = "") => new()
        {
            Text = text,
            Style = ServerVisuals.Style(style),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        };
    }

    /// <summary>The figure over its line graph. The label is in the table's heading.</summary>
    private sealed class GraphCell : FigureCell
    {
        private readonly HistoryGraph _graph = new(fill: 0.18) { Height = 16 };

        public GraphCell(string label, string explanation) : base(label, explanation)
        {
            // Both kinds of text take the same height, so the graphs in a row line up.
            Rate.VerticalAlignment = VerticalAlignment.Center;
            Element.RowSpacing = 2;
            Element.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            Element.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(_graph, 1);
            Element.Children.Add(Percent);
            Element.Children.Add(Rate);
            Element.Children.Add(_graph);
        }

        protected override void Draw(double? percent, ReadingHistory history, IReadOnlyList<double> values) => _graph.Show(values, percent);
    }

    /// <summary>The figure after a row of bars, the last of which is its own. The label is in the table's heading.</summary>
    private sealed class BarsCell : FigureCell
    {
        private readonly HistoryBars _bars = new(height: 30);

        public BarsCell(string label, string explanation) : base(label, explanation)
        {
            // Wide enough for "100%", so the bars don't change their width with the figure.
            var texts = new Grid { MinWidth = 36, VerticalAlignment = VerticalAlignment.Center, Children = { Percent, Rate } };
            Grid.SetColumn(texts, 1);
            Element.ColumnSpacing = 6;
            Element.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Element.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Element.Children.Add(_bars);
            Element.Children.Add(texts);
        }

        protected override void Draw(double? percent, ReadingHistory history, IReadOnlyList<double> values) =>
            _bars.Show(history.Bars(values, HistoryBars.Count), isLevel: percent != null);
    }

    /// <summary>A tile's cell: a wide gauge under its percentage and over its label. Rates are in the tooltip.</summary>
    private sealed class GaugeCell : FigureCell
    {
        private readonly CapacityBar _bar = new() { Width = 20, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };

        public GaugeCell(string label, string explanation) : base(label, explanation)
        {
            foreach (var text in new[] { Percent, Rate, Label })
            {
                text.HorizontalAlignment = HorizontalAlignment.Center;
                text.VerticalAlignment = VerticalAlignment.Bottom;
            }

            Element.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            Element.RowDefinitions.Add(new RowDefinition { Height = new GridLength(64) });
            Element.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(_bar, 1);
            Grid.SetRow(Label, 2);
            Element.Children.Add(Percent);
            Element.Children.Add(Rate);
            Element.Children.Add(_bar);
            Element.Children.Add(Label);
        }

        /// <summary>Without a limit there is nothing for a gauge to show.</summary>
        protected override void Draw(double? percent, ReadingHistory history, IReadOnlyList<double> values)
        {
            _bar.Set(percent ?? 0);
            _bar.Visibility = percent == null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>A box with its graph behind the label and percentage.</summary>
    private sealed class BoxCell : FigureCell
    {
        private readonly HistoryGraph _graph = new(fill: 0.35);

        public BoxCell(string label, string explanation) : base(label, explanation)
        {
            Element.Height = 50;
            Element.CornerRadius = new CornerRadius(4);
            Element.BorderThickness = new Thickness(1);
            Element.BorderBrush = ServerVisuals.Brush("CardStrokeColorDefaultBrush");
            Element.Background = ServerVisuals.Brush("SubtleFillColorSecondaryBrush");
            Element.Children.Add(_graph);
            Element.Children.Add(new StackPanel { Margin = new Thickness(7, 5, 5, 0), Children = { Label, Percent, Rate } });

            // Over a coloured area the secondary text colour would be too faint.
            Label.Foreground = ServerVisuals.Brush("TextFillColorPrimaryBrush");
        }

        protected override void Draw(double? percent, ReadingHistory history, IReadOnlyList<double> values) => _graph.Show(values, percent);
    }
}
