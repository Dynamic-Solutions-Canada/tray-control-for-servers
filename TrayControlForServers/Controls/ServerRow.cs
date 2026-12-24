using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.ViewModels;

namespace TrayControlForServers.Controls;

/// <summary>
/// One server in a list (flyout and Overview), in the layout the user chose: its name with a status dot,
/// its figures (or, in their place, what the server's state is), and its buttons. A borderless button under
/// it all opens the server's page; the other buttons sit above it, so their clicks never do. The hover and
/// press highlight belongs to the whole row or tile, so it reads as one item.
/// </summary>
public sealed partial class ServerRow : UserControl
{
    /// <summary>The table's columns: the name with its buttons, then the figures.</summary>
    private const double NameShare = 1.45, FiguresShare = 3.25;

    private const double EdgePadding = 10;

    private readonly ServerFigures? _figures;

    /// <param name="onOpen">Runs when the row itself is clicked.</param>
    /// <param name="onLaunched">Runs after the Terminal button opened a terminal.</param>
    /// <param name="menu">The server's menu button, after the Terminal button, or null.</param>
    /// <param name="reorder">Lets the row be dragged to another place, or null.</param>
    public ServerRow(Server server, ServerListLayout layout, Action onOpen, Action? onLaunched, Button? menu, ReorderDrag? reorder)
    {
        Server = server;

        // The open button carries the keyboard focus and the accessible name; the name is laid over it and
        // lets clicks through.
        var open = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        ClearButtonHighlight(open);
        string attention = AttentionVisuals.Summary(server);
        ToolTipService.SetToolTip(open, UiText.Format("row.details-tip", ("name", ServerVisuals.Name(server))) + (attention.Length > 0 ? "\n" + attention : ""));
        AutomationProperties.SetName(open, $"{ServerVisuals.Name(server)}, {ServerVisuals.StateText(server)}{(attention.Length > 0 ? ", " + attention : "")}");
        AutomationProperties.SetAutomationId(open, "ServerRow_" + server.Alias);
        open.Click += (_, _) => onOpen();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        buttons.Children.Add(TerminalButton.Build(server, onLaunched));
        if (menu != null)
        {
            buttons.Children.Add(menu);
        }

        FrameworkElement details = server.State == ServerState.Online
            ? _figures = new ServerFigures(server, layout)
            : StateLine(server);
        details.Tapped += (_, _) => onOpen();   // hit-testable for its tooltips, so it opens the page itself

        // The last icon, rather than the invisible edge of its button, lines up with the figures' end where those
        // are below it.
        bool isTable = layout is ServerListLayout.Graphs or ServerListLayout.Bars;

        // Where the figures are below the name, a second line would push them out of line with the next server's.
        if (!isTable && AttentionVisuals.Badges(server) is { } badges)
        {
            buttons.Children.Insert(0, badges);
        }

        var line = NameLine(server, buttons, mostLines: isTable ? 2 : 1);
        line.Margin = new Thickness(0, 0, isTable ? 0 : -RowIconButton.Inset, 0);

        var nameLine = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { line } };
        if (isTable && AttentionVisuals.Note(server) is { } note)
        {
            nameLine.Children.Add(note);
        }

        var content = layout switch
        {
            ServerListLayout.Tiles => ArrangeTile(open, nameLine, details),
            ServerListLayout.Boxes => ArrangeBoxes(open, nameLine, details),
            _ => ArrangeTable(open, nameLine, details),
        };
        Content = content;
        MenuButton = menu;
        reorder?.Attach(this, content, server.Alias, open, details);
    }

    public Server Server { get; }

    /// <summary>The server's menu button, or null in a list without one.</summary>
    public Button? MenuButton { get; }

    /// <summary>Update the figures in place after a new reading.</summary>
    public void ShowReading() => _figures?.Show(Server);

    /// <summary>The table's heading: the figures' labels over their columns.</summary>
    public static Grid TableHeading()
    {
        var labels = new Grid { ColumnSpacing = ServerFigures.TableSpacing };
        foreach (string key in ServerFigures.LabelKeys)
        {
            var label = new TextBlock
            {
                Text = UiText.Get(key),
                Style = ServerVisuals.Style("CaptionTextBlockStyle"),
                Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(label, labels.ColumnDefinitions.Count);
            labels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            labels.Children.Add(label);
        }

        Grid.SetColumn(labels, 1);
        var heading = TableGrid();
        heading.Margin = new Thickness(0, 2, 0, 4);
        heading.Children.Add(labels);

        // Every figure already says its label to a screen reader.
        AutomationProperties.SetAccessibilityView(heading, AccessibilityView.Raw);
        return heading;
    }

    // ── Parts ───────────────────────────────────────────────────────────
    /// <summary>The status dot and name, with the server's buttons at the end of the same line.</summary>
    /// <param name="mostLines">How many lines a long name may take.</param>
    private static Grid NameLine(Server server, StackPanel buttons, int mostLines)
    {
        Grid.SetColumn(buttons, 1);
        return new Grid
        {
            ColumnSpacing = 4,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Children = { NameWithDot(server, mostLines), buttons },
        };
    }

    private static Grid NameWithDot(Server server, int mostLines)
    {
        var dot = ServerVisuals.StatusDot(server);
        var text = new TextBlock
        {
            Text = ServerVisuals.Name(server),
            MaxLines = mostLines,
            TextWrapping = mostLines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap,
            Style = ServerVisuals.Style("BodyStrongTextBlockStyle"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAccessibilityView(text, AccessibilityView.Raw);
        Grid.SetColumn(text, 1);
        return new Grid
        {
            ColumnSpacing = 8,
            IsHitTestVisible = false,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
            Children = { dot, text },
        };
    }

    /// <summary>What the row says without figures: the reason it can't be read, or the state and address.</summary>
    private static TextBlock StateLine(Server server)
    {
        string text = server.Failure?.Message.Text
            ?? (server.Host?.Settings.HostName is { } address ? $"{ServerVisuals.StateText(server)}  ·  {address}" : ServerVisuals.StateText(server));
        return new TextBlock
        {
            Text = text,
            Style = ServerVisuals.Style("CaptionTextBlockStyle"),
            Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    // ── Layouts ─────────────────────────────────────────────────────────
    private static Grid TableGrid() => new()
    {
        Padding = new Thickness(EdgePadding, 0, EdgePadding, 0),
        ColumnSpacing = 8,
        ColumnDefinitions =
        {
            new ColumnDefinition { Width = new GridLength(NameShare, GridUnitType.Star) },
            new ColumnDefinition { Width = new GridLength(FiguresShare, GridUnitType.Star) },
        },
    };

    /// <summary>One line: the name with its buttons, and the figures under the table's heading.</summary>
    private static Grid ArrangeTable(Button open, StackPanel nameLine, FrameworkElement details)
    {
        var line = TableGrid();
        details.Margin = new Thickness(0, 7, 0, 7);
        Place(line, nameLine, 0, 0);
        Place(line, details, 0, 1);
        return Surface(open, line);
    }

    /// <summary>The name with its buttons over the figures.</summary>
    private static Grid ArrangeBoxes(Button open, StackPanel nameLine, FrameworkElement details) =>
        Surface(open, Stacked(nameLine, details, new Thickness(EdgePadding, 4, EdgePadding, 9)));

    /// <summary>A card of its own: the name with its buttons on top, the gauges below.</summary>
    private static Grid ArrangeTile(Button open, StackPanel nameLine, FrameworkElement details)
    {
        details.VerticalAlignment = VerticalAlignment.Top;
        var parts = Stacked(nameLine, details, new Thickness(EdgePadding, 6, EdgePadding, 10));

        var tile = Surface(open, parts, ServerVisuals.Brush("CardBackgroundFillColorDefaultBrush"));
        tile.BorderBrush = ServerVisuals.Brush("CardStrokeColorDefaultBrush");
        tile.BorderThickness = new Thickness(1);
        return tile;
    }

    /// <summary>The name line over the figures, both across the whole width.</summary>
    private static Grid Stacked(StackPanel nameLine, FrameworkElement details, Thickness padding)
    {
        var parts = new Grid
        {
            Padding = padding,
            RowSpacing = 2,
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } },
        };
        Place(parts, nameLine, 0, 0);
        Place(parts, details, 1, 0);
        return parts;
    }

    private static void Place(Grid grid, FrameworkElement part, int row, int column)
    {
        Grid.SetRow(part, row);
        Grid.SetColumn(part, column);
        grid.Children.Add(part);
    }

    /// <summary>The whole item: the open button under its parts, with one highlight for all of it.</summary>
    /// <param name="rest">Its background when the pointer is elsewhere; nothing when null.</param>
    private static Grid Surface(Button open, Grid parts, Brush? rest = null)
    {
        var surface = new Grid
        {
            CornerRadius = new CornerRadius(4),
            Background = rest ?? new SolidColorBrush(Microsoft.UI.Colors.Transparent),   // hit-testable everywhere
            Children = { open, parts },
        };
        HighlightOnHover(surface);
        return surface;
    }

    // ── Highlight ───────────────────────────────────────────────────────
    /// <summary>Make a button's own hover and press backgrounds transparent (the row draws them instead).</summary>
    private static void ClearButtonHighlight(Button button)
    {
        var clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (string key in new[]
                 {
                     "ButtonBackgroundPointerOver", "ButtonBackgroundPressed",
                     "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed",
                 })
        {
            button.Resources[key] = clear;
        }
    }

    /// <summary>
    /// The standard subtle list-item highlight on the whole row: secondary fill on hover, tertiary while
    /// pressed. Press events are observed even when a child button handles them.
    /// </summary>
    private static void HighlightOnHover(Grid row)
    {
        var rest = row.Background;
        var hover = ServerVisuals.Brush("SubtleFillColorSecondaryBrush");
        var pressed = ServerVisuals.Brush("SubtleFillColorTertiaryBrush");

        row.PointerEntered += (_, _) => row.Background = hover;
        row.PointerExited += (_, _) => row.Background = rest;
        row.PointerCanceled += (_, _) => row.Background = rest;
        row.PointerCaptureLost += (_, _) => row.Background = rest;
        row.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => row.Background = pressed), true);
        row.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => row.Background = hover), true);
    }
}
