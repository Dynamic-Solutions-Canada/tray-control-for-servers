using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;

namespace TrayControlForServers.Controls;

/// <summary>
/// The three-dot button at the end of a server on Overview: edit it, move it, or take it off the list. This PC
/// can only be hidden: it always comes first, and there is nothing about it to edit.
/// </summary>
public static class ServerMenuButton
{
    /// <summary>Segoe Fluent's three dots. They lie flat; the button stands them up.</summary>
    private const string MoreGlyph = "\uE712";

    /// <param name="edit">Opens the Edit dialog.</param>
    /// <param name="moveUp">Moves the server one place up, or null when it is first.</param>
    /// <param name="moveDown">Moves it one place down, or null when it is last.</param>
    /// <param name="remove">Takes it off the list.</param>
    public static Button ForServer(Server server, Action edit, Action? moveUp, Action? moveDown, Action remove) => Build(server,
        Item("server.edit", "EditItem", edit),
        Item("row.move-up", "MoveUpItem", moveUp),
        Item("row.move-down", "MoveDownItem", moveDown),
        new MenuFlyoutSeparator(),
        Item("server.remove", "RemoveItem", remove));

    /// <param name="hide">Hides this PC from the list.</param>
    public static Button ForThisPc(Server pc, Action hide) => Build(pc, Item("this-pc.hide", "HideItem", hide));

    private static Button Build(Server server, params MenuFlyoutItemBase[] items)
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        foreach (var item in items)
        {
            menu.Items.Add(item);
        }

        var icon = new FontIcon
        {
            Glyph = MoreGlyph,
            RenderTransformOrigin = new global::Windows.Foundation.Point(0.5, 0.5),
            RenderTransform = new RotateTransform { Angle = 90 },
        };
        var button = RowIconButton.Build(server, icon, "row.menu-name", "Menu_");
        button.Flyout = menu;
        return button;
    }

    /// <param name="run">What it does, or null to show it unavailable.</param>
    private static MenuFlyoutItem Item(string textKey, string automationId, Action? run)
    {
        var item = new MenuFlyoutItem { Text = UiText.Get(textKey), IsEnabled = run != null };
        AutomationProperties.SetAutomationId(item, automationId);
        item.Click += (_, _) => run?.Invoke();
        return item;
    }
}
