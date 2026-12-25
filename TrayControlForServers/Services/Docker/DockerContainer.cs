namespace TrayControlForServers.Services.Docker;

/// <summary>Why a container needs the user.</summary>
public enum ContainerProblem
{
    None,

    /// <summary>Docker keeps starting it again.</summary>
    Restarting,

    /// <summary>It runs, but its own health check fails.</summary>
    Unhealthy,

    /// <summary>It ended with an error, or never started.</summary>
    Failed,

    /// <summary>It was ended for using too much memory.</summary>
    OutOfMemory,
}

/// <summary>One container as Docker last described it.</summary>
/// <param name="Name">Its name, which identifies it on its server.</param>
/// <param name="Stack">The compose project it belongs to, or empty.</param>
/// <param name="Service">Its name within that project, or empty.</param>
/// <param name="Image">The image as the user named it, usually with a tag.</param>
/// <param name="State">Docker's word for its state, such as "running" or "exited".</param>
/// <param name="Health">What its health check says ("healthy", "starting", "unhealthy"), or empty without one.</param>
/// <param name="Restarts">How often Docker started it again since the user did.</param>
/// <param name="HasUpdate">True when the registry has another build of its image.</param>
/// <param name="CanRecreate">True when the compose files it was made from are still on the server.</param>
public sealed record DockerContainer(string Name, string Stack, string Service, string Image, string State, string Health,
    int ExitCode, int Restarts, ContainerProblem Problem, bool HasUpdate, bool CanRecreate = false)
{
    public bool IsRunning => State == "running";

    /// <summary>True when there is something to stop, which includes one that is between two attempts or paused.</summary>
    public bool IsActive => State is "running" or "restarting" or "paused";

    /// <summary>What to call it among its stack's containers.</summary>
    public string ShortName => Service.Length > 0 ? Service : Name;

    /// <summary>What to call it on its own.</summary>
    public string FullName => Stack.Length > 0 ? $"{Stack} / {ShortName}" : Name;
}

/// <summary>How a stack as a whole is doing, the most pressing first.</summary>
public enum StackStatus
{
    Failing,

    /// <summary>Nothing fails, and an image has an update.</summary>
    Updates,

    /// <summary>Something runs, and nothing is wrong.</summary>
    Healthy,

    /// <summary>Nothing runs, and nothing is wrong with that.</summary>
    Stopped,

    /// <summary>It has no containers; only its compose files are there.</summary>
    Down,
}

/// <summary>The containers of one compose project.</summary>
/// <param name="Name">The project, or empty for the containers without one.</param>
/// <param name="Containers">Empty for a stack that is down.</param>
/// <param name="Folder">Where its compose files are, or empty when unknown.</param>
/// <param name="IsKept">True when one of the user's <see cref="StackFolders"/> has it under this name, so it stays listed when it is down and can be brought up again as it was.</param>
public sealed record DockerStack(string Name, IReadOnlyList<DockerContainer> Containers, string Folder = "", bool IsKept = false)
{
    public bool IsDown => Containers.Count == 0;

    public int Failing => Containers.Count(c => c.Problem != ContainerProblem.None);

    public int Updates => Containers.Count(c => c.HasUpdate);

    public StackStatus Status => IsDown ? StackStatus.Down
        : Failing > 0 ? StackStatus.Failing
        : Updates > 0 ? StackStatus.Updates
        : Containers.Any(c => c.IsActive) ? StackStatus.Healthy
        : StackStatus.Stopped;
}
