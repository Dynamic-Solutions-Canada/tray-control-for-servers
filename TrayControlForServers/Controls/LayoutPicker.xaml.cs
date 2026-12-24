using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Classes;
using TrayControlForServers.ViewModels;

namespace TrayControlForServers.Controls;

/// <summary>
/// Chooses how servers are shown, right on the views it changes. The popup and Overview share one choice,
/// so choosing in one changes both.
/// </summary>
public sealed partial class LayoutPicker : UserControl
{
    private static readonly string[] LabelKeys = ["layout.graphs", "layout.bars", "layout.boxes", "layout.tiles"];

    public LayoutPicker() => InitializeComponent();

    private RadioButton[] Buttons => [GraphsChoice, BarsChoice, BoxesChoice, TilesChoice];

    /// <summary>Show the saved choice and the labels in the current language. Call when the view refreshes.</summary>
    public void Refresh()
    {
        // A number from a newer version's file shows as the default, as it does in the list.
        int chosen = (int)SettingsManager.Current.ServerLayout;
        if (chosen < 0 || chosen >= Buttons.Length)
        {
            chosen = 0;
        }

        for (int i = 0; i < Buttons.Length; i++)
        {
            string label = UiText.Get(LabelKeys[i]);
            Buttons[i].IsChecked = i == chosen;
            ToolTipService.SetToolTip(Buttons[i], label);
            AutomationProperties.SetName(Buttons[i], label);
        }
    }

    private void Choice_Click(object sender, RoutedEventArgs e)
    {
        var chosen = (ServerListLayout)Array.IndexOf(Buttons, (RadioButton)sender);
        MainWindow.ChangeSettings(settings => settings.ServerLayout = chosen);
    }
}
