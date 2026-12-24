using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using WinUIAppKit.Localization;
using TrayControlForServers.Classes;
using TrayControlForServers.Controls;
using TrayControlForServers.Models;
using TrayControlForServers.Services;
using TrayControlForServers.Services.Config;
using TrayControlForServers.Services.Metrics;
using TrayControlForServers.Services.Ssh;

namespace TrayControlForServers.Pages;

/// <summary>One server, or this PC: its state, the last minute of its figures, and a server's entry in the SSH config.</summary>
public sealed partial class ServerPage : LivePage
{
    private static ServerMonitorService Service => MainWindow.Service;

    private readonly DockerStacks _stacks;
    private readonly StorageList _storage;

    public ServerPage()
    {
        InitializeComponent();
        _stacks = new DockerStacks(StacksPanel, () => StackFilters.Filter, () => SettingsManager.Current.StackSort,
            action => DetailsWindow.Act(ServerName, action), stack => Service.CloseResult(ServerName, stack));
        StackFilters.FilterChanged += Refresh;
        StackFilters.ExpandAll += open =>
        {
            _stacks.SetAllOpen(open);
            Refresh();
        };
        _stacks.OpenChanged += () => StackFilters.ShowState(_stacks.AreAllOpen);
        _storage = new StorageList(StoragePanel);
        ActualThemeChanged += (_, _) => Refresh();   // parts built in code don't follow the theme by themselves
    }

    /// <summary>The shown server's name in the SSH config.</summary>
    public string ServerName { get; private set; } = "";

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ServerName = e.Parameter as string ?? "";
        Refresh();
    }

    protected override void OnAttach()
    {
        Service.Changed += Refresh;
        Service.ReadingChanged += OnReadingChanged;
        UiText.Changed += Refresh;
        UiText.Changed += StackFilters.Relabel;
        Refresh();
    }

    protected override void OnDetach()
    {
        Service.Changed -= Refresh;
        Service.ReadingChanged -= OnReadingChanged;
        UiText.Changed -= Refresh;
        UiText.Changed -= StackFilters.Relabel;
    }

    private void OnReadingChanged(Server server)
    {
        if (server.Alias == ServerName)
        {
            ShowUsage(server);
            _stacks.ShowProgress();
        }
    }

    // ── Showing ─────────────────────────────────────────────────────────
    private void Refresh()
    {
        // A removed or renamed server: the window moves on to another page.
        if (Service.Find(ServerName) is not { } server)
        {
            return;
        }

        TitleText.Text = ServerVisuals.Name(server);
        BadgeHost.Content = ServerVisuals.Badge(server);
        StateText.Text = ServerVisuals.StateText(server);
        DetailText.Text = server.Failure?.Message.Text ?? (server.State == ServerState.Online ? server.Info?.OsName ?? "" : "");
        DetailText.Visibility = Shown(DetailText.Text.Length > 0);
        RetryButton.Visibility = Shown(server.State == ServerState.Failed);

        CpuCard.SetText(UiText.Get("usage.cpu"), UiText.Get("usage.cpu-tip"));
        MemoryCard.SetText(UiText.Get("usage.memory"), UiText.Get("usage.memory-tip"));
        DiskCard.SetText(UiText.Get("usage.disk"), UiText.Get("usage.disk-tip"));
        NetworkCard.SetText(UiText.Get("usage.network"), UiText.Get("usage.network-tip"));
        UsageSection.Visibility = Shown(server.State == ServerState.Online);
        ShowUsage(server);
        StorageSection.Visibility = Shown(server.Partitions.Count > 0);
        _storage.Refresh(server);
        ShowDocker(server);
        ShowConnection(server.Host);
        RemoveButton.Content = UiText.Get(server.IsThisPc ? "this-pc.hide" : "server.remove");
        RemoveNote.Text = UiText.Get(server.IsThisPc ? "this-pc.hide-note" : "server.remove-note");
    }

    private void ShowDocker(Server server)
    {
        DockerSection.Visibility = Shown(server.Docker != null);
        StackFilters.Visibility = Shown(server.Docker?.Containers.Count > 1 || (server.Docker != null && StackFilters.Filter.IsActive));
        UpdateButton.Visibility = Shown(server.Docker?.Updates > 0);
        StackTools.Visibility = Shown(StackFilters.Visibility == Visibility.Visible || UpdateButton.Visibility == Visibility.Visible);   // or it leaves a gap
        _stacks.Refresh(server);
        StackFilters.ShowState(_stacks.AreAllOpen);

        bool isOn = SettingsManager.Current.CheckImageUpdates;
        var updates = server.ImageUpdates;
        UpdatesRow.Visibility = Shown(server.Docker?.Containers.Count > 0);
        CheckImagesButton.Visibility = Shown(isOn && !updates.IsChecking);
        UpdatesNote.Text = !isOn ? UiText.Get("docker.checks-off")
            : updates.IsChecking ? UiText.Get("docker.checking")
            : updates.CheckedAt is { } at ? UiText.Format("docker.checked", ("time", at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)))
            : "";
    }

    private void ShowUsage(Server server)
    {
        LinkSpeedPrompt.Visibility = Shown(server.HasUnknownLinkSpeed && server.LinkMegabits == null);
        var history = server.History.Readings;
        if (server.Reading is not { } now)
        {
            foreach (var card in new[] { CpuCard, MemoryCard, DiskCard, NetworkCard })
            {
                card.Show("…", "", [], 1);
            }

            return;
        }

        CpuCard.Show(ServerVisuals.Percent(now.CpuPercent), UiText.Plural("usage.processors", (long)Math.Ceiling(now.Processors)),
            Values(history, r => r.CpuPercent), 100);
        MemoryCard.Show(ServerVisuals.Percent(now.MemoryPercent),
            UiText.Format("usage.of", ("used", ServerVisuals.Size(now.MemoryUsedBytes)), ("total", ServerVisuals.Size(now.MemoryTotalBytes))),
            Values(history, r => r.MemoryPercent), 100);
        ShowRates(DiskCard, "usage.read", "usage.write", now.DiskReadPerSecond, now.DiskWritePerSecond,
            Values(history, r => r.DiskReadPerSecond), Values(history, r => r.DiskWritePerSecond));
        ShowRates(NetworkCard, "usage.received", "usage.sent", now.NetworkReceivedPerSecond, now.NetworkSentPerSecond,
            Values(history, r => r.NetworkReceivedPerSecond), Values(history, r => r.NetworkSentPerSecond));
        DiskCard.ShowLevel(ServerVisuals.DiskLevel(now));
        NetworkCard.ShowLevel(ServerVisuals.NetworkLevel(now, server.LinkMegabits));
    }

    /// <summary>Two rates have no natural maximum, so their graph spans the minute's peak, with a floor.</summary>
    private static void ShowRates(UsageCard card, string firstKey, string secondKey, double first, double second, List<double> firsts, List<double> seconds)
    {
        double peak = Math.Max(firsts.Max(), seconds.Max());
        card.Show(ServerVisuals.Rate(first + second),
            UiText.Format(firstKey, ("rate", ServerVisuals.Rate(first))), firsts,
            UiText.Format(secondKey, ("rate", ServerVisuals.Rate(second))), seconds,
            Math.Max(peak, ServerFigures.MinimumRateScale));
    }

    private static List<double> Values(IReadOnlyList<ServerReading> history, Func<ServerReading, double> value) => [.. history.Select(value)];

    /// <param name="host">Its entry in the SSH config, or null for this PC, which has none to show.</param>
    private void ShowConnection(SshHost? host)
    {
        ConnectionHeader.Visibility = ConnectionCard.Visibility = Shown(host != null);
        if (host == null)
        {
            return;
        }

        var settings = host.Settings;
        DetailsGrid.Children.Clear();
        DetailsGrid.RowDefinitions.Clear();
        AddDetail("editor.name", settings.Alias);
        AddDetail("editor.address", settings.HostName ?? settings.Alias);
        AddDetail("editor.user", settings.User);
        AddDetail("editor.port", settings.Port?.ToString(CultureInfo.InvariantCulture));
        AddDetail("editor.key", settings.IdentityFile);
        AddDetail("editor.jump", settings.ProxyJump);
        AddDetail("server.file", host.FilePath);

        bool canEdit = host.CanEdit;
        DeleteButton.Visibility = Shown(canEdit);
        ReadOnlyNote.Visibility = Shown(!canEdit);
        ReadOnlyNote.Text = canEdit ? "" : UiText.Get("server.read-only");
    }

    /// <summary>Add a label and value row; options that aren't set are left out.</summary>
    private void AddDetail(string labelKey, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        int row = DetailsGrid.RowDefinitions.Count;
        DetailsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var label = new TextBlock { Text = UiText.Get(labelKey), Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush") };
        var text = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        Grid.SetRow(label, row);
        Grid.SetRow(text, row);
        Grid.SetColumn(text, 1);
        DetailsGrid.Children.Add(label);
        DetailsGrid.Children.Add(text);
    }

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    // ── Acting ──────────────────────────────────────────────────────────
    private void Retry_Click(object sender, RoutedEventArgs e) => Service.Retry(ServerName);

    private void CheckImages_Click(object sender, RoutedEventArgs e) => Service.CheckImages(ServerName);

    private void Update_Click(object sender, RoutedEventArgs e) => DetailsWindow.UpdateContainers(ServerName);

    private void Terminal_Click(object sender, RoutedEventArgs e)
    {
        if (Service.Find(ServerName) is { } server)
        {
            SshLauncher.OpenTerminal(server);
        }
    }

    private void Edit_Click(object sender, RoutedEventArgs e) => DetailsWindow.EditServer(ServerName);

    private void EnterLinkSpeed_Click(object sender, RoutedEventArgs e) => DetailsWindow.EditServer(ServerName, startAtLinkSpeed: true);

    private void Delete_Click(object sender, RoutedEventArgs e) => DetailsWindow.DeleteServer(ServerName);

    /// <summary>The window moves on to Overview by itself once the server is off the list.</summary>
    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (ServerName == Server.ThisPcAlias)
        {
            MainWindow.ChangeSettings(settings => settings.ShowThisPc = false);
        }
        else
        {
            Service.RemoveFromList(ServerName);
        }
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (Service.Find(ServerName)?.Host is { } host)
        {
            SshLauncher.OpenInEditor(host.FilePath);
        }
    }
}
