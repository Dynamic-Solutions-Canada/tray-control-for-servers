using Microsoft.UI.Xaml.Controls;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Ssh;

namespace TrayControlForServers.Controls;

/// <summary>The icon-only button that opens a terminal on a server, or an ordinary one on this PC.</summary>
public static class TerminalButton
{
    /// <param name="onLaunched">Runs after the terminal opened, for example to close the flyout.</param>
    public static Button Build(Server server, Action? onLaunched)
    {
        var button = RowIconButton.Build(server, new FontIcon { Glyph = ServerVisuals.TerminalGlyph }, "row.terminal-name", "Terminal_");
        button.Click += (_, _) =>
        {
            if (SshLauncher.OpenTerminal(server))
            {
                onLaunched?.Invoke();
            }
        };
        return button;
    }
}
