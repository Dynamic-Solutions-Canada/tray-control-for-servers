using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Ssh;

namespace TrayControlForServers.Controls;

/// <summary>The parts about containers that several views have.</summary>
public static class DockerVisuals
{
    /// <summary>Segoe Fluent's page of text.</summary>
    private const string LogsGlyph = "\uE8A5";

    /// <summary>The icon-only button that follows a container's log in a terminal.</summary>
    /// <param name="onLaunched">Runs after the terminal opened.</param>
    public static Button LogsButton(Server server, DockerContainer container, Action? onLaunched)
    {
        var button = RowIconButton.Build(new FontIcon { Glyph = LogsGlyph },
            UiText.Format("docker.logs-name", ("name", container.FullName)), $"Logs_{server.Alias}_{container.Name}");
        button.Click += (_, _) =>
        {
            if (SshLauncher.OpenContainerLogs(server.Alias, container.Name))
            {
                onLaunched?.Invoke();
            }
        };
        return button;
    }
}
