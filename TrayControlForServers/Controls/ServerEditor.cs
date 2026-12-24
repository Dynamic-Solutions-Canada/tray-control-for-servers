using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using WinUIAppKit.Windowing;
using TrayControlForServers.Models;
using TrayControlForServers.Services;
using TrayControlForServers.Services.Config;

namespace TrayControlForServers.Controls;

/// <summary>
/// The Add, Edit and Delete dialogs. A form stays open with the reason when something can't be saved, so
/// nothing typed is lost.
/// </summary>
public static class ServerEditor
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>One dialog at a time: WinUI allows no second one in a window.</summary>
    private static bool _open;

    /// <summary>
    /// Add a server to the list: one from the SSH config, or a new one, which is written there too. With
    /// nothing in the config left to pick, the dialog starts at the form.
    /// </summary>
    /// <returns>The added server's name in the SSH config, or null when the user cancelled.</returns>
    public static async Task<string?> AddAsync(Window window, ServerMonitorService service)
    {
        if (CreateDialog(window, UiText.Get("editor.add-title")) is not { } dialog)
        {
            return null;
        }

        string? added = null;
        bool isPicking = false;
        var available = service.Available;
        var taken = service.ConfigNames;
        var form = new ServerForm(null, taken, window.AppWindow.Id, service.Config.SshDirectory);
        var picker = new ServerPicker(available, alias =>
        {
            service.AddFromConfig(alias);
            added = alias;
            dialog.Hide();
        });

        void ShowPicker()
        {
            isPicking = true;
            dialog.Content = picker;
            dialog.PrimaryButtonText = UiText.Get("add.new");
            dialog.SecondaryButtonText = "";
            dialog.DefaultButton = ContentDialogButton.None;
        }

        void ShowForm()
        {
            isPicking = false;
            dialog.Content = form;
            dialog.PrimaryButtonText = UiText.Get("editor.add");
            dialog.SecondaryButtonText = available.Count > 0 ? UiText.Get("add.back") : "";
            dialog.DefaultButton = ContentDialogButton.Primary;
        }

        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (isPicking)
            {
                args.Cancel = true;
                ShowForm();
                return;
            }

            var settings = form.Settings;
            args.Cancel = !TrySave(form, settings, taken, () =>
            {
                service.AddNew(settings, form.DisplayName);
                return true;
            });
            added = args.Cancel ? null : settings.Alias;
        };
        dialog.SecondaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            ShowPicker();
        };

        if (available.Count > 0)
        {
            ShowPicker();
        }
        else
        {
            ShowForm();
        }

        await ShowAsync(window, dialog);
        return added;
    }

    /// <summary>Change a server's display name, its link speed and its entry in the SSH config.</summary>
    /// <param name="startAtLinkSpeed">True to start in the link speed field, for a user who was just asked for it.</param>
    /// <returns>Its name in the SSH config after saving, or null when the user cancelled.</returns>
    public static async Task<string?> EditAsync(Window window, ServerMonitorService service, Server server, bool startAtLinkSpeed)
    {
        if (CreateDialog(window, UiText.Format("editor.edit-title", ("name", server.Name))) is not { } dialog)
        {
            return null;
        }

        string alias = server.Alias;
        var before = server.Host!.Settings;   // this PC has nothing to edit
        var others = service.ConfigNames.Where(name => name != alias).ToList();
        var form = new ServerForm(server, others, window.AppWindow.Id, service.Config.SshDirectory);
        dialog.Content = form;
        if (startAtLinkSpeed)
        {
            dialog.Opened += (_, _) => form.FocusLinkSpeed();
        }

        dialog.PrimaryButtonText = UiText.Get("editor.save");
        dialog.DefaultButton = ContentDialogButton.Primary;

        string? saved = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            // An entry the user left alone isn't checked: ssh may accept what this form wouldn't.
            var settings = form.Settings;
            args.Cancel = !TrySave(form, settings == before ? null : settings, others, () => service.Update(alias, settings, form.DisplayName, form.LinkMegabits));
            saved = args.Cancel ? null : settings.Alias;
        };

        await ShowAsync(window, dialog);
        return saved;
    }

    /// <summary>Ask, then delete a server from the SSH config, and so from the list. Returns true when it was deleted.</summary>
    public static async Task<bool> DeleteAsync(Window window, ServerMonitorService service, string alias)
    {
        bool confirmed = await ConfirmDialog.ConfirmAsync(window,
            UiText.Format("delete.title", ("name", alias)), UiText.Get("delete.body"), UiText.Get("delete.button"));
        if (!confirmed)
        {
            return false;
        }

        try
        {
            service.Delete(alias);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Warn(e, "Couldn't write the SSH config");
            return false;
        }
    }

    // ── Dialogs ─────────────────────────────────────────────────────────
    /// <returns>An empty dialog with Cancel, or null when the window can't show one now.</returns>
    private static ContentDialog? CreateDialog(Window window, string title)
    {
        if (_open || window.Content is not FrameworkElement { XamlRoot: { } xamlRoot } root)
        {
            return null;
        }

        return new ContentDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = root.ActualTheme,
            Title = title,
            CloseButtonText = UiText.Get("kit.dialog.cancel"),
        };
    }

    /// <summary>Show a dialog until it is answered or its window closes.</summary>
    private static async Task ShowAsync(Window window, ContentDialog dialog)
    {
        void OnWindowClosed(object sender, WindowEventArgs args) => dialog.Hide();
        window.Closed += OnWindowClosed;
        _open = true;
        try
        {
            await dialog.ShowAsync();
        }
        finally
        {
            _open = false;
            window.Closed -= OnWindowClosed;
        }
    }

    /// <summary>Check and save what the form says. When that fails, the form shows why.</summary>
    /// <param name="toCheck">The settings to check first, or null for none.</param>
    /// <param name="save">Saves them; false when the server is no longer in the file.</param>
    private static bool TrySave(ServerForm form, SshHostSettings? toCheck, IReadOnlyList<string> taken, Func<bool> save)
    {
        string? problem = form.LinkSpeedProblem ?? (toCheck == null ? null : SshHostRules.Problem(toCheck, taken));
        if (problem != null)
        {
            form.ShowError(UiText.Get(problem));
            return false;
        }

        try
        {
            if (save())
            {
                return true;
            }

            form.ShowError(UiText.Get("editor.gone"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Warn(e, "Couldn't write the SSH config");
            form.ShowError(UiText.Format("editor.write-failed", ("detail", e.Message)));
        }

        return false;
    }
}
