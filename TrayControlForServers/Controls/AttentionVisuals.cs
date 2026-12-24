using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Storage;

namespace TrayControlForServers.Controls;

/// <summary>How a list says that something on a server needs the user: failing containers, a nearly full partition, updates.</summary>
public static class AttentionVisuals
{
    /// <summary>Segoe Fluent's warning triangle, up arrow and hard drive.</summary>
    private const string ProblemGlyph = "\uE7BA", UpdateGlyph = "\uE74A", DiskGlyph = "\uEDA2";

    /// <summary>An amber triangle for a problem, or an accent arrow for an update.</summary>
    public static FontIcon Icon(bool isProblem, double size) =>
        BuildIcon(isProblem ? ProblemGlyph : UpdateGlyph, isProblem ? "SystemFillColorCautionBrush" : "AccentTextFillColorPrimaryBrush", size);

    /// <summary>"/srv/media is 93% full".</summary>
    public static string FullText(Partition partition) =>
        UiText.Format("disk.is-full", ("path", partition.Path), ("percent", ServerVisuals.Percent(partition.Percent)));

    /// <summary>Everything about a server that needs the user, in words, for a screen reader; empty when nothing does.</summary>
    public static string Summary(Server server) =>
        string.Join(", ", new[] { DockerVisuals.Summary(server) }.Concat(server.NearlyFull.Select(FullText)).Where(part => part.Length > 0));

    /// <summary>
    /// The line under a server's name in a table layout; null when nothing needs the user, so a list of healthy servers
    /// stays calm. The most pressing matter is in words, and one beside failing containers is only an icon and a figure;
    /// a path needs the whole line. More doesn't fit beside the figures in every language. The popup and the server's page name everything.
    /// </summary>
    public static Grid? Note(Server server)
    {
        int failing = server.Docker?.Failing.Count() ?? 0, updates = server.Docker?.Updates ?? 0;
        var fullest = server.NearlyFull.FirstOrDefault();
        if (failing + updates == 0 && fullest == null)
        {
            return null;
        }

        var note = new Grid
        {
            ColumnSpacing = 6,
            Margin = new Thickness(16, 0, 0, 2),   // under the name, past its dot
            HorizontalAlignment = HorizontalAlignment.Left,
            IsHitTestVisible = false,
        };
        var star = new GridLength(1, GridUnitType.Star);
        Add(note, Icon(isProblem: failing > 0 || fullest != null, 12), GridLength.Auto);
        if (failing > 0)
        {
            Add(note, Text(DockerVisuals.Summary(failing, 0)), star);
        }
        else if (fullest != null)
        {
            // A long path is cut short, never the percentage.
            Add(note, Text(fullest.Path), star);
            Add(note, Text(UiText.Format("disk.full", ("percent", ServerVisuals.Percent(fullest.Percent)))), GridLength.Auto);
        }
        else
        {
            Add(note, Text(DockerVisuals.Summary(0, updates)), star);
        }

        if (failing > 0 && fullest != null)
        {
            Add(note, BuildIcon(DiskGlyph, "SystemFillColorCautionBrush", 12), GridLength.Auto);
            Add(note, Text(ServerVisuals.Percent(fullest.Percent)), GridLength.Auto);
        }
        else if (failing > 0 && updates > 0)
        {
            Add(note, Icon(isProblem: false, 12), GridLength.Auto);
            Add(note, Text(updates.ToString(CultureInfo.CurrentCulture)), GridLength.Auto);
        }

        return note;
    }

    /// <summary>
    /// The same on the name's own line, for layouts with the figures below it: an icon and a figure for each matter.
    /// The row's tooltip and accessible name have the words. Null when nothing needs the user.
    /// </summary>
    public static Grid? Badges(Server server)
    {
        int failing = server.Docker?.Failing.Count() ?? 0, updates = server.Docker?.Updates ?? 0;
        var badges = new Grid { ColumnSpacing = 5, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        if (failing > 0)
        {
            AddBadge(badges, Icon(isProblem: true, 12), failing.ToString(CultureInfo.CurrentCulture));
        }

        if (server.NearlyFull.FirstOrDefault() is { } fullest)
        {
            AddBadge(badges, BuildIcon(DiskGlyph, "SystemFillColorCautionBrush", 12), ServerVisuals.Percent(fullest.Percent));
        }

        if (updates > 0)
        {
            AddBadge(badges, Icon(isProblem: false, 12), updates.ToString(CultureInfo.CurrentCulture));
        }

        return badges.Children.Count > 0 ? badges : null;
    }

    private static void AddBadge(Grid badges, FontIcon icon, string figure)
    {
        Add(badges, icon, GridLength.Auto);
        Add(badges, Text(figure), GridLength.Auto);
    }

    private static FontIcon BuildIcon(string glyph, string brush, double size)
    {
        var icon = new FontIcon { Glyph = glyph, FontSize = size, Foreground = ServerVisuals.Brush(brush), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);   // the text beside it says the same
        return icon;
    }

    private static void Add(Grid note, FrameworkElement part, GridLength width)
    {
        Grid.SetColumn(part, note.ColumnDefinitions.Count);
        note.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        note.Children.Add(part);
    }

    private static TextBlock Text(string text)
    {
        var label = new TextBlock
        {
            Text = text,
            Style = ServerVisuals.Style("CaptionTextBlockStyle"),
            Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush"),
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        AutomationProperties.SetAccessibilityView(label, AccessibilityView.Raw);   // part of the row's own name, in words
        return label;
    }
}
