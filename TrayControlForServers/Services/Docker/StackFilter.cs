namespace TrayControlForServers.Services.Docker;

/// <summary>Which containers a list of stacks is about.</summary>
public enum StackShow
{
    All,
    Failing,
    Updates,
    Stopped,
}

/// <summary>What the user is looking for among a server's stacks.</summary>
/// <param name="Text">Part of a stack's, container's or image's name, in any case; empty for everything.</param>
public sealed record StackFilter(string Text, StackShow Show)
{
    public static StackFilter None { get; } = new("", StackShow.All);

    public bool IsActive => Text.Length > 0 || Show != StackShow.All;

    /// <summary>The stacks to show, in order.</summary>
    /// <param name="isBusy">True for a stack with an action or its result to show, which stays whatever the filter: a stack must not vanish while it is updated.</param>
    /// <remarks>
    /// A stack stays whole, because its menu and counts are about all of it. The containers without a stack have
    /// nothing in common, so of those only the matching ones are left.
    /// </remarks>
    public IReadOnlyList<DockerStack> Apply(IEnumerable<DockerStack> stacks, StackSort sort, Func<string, bool> isBusy)
    {
        var shown = new List<DockerStack>();
        foreach (var stack in stacks)
        {
            var matching = stack.Containers.Where(c => Matches(stack, c)).ToList();
            if (stack.IsDown)
            {
                if (isBusy(stack.Name) || (Show is StackShow.All or StackShow.Stopped && Has(stack.Name)))
                {
                    shown.Add(stack);
                }
            }
            else if (isBusy(stack.Name) || matching.Count == stack.Containers.Count)
            {
                shown.Add(stack);
            }
            else if (matching.Count > 0)
            {
                shown.Add(stack.Name.Length > 0 ? stack : stack with { Containers = matching });
            }
        }

        var byName = shown.OrderBy(s => s.Name.Length == 0).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase);
        return sort switch
        {
            StackSort.Name => [.. byName],
            StackSort.Updates => [.. byName.OrderByDescending(s => s.Updates)],
            _ => [.. byName.OrderBy(s => s.Status)],
        };
    }

    /// <summary>True when the text is found only inside the stack, so the user has to see its containers to know why it is there.</summary>
    public bool IsInside(DockerStack stack) => Text.Length > 0 && !Has(stack.Name);

    private bool Matches(DockerStack stack, DockerContainer container)
    {
        bool isShown = Show switch
        {
            StackShow.Failing => container.Problem != ContainerProblem.None,
            StackShow.Updates => container.HasUpdate,
            StackShow.Stopped => !container.IsActive,
            _ => true,
        };
        return isShown && (Has(stack.Name) || Has(container.ShortName) || Has(container.Name) || Has(container.Image));
    }

    private bool Has(string name) => name.Contains(Text, StringComparison.OrdinalIgnoreCase);
}
