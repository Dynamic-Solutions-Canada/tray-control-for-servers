namespace TrayControlForServers.Services.Docker;

/// <summary>
/// The shell scripts that carry out a <see cref="DockerAction"/>, run like those in <see cref="DockerScript"/>.
/// They pass on what Docker writes, errors included, and end with one line saying how it went.
/// </summary>
public static class DockerActionScript
{
    /// <summary>The last line of every action.</summary>
    public const string Done = "@done", Failed = "@failed", PullFailed = "@pull-failed", NoFiles = "@no-files", NoCompose = "@no-compose", OtherVariables = "@variables";

    /// <summary>Structured progress where this compose has it (since the end of 2024); others write plain lines.</summary>
    private const string FindProgress = "j=; case $(docker compose --help 2>/dev/null) in *json*) j='--progress json';; esac; ";

    /// <param name="action">One whose verb <see cref="DockerAction.Offered"/> allows, so its names are safe in a script.</param>
    public static string For(DockerAction action) => DockerScript.FindDocker + (action.Verb, action.IsWholeStack) switch
    {
        (DockerVerb.Recreate, _) => Recreate(action),
        (DockerVerb.Up, _) => Up(action),
        (DockerVerb.Down, _) => Down(action),
        (DockerVerb.Remove, _) => Remove(action.Containers[0].Name),
        (_, true) => OnStack(action),
        _ => EndWith($"docker {Word(action.Verb)} {action.Containers[0].Name} 2>&1 >/dev/null"),
    };

    private static string Word(DockerVerb verb) => verb switch
    {
        DockerVerb.Start => "start",
        DockerVerb.Stop => "stop",
        _ => "restart",
    };

    private static string EndWith(string command, string failed = Failed) => $"if {command}; then echo {Done}; else echo {failed}; fi";

    /// <summary>
    /// Compose finds a stack's containers by their labels, so this needs no files. It must not run where a
    /// compose file lies, or it would use that one. Without compose, Docker does it in no particular order.
    /// </summary>
    private static string OnStack(DockerAction action)
    {
        string verb = Word(action.Verb);
        return "cd /; " + FindProgress + "if docker compose version >/dev/null 2>&1; then "
            + EndWith($"docker compose $j -p {action.Stack} {verb} 2>&1") + "; else "
            + EndWith($"docker {verb} {string.Join(' ', action.Containers.Select(c => c.Name))} 2>&1 >/dev/null") + "; fi";
    }

    private const string NeedCompose = "docker compose version >/dev/null 2>&1 || { echo " + NoCompose + "; exit; }; ";

    /// <summary>What a plain "docker compose up -d" in the stack's folder does. The folder's own name and .env count, as they would there.</summary>
    private static string Up(DockerAction action) =>
        $"cd {DockerScript.Quote(action.Folder)} || {{ echo {NoFiles}; exit; }}; " + NeedCompose + FindProgress + EndWith("docker compose $j up -d 2>&1");

    /// <summary>
    /// By labels, like <see cref="OnStack"/>. Never with the option that deletes volumes. What "docker compose run"
    /// left behind goes too, or it would hold on to the stack's networks.
    /// </summary>
    private static string Down(DockerAction action) =>
        "cd /; " + NeedCompose + FindProgress + EndWith($"docker compose $j -p {action.Stack} down --remove-orphans 2>&1");

    /// <summary>
    /// Stopped first, so it can finish what it is doing. One that Docker removes by itself when it ends is then gone
    /// or on its way, which is no failure.
    /// </summary>
    private static string Remove(string container) =>
        EndWith($"docker stop {container} 2>&1 >/dev/null && {{ e=$(docker rm {container} 2>&1 >/dev/null) || {{ sleep 1; "
            + $"! docker inspect --type container {container} >/dev/null 2>&1; }} || {{ echo \"$e\"; false; }}; }}");

    /// <summary>
    /// The same compose files, folder and environment files the stack was last made with, read from its newest
    /// container's labels. Images are pulled first, so a failed download changes nothing.
    /// </summary>
    private static string Recreate(DockerAction action)
    {
        string services = action.IsWholeStack ? "" : string.Join(' ', action.Containers.Select(c => c.Service).Distinct());
        string filter = $"--filter label=com.docker.compose.project={action.Stack} --filter label=com.docker.compose.oneoff=False";

        // Docker's filters all have to match, so each service is asked for by itself.
        string List(string arguments) => services.Length == 0
            ? $"docker ps {arguments} {filter}"
            : $"for s in {services}; do docker ps {arguments} {filter} --filter label=com.docker.compose.service=$s; done";

        // Reads a label; empty when it isn't there.
        string label = "l() { docker inspect --type container --format \"{{with index .Config.Labels \\\"com.docker.compose.project.$1\\\"}}{{.}}{{end}}\" $id; }; ";
        string arguments =
            $"id=$({List("-aq")} | head -n 1); [ \"$id\" ] || {{ echo {NoFiles}; exit; }}; "
            + "w=$(l working_dir); f=$(l config_files); e=$(l environment_file); "
            + "a() { [ -r \"$2\" ] || { echo " + NoFiles + "; exit; }; }; "
            + $"set -f; IFS=,; set -- -p {action.Stack} --project-directory \"$w\"; "
            + "for x in $f; do a -f \"$x\"; set -- \"$@\" -f \"$x\"; done; "
            + "for x in $e; do a -e \"$x\"; set -- \"$@\" --env-file \"$x\"; done; unset IFS; "
            + "[ \"$f\" ] || { echo " + NoFiles + "; exit; }; ";

        // A variable that was set only in the shell that started the stack is blank here, and a container made
        // with a blank password or path is worse than an old one. Fine when the containers come out the same.
        string checkVariables =
            "if docker compose \"$@\" config -q 2>&1 | grep -q 'variable is not set'; then "
            + "n=$(docker compose \"$@\" config --hash '*' 2>/dev/null); "
            + "o=$(" + List("-a --format '{{.Label \"com.docker.compose.service\"}} {{.Label \"com.docker.compose.config-hash\"}}'") + " "
            + "| while read -r h; do printf '%s\\n' \"$n\" | grep -qxF \"$h\" || echo \"$h\"; done); "
            + "[ -z \"$o\" ] || { echo " + OtherVariables + "; exit; }; fi; ";

        // What compose builds itself can't be pulled; older versions leave those out without being told.
        string ignoreBuilt = "b=; case $(docker compose pull --help 2>/dev/null) in *ignore-buildable*) b=--ignore-buildable;; esac; ";
        string pull = $"docker compose $j \"$@\" pull $b {services} 2>&1";
        string up = services.Length == 0
            ? "docker compose $j \"$@\" up -d  2>&1"
            : $"docker compose $j \"$@\" up -d --no-deps {services} 2>&1 && {{ {Reconnect(filter)}; }}";
        return NeedCompose + label + arguments + FindProgress + checkVariables + ignoreBuilt
            + $"if {pull}; then {EndWith(up)}; else echo {PullFailed}; fi";
    }

    /// <summary>
    /// A container that uses another's network (<c>network_mode: service:vpn</c>) is tied to that very container, and
    /// runs on without any network once that one is replaced. Compose only sees to it when it handles the whole stack.
    /// </summary>
    /// <param name="filter">Finds the stack's containers.</param>
    private static string Reconnect(string filter) =>
        "r=$(docker inspect --type container --format '{{.HostConfig.NetworkMode}} {{index .Config.Labels \"com.docker.compose.service\"}}' "
        + $"$(docker ps -q {filter}) | while read -r m s; do case $m in container:*) "
        + "docker inspect --type container ${m#container:} >/dev/null 2>&1 || echo $s;; esac; done | sort -u); "
        + "[ -z \"$r\" ] || docker compose $j \"$@\" up -d --no-deps --force-recreate $r 2>&1";
}
