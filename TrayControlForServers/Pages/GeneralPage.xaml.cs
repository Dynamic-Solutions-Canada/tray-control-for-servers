using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using WinUIAppKit.Settings;
using TrayControlForServers.Classes;
using TrayControlForServers.ViewModels;

namespace TrayControlForServers.Pages;

/// <summary>
/// App-wide settings (the NavigationView's built-in Settings item). The startup, language and theme
/// rows are the kit's shared Settings rows (UI-4); this page saves what they report. Edits apply and save
/// immediately.
/// </summary>
public sealed partial class GeneralPage : Page
{
    public GeneralPage()
    {
        InitializeComponent();

        StartupRow.Registration = MainWindow.Startup;
        StartupRow.StatusChanged += isOn =>
        {
            SettingsManager.Current.Startup = isOn;
            SettingsManager.Save();
        };
        LanguageRow.ChoiceChanged += identity =>
        {
            SettingsManager.Current.Language = identity;
            SettingsManager.Save();
        };
        ThemeRow.ChoiceChanged += choice =>
        {
            SettingsManager.Current.AppTheme = choice;
            SettingsManager.Save();
        };
        ThisPcSwitch.IsOn = SettingsManager.Current.ShowThisPc;
        ShowDiskLimits();
        DockerSwitch.IsOn = SettingsManager.Current.ShowDocker;
        ImageUpdatesSwitch.IsOn = SettingsManager.Current.CheckImageUpdates;
        ImageUpdatesSwitch.IsEnabled = DockerSwitch.IsOn;

        // The kit's Reset row asks on the details window (CONF-4). The window is read once the page is
        // shown, because the page can be built while the window is being created.
        Loaded += (_, _) => ResetRow.Window = DetailsWindow.Instance;
        ResetRow.ResetAsync = ResetSettingsAsync;
        ResetRow.KeptNote = () => UiText.Get("settings.reset-kept");
        ResetRow.ResetCompleted += DetailsWindow.ReloadSettingsPage;

        // Shown once, on the launch that found the settings file unreadable (CONF-2, UI-15).
        if (SettingsManager.TakeResetNotice() is { } notice)
        {
            NoticeHost.Content = SettingsResetNotice.Create(notice.BackupPath);
        }
    }

    private void ThisPc_Toggled(object sender, RoutedEventArgs e)
    {
        // Setting the switch to what is saved, as the page opens, is not a change.
        if (ThisPcSwitch.IsOn != SettingsManager.Current.ShowThisPc)
        {
            MainWindow.ChangeSettings(settings => settings.ShowThisPc = ThisPcSwitch.IsOn);
        }
    }

    // ── Storage ─────────────────────────────────────────────────────────
    /// <summary>True while the boxes are being filled in, which is not a change by the user.</summary>
    private bool _showingDiskLimits;

    private void ShowDiskLimits()
    {
        _showingDiskLimits = true;
        PercentFullBox.Value = SettingsManager.Current.WarnFromPercentFull;
        FreeGigabytesBox.Value = SettingsManager.Current.WarnBelowFreeGigabytes;
        _showingDiskLimits = false;
    }

    private void DiskLimit_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_showingDiskLimits)
        {
            return;
        }

        // An emptied box has no number: put the saved one back.
        if (double.IsNaN(PercentFullBox.Value) || double.IsNaN(FreeGigabytesBox.Value))
        {
            ShowDiskLimits();
            return;
        }

        MainWindow.ChangeSettings(settings =>
        {
            settings.WarnFromPercentFull = (int)Math.Round(PercentFullBox.Value);
            settings.WarnBelowFreeGigabytes = (int)Math.Round(FreeGigabytesBox.Value);
        });
        ShowDiskLimits();   // whole numbers only
    }

    // ── Docker ──────────────────────────────────────────────────────────
    private void Docker_Toggled(object sender, RoutedEventArgs e)
    {
        ImageUpdatesSwitch.IsEnabled = DockerSwitch.IsOn;   // without containers there is nothing to check
        if (DockerSwitch.IsOn != SettingsManager.Current.ShowDocker)
        {
            MainWindow.ChangeSettings(settings => settings.ShowDocker = DockerSwitch.IsOn);
        }
    }

    private void ImageUpdates_Toggled(object sender, RoutedEventArgs e)
    {
        if (ImageUpdatesSwitch.IsOn != SettingsManager.Current.CheckImageUpdates)
        {
            MainWindow.ChangeSettings(settings => settings.CheckImageUpdates = ImageUpdatesSwitch.IsOn);
        }
    }

    // ── Reset ───────────────────────────────────────────────────────────
    /// <summary>
    /// The app's part of "Reset settings", run by the kit's row once the user confirms: reset the store
    /// (which keeps the old file and applies the default theme and language), then empty the server list, as the
    /// default says. The SSH config isn't the app's to reset. The row then raises ResetCompleted, which
    /// opens this page again so every row shows the defaults.
    /// </summary>
    private static Task ResetSettingsAsync()
    {
        SettingsManager.Reset();
        MainWindow.Service.SettingsChanged();
        return Task.CompletedTask;
    }
}
