using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;

namespace TrayControlForServers.Controls;

/// <summary>A dialog with something to fill in or pick. Plain questions use the kit's ConfirmDialog.</summary>
public static class FormDialog
{
    /// <summary>One dialog at a time: WinUI allows no second one in a window.</summary>
    private static bool _open;

    /// <summary>True while one is open. The kit's ConfirmDialog doesn't know about these, so a question that can come from another window checks this first.</summary>
    public static bool IsOpen => _open;

    /// <summary>A dialog with a Cancel button; the caller adds the rest.</summary>
    /// <returns>Null while another dialog is open or the window isn't ready.</returns>
    public static ContentDialog? Create(Window window, string title)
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

    /// <summary>Show a dialog until it is answered or its window closes, which counts as no answer.</summary>
    public static async Task<ContentDialogResult> ShowAsync(Window window, ContentDialog dialog)
    {
        void OnWindowClosed(object sender, WindowEventArgs args) => dialog.Hide();
        window.Closed += OnWindowClosed;
        _open = true;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            _open = false;
            window.Closed -= OnWindowClosed;
        }
    }
}
