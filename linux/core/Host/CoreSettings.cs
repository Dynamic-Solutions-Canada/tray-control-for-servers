using System.Text.Json;
using System.Text.Json.Serialization;
using TrayControlForServers.Classes;
using TrayControlForServers.ViewModels;
using WinUIAppKit.Settings;

namespace TrayControlForServers.Core.Host;

/// <summary>
/// The app's settings: the same file with the same upgrades as on Windows, in the user's config folder (CONF-6). Only its
/// owner can open the folder and the file.
/// </summary>
public sealed class CoreSettings
{
    private readonly JsonSettingsStore<UserSettings> _store;

    /// <param name="folder">Where settings.json is.</param>
    public CoreSettings(string folder)
    {
        const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(folder, Private);
        File.SetUnixFileMode(folder, Private);   // also when it was there already

        var options = new JsonSerializerOptions(JsonSettingsStore<UserSettings>.DefaultOptions) { TypeInfoResolver = SettingsJson.Default };
        _store = new JsonSettingsStore<UserSettings>(Path.Combine(folder, "settings.json"), SettingsMigrations.Steps, options);
        var result = _store.Load();
        Current = result.Settings;
        IsFirstRun = result.Outcome == SettingsLoadOutcome.FirstRun;
        ReplacedFile = result.NeedsResetNotice ? result.BackupPath : null;
        KeepPrivate();
    }

    public UserSettings Current { get; private set; }

    /// <summary>True when there was no settings file yet.</summary>
    public bool IsFirstRun { get; }

    /// <summary>Where an unreadable settings file was kept when defaults took its place, or null.</summary>
    public string? ReplacedFile { get; }

    public void Save()
    {
        _store.Save(Current);
        KeepPrivate();
    }

    /// <summary>Back to the defaults; the current file is kept beside the new one.</summary>
    public void Reset()
    {
        Current = _store.Reset().Settings;
        KeepPrivate();
    }

    /// <summary>Saving makes a new file each time, with the permissions new files get.</summary>
    private void KeepPrivate()
    {
        if (File.Exists(_store.FilePath))
        {
            File.SetUnixFileMode(_store.FilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}

/// <summary>Reads and writes the settings without looking types up at run time, which a trimmed program can't.</summary>
[JsonSerializable(typeof(UserSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
