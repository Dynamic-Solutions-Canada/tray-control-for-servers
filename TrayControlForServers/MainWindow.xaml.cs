using System.IO;
using Microsoft.UI.Xaml;
using WinUIAppKit;
using WinUIAppKit.Hosting;
using WinUIAppKit.Localization;
using WinUIAppKit.Logging;
using WinUIAppKit.Startup;
using WinUIAppKit.Theming;
using WinUIAppKit.Tray;
using TrayControlForServers.Classes;
using TrayControlForServers.Controls;
using TrayControlForServers.Models;
using TrayControlForServers.Services;
using TrayControlForServers.Services.Config;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Ssh;
using TrayControlForServers.Services.Storage;
using TrayControlForServers.Services.ThisPc;
using TrayControlForServers.ViewModels;
using TrayControlForServers.Windows;
using static WinUIAppKit.Interop.NativeMethods;

namespace TrayControlForServers;

/// <summary>
/// Hidden, resident host window (the kit's <see cref="HostWindow"/>: 1×1, off-screen, never closes).
/// Owns the tray icon, the <see cref="ServerMonitorService"/> and the tray flyout. Exit happens only from
/// the tray menu.
/// </summary>
public sealed partial class MainWindow : Window
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    // App identity. Never reuse a sibling app's values: a shared tray GUID or mutex makes the apps
    // collide with each other. Never change them either: Windows keeps the tray icon's show or hide
    // choice by the GUID, and a second launch finds the running copy by the title and message.
    public const string HostTitle = "Tray Control for Servers Host";
    private const string MutexName = "TrayControlForServers";
    private const string ShowMessageName = "TrayControlForServers_Show";
    private static readonly Guid TrayGuid = new("5b450fbb-a6ed-49ef-9d3b-8f67f7ebc80d");

    /// <summary>"Start with Windows" (manifest task id / unpackaged Run value).</summary>
    public static StartupRegistration Startup { get; } = new("TrayControlForServersStartup", "Tray Control for Servers");

    public static ServerMonitorService Service { get; private set; } = null!;

    /// <summary>Change a setting that decides what the server lists show: save it, and every such view rebuilds.</summary>
    public static void ChangeSettings(Action<UserSettings> change)
    {
        change(SettingsManager.Current);
        SettingsManager.Save();
        Service.SettingsChanged();
    }

    private readonly HostWindow _host;
    private readonly TrayIcon _tray;
    private readonly ServersFlyout _flyout;
    private readonly global::Windows.UI.ViewManagement.UISettings _uiSettings = new();

    /// <summary>
    /// Claim the single instance. Called by <see cref="App"/> before settings are loaded, so a second
    /// launch never touches the settings file. When another copy is running, asks it to show itself
    /// (unless this is a silent sign-in launch) and returns false; the caller then exits.
    /// </summary>
    public static bool ClaimSingleInstance()
    {
        if (SingleInstance.TryClaim(MutexName))
        {
            return true;
        }

        if (!Startup.IsSilentLaunch())
        {
            SingleInstance.SignalRunningInstance(HostTitle, ShowMessageName);
        }

        return false;
    }

    /// <summary>Windows' ssh, or the pretend servers of a Store capture (development builds only).</summary>
    private static ISshLauncher Launcher() =>
        CaptureDemo.TryLoad<DemoFixture>(SettingsManager.DataFolderName, out var fixture) ? new DemoSshLauncher(fixture!) : new SshLauncher();

    public MainWindow()
    {
        InitializeComponent();

        // The kit's hidden host (TRAY-7): answers a second launch's "show yourself" message.
        _host = new HostWindow(this, HostTitle, ShowMessageName);
        _host.ShowRequested += () => DetailsWindow.ShowInstance();
        RegisterApplicationRestart("--silent", 0);

        string sshFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        Service = new ServerMonitorService(
            new SshConfigStore(sshFolder), Launcher(), () => SettingsManager.Current.Servers, SettingsManager.Save,
            new WindowsMachine(), () => SettingsManager.Current.ShowThisPc,
            () => new DockerChoice(SettingsManager.Current.ShowDocker, SettingsManager.Current.CheckImageUpdates),
            () => new DiskLimits(SettingsManager.Current.WarnFromPercentFull, SettingsManager.Current.WarnBelowFreeGigabytes));

        // In the tray the app only waits, so everything else goes first; while the user looks at it, it is an
        // ordinary app. Terminals start from an open window, so they never inherit the low priority.
        BackgroundPriority.SetForThisApp(isBackground: true);
        Service.WatchedChanged += isWatched => BackgroundPriority.SetForThisApp(!isWatched);
        _flyout = new ServersFlyout(Service);

        _tray = new TrayIcon(_host.Hwnd, TrayGuid, "TrayControlForServers_TrayCallback");
        _tray.Clicked += a => _flyout.Toggle(a.X, a.Y);
        _tray.DoubleClicked += a => _flyout.ShowAt(a.X, a.Y);   // double-click also just opens the flyout
        _tray.ContextMenuRequested += ShowContextMenu;
        _tray.RenderNeeded += UpdateTrayIcon;
        _tray.DisplayChanged += _flyout.OnDisplayChanged;

        Service.Changed += UpdateTrayIcon;
        AppTheme.Changed += UpdateTrayIcon;
        UiText.Changed += UpdateTrayIcon;   // tooltip wording
        // The shared "Our other apps" page has its own strings; point it at our language choice.
        TechnicallyReal.Promo.PromoLocalization.LocaleProvider = () => UiText.Locale;
        UiText.Changed += TechnicallyReal.Promo.PromoLocalization.Refresh;
        _uiSettings.ColorValuesChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateTrayIcon);
        UpdateTrayIcon();

        // Exit steps run in this order when the user picks Exit (HostWindow.Exit), and when Windows signs out,
        // shuts down or closes the app for an update.
        _host.AddExitStep("save settings", SettingsManager.Save);
        _host.AddExitStep("close the server connections", Service.Dispose);
        _host.AddExitStep("remove the tray icon", _tray.Dispose);

        if (SettingsManager.IsFirstRun && SettingsManager.Current.Startup)
        {
            _ = Startup.RegisterOnFirstRunAsync();
        }

        Startup.RemoveUnpackagedEntries();

        Logger.Info("Started v{Version}, packaged={Packaged}", AppEnvironment.Version, AppEnvironment.IsPackaged);
        Service.Start();

        // An unreadable settings file was replaced by defaults: say so on this launch, even a silent
        // one, because the next launch loads the new file normally (CONF-2). Startup is not re-registered.
        if (SettingsManager.NeedsResetNotice)
        {
            DetailsWindow.ShowSettings();
        }
        else if (!Startup.IsSilentLaunch() || SettingsManager.IsFirstRun)
        {
            DetailsWindow.ShowInstance();
        }
    }

    // ── Tray icon ───────────────────────────────────────────────────────
    private void UpdateTrayIcon()
    {
        var png = TrayIconRenderer.Render(TrayStatusNow(), TrayIcon.TaskbarIsDark(), TrayIcon.IconPixelSize);

        // Same summary as the flyout footer, so the two can't disagree.
        string tooltip = UiText.Format("tray.tooltip", ("detail", ServerVisuals.StatusLine(Service)));
        _tray.Update(png, tooltip);
    }

    /// <summary>Amber when a server or one of its containers needs attention or a partition is all but full, green when all are online, plain otherwise.</summary>
    private static TrayStatus TrayStatusNow()
    {
        var servers = Service.Servers;
        if (servers.Any(s => s.NeedsAttention || s.HasFailingContainers || s.UrgentlyFull.Any()))
        {
            return TrayStatus.Attention;
        }

        return servers.Count > 0 && servers.All(s => s.State != ServerState.Connecting) ? TrayStatus.Online : TrayStatus.Idle;
    }

    private void ShowContextMenu(int x, int y)
    {
        new TrayMenu()
            .Add(UiText.Get("menu.open"), DetailsWindow.ShowInstance)
            .Add(UiText.Get("kit.settings.title"), DetailsWindow.ShowSettings)
            .Add(UiText.Get("menu.logs"), OpenLogsFolder)
            .AddSeparator()
            .Add(UiText.Get("menu.exit"), ExitApp)
            .Show(_host.Hwnd, x, y);
    }

    public static void OpenLogsFolder() => AppLogging.OpenLogsFolder();

    /// <summary>Exits through the host: the exit steps run in order, the log is flushed, then the process ends.</summary>
    private void ExitApp() => _host.Exit();
}
