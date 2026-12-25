// The Linux core, run as the interface runs it and spoken to in the same lines.
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TrayControlForServers.Classes;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Metrics;
using TrayControlForServers.Services.Presentation;
using WinUIAppKit.Localization;
using static TrayControlForServers.Tests.Harness;

namespace TrayControlForServers.Tests;

internal static partial class CoreTests
{
    private const string Config = """
        Host web1
            HostName web1.example.com
            User deploy

        Host refused
            HostName 192.0.2.1

        Host shared other
            HostName shared.example.com

        """;

    private static int Main(string[] args) => args is ["core", .. var rest]
        ? Core.Host.Program.Main(rest)
        : Run(
            ("it introduces itself, then shows this computer", Sync(Introduces)),
            ("a server is added from the config, read, and its page opened", Sync(AddsAndReads)),
            ("several disks are listed by name, and the busiest is named", Sync(ListsDisks)),
            ("a server that can't be reached says why, in the list and on the tray", Sync(ShowsFailure)),
            ("a new server is checked, then written to the config", Sync(AddsNew)),
            ("a server is edited, moved, removed and deleted", Sync(EditsAndDeletes)),
            ("a shared entry keeps its place in the file whatever the form says", Sync(KeepsSharedEntry)),
            ("settings are kept privately, and followed at once", Sync(ChangesSettings)),
            ("reset empties the list, keeps the file, and doesn't touch starting at sign-in", Sync(Resets)),
            ("unreadable settings are kept and reported", Sync(ReportsUnreadableSettings)),
            ("nonsense from the interface is logged and survived", Sync(SurvivesNonsense)),
            ("programs in the current folder are never run", Sync(IgnoresPlantedPrograms)),
            ("it ends with the interface", Sync(EndsWithInterface)),
            ("Linux's wording exists in every language with the same placeholders", Sync(TranslatesLinuxTexts)),
            ("no text on Linux speaks of Windows", Sync(NeverSaysWindows)));

    // ── What it shows ───────────────────────────────────────────────────
    private static void Introduces()
    {
        using var core = new CoreProcess(CoreProcess.NewHome(Config), "xx-XX,fr-BE,en-US", ",");
        var hello = core.Next("hello");
        Equal(true, (bool)hello["isFirstRun"]!, "first run");
        Equal(core.ConfigPath, (string?)hello["configPath"], "config path");

        var texts = core.Next("texts");
        Equal("fr-FR", (string?)texts["locale"], "the first language it has");
        Equal("Cet ordinateur", (string?)texts["texts"]!["this-pc.name"], "Linux's own wording");
        Equal("0,1", string.Join(',', texts["singularCounts"]!.AsArray()), "singular counts");
        Equal("graphs", (string?)core.Next("settings")["layout"], "layout");

        core.Send(new { command = "viewer", viewer = "popup", isOpen = true });
        var list = core.Next("list", m => Row(m, "this pc") is { } pc && (string?)pc["state"] == "online");
        Equal("web1,refused,shared,other", string.Join(',', list["available"]!.AsArray().Select(s => (string?)s!["alias"])), "servers to add");
        Equal("idle", (string?)list["tray"], "nothing to report without servers");

        var reading = core.Next("reading", m => (string?)m["figures"]![1]!["percentText"] is { Length: > 0 });
        Equal("this pc", (string?)reading["alias"], "whose reading");
        Equal(4, reading["figures"]!.AsArray().Count, "figures");
        Equal(null, reading["cards"], "no details without a page");
    }

    private static void AddsAndReads()
    {
        using var core = Started();
        Equal(null, core.Ask(new() { ["command"] = "addFromConfig", ["alias"] = "web1" }), "added");
        core.Send(new { command = "viewer", viewer = "window", isOpen = true });
        core.Send(new { command = "openPage", alias = "web1" });
        var page = core.Next("page", m => (string?)m["state"] == "online");
        Equal("web1", (string?)page["name"], "name");
        Check(((string?)page["detail"])!.Length > 0, "names the system");
        Equal("web1.example.com", (string?)page["connection"]!["details"]![1]!["value"], "address");

        var reading = core.Next("reading", m => (string?)m["alias"] == "web1" && m["cards"]!.AsArray().Count == 4 && m["cards"]![0]!["values"]!.AsArray().Count > 1);
        Check(((string?)reading["cards"]![1]!["value"])!.EndsWith('%'), "memory in percent");
        Equal(100d, (double)reading["cards"]![0]!["top"]!, "top of the graph");

        core.Send(new { command = "changeSettings", layout = "bars" });
        core.Next("reading", m => m["figures"]![0]!["values"]!.AsArray().Count <= 10);
    }

    private static void ListsDisks()
    {
        UiText.Configure(AppLanguages.Supported, ["en-US"], null);
        static ServerSample Sample(double uptime, params DiskCounters[] disks) => new(uptime, 0, 1, 1, 2, 0, 0, 0, 0) { Disks = disks };
        static Server With(bool isContainer, params string[] names)
        {
            var server = new Server(null) { State = ServerState.Online, Info = new ServerInfo("Linux", "", 1, isContainer, []) };
            var before = Sample(1, [.. names.Select(n => new DiskCounters(n, 0, 0, 0))]);
            var after = Sample(2, [.. names.Select((n, i) => new DiskCounters(n, 2048 * i, 1024, 100 * i))]);
            server.Reading = ServerReading.Between(before, after);
            server.History.Add(server.Reading!);
            return server;
        }

        var server = With(isContainer: false, "sdb", "sda10", "sda2");
        server.Disks = [new("sdb", "Red 8", 2L * 1024 * 1024 * 1024 * 1024, []), new("sda10", "Blue", 0, ["/", "/srv"])];
        var lines = DiskLine.AllOf(server);
        Equal("sda2,sda10,sdb", string.Join(',', lines.Select(l => l.Name)), "order");
        Equal("|/, /srv|Red 8  ·  2 TB", string.Join('|', lines.Select(l => l.Detail)), "what is on them, or their model");
        Equal("sda10\n/, /srv\nBlue", lines[1].Tip, "all that is known");
        Equal(("20%", "4 KB/s", "1 KB/s"), (lines[0].PercentText, lines[0].Read, lines[0].Write), "figures");
        Equal("sda2 20% busy", DiskLine.BusiestLevel(server), "the busiest");
        Equal("sda2 20% busy", UsageDetail.AllOf(server)[2].Level, "on the card");

        Equal("Disk 0,Disk 1", string.Join(',', DiskLine.AllOf(With(isContainer: false, "0", "1")).Select(l => l.Name)), "Windows' numbers");
        var one = With(isContainer: false, "sda");
        Equal((0, "0% busy"), (DiskLine.AllOf(one).Count, DiskLine.BusiestLevel(one)), "one disk");
        var container = With(isContainer: true, "sda", "sdb");
        Equal((0, "10% busy"), (DiskLine.AllOf(container).Count, DiskLine.BusiestLevel(container)), "a container's machine");
    }

    private static void ShowsFailure()
    {
        using var core = Started();
        core.Ask(new() { ["command"] = "addFromConfig", ["alias"] = "refused" });
        var list = core.Next("list", m => (string?)m["tray"] == "attention");
        var row = Row(list, "refused")!;
        Equal("failed", (string?)row["state"], "state");
        Check(((string?)row["stateLine"])!.StartsWith("The server is there"), "says why");
        Equal(null, row["figures"], "no figures");
        Equal("refused is not connected", (string?)list["statusLine"], "status line");
    }

    // ── Changing the list ───────────────────────────────────────────────
    private static void AddsNew()
    {
        using var core = Started();
        string before = File.ReadAllText(core.ConfigPath);
        Equal("Enter a name.", core.Ask(Form("addNew", name: "", address: "a.example.com")), "no name");
        Equal("Your SSH config already has a server with this name.", core.Ask(Form("addNew", name: "web1", address: "a.example.com")), "taken");
        Equal("The port must be a number from 1 to 65535.", core.Ask(Form("addNew", name: "db", address: "db.example.com", port: "ssh")), "port");
        Equal(before, File.ReadAllText(core.ConfigPath), "nothing written until it is right");

        var form = Form("addNew", name: "db", address: "db.example.com", port: "2222");
        form["displayName"] = "Database";
        Equal(null, core.Ask(form), "added");
        Check(File.ReadAllText(core.ConfigPath).Contains("Port 2222"), "written");
        Check(File.ReadAllText(core.SettingsPath).Contains("Database"), "display name kept");
    }

    private static void EditsAndDeletes()
    {
        using var core = Started();
        core.Ask(new() { ["command"] = "addFromConfig", ["alias"] = "web1" });
        core.Ask(new() { ["command"] = "addFromConfig", ["alias"] = "refused" });

        var form = Form("update", name: "web2", address: "web2.example.com");
        form["alias"] = "web1";
        form["linkSpeed"] = "fast";
        Check(core.Ask(form)!.StartsWith("Enter the network link speed"), "link speed is checked");
        form["linkSpeed"] = "1000";
        form["stackFolders"] = "servers";
        Check(core.Ask(form)!.StartsWith("Enter stack folders"), "stack folders are checked");
        form["stackFolders"] = "/servers, ~/stacks";
        Equal(null, core.Ask(form), "saved");
        Check(File.ReadAllText(core.SettingsPath).Contains("/servers, ~/stacks"), "and kept");
        Check(File.ReadAllText(core.ConfigPath).Contains("Host web2"), "renamed in the file");

        core.Send(new { command = "move", alias = "refused", target = "web2", isAfter = false });
        core.Next("list", m => Names(m) == "this pc,refused,web2");
        core.Send(new { command = "remove", alias = "refused" });
        core.Next("list", m => Names(m) == "this pc,web2");
        Check(File.ReadAllText(core.ConfigPath).Contains("Host refused"), "removing leaves the config alone");
        Equal(null, core.Ask(new() { ["command"] = "delete", ["alias"] = "web2" }), "deleted");
        Check(!File.ReadAllText(core.ConfigPath).Contains("web2"), "gone from the config");
    }

    private static void KeepsSharedEntry()
    {
        using var core = Started();
        core.Ask(new() { ["command"] = "addFromConfig", ["alias"] = "shared" });
        string before = File.ReadAllText(core.ConfigPath);
        var form = Form("update", name: "renamed", address: "elsewhere.example.com");
        form["alias"] = "shared";
        form["displayName"] = "Shared box";
        Equal(null, core.Ask(form), "saved");
        Equal(before, File.ReadAllText(core.ConfigPath), "the file is untouched");
        core.Send(new { command = "viewer", viewer = "window", isOpen = true });
        Equal("Shared box", (string?)Row(core.Next("list"), "shared")!["name"], "display name");
    }

    // ── Settings ────────────────────────────────────────────────────────
    private static void ChangesSettings()
    {
        using var core = Started();
        core.Send(new { command = "changeSettings", language = "de-DE", showThisPc = false, layout = "tiles", windowWidth = 900, windowHeight = 700, windowMaximized = true });
        Equal("de-DE", (string?)core.Next("texts")["locale"], "language");
        var settings = core.Next("settings");
        Equal("tiles", (string?)settings["layout"], "layout");
        Equal(true, (bool)settings["showDocker"]!, "others stay");
        Equal(900, (int)settings["windowWidth"]!, "window");
        Check((bool)settings["windowMaximized"]!, "a maximized window is remembered as one");
        core.Next("list", m => Names(m) == "");
#pragma warning disable CA1416 // these tests run on Linux only
        Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(core.SettingsPath), "only its owner can read it");
#pragma warning restore CA1416
        core.Send(new { command = "changeSettings", language = (string?)null });
        Equal("en-US", (string?)core.Next("texts")["locale"], "back to the desktop's");
    }

    private static void Resets()
    {
        using var core = Started();
        core.Ask(new() { ["command"] = "addFromConfig", ["alias"] = "web1" });
        core.Send(new { command = "changeSettings", startAtLogin = false, theme = "dark" });
        core.Next("settings", m => (string?)m["theme"] == "dark");
        core.Send(new { command = "reset" });
        var settings = core.Next("settings");
        Equal("system", (string?)settings["theme"], "theme");
        Equal(false, (bool)settings["startAtLogin"]!, "starting at sign-in");
        core.Next("list", m => Names(m) == "this pc");
        Equal(2, Directory.GetFiles(Path.GetDirectoryName(core.SettingsPath)!, "settings*").Length, "the old file is kept");
    }

    private static void ReportsUnreadableSettings()
    {
        string home = CoreProcess.NewHome(Config);
        Directory.CreateDirectory(Path.Combine(home, "config"));
        File.WriteAllText(Path.Combine(home, "config", "settings.json"), "{ not json");
        using var core = new CoreProcess(home);
        var hello = core.Next("hello");
        Equal("{ not json", File.ReadAllText((string)hello["replacedSettings"]!), "the kept file");
        Equal(false, (bool)hello["isFirstRun"]!, "not a first run");
    }

    // ── Robustness ──────────────────────────────────────────────────────
    private static void SurvivesNonsense()
    {
        using var core = Started();
        foreach (string line in new[] { "", "nonsense", "[]", "{}", """{"command":"fly"}""", """{"command":"retry"}""", """{"command":"changeSettings","layout":"round"}""", """{"command":"viewer","viewer":3}""" })
        {
            core.SendLine(line);
        }

        // A server it doesn't have may have been removed a moment ago.
        core.Send(new { command = "act", alias = "gone", verb = "stop", stack = "web" });
        Equal(null, core.Ask(new() { ["command"] = "retry", ["alias"] = "gone" }), "still answers");
        Equal(8, Regex.Count(core.Log, "A request that makes no sense"), "logged");
    }

    private static void IgnoresPlantedPrograms()
    {
        string home = CoreProcess.NewHome(Config);
        var traces = new[] { "nice", "ssh", "sh" }.Select(name => CoreProcess.PlantProgram(home, name)).ToList();
        using var core = new CoreProcess(home);
        core.Ask(new() { ["command"] = "addFromConfig", ["alias"] = "web1" });
        core.Send(new { command = "viewer", viewer = "popup", isOpen = true });
        core.Next("list", m => Row(m, "this pc") is { } pc && (string?)pc["state"] == "online" && (string?)Row(m, "web1")?["state"] == "online");
        Equal("", string.Join(',', traces.Where(File.Exists)), "what ran");
    }

    private static void EndsWithInterface()
    {
        using var core = Started();
        core.Send(new { command = "viewer", viewer = "popup", isOpen = true });
        core.Next("reading");
        Equal(0, core.End(), "exit code");
    }

    // ── Wording ─────────────────────────────────────────────────────────
    private static void TranslatesLinuxTexts()
    {
        var linux = new TextCatalogs(typeof(UiText).Assembly, "Linux.", (_, e) => throw e);
        var english = linux.Catalog("en-US");
        Check(english.Count > 0, "there are some");
        foreach (string catalog in Catalogs())
        {
            var texts = linux.Catalog(catalog);
            Equal(string.Join(',', english.Keys.Order()), string.Join(',', texts.Keys.Order()), $"{catalog}: keys");
            foreach (var (key, text) in texts)
            {
                Equal(Placeholders(english[key]), Placeholders(text), $"{catalog}: {key}");
                Check(!text.Contains('—'), $"{catalog}: {key} has no em dash");
            }
        }
    }

    /// <summary>The kit's texts about features this app doesn't have are never shown.</summary>
    private static void NeverSaysWindows()
    {
        UiText.Configure(AppLanguages.Supported, [], null);
        foreach (string locale in AppLanguages.Supported.Identities)
        {
            UiText.SetOverride(locale);
            var wrong = UiText.Texts.Where(t => !t.Key.StartsWith("kit.shortcut.") && !t.Key.StartsWith("kit.home-assistant.") && !t.Key.StartsWith("kit.settings.startup-")
                && t.Key != "kit.about.store-opened" && t.Value.Contains("Windows"));
            Equal("", string.Join(',', wrong.Select(t => t.Key)), locale);
        }
    }

    private static IEnumerable<string> Catalogs() => AppLanguages.Supported.Identities.Select(AppLanguages.Supported.CatalogFor).Distinct();

    private static string Placeholders(string text) => string.Join(',', Placeholder().Matches(text).Select(m => m.Value).Order());

    // ── Helpers ─────────────────────────────────────────────────────────
    /// <summary>A core that has said hello.</summary>
    private static CoreProcess Started()
    {
        var core = new CoreProcess(CoreProcess.NewHome(Config));
        core.Next("list");
        return core;
    }

    private static JsonObject Form(string command, string name, string address, string port = "") =>
        new() { ["command"] = command, ["name"] = name, ["address"] = address, ["port"] = port };

    private static JsonNode? Row(JsonNode list, string alias) => list["rows"]!.AsArray().FirstOrDefault(r => (string?)r!["alias"] == alias);

    private static string Names(JsonNode list) => string.Join(',', list["rows"]!.AsArray().Select(r => (string?)r!["alias"]));

    [GeneratedRegex(@"\{\{\w+\}\}")]
    private static partial Regex Placeholder();
}
