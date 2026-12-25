using TrayControlForServers.Classes;
using TrayControlForServers.Core.Protocol;
using TrayControlForServers.Core.Views;
using TrayControlForServers.Models;
using TrayControlForServers.Services;
using TrayControlForServers.Services.Config;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Ssh;
using TrayControlForServers.Services.Storage;
using TrayControlForServers.ViewModels;
using WinUIAppKit.Localization;
using WinUIAppKit.Theming;
using WinUIAppKit.Windowing;

namespace TrayControlForServers.Core.Host;

/// <summary>
/// The app without its windows: it owns the settings and the monitoring service, does what the interface asks, and tells
/// it what to show. Used on the main thread only.
/// </summary>
public sealed partial class Session : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private readonly CoreOptions _options;
    private readonly MessageWriter _writer;
    private readonly CoreSettings _settings;
    private readonly ServerMonitorService _service;

    /// <summary>The open server page and what is looked for on it, or null when none is open.</summary>
    private (string Alias, StackFilter Filter)? _page;

    /// <summary>The windows that show readings, by the interface's names for them.</summary>
    private readonly HashSet<string> _viewers = [];

    private bool _isUpdateDue;

    public Session(CoreOptions options, MessageWriter writer)
    {
        (_options, _writer) = (options, writer);
        _settings = new CoreSettings(options.ConfigFolder);
        UiText.Configure(AppLanguages.Supported, options.Languages, Settings.Language);

        // No counters of its own for this computer: it is read as the servers are.
        _service = new ServerMonitorService(
            new SshConfigStore(options.SshFolder), Launcher(), () => Settings.Servers, _settings.Save,
            machine: null, () => Settings.ShowThisPc,
            () => new DockerChoice(Settings.ShowDocker, Settings.CheckImageUpdates),
            () => new DiskLimits(Settings.WarnFromPercentFull, Settings.WarnBelowFreeGigabytes));
        _service.Changed += OnChanged;
        _service.ReadingChanged += OnReading;
    }

    private UserSettings Settings => _settings.Current;

    /// <summary>The system's ssh or, in a build with pretend servers that is given some, those.</summary>
    private static ISshLauncher Launcher()
    {
#if DEMO
        if (DemoLauncher.TryLoad() is { } demo)
        {
            return demo;
        }
#endif
        return new LinuxLauncher();
    }

    /// <summary>Introduce the core, then connect to the servers.</summary>
    public void Start()
    {
        _writer.Send(new HelloMessage(_settings.IsFirstRun, _settings.ReplacedFile, _service.Config.ConfigPath));
        SendTexts();
        SendSettings();
        _service.Start();
        SendViews();
    }

    public void Dispose()
    {
        _service.Changed -= OnChanged;
        _service.ReadingChanged -= OnReading;
        _settings.Save();
        _service.Dispose();
    }

    // ── To the interface ────────────────────────────────────────────────
    /// <summary>
    /// Many things can change at once, such as when a config with twenty servers is read, so the views are sent once,
    /// after what is happening now.
    /// </summary>
    private void OnChanged()
    {
        if (!_isUpdateDue)
        {
            _isUpdateDue = true;
            SynchronizationContext.Current!.Post(_ => SendViews(), null);
        }
    }

    private void SendViews()
    {
        _isUpdateDue = false;
        _writer.Send(ListView.Of(_service, Layout));
        if (_page is not { } page)
        {
            return;
        }

        if (_service.Find(page.Alias) is { } server)
        {
            _writer.Send(PageView.Of(server, page.Filter, Settings.StackSort, Settings.CheckImageUpdates));
        }
        else
        {
            _page = null;   // the list no longer has it, which the interface sees too
        }
    }

    private void OnReading(Server server)
    {
        if (_viewers.Count == 0)
        {
            return;   // the list is sent when a window opens
        }

        bool isOpen = _page?.Alias == server.Alias;
        _writer.Send(new ReadingMessage(server.Alias, ListView.Figures(server, Layout),
            isOpen ? PageView.Cards(server) : null,
            isOpen ? PageView.Disks(server) : null,
            isOpen && server.DockerOperations.Count > 0 ? DockerView.Operations(server) : null));
    }

    private void SendTexts()
    {
        const int MostCounted = 100;
        _writer.Send(new TextsMessage(UiText.Locale, UiText.Texts,
            [.. Enumerable.Range(0, MostCounted + 1).Where(n => PluralRules.Category(UiText.Locale, n) == "one")],
            [.. AppLanguages.Supported.Identities.Select(id => new LanguageItem(id, AppLanguages.Supported.NativeName(id)))]));
    }

    private void SendSettings() => _writer.Send(new SettingsMessage(ListView.Name(Settings.AppTheme), Settings.Language, Settings.Startup,
        ListView.Name(Layout), Settings.ShowThisPc, Settings.ShowDocker, Settings.CheckImageUpdates, ListView.Name(Settings.StackSort),
        Settings.WarnFromPercentFull, Settings.WarnBelowFreeGigabytes, Settings.DetailsWindow?.Width ?? 0, Settings.DetailsWindow?.Height ?? 0,
        Settings.DetailsWindow?.IsMaximized ?? false));

    /// <summary>The chosen layout. A number from a newer version's file counts as the default.</summary>
    private ServerListLayout Layout => Enum.IsDefined(Settings.ServerLayout) ? Settings.ServerLayout : ServerListLayout.Graphs;

    // ── Settings ────────────────────────────────────────────────────────
    /// <summary>Change the settings a request mentions, and leave the others.</summary>
    private void ChangeSettings(Request request)
    {
        Settings.AppTheme = Choice(request, "theme", Settings.AppTheme);
        Settings.ServerLayout = Choice(request, "layout", Settings.ServerLayout);
        Settings.StackSort = Choice(request, "stackSort", Settings.StackSort);
        Settings.Startup = request.Flag("startAtLogin") ?? Settings.Startup;
        Settings.ShowThisPc = request.Flag("showThisPc") ?? Settings.ShowThisPc;
        Settings.ShowDocker = request.Flag("showDocker") ?? Settings.ShowDocker;
        Settings.CheckImageUpdates = request.Flag("checkImageUpdates") ?? Settings.CheckImageUpdates;
        Settings.WarnFromPercentFull = request.Number("warnFromPercentFull") ?? Settings.WarnFromPercentFull;
        Settings.WarnBelowFreeGigabytes = request.Number("warnBelowFreeGigabytes") ?? Settings.WarnBelowFreeGigabytes;
        if (request.Number("windowWidth") is { } width && request.Number("windowHeight") is { } height)
        {
            Settings.DetailsWindow = new WindowPlacement { Width = width, Height = height, IsMaximized = request.Flag("windowMaximized") ?? false };
        }

        if (request.Mentions("language"))
        {
            Settings.Language = request.TextOrNull("language");
        }

        _settings.Save();
        FollowSettings();
    }

    /// <summary>Forget everything the app keeps, but not that it starts at sign-in: the settings page says so.</summary>
    private void Reset()
    {
        bool startsAtLogin = Settings.Startup;
        _settings.Reset();
        Settings.Startup = startsAtLogin;
        _settings.Save();
        FollowSettings();
    }

    private void FollowSettings()
    {
        if (UiText.SetOverride(Settings.Language))
        {
            SendTexts();
        }

        SendSettings();
        _service.SettingsChanged();
        SendViews();
    }

    /// <summary>One of an enum's values by the name the messages use, or <paramref name="now"/> when the request doesn't mention it.</summary>
    private static T Choice<T>(Request request, string name, T now) where T : struct, Enum =>
        request.TextOrNull(name) is { } text ? Enum.Parse<T>(text, ignoreCase: true) : now;
}
