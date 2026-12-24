using System.IO;
using Microsoft.UI.Xaml;
using WinUIAppKit.Localization;
using TrayControlForServers.Classes;
using TrayControlForServers.Controls;
using TrayControlForServers.Services;
using TrayControlForServers.Services.Ssh;
using TrayControlForServers.ViewModels;

namespace TrayControlForServers.Pages;

/// <summary>The servers in the list, with a menu to change each, and adding more.</summary>
public sealed partial class OverviewPage : LivePage
{
    private readonly ServerList _list;

    private static ServerMonitorService Service => MainWindow.Service;

    public OverviewPage()
    {
        InitializeComponent();
        _list = new ServerList(ServerRows, Service, () => SettingsManager.Current.ServerLayout, s => DetailsWindow.ShowServer(s.Alias), null, canChange: true);
        ActualThemeChanged += (_, _) => Refresh();   // parts built in code don't follow the theme by themselves
    }

    protected override void OnAttach()
    {
        Service.Changed += Refresh;
        Service.ReadingChanged += _list.ShowReading;
        UiText.Changed += Refresh;
        Refresh();
    }

    protected override void OnDetach()
    {
        Service.Changed -= Refresh;
        Service.ReadingChanged -= _list.ShowReading;
        UiText.Changed -= Refresh;
    }

    private void Refresh()
    {
        // Tiles are cards themselves; the other layouts share one.
        bool isTiles = SettingsManager.Current.ServerLayout == ServerListLayout.Tiles && Service.Listed.Count > 0;
        ListCard.Style = isTiles ? null : ServerVisuals.Style("CardBorderStyle");
        ListCard.Padding = new Thickness(isTiles ? 0 : 6);

        _list.Refresh();
        Layouts.Refresh();
        Layouts.Visibility = Service.Listed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ListNote.Visibility = Service.Servers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        OpenConfigButton.IsEnabled = File.Exists(Service.Config.ConfigPath);
    }

    private void Add_Click(object sender, RoutedEventArgs e) => DetailsWindow.AddServer();

    private void OpenConfig_Click(object sender, RoutedEventArgs e) => SshLauncher.OpenInEditor(Service.Config.ConfigPath);
}
