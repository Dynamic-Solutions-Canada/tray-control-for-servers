using System.Text.RegularExpressions;

namespace TrayControlForServers.Services.Docker;

/// <summary>What the user can have done to a container or a whole stack.</summary>
public enum DockerVerb
{
    Start,
    Stop,
    Restart,

    /// <summary>Pull newer images, then make the containers again from the stack's compose files.</summary>
    Recreate,

    /// <summary>Make and start the containers of a stack that is down, from the compose files in its folder.</summary>
    Up,

    /// <summary>Stop and remove a stack's containers and networks. Its volumes stay.</summary>
    Down,

    /// <summary>Stop and remove one container. Its volumes stay.</summary>
    Remove,
}

/// <summary>Something the user asked Docker on a server to do. Nothing here ever runs by itself.</summary>
/// <param name="Stack">The compose project, or empty for a container without one.</param>
/// <param name="Containers">What it is about: one container, several of a stack's to recreate, or all of the stack's.</param>
/// <param name="IsWholeStack">True for the stack itself, which compose handles in the order its services depend on each other.</param>
/// <param name="Folder">Where the stack's compose files are, or empty when unknown.</param>
/// <param name="IsKept">True when the stack stays listed without its containers.</param>
public sealed partial record DockerAction(DockerVerb Verb, string Stack, IReadOnlyList<DockerContainer> Containers, bool IsWholeStack, string Folder = "", bool IsKept = false)
{
    public static DockerAction OnStack(DockerVerb verb, DockerStack stack) => new(verb, stack.Name, stack.Containers, true, stack.Folder, stack.IsKept);

    /// <param name="stack">The stack it is in, or null when that is unknown.</param>
    public static DockerAction OnContainer(DockerVerb verb, DockerContainer container, DockerStack? stack) =>
        new(verb, container.Stack, [container], false, stack?.Folder ?? "", stack?.IsKept ?? false) { EmptiesStack = container.Stack.Length > 0 && stack is { Containers.Count: 1 } };

    /// <summary>True when it is about the only container of a stack: removing that is the same as taking the stack down.</summary>
    public bool EmptiesStack { get; private init; }

    /// <summary>Pull and recreate the picked containers: one action per stack, in the order they come.</summary>
    /// <param name="picked">Those for which <see cref="CanUpdate"/> is true.</param>
    public static IReadOnlyList<DockerAction> Updates(IEnumerable<DockerContainer> picked) =>
        [.. picked.GroupBy(c => c.Stack).Select(stack => new DockerAction(DockerVerb.Recreate, stack.Key, [.. stack], false))];

    /// <summary>True for a container with an update that the app can make again.</summary>
    public static bool CanUpdate(DockerContainer container) => container.HasUpdate && Offered(null, [container]).Contains(DockerVerb.Recreate);

    /// <summary>True when the user is asked first: it takes something away until it is started or made again.</summary>
    public bool NeedsConfirmation => Verb is DockerVerb.Stop or DockerVerb.Recreate or DockerVerb.Down or DockerVerb.Remove;

    /// <summary>What it is about, in the user's words for it.</summary>
    public string Target => IsWholeStack ? Stack : string.Join(", ", Containers.Select(c => c.ShortName).Distinct());

    /// <summary>
    /// The verbs that make sense now. None when a name holds anything unusual, as names become part of a script;
    /// Docker and compose allow only these characters themselves.
    /// </summary>
    /// <param name="stack">The stack, or null for one container.</param>
    public static IReadOnlyList<DockerVerb> Offered(DockerStack? stack, IReadOnlyList<DockerContainer> containers)
    {
        if ((stack != null && !IsPlain(stack.Name)) || !containers.All(c => IsPlain(c.Name)))
        {
            return [];
        }

        if (stack is { IsDown: true })
        {
            return [DockerVerb.Up];
        }

        var verbs = new List<DockerVerb>();
        if (containers.Any(c => !c.IsActive))
        {
            verbs.Add(DockerVerb.Start);
        }

        if (containers.Any(c => c.IsActive))
        {
            verbs.AddRange([DockerVerb.Stop, DockerVerb.Restart]);
        }

        bool canRecreate = stack != null
            ? containers.Any(c => c.CanRecreate)
            : containers[0].CanRecreate && IsPlain(containers[0].Stack) && IsPlain(containers[0].Service);
        if (canRecreate)
        {
            verbs.Add(DockerVerb.Recreate);
        }

        verbs.Add(stack != null ? DockerVerb.Down : DockerVerb.Remove);

        return verbs;
    }

    private static bool IsPlain(string name) => PlainName().IsMatch(name);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]*\z")]
    private static partial Regex PlainName();
}
