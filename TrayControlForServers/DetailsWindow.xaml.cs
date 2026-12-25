using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using WinUIAppKit.Pages;
using WinUIAppKit.Windowing;
using TrayControlForServers.Classes;
using TrayControlForServers.Controls;
using TrayControlForServers.Pages;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Presentation;

namespace TrayControlForServers;

/// <summary>
/// The full window, hosted in the kit's <see cref="SettingsShell"/> (UI-1, UI-2): an Overview page, one
/// page per server, Settings, Our other apps and About. Opened from the flyout's Details button, a server's
/// row, or the tray menu. One instance at a time.
/// </summary>
public sealed partial class DetailsWindow : Window
{
    // This window's own item tags. Server items are prefixed, so a server named like a page can't collide;
    // Settings, Our other apps and About use the shell's tags.
    private const string OverviewTag = "overview";
    private const string ServerTagPrefix = "server:";
    private const string AddTag = "add";

    private static DetailsWindow? _instance;

    private string _menuSignature = "";

    /// <summary>The open window, or null when it is closed. The Settings page's Reset row asks its question on it.</summary>
    internal static Window? Instance => _instance;

    // ── Opening ─────────────────────────────────────────────────────────
    /// <summary>Show the window (creating it if needed) on its current page (Overview for a new window).</summary>
    public static void ShowInstance() => Show(null);

    /// <summary>Show the window on the Settings page.</summary>
    public static void ShowSettings() => Show(SettingsShell.SettingsTag);

    /// <summary>Show the window on a server's page (Overview if no such server is listed).</summary>
    public static void ShowServer(string name) => Show(ServerTagPrefix + name);

    /// <summary>
    /// Open the Settings page afresh after Reset settings, so the kit's rows, which read their state
    /// when created, show the defaults. Unlike a language change, a reset changes what the rows hold.
    /// </summary>
    public static void ReloadSettingsPage()
    {
        if (_instance?.Shell.ContentFrame.Content is GeneralPage)
        {
            _instance.Shell.ContentFrame.Navigate(typeof(GeneralPage), null);
        }
    }

    private static void Show(string? tag)
    {
        _instance ??= new DetailsWindow();
        if (tag != null)
        {
            _instance.Select(tag);
        }

        WindowChrome.BringToFront(_instance);
    }

    private DetailsWindow()
    {
        InitializeComponent();
        Closed += OnClosed;

        Shell.Caption = "Tray Control for Servers";
        Shell.IconPngPath = App.IconPngPath;
        WindowChrome.SetUpSettingsWindow(this, Shell.TitleBar, App.IconPath, SettingsManager.Current.DetailsWindow);
        Shell.PageSelected += OnPageSelected;
        Shell.ActionInvoked += _ => AddServer();   // the only item that runs something

        RebuildMenu();
        Select(OverviewTag);

        MainWindow.Service.Changed += OnServiceChanged;
        UiText.Changed += OnLanguageChanged;

        // Readings are frequent only while the window can be seen, so not for a minimized one.
        AppWindow.Changed += (_, _) => UpdateViewerState();
        UpdateViewerState();
    }

    private void UpdateViewerState()
    {
        bool minimized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        MainWindow.Service.SetViewerActive(this, AppWindow.IsVisible && !minimized);
    }

    // ── Menu ────────────────────────────────────────────────────────────
    /// <summary>Rebuild the menu when servers are added, removed or renamed.</summary>
    private void OnServiceChanged()
    {
        if (MenuSignature() != _menuSignature)
        {
            RebuildMenuKeepingSelection();
        }
    }

    /// <summary>
    /// The interface language changed. Static labels and the pages relabel themselves; the server
    /// menu is built in code, so rebuild it.
    /// </summary>
    private void OnLanguageChanged() => RebuildMenuKeepingSelection();

    /// <summary>What the server menu shows, to tell whether it needs rebuilding.</summary>
    private static string MenuSignature() =>
        string.Join("|", MainWindow.Service.Listed.Select(s => $"{s.Alias}:{s.Name}"));

    /// <summary>
    /// Rebuild the menu and select the same item again. Clearing the menu leaves nothing selected, which
    /// the shell does not report; selecting the item again finds its page already showing (see Navigate).
    /// </summary>
    private void RebuildMenuKeepingSelection()
    {
        string tag = Shell.SelectedTag ?? OverviewTag;
        RebuildMenu();
        Select(tag);
    }

    /// <summary>Overview and this PC, then a "Servers" header, one item per server, and "Add server", which opens the dialog.</summary>
    private void RebuildMenu()
    {
        _menuSignature = MenuSignature();

        Shell.MenuItems.Clear();
        Shell.MenuItems.Add(MenuItem(UiText.Get("nav.overview"), OverviewTag, "\uE80F", "OverviewNavItem"));
        if (MainWindow.Service.ThisPc is { } pc)
        {
            Shell.MenuItems.Add(MenuItem(ServerText.Name(pc), ServerTagPrefix + pc.Alias, ServerVisuals.GlyphOf(pc), "ThisPcNavItem"));
        }

        Shell.MenuItems.Add(new NavigationViewItemHeader { Content = UiText.Get("nav.servers") });
        foreach (var server in MainWindow.Service.Servers)
        {
            Shell.MenuItems.Add(MenuItem(ServerText.Name(server), ServerTagPrefix + server.Alias, ServerVisuals.GlyphOf(server), "ServerNavItem_" + server.Alias));
        }

        var add = MenuItem(UiText.Get("nav.add"), AddTag, "\uE710", "AddServerNavItem");
        add.SelectsOnInvoked = false;
        Shell.MenuItems.Add(add);
    }

    /// <param name="automationId">Language-neutral, for UI automation (the Store capture script); the label is translated.</param>
    private static NavigationViewItem MenuItem(string label, string tag, string glyph, string automationId)
    {
        var item = new NavigationViewItem { Content = label, Tag = tag, Icon = new FontIcon { Glyph = glyph } };
        AutomationProperties.SetAutomationId(item, automationId);
        return item;
    }

    // ── Navigation ──────────────────────────────────────────────────────
    /// <summary>
    /// Select an item by tag; the shell applies it once loaded if the window is still opening. An
    /// unknown server falls back to Overview.
    /// </summary>
    private void Select(string tag)
    {
        if (!Shell.Select(tag))
        {
            Shell.Select(OverviewTag);
        }
    }

    private void OnPageSelected(string tag)
    {
        if (tag == SettingsShell.SettingsTag)
        {
            Navigate(typeof(GeneralPage), null);
        }
        else if (tag == SettingsShell.AboutTag)
        {
            Navigate(typeof(AboutPage), AboutContent.Create());
        }
        else if (tag == SettingsShell.OtherAppsTag)
        {
            Navigate(typeof(TechnicallyReal.Promo.PromotedAppsPage), null);
        }
        else if (tag.StartsWith(ServerTagPrefix))
        {
            Navigate(typeof(ServerPage), tag[ServerTagPrefix.Length..]);
        }
        else
        {
            Navigate(typeof(OverviewPage), null);
        }
    }

    /// <summary>Show a page, unless that exact page (and server) is already showing.</summary>
    /// <param name="parameter">The server's name for a server page, the <see cref="AboutInfo"/> for About, otherwise null.</param>
    private void Navigate(Type page, object? parameter)
    {
        var frame = Shell.ContentFrame;
        if (frame.Content is ServerPage current && page == typeof(ServerPage) && current.ServerName == parameter as string)
        {
            return;
        }

        if (frame.Content?.GetType() == page && page != typeof(ServerPage))
        {
            return;
        }

        frame.Navigate(page, parameter);
    }

    // ── Editing servers ─────────────────────────────────────────────────
    /// <summary>Ask which server to add on this window and show its page.</summary>
    public static async void AddServer()
    {
        if (_instance is { } window && await ServerEditor.AddAsync(window, MainWindow.Service) is { } added)
        {
            window.SelectAndFocus(ServerTagPrefix + added);
        }
    }

    /// <summary>Edit a server on this window, and stay on the page it was opened from: Overview, or the server's own,
    /// which a new SSH name moves.</summary>
    /// <param name="startAtLinkSpeed">True to start in the dialog's link speed field.</param>
    public static async void EditServer(string name, bool startAtLinkSpeed = false)
    {
        if (_instance is { } window && MainWindow.Service.Find(name) is { } server
            && await ServerEditor.EditAsync(window, MainWindow.Service, server, startAtLinkSpeed) is { } saved)
        {
            bool isOnServerPage = window.Shell.SelectedTag?.StartsWith(ServerTagPrefix) == true;
            window.SelectAndFocus(isOnServerPage ? ServerTagPrefix + saved : OverviewTag);
        }
    }

    /// <summary>Ask, then delete a server from the SSH config.</summary>
    public static async void DeleteServer(string name)
    {
        if (_instance is { } window && await ServerEditor.DeleteAsync(window, MainWindow.Service, name))
        {
            window.SelectAndFocus(OverviewTag);
        }
    }

    /// <summary>
    /// Do something to a server's containers, after asking on this window where that is needed. The popup opens
    /// the server's page here first, so the question may have to wait for the window to load.
    /// </summary>
    public static async void Act(string name, DockerAction action)
    {
        if (_instance is not { Content: FrameworkElement root } window)
        {
            return;
        }

        if (!root.IsLoaded)
        {
            var loaded = new TaskCompletionSource();
            root.Loaded += (_, _) => loaded.TrySetResult();
            await loaded.Task;
        }

        if (await DockerActions.ConfirmAsync(window, action))
        {
            MainWindow.Service.Act(name, action);
        }
    }

    /// <summary>Let the user pick which of a server's containers to update, then do it.</summary>
    public static async void UpdateContainers(string name)
    {
        if (_instance is { } window && MainWindow.Service.Find(name) is { } server
            && await UpdateDialog.AskAsync(window, server) is { Count: > 0 } actions)
        {
            MainWindow.Service.UpdateContainers(name, actions);
        }
    }

    /// <summary>
    /// Show a page after a dialog changed the server list. The menu was rebuilt meanwhile, so the item that
    /// had the keyboard focus is gone and Windows moved it to the menu button; put it on the page's item.
    /// </summary>
    private void SelectAndFocus(string tag)
    {
        Select(tag);
        Shell.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(item => (item.Tag as string) == tag)?.Focus(FocusState.Programmatic);
    }

    // ── Closing ─────────────────────────────────────────────────────────
    private void OnClosed(object sender, WindowEventArgs e)
    {
        _instance = null;
        MainWindow.Service.Changed -= OnServiceChanged;
        UiText.Changed -= OnLanguageChanged;
        MainWindow.Service.SetViewerActive(this, false);

        // Unloaded isn't reliably raised when a window closes; drop the current page's subscriptions here.
        if (Shell.ContentFrame.Content is LivePage page)
        {
            page.Detach();
        }

        if (WindowChrome.CapturePlacement(this) is { } placement)
        {
            SettingsManager.Current.DetailsWindow = placement;
            SettingsManager.Save();
        }
    }
}
