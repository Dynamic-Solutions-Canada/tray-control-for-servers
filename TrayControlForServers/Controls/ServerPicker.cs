using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Services.Config;

namespace TrayControlForServers.Controls;

/// <summary>The first step of the Add dialog: the servers in the SSH config that aren't in the list yet. A click picks one.</summary>
public sealed partial class ServerPicker : UserControl
{
    /// <summary>About six servers; more scroll.</summary>
    private const double MaxListHeight = 320;

    /// <param name="picked">Runs with the name of the server that was clicked.</param>
    public ServerPicker(IReadOnlyList<SshHost> hosts, Action<string> picked)
    {
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            IsItemClickEnabled = true,
            MaxHeight = MaxListHeight,
        };
        AutomationProperties.SetName(list, UiText.Get("nav.servers"));
        foreach (var host in hosts)
        {
            list.Items.Add(Item(host));
        }

        // The clicked item is what the list item holds, not the list item.
        list.ItemClick += (_, e) => picked((string)((FrameworkElement)e.ClickedItem).Tag);

        Content = new StackPanel
        {
            Spacing = 12,
            MinWidth = 360,
            Children = { new TextBlock { Text = UiText.Get("add.pick"), TextWrapping = TextWrapping.Wrap }, list },
        };
    }

    private static ListViewItem Item(SshHost host)
    {
        string address = host.Settings.HostName ?? host.Alias;
        var texts = new StackPanel
        {
            Tag = host.Alias,
            Padding = new Thickness(0, 6, 0, 8),
            Children =
            {
                new TextBlock { Text = host.Alias, Style = ServerVisuals.Style("BodyStrongTextBlockStyle"), TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock
                {
                    Text = address,
                    Style = ServerVisuals.Style("CaptionTextBlockStyle"),
                    Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            },
        };
        var item = new ListViewItem { Content = texts };
        AutomationProperties.SetName(item, $"{host.Alias}, {address}");
        AutomationProperties.SetAutomationId(item, "Pick_" + host.Alias);
        return item;
    }
}
