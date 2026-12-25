namespace TrayControlForServers.Services.Docker;

/// <summary>
/// One thing the user can tick when picking what to update: a service with all of its containers, because compose
/// replaces them together, or a single container without a service.
/// </summary>
/// <param name="NoteKey">Why it can't be picked, or what updating would do besides, as an interface text key; null for nothing.</param>
/// <param name="CanPick">False for one the app can't update now. It is listed with the reason, as its update would otherwise seem forgotten.</param>
/// <param name="IsPicked">Whether it is ticked from the start: unless updating would do more than that, as one that is stopped gets started.</param>
public sealed record UpdateChoice(IReadOnlyList<DockerContainer> Containers, string? NoteKey, bool CanPick, bool IsPicked)
{
    private DockerContainer First => Containers[0];

    public string Title => Containers.Count > 1 ? $"{First.ShortName}  ×{Containers.Count}" : First.ShortName;

    public string FullName => First.FullName;

    public string Image => First.Image;

    /// <summary>Names it for UI automation, and is the name of its first container.</summary>
    public string Id => First.Name;

    /// <summary>What has a newer image, under its stack, those without a stack last.</summary>
    /// <param name="isBusy">True for a stack that something is already being done to.</param>
    public static IReadOnlyList<(DockerStack Stack, IReadOnlyList<UpdateChoice> Choices)> ByStack(DockerStatus? docker, Func<string, bool> isBusy) =>
        [.. (docker?.Stacks ?? []).Where(s => s.Updates > 0)
            .OrderBy(s => s.Name.Length == 0)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Select(s => (s, Of(s, isBusy(s.Name))))];

    private static IReadOnlyList<UpdateChoice> Of(DockerStack stack, bool isBusy) =>
        [.. stack.Containers.Where(c => c.HasUpdate).GroupBy(c => c.ShortName).Select(copies => Of([.. copies], isBusy))];

    /// <param name="copies">The service's containers, usually one.</param>
    private static UpdateChoice Of(IReadOnlyList<DockerContainer> copies, bool isBusy)
    {
        bool canUpdate = copies.All(DockerAction.CanUpdate), isActive = copies.All(c => c.IsActive);
        string? note = isBusy ? "update.busy"
            : !canUpdate ? "update.no-files"
            : !isActive ? "update.stopped"
            : null;
        return new UpdateChoice(copies, note, !isBusy && canUpdate, !isBusy && canUpdate && isActive);
    }
}
