using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Ssh;

namespace TrayControlForServers.Controls;

/// <summary>How containers, their problems and their updates look and read in every view.</summary>
public static class DockerVisuals
{
    /// <summary>Segoe Fluent's page of text.</summary>
    private const string LogsGlyph = "\uE8A5";

    /// <summary>What a container is doing, in a few words.</summary>
    public static string StateText(DockerContainer c) => c.Problem switch
    {
        ContainerProblem.Restarting => c.Restarts > 0 ? UiText.Plural("docker.restarting-times", c.Restarts) : UiText.Get("docker.restarting"),
        ContainerProblem.Unhealthy => UiText.Get("docker.unhealthy"),
        ContainerProblem.OutOfMemory => UiText.Get("docker.out-of-memory"),
        ContainerProblem.Failed => c.State == "created" ? UiText.Get("docker.not-started") : UiText.Format("docker.failed", ("code", c.ExitCode)),
        _ => UiText.Get(OrdinaryStateKey(c)),
    };

    /// <summary>The text for a container without a problem.</summary>
    private static string OrdinaryStateKey(DockerContainer c)
    {
        if (!c.IsRunning)
        {
            return c.State == "paused" ? "docker.paused" : "docker.stopped";
        }

        return c.Health switch
        {
            "healthy" => "docker.healthy",
            "starting" => "docker.starting",
            _ => "docker.running",
        };
    }

    /// <summary>What an action is called in a menu and on a button.</summary>
    public static string VerbKey(DockerVerb verb) => verb switch
    {
        DockerVerb.Start => "docker.start",
        DockerVerb.Stop => "docker.stop",
        DockerVerb.Restart => "docker.restart",
        _ => "docker.recreate",
    };

    /// <summary>What an action is doing, or how it ended and what that means for the containers.</summary>
    public static string OperationText(DockerOperation operation) => UiText.Get(operation.State switch
    {
        OperationState.Waiting => "update.waiting",
        OperationState.NotBegun => "update.not-begun",
        OperationState.Running => operation.Action.Verb switch
        {
            DockerVerb.Start => "docker.starting-now",
            DockerVerb.Stop => "docker.stopping-now",
            DockerVerb.Restart => "docker.restarting-now",
            _ => "docker.recreating-now",
        },
        OperationState.Done => "docker.recreated",   // the others leave no result behind
        OperationState.PullFailed => "docker.pull-failed",
        OperationState.NoFiles => "docker.no-files",
        OperationState.NoCompose => "docker.no-compose",
        OperationState.OtherVariables => "docker.other-variables",
        OperationState.ConnectionLost => "docker.connection-lost",
        _ => operation.Action.Verb switch
        {
            DockerVerb.Start => "docker.not-started",
            DockerVerb.Stop => "docker.not-stopped",
            DockerVerb.Restart => "docker.not-restarted",
            _ => "docker.not-recreated",
        },
    });

    /// <summary>What is happening to one image or container, and how much of an image has arrived.</summary>
    public static string StepText(OperationStep step)
    {
        string text = UiText.Get(step.Phase switch
        {
            StepPhase.Downloading => "docker.step-downloading",
            StepPhase.Extracting => "docker.step-extracting",
            StepPhase.Creating => "docker.step-creating",
            StepPhase.Starting => "docker.starting",
            StepPhase.Stopping => "docker.step-stopping",
            StepPhase.Restarting => "docker.step-restarting",
            StepPhase.Removing => "docker.step-removing",
            StepPhase.Done => "docker.step-done",
            StepPhase.Failed => "docker.step-failed",
            _ => "docker.step-waiting",
        });
        return step.DownloadedBytes > 0 ? $"{text}  ·  {ServerVisuals.Size((long)step.DownloadedBytes)}" : text;
    }

    /// <summary>What matters about some containers ("1 failing  ·  2 updates"), or empty when nothing does.</summary>
    public static string Summary(int failing, int updates) => string.Join("  ·  ", new[]
    {
        failing > 0 ? UiText.Plural("docker.failing", failing) : "",
        updates > 0 ? UiText.Plural("docker.updates", updates) : "",
    }.Where(part => part.Length > 0));

    /// <summary>The same for a server; empty as well when it has no Docker.</summary>
    public static string Summary(Server server) =>
        server.Docker is { } docker ? Summary(docker.Failing.Count(), docker.Updates) : "";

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
