using TrayControlForServers.Core.Protocol;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Presentation;
using WinUIAppKit.Localization;
using DockerContainer = TrayControlForServers.Services.Docker.DockerContainer;

namespace TrayControlForServers.Core.Views;

/// <summary>The containers on a server's page: stacks with what can be done to them, and what is being done.</summary>
public static class DockerView
{
    /// <returns>Null when the server has no Docker, or the user doesn't want to see it.</returns>
    /// <inheritdoc cref="PageView.Of"/>
    public static DockerSection? Of(Server server, StackFilter filter, StackSort sort, bool checksImages)
    {
        if (server.Docker is not { } docker)
        {
            return null;
        }

        string? message = docker.Access switch
        {
            DockerAccess.Denied => "docker.no-access",
            DockerAccess.NotRunning => "docker.not-answering",
            _ => docker.Stacks.Count == 0 ? "docker.empty" : null,
        };
        var stacks = message == null ? Stacks(server, docker, filter, sort) : [];
        if (message == null && stacks.Count == 0)
        {
            message = "stacks.no-match";
        }

        // An action that failed halfway can leave its stack without containers; its result still matters.
        var loose = server.DockerOperations.Where(o => docker.Stacks.All(s => s.Name != o.Key)).Select(o => Operation(o.Value));

        var updates = server.ImageUpdates;
        return new DockerSection(message == null ? null : UiText.Get(message), docker.Containers.Count > 1 || filter.IsActive, [.. loose], stacks,
            docker.Containers.Count > 0, updates.CheckedAt,
            !checksImages ? UiText.Get("docker.checks-off") : updates.IsChecking ? UiText.Get("docker.checking") : null,
            checksImages && !updates.IsChecking,
            [.. UpdateChoice.ByStack(docker, stack => IsBusy(server, stack)).Select(g => new UpdateGroup(StackName(g.Stack.Name), [.. g.Choices.Select(Update)]))]);
    }

    /// <summary>What is being done to the server's containers, or was and is still shown.</summary>
    public static IReadOnlyList<Operation> Operations(Server server) => [.. server.DockerOperations.Values.Select(Operation)];

    /// <summary>What can be done to one container.</summary>
    public static IReadOnlyList<ActionItem> Actions(Server server, DockerContainer container) =>
        Actions(server, container.Stack, DockerAction.Offered(null, [container]), verb => DockerAction.OnContainer(verb, container));

    /// <summary>One action at a time per stack, so nothing can be picked while one runs.</summary>
    private static IReadOnlyList<ActionItem> Actions(Server server, string stack, IReadOnlyList<DockerVerb> verbs, Func<DockerVerb, DockerAction> action) =>
        [.. verbs.Select(verb => new ActionItem(ListView.Name(verb), UiText.Get(DockerText.VerbKey(verb)), !IsBusy(server, stack), Question(action(verb))))];

    private static Confirmation? Question(DockerAction action)
    {
        if (!action.NeedsConfirmation)
        {
            return null;
        }

        var (title, body, button) = DockerText.Confirmation(action);
        return new Confirmation(title, body, button);
    }

    private static bool IsBusy(Server server, string stack) => server.DockerOperations.TryGetValue(stack, out var operation) && operation.IsUnderWay;

    private static string StackName(string name) => name.Length > 0 ? name : UiText.Get("docker.no-stack");

    // ── Stacks ──────────────────────────────────────────────────────────
    private static IReadOnlyList<Stack> Stacks(Server server, DockerStatus docker, StackFilter filter, StackSort sort)
    {
        var stacks = filter.Apply(docker.Stacks, sort, server.DockerOperations.ContainsKey);
        bool isGrouped = sort == StackSort.Status && docker.Stacks.Count > 1;   // a heading over a single stack says nothing new
        var shown = new List<Stack>();
        for (int i = 0; i < stacks.Count; i++)
        {
            bool isFirstOfKind = isGrouped && (i == 0 || stacks[i].Status != stacks[i - 1].Status);
            string? heading = isFirstOfKind ? $"{StatusName(stacks[i].Status)}  ·  {stacks.Count(s => s.Status == stacks[i].Status)}" : null;
            shown.Add(Stack(server, stacks[i], heading, filter.IsInside(stacks[i])));
        }

        return shown;
    }

    private static string StatusName(StackStatus status) => UiText.Get(status switch
    {
        StackStatus.Failing => "stacks.show-failing",
        StackStatus.Updates => "stacks.show-updates",
        StackStatus.Healthy => "stacks.healthy",
        _ => "stacks.show-stopped",
    });

    /// <param name="hasMatchInside">True when the search found something in it, which opens it.</param>
    private static Stack Stack(Server server, DockerStack stack, string? heading, bool hasMatchInside)
    {
        var operation = server.DockerOperations.GetValueOrDefault(stack.Name);
        string summary = DockerText.Summary(stack.Failing, stack.Updates);
        string icon = summary.Length == 0 ? "none" : stack.Failing > 0 ? "problem" : "update";
        if (summary.Length == 0)
        {
            int running = stack.Containers.Count(c => c.IsRunning);
            summary = running > 0 ? UiText.Plural("docker.running-count", running) : UiText.Get("docker.stopped");
        }

        if (operation is { IsUnderWay: true })
        {
            (icon, summary) = ("none", DockerText.OperationText(operation));   // the stack may be closed
        }

        return new Stack(stack.Name, StackName(stack.Name), heading, icon, summary,
            hasMatchInside || stack.Failing > 0 || operation is { State: not OperationState.Waiting },
            Actions(server, stack.Name, DockerAction.Offered(stack, stack.Containers), verb => DockerAction.OnStack(verb, stack)),
            operation == null ? null : Operation(operation),
            [.. stack.Containers.Select(c => Container(server, c))]);
    }

    private static Container Container(Server server, DockerContainer container) => new(container.Name, container.ShortName, container.FullName, container.Image,
        DockerText.StateText(container), container.Problem != ContainerProblem.None, container.HasUpdate, Actions(server, container));

    private static UpdateItem Update(UpdateChoice choice) => new([.. choice.Containers.Select(c => c.Name)], choice.Title, choice.FullName, choice.Image,
        choice.NoteKey == null ? null : UiText.Get(choice.NoteKey), choice.CanPick, choice.IsPicked);

    // ── Operations ──────────────────────────────────────────────────────
    private static Operation Operation(DockerOperation operation)
    {
        string state = operation.State switch
        {
            OperationState.Waiting => "waiting",
            OperationState.Running => "running",
            OperationState.Done => "done",
            _ => "failed",
        };
        string? close = operation.IsRunning ? null
            : UiText.Format(operation.State == OperationState.Waiting ? "update.take-back" : "docker.close-result", ("name", operation.Action.Target));
        return new Operation(operation.Action.Stack, state, $"{operation.Action.Target}  ·  {DockerText.OperationText(operation)}",
            [.. operation.Steps.Select(Step)], string.Join('\n', operation.Messages), close);
    }

    private static Step Step(OperationStep step) => new(step.Name, step.IsImage,
        step.Phase switch { StepPhase.Done => "done", StepPhase.Failed => "failed", _ => "busy" },
        DockerText.StepText(step), step.Percent, step.Percent is { } percent ? ServerText.Percent(percent) : null);
}
