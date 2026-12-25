using System.Globalization;

namespace TrayControlForServers.Services.Docker;

/// <summary>Whether a server's containers can be seen.</summary>
public enum DockerAccess
{
    /// <summary>They can.</summary>
    Available,

    /// <summary>The account isn't allowed to use Docker.</summary>
    Denied,

    /// <summary>Docker is installed but doesn't answer.</summary>
    NotRunning,
}

/// <summary>A server's containers at one moment. Never changed, only replaced.</summary>
public sealed class DockerStatus
{
    /// <summary>
    /// How long a container that was started again must run before it counts as well. Docker waits at most a
    /// minute between attempts, so a container that keeps failing stays a problem throughout.
    /// </summary>
    private static readonly TimeSpan SettledAfter = TimeSpan.FromMinutes(2);

    /// <param name="folders">Where the stacks with containers are, by project.</param>
    /// <param name="found">The stacks in the user's stack folders, down or not.</param>
    private DockerStatus(DockerAccess access, IReadOnlyList<DockerContainer> containers, IReadOnlyDictionary<string, string>? folders = null, IReadOnlyList<FoundStack>? found = null)
    {
        Access = access;
        Containers = containers;
        found ??= [];

        // By name, however its folder was reached. One that was started under another name than its folder gives it isn't
        // kept: "up" there would make a new stack, with volumes of its own.
        var kept = found.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var present = containers.GroupBy(c => c.Stack)
            .Select(g => (g.Key, Folder: folders?.GetValueOrDefault(g.Key) ?? "", Containers: g.OrderByDescending(Urgency).ThenBy(c => c.ShortName, StringComparer.OrdinalIgnoreCase)))
            .Select(s => new DockerStack(s.Key, [.. s.Containers], s.Folder, kept.Contains(s.Key)))
            .ToList();

        // By folder and by name: a stack can have been started under another name, or its folder be reached by another path.
        var down = found.Where(f => !present.Exists(s => s.Folder == f.Folder || s.Name == f.Name))
            .DistinctBy(f => f.Name)
            .Select(f => new DockerStack(f.Name, [], f.Folder, IsKept: true));
        Stacks = [.. present.Concat(down)
            .OrderByDescending(s => s.Containers.Select(Urgency).DefaultIfEmpty(-1).Max())
            .ThenBy(s => s.Name.Length == 0)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public DockerAccess Access { get; }

    public IReadOnlyList<DockerContainer> Containers { get; }

    /// <summary>The containers by compose project, problems first, then updates, and last the stacks that are down.</summary>
    public IReadOnlyList<DockerStack> Stacks { get; }

    /// <summary>The stack a container is in, or null when it is gone.</summary>
    public DockerStack? StackOf(DockerContainer container) => Stacks.FirstOrDefault(s => s.Name == container.Stack);

    /// <summary>True when there is enough to search and filter.</summary>
    public bool HasSeveral => Containers.Count > 1 || Stacks.Count > 1;

    /// <summary>The user's stack folders that aren't there or that this account can't look into.</summary>
    public IReadOnlyList<string> MissingFolders { get; private init; } = [];

    public IEnumerable<DockerContainer> Failing => Stacks.SelectMany(s => s.Containers).Where(c => c.Problem != ContainerProblem.None);

    public int Updates => Containers.Count(c => c.HasUpdate);

    /// <summary>The state for a Docker that doesn't answer in time.</summary>
    public static DockerStatus Silent { get; } = new(DockerAccess.NotRunning, []);

    /// <summary>Read the answer to <see cref="DockerScript.Status"/>. Null when the server has no Docker.</summary>
    /// <param name="remoteDigest">The digest an image's tag stands for in its registry, or null when unknown.</param>
    public static DockerStatus? Parse(IReadOnlyList<string> lines, Func<string, string?> remoteDigest)
    {
        switch (lines.FirstOrDefault())
        {
            case DockerScript.NotInstalled:
                return null;
            case DockerScript.NoAccess:
                return new DockerStatus(DockerAccess.Denied, []);
            case { } first when first.StartsWith("now|", StringComparison.Ordinal):
                break;
            default:
                return Silent;
        }

        var now = long.TryParse(lines[0][4..], NumberStyles.None, CultureInfo.InvariantCulture, out long seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : DateTimeOffset.UtcNow;
        var images = ReadImages(lines);
        var digestOf = lines.Contains(DockerScript.ImagesUnknown) ? _ => null : remoteDigest;
        var recreatable = lines.Where(l => l.StartsWith("r|", StringComparison.Ordinal)).Select(l => l[2..]).ToHashSet(StringComparer.Ordinal);
        return new DockerStatus(DockerAccess.Available,
            [.. lines.Select(l => l.Split('|')).Where(f => f is ["c", ..] && f.Length == 14).Select(f => ReadContainer(f, now, images, recreatable, digestOf))],
            ReadWorkingFolders(lines), FoundStack.Read(lines))
        {
            MissingFolders = [.. lines.Where(l => l.StartsWith("x|", StringComparison.Ordinal)).Select(l => l[2..])],
        };
    }

    /// <summary>True when showing the other one would change nothing.</summary>
    public static bool Same(DockerStatus? a, DockerStatus? b) =>
        ReferenceEquals(a, b) || (a != null && b != null && a.Access == b.Access && a.Containers.SequenceEqual(b.Containers)
            && a.MissingFolders.SequenceEqual(b.MissingFolders)
            && a.Stacks.Select(s => (s.Name, s.Folder, s.IsKept)).SequenceEqual(b.Stacks.Select(s => (s.Name, s.Folder, s.IsKept))));

    // ── Stacks ──────────────────────────────────────────────────────────
    /// <summary>The folder each project was last started from.</summary>
    private static Dictionary<string, string> ReadWorkingFolders(IEnumerable<string> lines)
    {
        var folders = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in lines)
        {
            if (line.Split('|', 3) is ["w", { Length: > 0 } project, var folder])
            {
                folders.TryAdd(project, Value(folder));
            }
        }

        return folders;
    }

    // ── Containers ──────────────────────────────────────────────────────
    /// <param name="recreatable">The compose projects whose files can be read.</param>
    private static DockerContainer ReadContainer(string[] fields, DateTimeOffset now, Dictionary<string, LocalImage> images, HashSet<string> recreatable, Func<string, string?> remoteDigest)
    {
        string state = fields[3], health = fields[7], stack = Value(fields[10]), image = fields[13];
        int.TryParse(fields[4], out int exitCode);
        int.TryParse(fields[5], out int restarts);
        bool settled = !DateTimeOffset.TryParse(fields[6], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var started) || now - started > SettledAfter;

        // "docker compose run" leaves one-time containers behind; they aren't part of the stack.
        bool isOneTime = string.Equals(fields[12], "True", StringComparison.OrdinalIgnoreCase);
        var problem = ProblemOf(state, health, exitCode, restarts, settled, policy: fields[8], flags: fields[9], isExpected: stack.Length > 0 && !isOneTime);
        return new DockerContainer(fields[2].TrimStart('/'), stack, Value(fields[11]), image, state, health, exitCode, restarts, problem,
            HasUpdate(fields[1], images, remoteDigest(image)), !isOneTime && recreatable.Contains(stack));
    }

    /// <param name="settled">True when it has run long enough since it was last started.</param>
    /// <param name="policy">When Docker starts it again: "no", "on-failure", "always" or "unless-stopped".</param>
    /// <param name="flags">"o" when it ran out of memory, "e" when Docker couldn't start it.</param>
    /// <param name="isExpected">True for a compose service, which is meant to stay.</param>
    private static ContainerProblem ProblemOf(string state, string health, int exitCode, int restarts, bool settled, string policy, string flags, bool isExpected)
    {
        if (state == "restarting" || (state == "running" && restarts > 0 && !settled))
        {
            return ContainerProblem.Restarting;
        }

        if (state == "running")
        {
            return health == "unhealthy" ? ContainerProblem.Unhealthy : ContainerProblem.None;
        }

        if (state == "dead")
        {
            return ContainerProblem.Failed;
        }

        // An old "docker run" that ended badly is history, not something that should be running.
        bool restartsItself = policy is not ("" or "no");
        if (state is not ("exited" or "created") || !(isExpected || restartsItself))
        {
            return ContainerProblem.None;
        }

        if (flags.Contains('o'))
        {
            return ContainerProblem.OutOfMemory;
        }

        if (flags.Contains('e'))
        {
            return ContainerProblem.Failed;
        }

        // Docker would have started these again, so somebody stopped them, whatever code they ended with. The
        // codes are what a program ends with when it is told to stop.
        bool wasStopped = policy is "always" or "unless-stopped" || exitCode is 0 or 130 or 137 or 143;
        return state == "exited" && !wasStopped ? ContainerProblem.Failed : ContainerProblem.None;
    }

    private static int Urgency(DockerContainer container) => container.Problem != ContainerProblem.None ? 2 : container.HasUpdate ? 1 : 0;

    // ── Images ──────────────────────────────────────────────────────────
    /// <param name="IsBuiltHere">True when compose built it, so no registry has another build.</param>
    /// <param name="Digests">What registries call it; empty for one that never came from a registry.</param>
    private sealed record LocalImage(bool IsBuiltHere, List<string> Digests);

    private static Dictionary<string, LocalImage> ReadImages(IEnumerable<string> lines)
    {
        var images = new Dictionary<string, LocalImage>(StringComparer.Ordinal);
        LocalImage? current = null;
        foreach (string line in lines)
        {
            if (line.Split('|') is ["i", var id, var project])
            {
                images[id] = current = new LocalImage(Value(project).Length > 0, []);
            }
            else if (line.StartsWith("g|", StringComparison.Ordinal))
            {
                current?.Digests.Add(line[(line.IndexOf('@') + 1)..]);
            }
        }

        return images;
    }

    /// <summary>
    /// Compared with the image the container runs, not with the newest one on the server: after a pull the
    /// container still needs to be made again.
    /// </summary>
    private static bool HasUpdate(string imageId, Dictionary<string, LocalImage> images, string? remote)
    {
        if (remote == null || remote == imageId)
        {
            return false;
        }

        // An image that was replaced can be gone while its container still runs.
        return !images.TryGetValue(imageId, out var image)
            || (!image.IsBuiltHere && image.Digests.Count > 0 && !image.Digests.Contains(remote));
    }

    /// <summary>A label, where Docker writes "&lt;no value&gt;" for one that isn't there.</summary>
    private static string Value(string field) => field == "<no value>" ? "" : field;
}
