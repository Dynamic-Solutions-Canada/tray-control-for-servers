// Portable harness for the settings file (CONF-3, CONF-4): the kit's real JsonSettingsStore with the
// app's real schema steps (SettingsMigrations) and settings class, run against real files in a
// temporary folder. Each scenario writes the file a real install could have, loads it the way
// SettingsManager does, and checks what the user would get back. Exits non-zero on the first failure.
using System.Text.Json.Nodes;
using WinUIAppKit.Settings;
using TrayControlForServers.Classes;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.ViewModels;

var scenarios = new List<(string Name, Action<string> Body)>
{
    ("with no file, it is a first run and the file is written with a schema version", FirstRun),
    ("every setting is kept when saved and loaded again", KeepsValues),
    ("a saved false for a setting that defaults to true stays false", FalseStaysFalse),
    ("a file that isn't JSON is kept as .bad, defaults are written, and it is not a first run", NotJson),
    ("a current file loads without a backup", CurrentVersion),
    ("a file from 1.0.0 gets the defaults for what came later", FromFirstVersion),
    ("a file from a newer version is backed up and loaded as far as this version understands", NewerVersion),
    ("Reset keeps the old file and writes defaults", ResetKeepsOldFile),
};

string root = Path.Combine(Path.GetTempPath(), "tray-control-for-servers-settings-tests-" + Guid.NewGuid().ToString("N"));
try
{
    for (int i = 0; i < scenarios.Count; i++)
    {
        var (name, body) = scenarios[i];
        string folder = Path.Combine(root, i.ToString());
        Directory.CreateDirectory(folder);
        try
        {
            body(Path.Combine(folder, "settings.json"));
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL: " + name);
            Console.WriteLine("  " + ex.Message);
            return 1;
        }

        Console.WriteLine("PASS: " + name);
    }
}
finally
{
    Directory.Delete(root, recursive: true);
}

Console.WriteLine($"All {scenarios.Count} scenarios passed.");
return 0;

// ── Scenarios ───────────────────────────────────────────────────────────

void FirstRun(string path)
{
    var result = Store(path).Load();

    Check(result.Outcome == SettingsLoadOutcome.FirstRun, "the outcome is FirstRun");
    Check(File.Exists(path), "the file was written");
    Check(FileVersion(path) == SettingsMigrations.Steps.Count, "the file carries the current schema version");
    Check(result.Settings.Startup, "the defaults apply");
    Check(result.Settings.ServerLayout == ServerListLayout.Graphs, "line graphs are the default layout");
    Check(result.Settings.ShowThisPc, "this PC is shown");
    Check(result.Settings.Servers.Count == 0, "the list is empty until the user adds a server");
}

void KeepsValues(string path)
{
    var store = Store(path);
    var settings = store.Load().Settings;
    settings.Language = "fr-CA";
    settings.ServerLayout = ServerListLayout.Boxes;
    settings.ShowThisPc = false;
    settings.ShowDocker = false;
    settings.CheckImageUpdates = true;
    settings.StackSort = StackSort.Name;
    settings.Servers = [new("web1", "Web server"), new("db.home", null, 1000, false)];
    store.Save(settings);

    var loaded = Store(path).Load().Settings;
    Check(loaded.Language == "fr-CA", "the language is kept");
    Check(loaded.ServerLayout == ServerListLayout.Boxes && (int)ServerListLayout.Boxes == 2, "the layout is kept, under its permanent number");
    Check(!loaded.ShowThisPc, "hiding this PC is kept");
    Check(loaded.Servers.SequenceEqual([new("web1", "Web server"), new("db.home", null, 1000, false)]), "the servers with their own settings are kept, in order");
    Check(loaded is { ShowDocker: false, CheckImageUpdates: true, StackSort: StackSort.Name }, "the Docker choices are kept");
}

void FalseStaysFalse(string path)
{
    File.WriteAllText(path, $$"""{ "SchemaVersion": {{SettingsMigrations.Steps.Count}}, "Startup": false }""");
    var store = Store(path);
    store.Load();

    var reloaded = store.Load();
    Check(reloaded.Outcome == SettingsLoadOutcome.Loaded, "the second load finds a current file");
    Check(!reloaded.Settings.Startup, "false is still false after saving and loading again");
}

void NotJson(string path)
{
    File.WriteAllText(path, "not json {");
    var result = Store(path).Load();

    Check(result.Outcome == SettingsLoadOutcome.Unreadable, "the outcome is Unreadable, not FirstRun");
    Check(File.ReadAllText(path + ".bad") == "not json {", "the unreadable file is kept as .bad");
    Check(FileVersion(path) == SettingsMigrations.Steps.Count, "defaults were written with the current schema version");
}

void CurrentVersion(string path)
{
    var store = Store(path);
    store.Load();
    var result = store.Load();

    Check(result.Outcome == SettingsLoadOutcome.Loaded, "the outcome is Loaded");
    Check(result.BackupPath == null && Directory.GetFiles(Path.GetDirectoryName(path)!).Length == 1, "no backup was made");
}

void FromFirstVersion(string path)
{
    File.WriteAllText(path, """{ "SchemaVersion": 0, "Servers": [{ "Name": "web1", "DisplayName": null, "LinkMegabits": 1000 }] }""");
    var settings = Store(path).Load().Settings;

    Check(settings is { ShowDocker: true, CheckImageUpdates: false, StackSort: StackSort.Status }, "containers show, and no registry is asked");
    Check(settings is { WarnFromPercentFull: 90, WarnBelowFreeGigabytes: 50 }, "the storage warnings have their defaults");
    Check(settings.Servers.SequenceEqual([new("web1", null, 1000)]) && settings.Servers[0].ShowDocker, "a server shows its containers");
}

void NewerVersion(string path)
{
    string newer = """{ "SchemaVersion": 99, "AppTheme": 1, "SomethingNew": true }""";
    File.WriteAllText(path, newer);
    var result = Store(path).Load();

    Check(result.Outcome == SettingsLoadOutcome.NewerVersion, "the outcome is NewerVersion");
    Check(File.ReadAllText(path + ".v99.bak") == newer, "the newer file is kept as .v99.bak");
    Check((int)result.Settings.AppTheme == 1, "what this version understands is loaded");
}

void ResetKeepsOldFile(string path)
{
    var store = Store(path);
    File.WriteAllText(path, $$"""{ "SchemaVersion": {{SettingsMigrations.Steps.Count}}, "AppTheme": 2, "Language": "de-DE", "Servers": [{ "Name": "web1" }] }""");
    store.Load();

    var result = store.Reset();
    var resetFiles = Directory.GetFiles(Path.GetDirectoryName(path)!, "settings.json.*.reset");

    Check(result.Outcome == SettingsLoadOutcome.Reset, "the outcome is Reset");
    Check(resetFiles.Length == 1 && File.ReadAllText(resetFiles[0]).Contains("de-DE"), "the previous file is kept as .reset");
    Check((int)result.Settings.AppTheme == 0 && result.Settings.Language == null && result.Settings.Servers.Count == 0, "defaults are back");
    Check(FileVersion(path) == SettingsMigrations.Steps.Count, "the new file carries the current schema version");
}

// ── Helpers ─────────────────────────────────────────────────────────────

// The store as SettingsManager creates it, at a test path.
static JsonSettingsStore<UserSettings> Store(string path) => new(path, SettingsMigrations.Steps);

static int? FileVersion(string path) =>
    JsonNode.Parse(File.ReadAllText(path))?[JsonSettingsStore<UserSettings>.SchemaVersionProperty]?.GetValue<int>();

static void Check(bool condition, string what)
{
    if (!condition)
    {
        throw new Exception(what);
    }
}
