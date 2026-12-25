using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Docker;

namespace TrayControlForServers.Services.Presentation;

/// <summary>How containers, their problems, their updates and what is done to them read in every view.</summary>
public static class DockerText
{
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
        DockerVerb.Up => "docker.up",
        DockerVerb.Down => "docker.down",
        DockerVerb.Remove => "docker.remove",
        _ => "docker.recreate",
    };

    /// <summary>What a stack without anything pressing is doing.</summary>
    public static string QuietSummary(DockerStack stack)
    {
        int running = stack.Containers.Count(c => c.IsRunning);
        return stack.IsDown ? UiText.Get("stacks.down")
            : running > 0 ? UiText.Plural("docker.running-count", running)
            : UiText.Get("docker.stopped");
    }

    /// <summary>The heading over the stacks that have this in common.</summary>
    public static string StatusName(StackStatus status) => UiText.Get(status switch
    {
        StackStatus.Failing => "stacks.show-failing",
        StackStatus.Updates => "stacks.show-updates",
        StackStatus.Healthy => "stacks.healthy",
        StackStatus.Down => "stacks.down",
        _ => "stacks.show-stopped",
    });

    /// <summary>What to say about stack folders that can't be looked into, or null when there are none.</summary>
    public static string? MissingFolders(DockerStatus docker) => docker.MissingFolders.Count == 0 ? null
        : UiText.Format("docker.missing-folders", ("folders", string.Join(", ", docker.MissingFolders)));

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
            DockerVerb.Up => "docker.starting-now",
            DockerVerb.Down or DockerVerb.Remove => "docker.removing-now",
            _ => "docker.recreating-now",
        },
        OperationState.Done => operation.Action.Verb == DockerVerb.Up ? "docker.up-with-blanks" : "docker.recreated",   // the others leave no result behind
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
            DockerVerb.Up => "docker.not-started",
            DockerVerb.Down or DockerVerb.Remove => "docker.not-removed",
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
        return step.DownloadedBytes > 0 ? $"{text}  ·  {ServerText.Size((long)step.DownloadedBytes)}" : text;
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

    /// <summary>What to ask before something is taken away, naming what is affected.</summary>
    /// <param name="action">One that needs it (<see cref="DockerAction.NeedsConfirmation"/>).</param>
    /// <param name="canKeep">True when the user can add stack folders for this server, which keeps a stack listed when it is down.</param>
    public static (string Title, string Body, string Button) Confirmation(DockerAction action, bool canKeep)
    {
        string affected = action.IsWholeStack
            ? UiText.Format("docker.affected", ("names", string.Join(", ", action.Containers.Select(c => c.ShortName)))) + "\n\n"
            : "";   // the title names the only one
        var (title, body) = action.Verb switch
        {
            DockerVerb.Stop => ("docker.stop-title", UiText.Get("docker.stop-body")),
            DockerVerb.Down => ("docker.down-title", $"{UiText.Get("docker.down-body")}\n\n{AfterDown(action, canKeep)}"),
            DockerVerb.Remove => ("docker.remove-title", $"{UiText.Get("docker.remove-body")}\n\n{AfterRemove(action, canKeep)}"),
            _ => ("docker.recreate-title", UiText.Get("docker.recreate-body")),
        };
        return (UiText.Format(title, ("name", action.Target)), affected + body, UiText.Get(VerbKey(action.Verb)));
    }

    /// <summary>Where the stack can be found again: Docker itself forgets it.</summary>
    private static string AfterDown(DockerAction action, bool canKeep)
    {
        if (action.IsKept)
        {
            return UiText.Get("docker.down-kept");
        }

        string gone = action.Folder.Length > 0 ? UiText.Format("docker.down-gone", ("name", action.Stack), ("path", action.Folder)) : UiText.Get("docker.down-gone-nowhere");
        return canKeep ? $"{gone} {UiText.Get("docker.down-tip")}" : gone;
    }

    /// <summary>Whether there is a way back.</summary>
    private static string AfterRemove(DockerAction action, bool canKeep) =>
        !action.Containers[0].CanRecreate ? UiText.Get("docker.remove-for-good")
        : action.EmptiesStack ? AfterDown(action, canKeep)
        : UiText.Get("docker.remove-again");
}
