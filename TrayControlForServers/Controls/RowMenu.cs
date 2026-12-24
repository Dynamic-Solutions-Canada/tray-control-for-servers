using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinUIAppKit.Localization;

namespace TrayControlForServers.Controls;

/// <summary>The three-dot button at the end of a line in a list, and the items of its menu.</summary>
public static class RowMenu
{
    /// <summary>Segoe Fluent's three dots. They lie flat; the button stands them up.</summary>
    private const string MoreGlyph = "\uE712";

    /// <param name="name">What the menu is about, for the button's tooltip and screen readers.</param>
    public static Button Button(string name, string automationId, IEnumerable<MenuFlyoutItemBase> items)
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
        var button = RowIconButton.Build(icon, UiText.Format("row.menu-name", ("name", name)), automationId);
        button.Flyout = menu;
        return button;
    }

    /// <param name="run">What it does, or null to show it unavailable.</param>
    public static MenuFlyoutItem Item(string textKey, string automationId, Action? run)
    {
        var item = new MenuFlyoutItem { Text = UiText.Get(textKey), IsEnabled = run != null };
        AutomationProperties.SetAutomationId(item, automationId);
        item.Click += (_, _) => run?.Invoke();
        return item;
    }
}
