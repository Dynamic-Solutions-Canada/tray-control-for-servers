using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services;
using TrayControlForServers.ViewModels;

namespace TrayControlForServers.Controls;

/// <summary>
/// This PC and the servers in a panel, in the layout the user chose, or a message in their place. On the Overview page
/// each also has a menu to change it, and they can be dragged into another order.
/// </summary>
/// <param name="layout">The chosen layout, read at every rebuild.</param>
/// <param name="onOpen">Runs when a row is clicked.</param>
/// <param name="onLaunched">Runs after a row's Terminal button opened a terminal.</param>
/// <param name="canChange">True for menus and dragging, false for a list that only shows.</param>
public sealed class ServerList(Panel panel, ServerMonitorService service, Func<ServerListLayout> layout, Action<Server> onOpen, Action? onLaunched, bool canChange)
{
    private readonly List<ServerRow> _rows = [];

    /// <summary>Rebuild the rows. Call when the service's list or a state changed, or the language did.</summary>
    public void Refresh()
    {
        panel.Children.Clear();
        _rows.Clear();

        if (service.ConfigUnreadable)
        {
            panel.Children.Add(Message("list.unreadable"));
        }

        var servers = service.Servers;
        var chosen = layout();
        var reorder = canChange && servers.Count > 1
            ? new ReorderDrag(sideBySide: chosen == ServerListLayout.Tiles,
                (alias, target, after) => ChangeAndRefocus(alias, () => service.Move(alias, target, after)))
            : null;
        if (service.ThisPc is { } pc)
        {
            // Always first, so it takes no part in the reordering.
            var menu = canChange ? ServerMenuButton.ForThisPc(pc, () => ChangeAndRefocus(servers.FirstOrDefault()?.Alias, HideThisPc)) : null;
            _rows.Add(new ServerRow(pc, chosen, () => onOpen(pc), onLaunched, menu, reorder: null));
        }

        for (int i = 0; i < servers.Count; i++)
        {
            var server = servers[i];
            _rows.Add(new ServerRow(server, chosen, () => onOpen(server), onLaunched, canChange ? Menu(servers, i) : null, reorder));
        }

        AddRows(chosen);

        if (servers.Count == 0 && !service.ConfigUnreadable)
        {
            panel.Children.Add(Message(canChange ? "list.empty" : "list.empty-popup"));
        }
    }

    /// <summary>Show a server's new reading in its row, without rebuilding anything.</summary>
    public void ShowReading(Server server) =>
        _rows.FirstOrDefault(row => row.Server == server)?.ShowReading();

    private void AddRows(ServerListLayout chosen)
    {
        if (chosen == ServerListLayout.Tiles)
        {
            var tiles = new TilePanel();
            _rows.ForEach(tiles.Children.Add);
            panel.Children.Add(tiles);
            return;
        }

        // A heading over nothing but reasons and addresses would label the wrong thing.
        bool isTable = chosen != ServerListLayout.Boxes;
        if (isTable && _rows.Any(row => row.Server.State == ServerState.Online))
        {
            panel.Children.Add(ServerRow.TableHeading());
        }

        foreach (var row in _rows)
        {
            if (isTable && row != _rows[0])
            {
                panel.Children.Add(new Border { Height = 1, Margin = new Thickness(10, 0, 10, 0), Background = ServerVisuals.Brush("DividerStrokeColorDefaultBrush") });
            }

            panel.Children.Add(row);
        }
    }

    // ── Changing the list ───────────────────────────────────────────────
    private static void HideThisPc() => MainWindow.ChangeSettings(settings => settings.ShowThisPc = false);

    /// <param name="place">The server's place in <paramref name="servers"/>.</param>
    private Button Menu(IReadOnlyList<Server> servers, int place)
    {
        string alias = servers[place].Alias;
        Action? MoveTo(int target, bool after) => target < 0 || target >= servers.Count
            ? null
            : () => ChangeAndRefocus(alias, () => service.Move(alias, servers[target].Alias, after));

        // The removed server's own button is gone, so the focus goes to the one that takes its place.
        var neighbour = servers.ElementAtOrDefault(place + 1) ?? servers.ElementAtOrDefault(place - 1);
        return ServerMenuButton.ForServer(servers[place],
            edit: () => DetailsWindow.EditServer(alias),
            moveUp: MoveTo(place - 1, after: false),
            moveDown: MoveTo(place + 1, after: true),
            remove: () => ChangeAndRefocus(neighbour?.Alias, () => service.RemoveFromList(alias)));
    }

    /// <summary>
    /// Make a change to a server from its row, then put the keyboard focus on a server's menu button: the
    /// change rebuilt the rows, so the button that had it is gone.
    /// </summary>
    private void ChangeAndRefocus(string? alias, Action change)
    {
        change();
        panel.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            _rows.FirstOrDefault(row => row.Server.Alias == alias)?.MenuButton?.Focus(FocusState.Programmatic));
    }

    /// <summary>Secondary-coloured explanation in place of the rows, aligned with row content.</summary>
    private static TextBlock Message(string key) => new()
    {
        Text = UiText.Get(key),
        Margin = new Thickness(10, 6, 10, 8),
        TextWrapping = TextWrapping.Wrap,
        Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush"),
    };
}
