using Microsoft.UI.Xaml;
using WinUIAppKit.Interop;
using WinUIAppKit.Localization;
using WinUIAppKit.Theming;
using WinUIAppKit.Windowing;
using TrayControlForServers.Classes;
using TrayControlForServers.Controls;
using TrayControlForServers.Models;
using TrayControlForServers.Services;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Presentation;

namespace TrayControlForServers.Windows;

/// <summary>
/// Tray flyout: one row per server with its figures and a Terminal button, and a Details button
/// for the full window. Window behaviour (placement, acrylic, parking, dismissal) comes from the shared
/// <see cref="FlyoutController"/>; this class only builds content.
/// </summary>
public sealed partial class ServersFlyout : Window
{
    private const double WidthDip = 560;

    /// <summary>What <see cref="FlyoutController"/> keeps free around a flyout (8), and a little for its rounding.</summary>
    private const double EdgeGapDip = 9;

    private readonly ServerMonitorService _service;
    private readonly FlyoutController _controller;
    private readonly ServerList _list;
    private readonly AttentionList _attention;

    public ServersFlyout(ServerMonitorService service)
    {
        InitializeComponent();
        _service = service;
        _list = new ServerList(RowsPanel, service, () => SettingsManager.Current.ServerLayout, OpenServer, () => _controller!.Dismiss(), canChange: false);
        _attention = new AttentionList(AttentionPanel, () => service.Listed, OpenServer, OpenWindow, () => _controller!.Dismiss(), Act);

        AppTheme.Track(this);
        Refresh();
        _controller = new FlyoutController(this, WindowRoot, WidthDip);
        _controller.Opening += () =>
        {
            _service.SetViewerActive(this, true);
            Refresh();
        };
        _controller.Dismissed += () => _service.SetViewerActive(this, false);

        _service.Changed += OnChanged;
        _service.ReadingChanged += OnReadingChanged;
        WindowRoot.ActualThemeChanged += (_, _) => OnChanged();
        UiText.Changed += OnChanged;   // code-built rows and status relabel the same way
    }

    /// <summary>Tray single click: open, or close if open.</summary>
    public void Toggle(int anchorX, int anchorY)
    {
        FitToScreen(anchorX, anchorY);
        _controller.Toggle(anchorX, anchorY);
    }

    /// <summary>Tray double-click: make sure it is open.</summary>
    public void ShowAt(int anchorX, int anchorY)
    {
        FitToScreen(anchorX, anchorY);
        _controller.Show(anchorX, anchorY);
    }

    /// <summary>
    /// Let the flyout grow to the height of the screen it opens on, without the taskbar and the gap it keeps from
    /// each edge. Only then does the server list scroll.
    /// </summary>
    private void FitToScreen(int anchorX, int anchorY)
    {
        var monitor = NativeMethods.MonitorFromPoint(new NativeMethods.POINT { X = anchorX, Y = anchorY }, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var (_, work, scale) = NativeMethods.MonitorArea(monitor);
        WindowRoot.MaxHeight = ((work.Bottom - work.Top) / scale) - (2 * EdgeGapDip);
    }

    /// <summary>The display layout changed: close and re-park off-screen.</summary>
    public void OnDisplayChanged()
    {
        _controller.Dismiss();
        _controller.Park();
    }

    private void OnChanged()
    {
        if (!_controller.IsOpen)
        {
            return;   // rebuilt on the next open anyway
        }

        Refresh();
        _controller.UpdateSize();
    }

    private void OnReadingChanged(Server server)
    {
        if (_controller.IsOpen)
        {
            _list.ShowReading(server);
        }
    }

    private void Refresh()
    {
        _list.Refresh();
        _attention.Refresh();
        Layouts.Refresh();
        Layouts.Visibility = _service.Listed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // With no rows the list's own message already says so; don't repeat it in the footer.
        StatusText.Text = _service.Servers.Count == 0 ? "" : OverallStatus.Line(_service);
    }

    private void OpenServer(Server server)
    {
        _controller.Dismiss();
        DetailsWindow.ShowServer(server.Alias);
    }

    /// <summary>Do something to a container at once, or on its server's page when it is asked about or worth following.</summary>
    private void Act(Server server, DockerAction action)
    {
        if (action.NeedsConfirmation)
        {
            OpenServer(server);
            DetailsWindow.Act(server.Alias, action);
        }
        else
        {
            _service.Act(server.Alias, action);
        }
    }

    private void Details_Click(object sender, RoutedEventArgs e) => OpenWindow();

    private void OpenWindow()
    {
        _controller.Dismiss();
        DetailsWindow.ShowInstance();
    }
}
