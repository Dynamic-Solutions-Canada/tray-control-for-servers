using System.Text.RegularExpressions;
using TrayControlForServers.Services.Metrics;

namespace TrayControlForServers.Services.Docker;

/// <summary>
/// What the app asks Docker on a server, as shell scripts that <see cref="Ssh.ProbeClient.RunJobAsync"/> runs beside
/// the readings. They only look: nothing is started, stopped, pulled or written (<see cref="DockerActionScript"/>
/// does that, when the user asks). Each is one line for sh, and may hold quotes, because it travels as input rather than on a command line.
/// </summary>
public static partial class DockerScript
{
    /// <summary>What <see cref="Status"/> answers, in place of a list, when there is nothing to list.</summary>
    public const string NotInstalled = "none", NoAccess = "denied", NotRunning = "down";

    /// <summary>A line of <see cref="Status"/> saying that Docker took too long to describe the images, so nothing is known about updates.</summary>
    public const string ImagesUnknown = "slow";

    /// <summary>Synology and snap put docker where a session without a login shell doesn't look.</summary>
    internal const string FindDocker = "PATH=$PATH:/usr/local/bin:/snap/bin; ";

    /// <summary>docker with a time limit where the server can set one, so a stuck Docker leaves no process behind.</summary>
    private const string Docker = "d() { if " + ProbeScript.CanLimit + "; then timeout 20 docker \"$@\"; else docker \"$@\"; fi; }; ";

    /// <summary>
    /// A container, in the order <see cref="DockerStatus.Parse"/> reads. None of these can hold the separator. Its
    /// stack's compose files follow on a line of their own, for <see cref="FindRecreatable"/>, and then their folder.
    /// </summary>
    private const string ContainerFormat =
        "c|{{.Image}}|{{.Name}}|{{.State.Status}}|{{.State.ExitCode}}|{{.RestartCount}}|{{.State.StartedAt}}"
        + "|{{if .State.Health}}{{.State.Health.Status}}{{end}}|{{.HostConfig.RestartPolicy.Name}}"
        + "|{{if .State.OOMKilled}}o{{end}}{{if .State.Error}}e{{end}}"
        + "|{{index .Config.Labels \"com.docker.compose.project\"}}|{{index .Config.Labels \"com.docker.compose.service\"}}"
        + "|{{index .Config.Labels \"com.docker.compose.oneoff\"}}|{{.Config.Image}}"
        + "{{println}}f|{{index .Config.Labels \"com.docker.compose.project\"}}|{{index .Config.Labels \"com.docker.compose.project.config_files\"}}"
        + "{{println}}w|{{index .Config.Labels \"com.docker.compose.project\"}}|{{index .Config.Labels \"com.docker.compose.project.working_dir\"}}";

    /// <summary>Names each stack whose compose files this account can read, from the "f" lines in $c.</summary>
    private const string FindRecreatable =
        "printf '%s\\n' \"$c\" | grep '^f|' | sort -u | while IFS='|' read -r t p f; do [ \"$f\" ] "
        + "&& (IFS=,; set -f; for x in $f; do [ -r \"$x\" ] || exit 1; done) && echo \"r|$p\"; done; ";

    /// <summary>
    /// An image and, on lines of their own, the registry digests it is known by. Newer Dockers leave Labels out of an
    /// image without any, and naming it directly would then fail for the whole image.
    /// </summary>
    private const string ImageFormat =
        "i|{{.Id}}|{{range $k, $v := .Config}}{{if eq $k \"Labels\"}}{{if $v}}{{index $v \"com.docker.compose.project\"}}{{end}}{{end}}{{end}}"
        + "{{range .RepoDigests}}{{println}}g|{{.}}{{end}}";

    /// <summary>
    /// Lists the compose file of each folder inside the user's stack folders ("s"), the first that compose would take,
    /// and the lines that name a stack ("n"); or a stack folder that can't be looked into ("x"). Reading those
    /// lines takes two programs per stack folder, however many stacks it holds. Each is listed under a time limit
    /// first: a share whose server is gone would hold up everything after it, and leave a process behind every time.
    /// </summary>
    /// <param name="folders">Those for which <see cref="StackFolders.Problem"/> finds nothing wrong.</param>
    private static string FindStacks(IReadOnlyList<string> folders) => folders.Count == 0 ? "k() { :; }; "
        : "l() { if " + ProbeScript.CanLimit + "; then timeout 10 ls \"$1\"; else ls \"$1\"; fi >/dev/null 2>&1; }; "
            + "k() { for r in " + string.Join(' ', folders.Select(Quote)) + "; do "
            + "l \"$r/\" && [ -x \"$r\" ] || { echo \"x|$r\"; continue; }; "
            + "for w in \"$r\"/*/; do for f in compose.yaml compose.yml docker-compose.yml docker-compose.yaml; do "
            + "[ -r \"$w$f\" ] && { echo \"s|$w$f\"; break; }; done; done; "
            + "grep -sE '^(name:|COMPOSE_PROJECT_NAME=)' /dev/null \"$r\"/*/compose.y*ml \"$r\"/*/docker-compose.y*ml \"$r\"/*/.env | sed 's/^/n|/'; done; }; ";

    /// <summary>A path as one word of a script. One that starts with ~ is in the account's home folder.</summary>
    internal static string Quote(string path) => path.StartsWith("~/", StringComparison.Ordinal)
        ? "\"$HOME\"" + Quote(path[1..])
        : "'" + path.Replace("'", "'\\''") + "'";

    /// <summary>Every container, the images they were made from, and the stacks in the user's stack folders.</summary>
    public static string Status(IReadOnlyList<string> stackFolders) => FindStacks(stackFolders)
        + FindDocker + "command -v docker >/dev/null || { echo " + NotInstalled + "; exit; }; " + Docker
        + "if ! ids=$(d ps -aq --no-trunc 2>&1); then case $ids in *denied*) echo " + NoAccess + ";; *) echo " + NotRunning + ";; esac; exit; fi; "

        // A warning in the same output must not be taken for a container.
        + "ids=$(printf '%s\\n' \"$ids\" | grep '^[0-9a-f]*$'); [ \"$ids\" ] || { echo \"now|$(date +%s)\"; k; exit; }; "

        // Containers without a description mean that Docker ran out of time, not that there are none.
        + "c=$(d inspect --type container --format '" + ContainerFormat + "' $ids); [ \"$c\" ] || { echo " + NotRunning + "; exit; }; "
        + "echo \"now|$(date +%s)\"; printf '%s\\n' \"$c\" | grep '^c|'; printf '%s\\n' \"$c\" | grep '^w|' | sort -u; k; " + FindRecreatable
        + "d image inspect --format '" + ImageFormat + "' $(printf '%s\\n' \"$c\" | grep '^c|' | cut -d'|' -f2 | sort -u); [ $? != 124 ] || echo " + ImagesUnknown;

    /// <summary>
    /// Asks an image's registry which build its tag stands for now. Docker's own service is asked first: that
    /// costs a registry next to nothing, but it can't use the account's registry logins. The buildx command can,
    /// but it reads every platform's build, about ten of the 100 or so downloads Docker Hub allows, so it
    /// is only for other registries.
    /// </summary>
    /// <param name="image">An image name for which <see cref="CanCheck"/> is true.</param>
    public static string RemoteDigest(string image)
    {
        string engine =
            FindDocker + "s=${DOCKER_HOST#unix://}; "
            + "r=$(curl -s --max-time 25 --unix-socket \"${s:-/var/run/docker.sock}\" http://localhost/distribution/" + image + "/json "
            + "| grep -o 'sha256:[0-9a-f]*' | head -n 1); ";
        string buildx = Docker + "[ \"$r\" ] || r=$(d buildx imagetools inspect " + image + " --format '{{.Manifest.Digest}}'); ";
        return engine + (IsOnDockerHub(image) ? "" : buildx) + "echo \"$r\"";
    }

    /// <summary>
    /// True for an image named by a tag. One pinned to a digest never changes. Anything but the usual characters
    /// is refused too, because the name becomes part of a script.
    /// </summary>
    public static bool CanCheck(string image) => ImageName().IsMatch(image) && !image.StartsWith("sha256:", StringComparison.Ordinal);

    /// <summary>A name's first part is a registry only when it looks like an address.</summary>
    private static bool IsOnDockerHub(string image)
    {
        int slash = image.IndexOf('/');
        string first = slash < 0 ? "" : image[..slash];
        return first is "docker.io" or "index.docker.io" || (first != "localhost" && first.IndexOfAny(['.', ':']) < 0);
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._/:-]*\z")]
    private static partial Regex ImageName();
}
