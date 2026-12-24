using System.Text.Json.Nodes;

namespace TrayControlForServers.Classes;

/// <summary>
/// Upgrades for older settings files, one step per schema version (CONF-3). The kit's versioned
/// <see cref="WinUIAppKit.Settings.JsonSettingsStore{T}"/> backs the file up first, then runs the step at
/// index <c>n</c> to take it from version <c>n</c> to <c>n + 1</c>. A file with no
/// <c>SchemaVersion</c> is version 0. Steps are never removed or reordered once shipped.
/// </summary>
internal static class SettingsMigrations
{
    /// <summary>The steps, in order; the current schema version is their count. None yet: no version has shipped.</summary>
    public static IReadOnlyList<Action<JsonObject>> Steps { get; } = [];
}
