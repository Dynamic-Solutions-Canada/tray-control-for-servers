using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;

namespace TrayControlForServers.Controls;

/// <summary>
/// The look shared by the icon-only buttons on a server's name line: no box until the pointer is over it, so the
/// icon reads as part of the line, and low enough to add little to the line's height.
/// </summary>
public static class RowIconButton
{
    /// <summary>The button's width and height.</summary>
    public const double Size = 28;

    /// <summary>The size Segoe Fluent's icons are drawn for; others blur the thin lines.</summary>
    public const double IconSize = 16;

    /// <summary>The empty space on each side of the icon.</summary>
    public const double Inset = (Size - IconSize) / 2;

    /// <param name="nameKey">
    /// The text for its tooltip and screen readers. It includes the server's name: a list of buttons all called
    /// "Terminal" can't be told apart by ear.
    /// </param>
    /// <param name="idPrefix">What its automation id starts with; the server's SSH name follows.</param>
    public static Button Build(Server server, FontIcon icon, string nameKey, string idPrefix)
    {
        icon.FontSize = IconSize;
        var button = new Button
        {
            // A fixed size without padding, so the icon sits exactly in the middle whatever its own margins.
            Width = Size,
            Height = Size,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),   // still highlights on hover
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Content = icon,
        };

        string name = UiText.Format(nameKey, ("name", ServerVisuals.Name(server)));
        ToolTipService.SetToolTip(button, name);
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetAutomationId(button, idPrefix + server.Alias);
        return button;
    }
}
