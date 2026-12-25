// Portable harness for what the app asks Docker and how it judges the answers. The last scenario runs the real
// scripts with this machine's shells, against pretend docker and curl programs.
using System.Diagnostics;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Metrics;
using static TrayControlForServers.Tests.Harness;

if (args is ["--dump", .. var folders])
{
    // What the app sends, for trying it on a machine with a real Docker.
    Console.WriteLine(ProbeScript.Command);
    Console.WriteLine(ProbeScript.Job(1, DockerScript.Status(StackFolders.Split(folders.FirstOrDefault()))));
    Console.WriteLine(ProbeScript.Job(2, DockerScript.RemoteDigest("mariadb:latest")));
    return 0;
}

if (args is ["--dump-action", var verb, var project, .. var one])
{
    // One action on a stack, or on some of its services, for trying it on a throwaway stack.
    static DockerContainer Target(string project, string service) =>
        new($"{project}-{service}-1", project, service, "", "running", "", 0, 0, ContainerProblem.None, false, true);
    DockerContainer[] targets = one.Length == 0 ? [Target(project, "")] : [.. one.Select(service => Target(project, service))];
    Console.WriteLine(ProbeScript.Job(1, DockerActionScript.For(new DockerAction(Enum.Parse<DockerVerb>(verb), project, targets, one.Length == 0, Directory.GetCurrentDirectory()))));
    return 0;
}

const string Old = "sha256:aaaa", New = "sha256:bbbb";

return Run(
    ("a server without Docker, without access or with a stopped Docker is told apart", Sync(Access)),
    ("a healthy stack has no problems", Sync(Healthy)),
    ("restarting, unhealthy, failed and out of memory are problems", Sync(Problems)),
    ("what the user stopped, finished jobs and old one-time runs are not", Sync(NotProblems)),
    ("stacks come problems first, then updates, then by name", Sync(Order)),
    ("stacks are found by stack, container and image, filtered, and sorted", Sync(Filters)),
    ("a stack that is down is found in the user's stack folders, once and under compose's name", Sync(DownStacks)),
    ("stack folders are full paths, separated by commas", Sync(FolderNames)),
    ("an update is another build than the container runs, even after a pull", Sync(Updates)),
    ("only tagged images with ordinary names are checked", Sync(Checkable)),
    ("an image is checked once a day, and a failed check keeps the last answer", Sync(Daily)),
    ("the same containers count as no change", Sync(Sameness)),
    ("only what makes sense is offered, and never for unusual names", Sync(Offers)),
    ("several updates are one action per stack, of what can be updated", Sync(SeveralUpdates)),
    ("a pull's progress only grows, per image", Sync(PullProgress)),
    ("containers, warnings, errors and plain lines are followed too", Sync(OtherProgress)),
    ("every way an action can end is told apart", Sync(Endings)),
    ("the real action scripts do what was asked, with the stack's own files", RealActions),
    ("an action goes on when the connection breaks", ActionOutlivesConnection),
    ("the real scripts run in sh, dash and bash beside the readings", RealScripts));

// ── Helpers ─────────────────────────────────────────────────────────────
static string Line(string name = "web-1", string state = "running", int exit = 0, int restarts = 0, int startedAgo = 9999, string health = "",
    string policy = "unless-stopped", string flags = "", string stack = "site", string oneOff = "False", string image = "nginx:1", string id = Old) =>
    $"c|{id}|/{name}|{state}|{exit}|{restarts}|{DateTimeOffset.FromUnixTimeSeconds(100_000 - startedAgo):yyyy-MM-ddTHH:mm:ss}.876800374Z|{health}|{policy}|{flags}|{stack}|{name}|{oneOff}|{image}";

static DockerStatus Parse(params string[] lines) => DockerStatus.Parse(["now|100000", .. lines], _ => null)!;

static ContainerProblem Problem(string line) => Parse(line).Containers.Single().Problem;

// ── Scenarios ───────────────────────────────────────────────────────────
static void Access()
{
    Equal(null, DockerStatus.Parse(["none"], _ => null), "no Docker");
    Equal(DockerAccess.Denied, DockerStatus.Parse(["denied"], _ => null)!.Access, "no access");
    Equal(DockerAccess.NotRunning, DockerStatus.Parse(["down"], _ => null)!.Access, "stopped");
    Equal(DockerAccess.NotRunning, DockerStatus.Parse([], _ => null)!.Access, "no answer");
    var empty = Parse();
    Check(empty.Access == DockerAccess.Available && empty.Stacks.Count == 0, "no containers");
}

static void Healthy()
{
    var status = Parse(Line("db", health: "healthy"), Line("web"), Line("other", stack: "<no value>"));
    Equal(0, status.Failing.Count(), "failing");
    Equal("site:db,web|:other", string.Join('|', status.Stacks.Select(s => s.Name + ":" + string.Join(',', s.Containers.Select(c => c.ShortName)))), "stacks");
    Equal("site / db", status.Stacks[0].Containers[0].FullName, "name");
}

static void Problems()
{
    Equal(ContainerProblem.Restarting, Problem(Line(state: "restarting", restarts: 14)), "between attempts");
    Equal(ContainerProblem.Restarting, Problem(Line(restarts: 14, startedAgo: 30)), "during an attempt");
    Equal(ContainerProblem.Unhealthy, Problem(Line(health: "unhealthy")), "failing its health check");
    Equal(ContainerProblem.Failed, Problem(Line(state: "exited", exit: 1, policy: "no")), "a service that ended with an error");
    Equal(ContainerProblem.Failed, Problem(Line(state: "exited", exit: 1, policy: "on-failure", stack: "")), "given up on, outside a stack");
    Equal(ContainerProblem.Failed, Problem(Line(state: "created", exit: 128, flags: "e")), "couldn't start, such as a port in use");
    Equal(ContainerProblem.OutOfMemory, Problem(Line(state: "exited", exit: 137, flags: "o", policy: "no")), "out of memory");
    Equal(ContainerProblem.Failed, Problem(Line(state: "dead")), "dead");
}

static void NotProblems()
{
    Equal(ContainerProblem.None, Problem(Line(restarts: 2, startedAgo: 3600)), "recovered an hour ago");
    Equal(ContainerProblem.None, Problem(Line(startedAgo: 5)), "just started by the user");
    Equal(ContainerProblem.None, Problem(Line(health: "starting", startedAgo: 5)), "still starting");
    Equal(ContainerProblem.None, Problem(Line(state: "exited", exit: 0, policy: "no")), "a finished job");
    Equal(ContainerProblem.None, Problem(Line(state: "exited", exit: 137, policy: "no")), "stopped");
    Equal(ContainerProblem.None, Problem(Line(state: "exited", exit: 1)), "stopped, whatever its code: Docker would have restarted it");
    Equal(ContainerProblem.None, Problem(Line(state: "exited", exit: 1, policy: "no", stack: "")), "an old docker run");
    Equal(ContainerProblem.None, Problem(Line(state: "exited", exit: 1, policy: "no", oneOff: "True")), "an old compose run");
    Equal(ContainerProblem.None, Problem(Line(state: "created")), "never started");
    Equal(ContainerProblem.None, Problem(Line(state: "paused")), "paused");
}

static void Order()
{
    var status = DockerStatus.Parse(["now|100000", Line("a", stack: "alpha"), Line("b", stack: "beta", image: "new:1"), Line("c", stack: "gamma"),
        Line("d", stack: "gamma", health: "unhealthy"), Line("e", stack: ""), $"i|{Old}|", $"g|new@{Old}"], image => image == "new:1" ? New : null)!;
    Equal("gamma,beta,alpha,", string.Join(',', status.Stacks.Select(s => s.Name)), "stacks");
    Equal("d,c", string.Join(',', status.Stacks[0].Containers.Select(c => c.ShortName)), "containers");
    Equal((1, 0, 1), (status.Stacks[0].Failing, status.Stacks[0].Updates, status.Updates), "counts");
}

static void Filters()
{
    var stacks = DockerStatus.Parse(["now|100000", Line("web", stack: "beta", image: "nginx:1"), Line("db", stack: "beta", image: "postgres:18", health: "unhealthy"),
        Line("app", stack: "Alpha", image: "new:1"), Line("job", stack: "Alpha", image: "new:1"), Line("cache", stack: "gamma", image: "redis:8", state: "exited"),
        Line("old-nginx", stack: ""), Line("tool", stack: "", image: "new:1"), $"i|{Old}|", $"g|new@{Old}"], image => image == "new:1" ? New : null)!.Stacks;
    string Shown(string text = "", StackShow show = StackShow.All, StackSort sort = StackSort.Name, string busy = "none") =>
        string.Join(' ', new StackFilter(text, show).Apply(stacks, sort, name => name == busy).Select(s => $"{s.Name}:{s.Containers.Count}"));

    Equal("beta:2 Alpha:2 :2 gamma:1", Shown(sort: StackSort.Status), "by status");
    Equal("Failing Updates Updates Stopped", string.Join(' ', StackFilter.None.Apply(stacks, StackSort.Status, _ => false).Select(s => s.Status)), "the groups");
    Equal(StackStatus.Healthy, Parse(Line("a"), Line("b", state: "exited")).Stacks[0].Status, "one of two runs, and nothing is wrong");
    Equal("Alpha:2 beta:2 gamma:1 :2", Shown(), "by name, those without a stack last");
    Equal("Alpha:2 :2 beta:2 gamma:1", Shown(sort: StackSort.Updates), "most updates");
    Equal("Alpha:2", Shown("alph"), "a stack's name, in any case");
    Equal("beta:2 :1", Shown("NGINX"), "a container or image; a stack stays whole");
    Equal("beta:2", Shown(show: StackShow.Failing), "failing");
    Equal("Alpha:2 :1", Shown(show: StackShow.Updates), "with updates");
    Equal("gamma:1", Shown(show: StackShow.Stopped), "stopped");
    Equal("", Shown("web", StackShow.Failing), "both must fit the same container");
    Equal("gamma:1", Shown("web", StackShow.Failing, busy: "gamma"), "one with an action stays");
    var search = new StackFilter("web", StackShow.All);
    Check(search.IsInside(stacks[0]) && !new StackFilter("bet", StackShow.All).IsInside(stacks[0]) && !StackFilter.None.IsInside(stacks[0]), "opened for a match inside");
}

static void DownStacks()
{
    string[] found = ["w|site|/servers/site", "w|media|/servers/films", "s|/servers/site/compose.yaml", "s|/servers/films/compose.yml", "s|/servers/My Shop/compose.yaml",
        "s|/servers/a/docker-compose.yml", "s|/servers/b/compose.yaml", "s|/servers/c/compose.yaml", "s|/other/c/compose.yaml", "s|/servers/%/compose.yaml",
        "n|/servers/a/docker-compose.yml:name: \"alpha\"  # its name", "n|/servers/a/compose.yml:name: unused", "n|/servers/b/compose.yaml:name: ${NAME}",
        "n|/servers/c/compose.yaml:name: lost", "n|/servers/c/.env:COMPOSE_PROJECT_NAME=gamma"];
    var status = Parse([Line("web"), Line("tv", stack: "media"), Line("tool", stack: ""), .. found]);
    Equal("media site  alpha b c gamma myshop", string.Join(' ', status.Stacks.Select(s => s.Name)), "names, those that are down last");
    Equal("alpha b c gamma myshop", string.Join(' ', status.Stacks.Where(s => s.IsDown).Select(s => s.Name)), "down");
    Equal("/servers/My Shop", status.Stacks[^1].Folder, "its folder");
    Check(status.Stacks[0] is { IsKept: false, Folder: "/servers/films" }, "a stack that runs under another name than its folder's isn't down as well, nor promised to come back as it was");
    Check(status.Stacks[1].IsKept, "one that does is kept");
    Check(Parse([Line("web"), "w|site|/mnt/data/servers/site", "s|/servers/site/compose.yaml"]).Stacks.Single().IsKept, "also when its folder was reached by another path");
    Equal(StackStatus.Down, status.Stacks[^1].Status, "its status");
    Equal("Up", string.Join(',', DockerAction.Offered(status.Stacks[^1], [])), "offered");
    Equal(0, status.Failing.Count() + status.Updates, "nothing about it needs the user");
    Check(!Parse(Line("web"), "w|site|/srv/site").Stacks[0].IsKept, "one outside the stack folders isn't kept");

    string Shown(string text, StackShow show) => string.Join(' ', new StackFilter(text, show).Apply(status.Stacks, StackSort.Name, _ => false).Select(s => s.Name));
    Equal("gamma", Shown("gam", StackShow.All), "found by name");
    Equal("alpha b c gamma myshop", Shown("", StackShow.Stopped), "stopped includes down");
    Equal("", Shown("", StackShow.Updates), "but has no updates");

    var empty = Parse(["s|/servers/a/compose.yaml", "x|/nowhere"]);
    Equal(("a", "/nowhere"), (empty.Stacks.Single().Name, empty.MissingFolders.Single()), "without any container");
    Check(!DockerStatus.Same(empty, Parse("x|/nowhere")) && !DockerStatus.Same(empty, Parse("s|/servers/a/compose.yaml")), "a change shows");
    Check(DockerStatus.Same(empty, Parse(["s|/servers/a/compose.yaml", "x|/nowhere"])), "no change");

    var last = DockerAction.OnContainer(DockerVerb.Remove, status.Stacks[0].Containers[0], status.Stacks[0]);
    Check(last is { EmptiesStack: true, Folder: "/servers/films", NeedsConfirmation: true }, "removing a stack's only container takes the stack down");
}

static void FolderNames()
{
    Equal("/servers|~/my stacks", string.Join('|', StackFolders.Split(" /servers/, ~/my stacks ,,/servers")), "split");
    Equal(null, StackFolders.Problem(null) ?? StackFolders.Problem("") ?? StackFolders.Problem("/servers, ~/it's"), "accepted");
    Check(new[] { "servers", "/", "~", "~user/x", "/a\nb", "/a, b" }.All(f => StackFolders.Problem(f) != null), "refused");
}

static void Updates()
{
    static bool HasUpdate(string? remote, params string[] images) =>
        DockerStatus.Parse(["now|100000", Line(), .. images], _ => remote)!.Containers.Single().HasUpdate;

    Check(HasUpdate(New, $"i|{Old}|", $"g|nginx@{Old}"), "another build");
    Check(!HasUpdate(Old, $"i|{Old}|", $"g|nginx@{Old}"), "the same build");
    Check(!HasUpdate(New, $"i|{Old}|", "g|nginx@sha256:cccc", $"g|nginx@{New}"), "the same build under one of its digests");
    Check(!HasUpdate(null, $"i|{Old}|", $"g|nginx@{Old}"), "an unknown registry answer");
    Check(!HasUpdate(New, $"i|{Old}|site", $"g|site-web@{Old}"), "built here by compose");
    Check(!HasUpdate(New, $"i|{Old}|<no value>"), "never came from a registry");
    Check(HasUpdate(New), "its image was replaced and is gone");
    Check(!HasUpdate(New, "slow"), "Docker took too long to say");
}

static void Checkable()
{
    foreach (string image in new[] { "nginx", "nginx:1.29", "ghcr.io/a/b_c:v1", "localhost:5000/x" })
    {
        Check(DockerScript.CanCheck(image), image);
    }

    foreach (string image in new[] { "", Old, "nginx@sha256:aaaa", "a b", "a;reboot", "$(reboot)", "-x", "a\nb", "a\n" })
    {
        Check(!DockerScript.CanCheck(image), "not " + image);
    }

    foreach (string image in new[] { "nginx", "library/nginx:1", "docker.io/library/nginx" })
    {
        Check(!DockerScript.RemoteDigest(image).Contains("buildx"), image + " never uses up Docker Hub's allowance");
    }

    Check(DockerScript.RemoteDigest("ghcr.io/a/b").Contains("buildx") && DockerScript.RemoteDigest("localhost:5000/x").Contains("buildx"), "other registries");
}

static void Daily()
{
    var updates = new ImageUpdates();
    var now = DateTimeOffset.UnixEpoch;
    string[] images = ["nginx@sha256:aaaa", "a", "b"];
    Equal("a", updates.NextDue(images, now), "first");
    updates.Add("a", New, now);
    Equal("b", updates.NextDue(images, now), "then the other");
    updates.Add("b", null, now);
    Equal(null, updates.NextDue(images, now.AddHours(23)), "nothing for a day, also after a failure");
    Equal("a", updates.NextDue(images, now.AddHours(24)), "the next day");
    updates.Add("a", null, now.AddHours(24));
    Equal(New, updates.DigestOf("a"), "the last answer");
    updates.CheckAgain();
    Equal("a", updates.NextDue(images, now.AddHours(24)), "on request");
    updates.Add("a", New, now.AddHours(24));
    updates.Forget(["a"]);
    Equal(null, updates.DigestOf("a"), "nothing is claimed about an image that was just pulled");
    Equal("a", updates.NextDue(images, now.AddHours(24)), "and it is checked again");
}

static void Sameness()
{
    Check(DockerStatus.Same(Parse(Line()), Parse(Line(startedAgo: 9998))), "time passing");
    Check(!DockerStatus.Same(Parse(Line()), Parse(Line(health: "healthy"))), "another state");
    Check(!DockerStatus.Same(Parse(Line()), null), "gone");
}

static void Offers()
{
    static string Of(params string[] lines)
    {
        var stack = Parse(lines).Stacks.Single();
        return string.Join(',', DockerAction.Offered(stack.Name.Length > 0 ? stack : null, stack.Containers));
    }

    Equal("Stop,Restart,Recreate,Down", Of(Line(), "r|site"), "running");
    Equal("Start,Recreate,Down", Of(Line(state: "exited"), "r|site"), "stopped");
    Equal("Start,Stop,Restart,Recreate,Down", Of(Line("a"), Line("b", state: "exited"), "r|site"), "some of both");
    Equal("Stop,Restart,Down", Of(Line(state: "restarting"), "r|other"), "between attempts, without its compose files");
    Equal("Stop,Restart,Remove", Of(Line(stack: "")), "made with docker run");
    Equal("Stop,Restart,Down", Of(Line(oneOff: "True"), "r|site"), "a one-time run is never made again");
    Equal("", Of(Line("a;reboot")), "an unusual container name");
    Equal("", Of(Line(stack: "a$(reboot)")), "an unusual stack name");
    var odd = Parse(Line(stack: "a b"), "r|a b").Containers;
    Equal("Stop,Restart,Remove", string.Join(',', DockerAction.Offered(null, odd)), "one container of an unusual stack");
}

static void SeveralUpdates()
{
    var status = DockerStatus.Parse(["now|100000", Line("vpn", stack: "media", image: "new:1"), Line("db", stack: "media"), Line("app", stack: "media", image: "new:1"),
        Line("web", stack: "site", image: "new:1"), Line("lost", stack: "gone", image: "new:1"), Line("tool", stack: "", image: "new:1"),
        $"i|{Old}|", $"g|new@{Old}", "r|media", "r|site"], image => image == "new:1" ? New : null)!;
    var actions = DockerAction.Updates(status.Containers.Where(DockerAction.CanUpdate).OrderBy(c => c.Stack));
    Equal("media:2 site:1", string.Join(' ', actions.Select(a => $"{a.Stack}:{a.Containers.Count}")), "with compose files, and an update");
    Check(actions.All(a => a is { Verb: DockerVerb.Recreate, IsWholeStack: false }), "only the picked containers");
}

static DockerOperation Operation(params string[] lines)
{
    var operation = new DockerOperation(DockerAction.OnStack(DockerVerb.Recreate, Parse(Line(), "r|site").Stacks[0]));
    Array.ForEach(lines, operation.Add);
    operation.Refresh();
    return operation;
}

static void PullProgress()
{
    static string Layer(string id, string text, int current = 0, int total = 0) =>
        $$"""{"id":"{{id}}","parent_id":"Image nginx:1","status":"Working","text":"{{text}}","current":{{current}},"total":{{total}}}""";

    var operation = Operation("""{"id":"Image nginx:1","status":"Working","text":"Pulling"}""");
    var image = operation.Steps.Single();
    Check(image is { Name: "nginx:1", IsImage: true, Phase: StepPhase.Downloading, Percent: null }, "just started");

    double last = 0;
    foreach (string line in new[]
    {
        Layer("a", "Pulling fs layer"), Layer("b", "Already exists"), Layer("a", "Downloading", 50, 100), Layer("a", "Extracting", 1),
        Layer("a", "Downloading", 60, 100), Layer("a", "Download complete"), Layer("a", "Extracting", 50, 100), Layer("a", "Pull complete"),
    })
    {
        operation.Add(line);
        operation.Refresh();
        Check(image.Percent >= last, $"never goes back: {line}");
        last = image.Percent!.Value;
    }

    Equal((100.0, 60.0, StepPhase.Extracting), (last, image.DownloadedBytes, image.Phase), "all layers in place");
    operation.Add("""{"id":"Image nginx:1","status":"Done","text":"Pulled"}""");
    operation.Refresh();
    Equal(StepPhase.Done, image.Phase, "pulled");
    Equal(100.0, Operation("""{"id":"Image x","status":"Done","text":"Pulled"}""").Steps[0].Percent, "one that was up to date");
}

static void OtherProgress()
{
    var operation = Operation(
        """{"level":"warning","msg":"The \"X\" variable is not set."}""", """{"level":"warning","msg":"The \"X\" variable is not set."}""",
        """{"id":"Container site-web-1","status":"Working","text":"Recreate"}""", """{"id":"Network site_default","status":"Done","text":"Created"}""",
        """{"error":true,"message":"no such service: x"}""", " Container old  Stopping", "", "{broken", """{"id":5}""");
    Equal("site-web-1 Creating,Network site_default Done", string.Join(',', operation.Steps.Select(s => $"{s.Name} {s.Phase}")), "steps");
    Equal("The \"X\" variable is not set.|no such service: x|Container old  Stopping|{broken", string.Join('|', operation.Messages), "messages");
    operation.Add("""{"id":"Container site-web-1","status":"Error","text":"Error","details":"port in use"}""");
    operation.Refresh();
    Check(operation.Steps[0].Phase == StepPhase.Failed && operation.Messages[^1].Contains("port in use"), "a failed step");
    Equal(50, Operation([.. Enumerable.Range(0, 80).Select(i => "line " + i)]).Messages.Count, "kept");
}

static void Endings()
{
    static OperationState End(bool wasLost, params string[] lines)
    {
        var operation = Operation(lines);
        operation.End(wasLost);
        return operation.State;
    }

    Equal(OperationState.Running, Operation("x").State, "not yet");
    Equal(OperationState.Running, Operation("@done").State, "not before the new list of containers is there");
    Equal(OperationState.Done, End(false, "@done"), "done");
    Equal(OperationState.PullFailed, End(false, "x", "@pull-failed"), "a failed download");
    Equal(OperationState.NoFiles, End(false, "@no-files"), "no files");
    Equal(OperationState.Failed, End(false, "x"), "ended without a word");
    Equal(OperationState.ConnectionLost, End(true, "x"), "lost");
    Equal(OperationState.Done, End(true, "@done"), "lost after the end");
}

/// <summary>Run an action's real script, with a docker that writes down what it is asked.</summary>
static async Task RealActions()
{
    string folder = Directory.CreateTempSubdirectory("docker-act").FullName;
    try
    {
        string file = Path.Combine(folder, "my compose.yml"), other = Path.Combine(folder, "o.yml"), log = Path.Combine(folder, "log");
        File.WriteAllText(file, "");
        File.WriteAllText(other, "");
        WriteProgram(folder, "docker", $$"""
            echo "$*" >> '{{log}}'
            case "$*" in
              'compose version') [ ! -e '{{folder}}/no-compose' ];;
              'compose --help') echo '--progress string (auto, tty, plain, json, quiet)';;
              'compose pull --help') echo --ignore-buildable;;
              ps\ -aq*) echo c1; echo c2;;
              ps\ -q*) echo c1;;
              *'container gone'|*'container auto') exit 1;;
              inspect*NetworkMode*) if [ -e '{{folder}}/cut-off' ]; then echo 'container:gone app'; else echo 'container:there app'; fi; echo 'bridge web';;
              ps\ -a*) echo 'web 111';;
              inspect*) case "$5" in *working_dir*) echo '{{folder}}';; *config_files*) echo '{{file}},{{other}}';; esac;;
              *'config -q') [ ! -e '{{folder}}/unset' ] || echo 'The "X" variable is not set.' >&2;;
              *'config --hash *') cat '{{folder}}/hash';;
              *pull*) echo pulled; [ ! -e '{{folder}}/offline' ];;
              'stop there'|'stop held'|'stop auto') echo c1;;
              'rm there') echo there;;
              'rm held') echo 'it is held' >&2; exit 1;;
              'rm auto') echo 'already in progress' >&2; exit 1;;
              stop*) echo c1; echo 'no such container' >&2; exit 1;;
              *) echo "ran in $PWD";;
            esac
            """);

        async Task<string> Act(DockerVerb verb, bool wholeStack, params string[] services)
        {
            File.Delete(log);
            var container = Parse(Line("web-1", stack: "site"), "r|site").Containers[0] with { Service = "web" };
            var action = new DockerAction(verb, "site", services.Length == 0 ? [container] : [.. services.Select(s => container with { Service = s })], wholeStack);
            return await RunScript(action);
        }

        async Task<string> RunScript(DockerAction action)
        {
            var start = new ProcessStartInfo("/bin/sh") { ArgumentList = { "-c", ProbeScript.Job(1, DockerActionScript.For(action)) }, RedirectStandardOutput = true };
            start.Environment["PATH"] = folder + ":" + Environment.GetEnvironmentVariable("PATH");
            using var process = Process.Start(start)!;
            string output = await process.StandardOutput.ReadToEndAsync();
            return output.Replace("TCS1:1 ", "").Replace("\nTCS1:1.", "").Trim().Replace('\n', '|');
        }

        string[] Asked() => File.ReadAllLines(log);
        string files = $"compose --progress json -p site --project-directory {folder} -f {file} -f {other}";

        Equal("@done", await Act(DockerVerb.Restart, false), "one container");
        Equal("restart web-1", Asked().Single(), "asked for one container");
        Equal("no such container|@failed", await Act(DockerVerb.Stop, false), "an error is passed on, a name isn't");
        Equal("ran in /|@done", await Act(DockerVerb.Stop, true), "a stack, away from any compose file");
        Equal("compose --progress json -p site stop", Asked()[^1], "asked for a stack");

        Equal("pulled|ran in " + Directory.GetCurrentDirectory() + "|@done", await Act(DockerVerb.Recreate, true), "recreate");
        Equal($"{files} pull --ignore-buildable|{files} up -d", string.Join('|', Asked()[^2..]), "with the stack's own files");
        string Composed() => string.Join('|', Asked().Where(l => l.Contains(" pull --ignore-buildable") || l.Contains(" up ")));
        Check((await Act(DockerVerb.Recreate, false)).EndsWith("@done"), "one service");
        Equal($"{files} pull --ignore-buildable web|{files} up -d --no-deps web", Composed(), "one service only");
        await Act(DockerVerb.Recreate, false, "web", "db", "web");
        Equal($"{files} pull --ignore-buildable web db|{files} up -d --no-deps web db", Composed(), "several services");

        void Mark(string name, string text = "") => File.WriteAllText(Path.Combine(folder, name), text);
        void NothingRan(string when) => Check(!Asked().Any(l => l.Contains(" up ")), "nothing is recreated " + when);
        Mark("cut-off");
        Check((await Act(DockerVerb.Recreate, false)).EndsWith("@done"), "a shared network");
        Equal($"{files} up -d --no-deps --force-recreate app", Asked()[^1], "what used the replaced container's network is made again too");
        File.Delete(Path.Combine(folder, "cut-off"));

        Mark("offline");
        Equal("pulled|@pull-failed", await Act(DockerVerb.Recreate, true), "offline");
        NothingRan("after a failed pull");
        File.Delete(Path.Combine(folder, "offline"));

        Mark("unset");
        Mark("hash", "web 222\n");
        Equal("@variables", await Act(DockerVerb.Recreate, true), "a variable is gone");
        NothingRan("with other variables");
        Mark("hash", "web 111\n");
        Check((await Act(DockerVerb.Recreate, true)).EndsWith("@done"), "a variable that never was set");

        async Task<string> Take(DockerVerb verb, string name, string where = "")
        {
            File.Delete(log);
            var container = Parse(Line(name, stack: "site")).Containers[0];
            return await RunScript(new DockerAction(verb, "site", [container], verb != DockerVerb.Remove, where));
        }

        Equal("@done", await Take(DockerVerb.Remove, "there"), "removed");
        Equal("stop there|rm there", string.Join('|', Asked()), "stopped first, and nothing said about volumes");
        Equal("it is held|@failed", await Take(DockerVerb.Remove, "held"), "why it couldn't be removed");
        Equal("@done", await Take(DockerVerb.Remove, "auto"), "one that Docker removes by itself");
        Equal("no such container|@failed", await Take(DockerVerb.Remove, "web-1"), "one that couldn't be stopped");
        Check(!Asked().Any(l => l.StartsWith("rm")), "isn't removed");

        Equal("ran in /|@done", await Take(DockerVerb.Down, "there"), "down, away from any compose file");
        Equal("compose --progress json -p site down --remove-orphans", Asked()[^1], "without the option that deletes volumes");
        string place = Path.Combine(folder, "it's $HOME, café");
        Directory.CreateDirectory(place);
        Equal($"ran in {place}|@done", await Take(DockerVerb.Up, "there", place), "up, in its folder");
        Equal("compose --progress json up -d", Asked()[^1], "a plain up");
        Equal("@no-files", await Take(DockerVerb.Up, "there", folder + "/gone"), "up without its folder");

        File.Delete(other);
        Equal("@no-files", await Act(DockerVerb.Recreate, true), "a file is gone");
        Mark("no-compose");
        Equal("@no-compose", await Act(DockerVerb.Recreate, true), "no compose");
        Equal("@no-compose", await Take(DockerVerb.Down, "there"), "down without compose");
        Equal("@done", (await Act(DockerVerb.Start, true)).Split('|')[^1], "a stack without compose");
        Equal("start web-1", Asked()[^1], "Docker itself is asked");
    }
    finally
    {
        Directory.Delete(folder, recursive: true);
    }
}

/// <summary>Half a recreated stack would be worse than none, so the server must finish what it began.</summary>
static async Task ActionOutlivesConnection()
{
    string folder = Directory.CreateTempSubdirectory("docker-lost").FullName;
    try
    {
        string finished = Path.Combine(folder, "finished");
        foreach (string shell in new[] { "sh", "bash" })
        {
            File.Delete(finished);
            using var process = Process.Start(new ProcessStartInfo("/bin/" + shell) { ArgumentList = { "-c", ProbeScript.Command }, RedirectStandardInput = true, RedirectStandardOutput = true })!;
            string script = $"for i in 1 2 3 4 5 6; do echo step $i; sleep 0.1; done; /bin/echo written by a program || exit; echo yes > '{finished}'";
            await process.StandardInput.WriteAsync(ProbeScript.Job(1, script) + "\n");
            await process.StandardInput.FlushAsync();
            while (await process.StandardOutput.ReadLineAsync() != ProbeScript.JobMark + "1 step 1")
            {
            }

            process.StandardInput.Close();
            process.StandardOutput.Close();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Check(!File.Exists(finished), shell + " was cut off in the middle");
            await Task.Delay(1500);
            Check(File.Exists(finished), shell + " finished it");
        }
    }
    finally
    {
        Directory.Delete(folder, recursive: true);
    }
}

static void WriteProgram(string folder, string name, string body)
{
    string path = Path.Combine(folder, name);
    File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
#pragma warning disable CA1416   // the harness runs on Linux
    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
#pragma warning restore CA1416
}

static async Task RealScripts()
{
    string folder = Directory.CreateTempSubdirectory("docker-test").FullName;
    try
    {
        // One container, a warning on the error output, and a registry that knows a newer build.
        Program("docker", $"""
            case "$*" in
              ps*) echo 'WARNING: something' >&2; echo {new string('a', 64)};;
              *--type*) case "$*" in *' {new string('a', 64)}'*) ;; *) exit 1;; esac
                 echo '{Line("web*  1")}'; echo 'f|site|/etc/passwd,/etc/group'; echo 'f|gone|/etc/passwd,/no such file'; echo gone >&2; exit 1;;
              image*{Old}) echo 'i|{Old}|'; echo 'g|nginx@{Old}';;
              buildx*ghcr.io/x*) echo {New};;
            esac
            """);
        Program("curl", $$$"""
            case "$*" in *distribution/nginx:1/json) echo '{"Descriptor":{"digest":"{{{New}}}","size":1}}';; *) echo '{"message":"unauthorized"}';; esac
            """);

        foreach (string shell in new[] { "sh", "dash", "bash" }.Where(s => File.Exists("/bin/" + s)))
        {
            var start = new ProcessStartInfo("/bin/" + shell) { ArgumentList = { "-c", ProbeScript.Command }, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.Environment["PATH"] = folder + ":" + Environment.GetEnvironmentVariable("PATH");
            using var process = Process.Start(start)!;
            await process.StandardOutput.ReadLineAsync();

            async Task<List<string>> Job(int number, string script)
            {
                string mark = ProbeScript.JobMark + number;
                await process.StandardInput.WriteAsync(ProbeScript.Job(number, script) + "\n");
                await process.StandardInput.FlushAsync();
                var lines = new List<string>();
                while (await process.StandardOutput.ReadLineAsync() is { } line && line != mark + ".")
                {
                    if (line.StartsWith(mark + " "))
                    {
                        lines.Add(line[(mark.Length + 1)..]);
                    }
                }

                return lines;
            }

            Equal("two  spaces * \\n $HOME", (await Job(1, "printf '%s\\n' 'two  spaces * \\n $HOME'")).Single(), shell + " passes a script on unchanged");
            var status = DockerStatus.Parse(await Job(2, DockerScript.Status([])), _ => New)!;
            Check(status.Containers is [{ Name: "web*  1", HasUpdate: true, CanRecreate: true }], shell + " lists the container");

            // Stack folders: every name of a compose file, one that has two, one without any, and a folder that isn't there.
            string servers = Path.Combine(folder, "my servers");
            foreach (string file in new[] { "a/compose.yaml", "a/docker-compose.yml", "b/docker-compose.yaml", "c/compose.yml", "d/notes.txt", "with space/docker-compose.yml" })
            {
                Directory.CreateDirectory(Path.Combine(servers, Path.GetDirectoryName(file)!));
                File.WriteAllText(Path.Combine(servers, file), file.StartsWith("b") ? "services: {}\nname: beta\n" : "services:\n  name: x\n");
            }

            File.WriteAllText(Path.Combine(servers, "c/.env"), "SECRET=1\nCOMPOSE_PROJECT_NAME=gamma\n");
            var looked = await Job(11, DockerScript.Status([servers, folder + "/nowhere"]));
            Check(!looked.Any(l => l.Contains("SECRET")), shell + " takes nothing else from a stack's files");
            status = DockerStatus.Parse(looked, _ => New)!;
            Equal("site a beta gamma withspace", string.Join(' ', status.Stacks.Select(s => s.Name)), shell + " finds the stacks that are down");
            Equal(folder + "/nowhere", status.MissingFolders.Single(), shell + " says which folder isn't there");
            looked = await Job(13, "timeout() { shift; case $1 in ls) return 124;; *) \"$@\";; esac; }; " + DockerScript.Status([servers]));
            status = DockerStatus.Parse(looked, _ => New)!;
            Check(status.Containers.Count == 1 && status.MissingFolders.Single() == servers, shell + " goes on without a folder that doesn't answer");
            looked = await Job(12, "docker() { :; }; timeout() { shift; \"$@\"; }; " + DockerScript.Status([servers]));
            Equal(4, DockerStatus.Parse(looked, _ => New)!.Stacks.Count, shell + " finds them on a server without any container");

            Equal(New, (await Job(3, DockerScript.RemoteDigest("nginx:1"))).Single(), shell + " asks the engine");
            Equal(New, (await Job(4, DockerScript.RemoteDigest("ghcr.io/x"))).Single(), shell + " asks buildx for a private registry");
            Equal("", (await Job(5, DockerScript.RemoteDigest("private/x"))).Single(), shell + " has no answer for a private Docker Hub image");

            // Docker that takes too long, and a BusyBox whose timeout wants "-t" before the seconds.
            const string OldTimeout = "timeout() { echo \"$1: not found\" >&2; return 127; }; ";
            Check(DockerStatus.Parse(await Job(8, OldTimeout + DockerScript.Status([])), _ => New)!.Containers.Count == 1, shell + " does without a timeout it can't use");
            status = DockerStatus.Parse(await Job(9, "timeout() { shift; case $* in *image*) return 124;; *) \"$@\";; esac; }; " + DockerScript.Status([])), _ => New)!;
            Check(status.Containers is [{ HasUpdate: false }], shell + " claims no updates when Docker is too slow to describe the images");
            Equal("down", (await Job(10, "timeout() { shift; case $* in *--type*) return 124;; *) \"$@\";; esac; }; " + DockerScript.Status([]))).Single(), shell + " tells a slow Docker from an empty one");

            Program("docker", "echo 'permission denied while trying to connect' >&2; exit 1", "docker-denied");
            Equal("denied", (await Job(6, "docker() { docker-denied; }; timeout() { shift; \"$@\"; }; " + DockerScript.Status([]))).Single(), shell + " without access");
            Equal("none", (await Job(7, "command() { return 1; }; " + DockerScript.Status([]))).Single(), shell + " without Docker");

            process.StandardInput.Close();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Equal("", await process.StandardError.ReadToEndAsync(), shell + " errors");
        }
    }
    finally
    {
        Directory.Delete(folder, recursive: true);
    }

    void Program(string name, string body, string? file = null) => WriteProgram(folder, file ?? name, body);
}
