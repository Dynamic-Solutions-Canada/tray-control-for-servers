using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Presentation;

namespace TrayControlForServers.Controls;

/// <summary>How a list says that something on a server needs the user: failing containers, a nearly full partition, updates.</summary>
public static class AttentionVisuals
{
    /// <summary>Segoe Fluent's warning triangle, up arrow and hard drive.</summary>
    private const string ProblemGlyph = "\uE7BA", UpdateGlyph = "\uE74A", DiskGlyph = "\uEDA2";

    /// <summary>An amber triangle for a problem, or an accent arrow for an update.</summary>
    public static FontIcon Icon(bool isProblem, double size) =>
        BuildIcon(isProblem ? ProblemGlyph : UpdateGlyph, isProblem ? "SystemFillColorCautionBrush" : "AccentTextFillColorPrimaryBrush", size);

    /// <summary>The line under a server's name in a table layout (<see cref="AttentionMark.Note"/>), or null for none.</summary>
    public static Grid? Note(Server server)
    {
        var note = Line(AttentionMark.Note(server), spacing: 6);
        if (note != null)
        {
            note.Margin = new Thickness(16, 0, 0, 2);   // under the name, past its dot
            note.HorizontalAlignment = HorizontalAlignment.Left;
        }

        return note;
    }

    /// <summary>The same on the name's own line, for layouts with the figures below it (<see cref="AttentionMark.Badges"/>), or null for none.</summary>
    public static Grid? Badges(Server server)
    {
        var badges = Line(AttentionMark.Badges(server), spacing: 5);
        if (badges != null)
        {
            badges.Margin = new Thickness(0, 0, 4, 0);
            badges.VerticalAlignment = VerticalAlignment.Center;
        }

        return badges;
    }

    /// <summary>Marks beside each other, or null when there are none.</summary>
    private static Grid? Line(IReadOnlyList<AttentionMark> marks, double spacing)
    {
        if (marks.Count == 0)
        {
            return null;
        }

        var line = new Grid { ColumnSpacing = spacing, IsHitTestVisible = false };
        foreach (var mark in marks)
        {
            if (mark.Icon != AttentionIcon.None)
            {
                Add(line, mark.Icon == AttentionIcon.Disk ? BuildIcon(DiskGlyph, "SystemFillColorCautionBrush", 12) : Icon(mark.Icon == AttentionIcon.Problem, 12), GridLength.Auto);
            }

            Add(line, Text(mark.Text), mark.CanShorten ? new GridLength(1, GridUnitType.Star) : GridLength.Auto);
        }

        return line;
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
