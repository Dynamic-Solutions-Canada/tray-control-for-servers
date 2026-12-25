using System.Globalization;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;

namespace TrayControlForServers.Services.Presentation;

/// <summary>The small picture before a mark's text.</summary>
public enum AttentionIcon
{
    None,
    Problem,
    Update,
    Disk,
}

/// <summary>A piece of what a list says beside a server's name about what needs the user.</summary>
/// <param name="CanShorten">True for a text that gives way when there is no room.</param>
public sealed record AttentionMark(AttentionIcon Icon, string Text, bool CanShorten = false)
{
    /// <summary>
    /// The line under a server's name in a table layout; empty when nothing needs the user, so a list of healthy servers
    /// stays calm. The most pressing matter is in words, and one beside failing containers is only an icon and a figure;
    /// a path needs the whole line. More doesn't fit beside the figures in every language. The popup and the server's page name everything.
    /// </summary>
    public static IReadOnlyList<AttentionMark> Note(Server server)
    {
        int failing = server.Docker?.Failing.Count() ?? 0, updates = server.Docker?.Updates ?? 0;
        var fullest = server.NearlyFull.FirstOrDefault();
        if (failing == 0 && fullest != null)
        {
            // A long path is cut short, never the percentage.
            return
            [
                new(AttentionIcon.Problem, fullest.Path, CanShorten: true),
                new(AttentionIcon.None, UiText.Format("disk.full", ("percent", ServerText.Percent(fullest.Percent)))),
            ];
        }

        if (failing == 0)
        {
            return updates > 0 ? [new(AttentionIcon.Update, DockerText.Summary(0, updates), CanShorten: true)] : [];
        }

        var words = new AttentionMark(AttentionIcon.Problem, DockerText.Summary(failing, 0), CanShorten: true);
        return fullest != null ? [words, Full(fullest.Percent)]
            : updates > 0 ? [words, Count(AttentionIcon.Update, updates)]
            : [words];
    }

    /// <summary>
    /// The same on the name's own line, for layouts with the figures below it: an icon and a figure for each matter.
    /// The row's tooltip and accessible name have the words. Empty when nothing needs the user.
    /// </summary>
    public static IReadOnlyList<AttentionMark> Badges(Server server)
    {
        var badges = new List<AttentionMark>();
        if (server.Docker?.Failing.Count() is > 0 and var failing)
        {
            badges.Add(Count(AttentionIcon.Problem, failing));
        }

        if (server.NearlyFull.FirstOrDefault() is { } fullest)
        {
            badges.Add(Full(fullest.Percent));
        }

        if (server.Docker?.Updates is > 0 and var updates)
        {
            badges.Add(Count(AttentionIcon.Update, updates));
        }

        return badges;
    }

    private static AttentionMark Count(AttentionIcon icon, int count) => new(icon, count.ToString(CultureInfo.CurrentCulture));

    private static AttentionMark Full(int percent) => new(AttentionIcon.Disk, ServerText.Percent(percent));
}
