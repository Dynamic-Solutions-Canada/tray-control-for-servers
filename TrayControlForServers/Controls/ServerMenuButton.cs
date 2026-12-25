using Microsoft.UI.Xaml.Controls;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Presentation;

namespace TrayControlForServers.Controls;

/// <summary>
/// The three-dot button at the end of a server on Overview: edit it, move it, or take it off the list. This PC
/// can only be hidden: it always comes first, and there is nothing about it to edit.
/// </summary>
public static class ServerMenuButton
{
    /// <param name="edit">Opens the Edit dialog.</param>
    /// <param name="moveUp">Moves the server one place up, or null when it is first.</param>
    /// <param name="moveDown">Moves it one place down, or null when it is last.</param>
    /// <param name="remove">Takes it off the list.</param>
    public static Button ForServer(Server server, Action edit, Action? moveUp, Action? moveDown, Action remove) => Build(server,
        RowMenu.Item("server.edit", "EditItem", edit),
        RowMenu.Item("row.move-up", "MoveUpItem", moveUp),
        RowMenu.Item("row.move-down", "MoveDownItem", moveDown),
        new MenuFlyoutSeparator(),
        RowMenu.Item("server.remove", "RemoveItem", remove));

    /// <param name="hide">Hides this PC from the list.</param>
    public static Button ForThisPc(Server pc, Action hide) => Build(pc, RowMenu.Item("this-pc.hide", "HideItem", hide));

    private static Button Build(Server server, params MenuFlyoutItemBase[] items) =>
        RowMenu.Button(ServerText.Name(server), "Menu_" + server.Alias, items);
}
