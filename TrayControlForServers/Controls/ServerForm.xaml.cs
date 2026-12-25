using System.Globalization;
using System.IO;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using WinUIAppKit.Localization;
using TrayControlForServers.Classes;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Config;

namespace TrayControlForServers.Controls;

/// <summary>What the app keeps about a server (such as its display name and link speed) and the fields of its SSH config entry, for the Add and Edit dialogs.</summary>
public sealed partial class ServerForm : UserControl
{
    /// <summary>The fastest link speed the form takes, in Mbit/s (1 Tbit/s); more is a typing mistake.</summary>
    private const int MaxLinkMegabits = 1_000_000;

    /// <summary>An entry the app can't edit, given back as it is; null when the fields count.</summary>
    private readonly SshHostSettings? _fixed;

    private readonly WindowId _window;
    private readonly string _sshDirectory;

    /// <summary>The jump server each JumpBox item stands for; the first is null, a direct connection.</summary>
    private readonly List<string?> _jumps = [null];

    /// <param name="server">The server to edit, or null to add one.</param>
    /// <param name="others">The other names in the SSH config, to jump through.</param>
    /// <param name="window">The window that owns the file dialog.</param>
    public ServerForm(Server? server, IReadOnlyList<string> others, WindowId window, string sshDirectory)
    {
        InitializeComponent();
        _window = window;
        _sshDirectory = sshDirectory;

        var host = server?.Host;
        var settings = host?.Settings;
        DisplayNameBox.Text = server?.DisplayName ?? "";
        NameBox.Text = settings?.Alias ?? "";

        // Only for a server that doesn't report its own speed, which would win over this one. An entered speed
        // always shows, so it can be changed while the server is offline.
        LinkSpeedBox.Text = server?.LinkMegabits?.ToString(CultureInfo.InvariantCulture) ?? "";
        LinkSpeedBox.Visibility = server is { HasUnknownLinkSpeed: true } or { LinkMegabits: not null } ? Visibility.Visible : Visibility.Collapsed;

        // Only once the server is in the list, and while Settings shows containers at all.
        DockerBox.IsChecked = server?.ShowsDocker ?? true;
        DockerBox.Visibility = server != null && SettingsManager.Current.ShowDocker ? Visibility.Visible : Visibility.Collapsed;
        StackFoldersBox.Text = server?.StackFolders ?? "";
        StackFoldersBox.Visibility = DockerBox.Visibility;
        AddressBox.Text = settings?.HostName ?? "";
        UserBox.Text = settings?.User ?? "";
        PortBox.Text = settings?.Port?.ToString() ?? "";
        KeyBox.Text = settings?.IdentityFile ?? "";

        // A jump written by hand (another user, or several servers) isn't in the list; offer it as it is.
        _jumps.AddRange(others);
        if (settings?.ProxyJump is { } jump && !_jumps.Contains(jump))
        {
            _jumps.Add(jump);
        }

        JumpBox.Items.Add(UiText.Get("editor.jump-none"));
        foreach (string? name in _jumps.Skip(1))
        {
            JumpBox.Items.Add(name);
        }

        JumpBox.SelectedIndex = _jumps.IndexOf(settings?.ProxyJump);

        KeptNote.Text = host switch
        {
            { CanEdit: false } => UiText.Get("server.read-only"),
            { OtherOptions: > 0 } => UiText.Plural("editor.kept", host.OtherOptions),
            _ => "",
        };
        KeptNote.Visibility = KeptNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (host is { CanEdit: false })
        {
            _fixed = settings;
            foreach (var field in new Control[] { NameBox, AddressBox, UserBox, PortBox, KeyBox, BrowseButton, JumpBox })
            {
                field.IsEnabled = false;
            }
        }
    }

    /// <summary>What the app should call the server, or null for its SSH name.</summary>
    public string? DisplayName => TextOf(DisplayNameBox);

    /// <summary>The network link speed in Mbit/s, or null when the field is empty.</summary>
    public int? LinkMegabits => int.TryParse(LinkSpeedBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int megabits) ? megabits : null;

    /// <summary>Whether to show the server's Docker containers.</summary>
    public bool ShowDocker => DockerBox.IsChecked == true;

    /// <summary>Where the server's compose stacks are, or null when the field is empty.</summary>
    public string? StackFolders => TextOf(StackFoldersBox);

    /// <summary>The text key of what is wrong with what the app itself keeps about the server, or null.</summary>
    public string? Problem => TextOf(LinkSpeedBox) != null && LinkMegabits is not (>= 1 and <= MaxLinkMegabits)
        ? "editor.link-speed-invalid"
        : Services.Docker.StackFolders.Problem(StackFolders);

    /// <summary>What the fields say now. Empty fields are "not set".</summary>
    public SshHostSettings Settings => _fixed ?? new(
        NameBox.Text.Trim(),
        TextOf(AddressBox),
        TextOf(UserBox),
        PortBox.Text.Trim() is { Length: > 0 } port ? int.TryParse(port, out int number) ? number : 0 : null,
        TextOf(KeyBox),
        _jumps[Math.Max(0, JumpBox.SelectedIndex)]);

    public void FocusLinkSpeed() => LinkSpeedBox.Focus(FocusState.Programmatic);

    public void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
        ErrorBar.Visibility = Visibility.Visible;   // collapsed until now, as its margin would leave a gap
    }

    private static string? TextOf(TextBox box) => box.Text.Trim() is { Length: > 0 } text ? text : null;

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(_window);
        picker.FileTypeFilter.Add("*");
        if (await picker.PickSingleFileAsync() is not { } file)
        {
            return;
        }

        // The usual home for keys is written the usual way, which also works when the config is shared.
        KeyBox.Text = string.Equals(Path.GetDirectoryName(file.Path), _sshDirectory, StringComparison.OrdinalIgnoreCase)
            ? "~/.ssh/" + Path.GetFileName(file.Path)
            : file.Path;
    }
}
