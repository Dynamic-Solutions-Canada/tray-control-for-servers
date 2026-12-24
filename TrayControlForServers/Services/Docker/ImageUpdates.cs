namespace TrayControlForServers.Services.Docker;

/// <summary>
/// What registries last said about a server's images. Kept while the app runs, also when the connection is lost,
/// so a server that keeps reconnecting isn't checked each time.
/// </summary>
public sealed class ImageUpdates
{
    /// <summary>An image is checked again after this long.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromDays(1);

    private readonly Dictionary<string, (string? Digest, DateTimeOffset? At)> _checks = new(StringComparer.Ordinal);

    /// <summary>True while registries are being asked.</summary>
    public bool IsChecking { get; set; }

    /// <summary>When the last check ended, or null before the first one.</summary>
    public DateTimeOffset? CheckedAt { get; private set; }

    /// <summary>The digest an image's tag stands for in its registry, or null when that isn't known.</summary>
    public string? DigestOf(string image) => _checks.GetValueOrDefault(image).Digest;

    /// <summary>The next of these images to check, or null when all were checked lately.</summary>
    public string? NextDue(IEnumerable<string> images, DateTimeOffset now) =>
        images.FirstOrDefault(image => DockerScript.CanCheck(image) && (_checks.GetValueOrDefault(image).At is not { } at || now - at >= CheckEvery));

    /// <param name="digest">What the registry said, or null when it couldn't; an earlier answer is then kept.</param>
    public void Add(string image, string? digest, DateTimeOffset now)
    {
        _checks[image] = (digest ?? DigestOf(image), now);
        CheckedAt = now;
    }

    /// <summary>Drop what is known about some images, so that nothing is claimed about them until they are checked again.</summary>
    public void Forget(IEnumerable<string> images)
    {
        foreach (string image in images)
        {
            _checks.Remove(image);
        }
    }

    /// <summary>Make every image due again, for a user who wants to know now.</summary>
    public void CheckAgain()
    {
        foreach (string image in _checks.Keys.ToList())
        {
            _checks[image] = (_checks[image].Digest, null);
        }
    }
}
