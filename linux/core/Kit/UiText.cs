#pragma warning disable IDE0130 // the kit's namespace: the shared code asks for texts by the kit's name

namespace WinUIAppKit.Localization;

/// <summary>
/// The interface wording on Linux, with the same members the shared code uses of the kit's Windows class. A text comes
/// from the first of these that has it: Linux's own wording, the app's catalogs, the kit's shared labels. Each falls back
/// to English by itself, so Linux's wording must exist in every language (checked by the core's tests).
/// </summary>
public static class UiText
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private static readonly TextCatalogs LinuxCatalogs = Catalogs("Linux."), AppCatalogs = Catalogs("App."), KitCatalogs = Catalogs("Kit.");

    private static SupportedLanguages _languages = null!;
    private static IReadOnlyList<string> _preferences = [];
    private static Dictionary<string, string> _texts = [];

    /// <summary>The language in use, such as "fr-CA".</summary>
    public static string Locale { get; private set; } = "";

    /// <summary>Every text in the language in use, by key.</summary>
    public static IReadOnlyDictionary<string, string> Texts => _texts;

    /// <summary>Set up lookups. Call once, before anything asks for a text.</summary>
    /// <param name="preferences">The desktop's languages, most wanted first, such as "fr-CA".</param>
    /// <param name="choice">The user's own choice, or null to follow the desktop.</param>
    public static void Configure(SupportedLanguages languages, IReadOnlyList<string> preferences, string? choice)
    {
        (_languages, _preferences) = (languages, preferences);
        SetOverride(choice);
    }

    /// <summary>Change the user's choice; null follows the desktop.</summary>
    /// <returns>True when that changed the language in use.</returns>
    public static bool SetOverride(string? choice)
    {
        string locale = _languages.NormalizeOverride(choice) ?? _languages.Resolve(_preferences);
        if (locale == Locale)
        {
            return false;
        }

        Locale = locale;
        _texts = [];
        foreach (string catalog in new[] { _languages.CatalogFor(_languages.Default), _languages.CatalogFor(locale) })
        {
            foreach (var catalogs in new[] { KitCatalogs, AppCatalogs, LinuxCatalogs })
            {
                foreach (var (key, text) in catalogs.Catalog(catalog))
                {
                    _texts[key] = text;
                }
            }
        }

        Logger.Info("Interface language {Locale}", locale);
        return true;
    }

    public static string Get(string key)
    {
        if (_texts.TryGetValue(key, out string? text))
        {
            return text;
        }

        Logger.Warn("Missing interface text {Key}", key);
        return key;
    }

    /// <summary>The text with each <c>{{name}}</c> replaced by its value.</summary>
    public static string Format(string key, params (string Name, object? Value)[] values) => TextFormat.Fill(Get(key), values);

    /// <summary>The text for a number of things, by the language's plural rule, with <c>{{count}}</c> filled in too.</summary>
    public static string Plural(string key, long count, params (string Name, object? Value)[] values) =>
        TextFormat.Fill(Get(PluralRules.KeyFor(key, Locale, count)), TextFormat.WithCount(count, values));

    private static TextCatalogs Catalogs(string prefix) => new(typeof(UiText).Assembly, prefix,
        (catalog, e) => Logger.Warn(e, "Language catalog {Prefix}{Catalog}", prefix, catalog));
}
