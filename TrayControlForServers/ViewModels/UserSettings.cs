using WinUIAppKit.Theming;
using WinUIAppKit.Windowing;
using TrayControlForServers.Models;

namespace TrayControlForServers.ViewModels;

/// <summary>How the tray popup and Overview show the servers. Saved as a number, so never reorder these.</summary>
public enum ServerListLayout
{
    /// <summary>One line per server under shared labels, with a line graph under each figure.</summary>
    Graphs,

    /// <summary>The same with the last minute as bars beside each figure.</summary>
    Bars,

    /// <summary>A row per server with a box per figure, and its graph behind the text.</summary>
    Boxes,

    /// <summary>A card per server with large gauges, and no history.</summary>
    Tiles,
}

/// <summary>
/// User settings, saved as settings.json by <see cref="Classes.SettingsManager"/>. The kit's store owns
/// the file's <c>SchemaVersion</c>; never declare one here. A change to the shape needs a step in
/// <see cref="Classes.SettingsMigrations"/>.
/// </summary>
public sealed class UserSettings
{
    public AppThemeChoice AppTheme { get; set; }

    /// <summary>Interface language identity (for example "fr-CA"), or null to follow Windows.</summary>
    public string? Language { get; set; }

    /// <summary>Start at sign-in. Registered once on first run; afterwards the startup task/Run key is the truth.</summary>
    public bool Startup { get; set; } = true;

    public ServerListLayout ServerLayout { get; set; }

    /// <summary>
    /// The servers in the list, in the user's order. Empty until the user adds one: the app never signs in
    /// anywhere by itself.
    /// </summary>
    public List<AddedServer> Servers { get; set; } = [];

    /// <summary>Show the PC the app runs on above the servers.</summary>
    public bool ShowThisPc { get; set; } = true;

    /// <summary>Last normal position and size of the details window.</summary>
    public WindowPlacement? DetailsWindow { get; set; }
}
