using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Storage;

namespace TrayControlForServers.Services.Presentation;

/// <summary>
/// One line of the popup's "Needs attention" list: a failing container, a nearly full partition, or how many more
/// there are. Image updates can wait, so they aren't here and only show beside their server.
/// </summary>
/// <param name="Id">Names the line for UI automation.</param>
/// <param name="Servers">The servers it is about; a click opens the only one, or the list.</param>
/// <param name="Container">The failing container, whose log and menu belong on the line, or null.</param>
public sealed record AttentionItem(string Id, string Title, string Detail, IReadOnlyList<Server> Servers, DockerContainer? Container)
{
    /// <summary>The most containers, and the most partitions, named; the rest are counted, so a server that is down hard can't fill the screen.</summary>
    private const int MostNamed = 5;

    /// <summary>Everything about these servers that needs the user, failing containers first; empty when nothing does.</summary>
    public static IReadOnlyList<AttentionItem> AllOf(IReadOnlyList<Server> servers)
    {
        var failing = servers.SelectMany(s => s.Docker?.Failing.Select(c => (Server: s, Container: c)) ?? []).ToList();
        var full = servers.SelectMany(s => s.NearlyFull.Select(p => (Server: s, Partition: p))).OrderByDescending(f => f.Partition.Percent).ToList();
        var items = new List<AttentionItem>();

        foreach (var (server, container) in failing.Take(MostNamed))
        {
            items.Add(new AttentionItem($"Failing_{server.Alias}_{container.Name}", container.FullName,
                $"{ServerText.Name(server)}  ·  {StateText(server, container)}", [server], container));
        }

        if (failing.Count > MostNamed)
        {
            items.Add(Rest("MoreFailing", UiText.Plural("docker.more-failing", failing.Count - MostNamed), [.. failing.Skip(MostNamed).Select(f => f.Server)]));
        }

        foreach (var (server, partition) in full.Take(MostNamed))
        {
            items.Add(new AttentionItem($"Full_{server.Alias}_{partition.Path}", FullText(partition),
                $"{ServerText.Name(server)}  ·  {UiText.Format("disk.free", ("free", ServerText.Size(partition.FreeBytes)))}", [server], null));
        }

        if (full.Count > MostNamed)
        {
            items.Add(Rest("MoreFull", UiText.Plural("disk.more-full", full.Count - MostNamed), [.. full.Skip(MostNamed).Select(f => f.Server)]));
        }

        return items;
    }

    /// <summary>"/srv/media is 93% full".</summary>
    public static string FullText(Partition partition) =>
        UiText.Format("disk.is-full", ("path", partition.Path), ("percent", ServerText.Percent(partition.Percent)));

    /// <summary>Everything about a server that needs the user, in words, for a screen reader; empty when nothing does.</summary>
    public static string Summary(Server server) =>
        string.Join(", ", new[] { DockerText.Summary(server) }.Concat(server.NearlyFull.Select(FullText)).Where(part => part.Length > 0));

    /// <summary>What the user is having done to a container, or how that failed, before what is wrong with it.</summary>
    private static string StateText(Server server, DockerContainer container) =>
        server.DockerOperations.GetValueOrDefault(container.Stack) is { State: not OperationState.Done } operation && operation.Concerns(container)
            ? DockerText.OperationText(operation)
            : DockerText.StateText(container);

    /// <summary>The line that counts what isn't named.</summary>
    /// <param name="about">The server of each of those, so one can be in it several times.</param>
    private static AttentionItem Rest(string id, string title, IReadOnlyList<Server> about)
    {
        var servers = about.Distinct().ToList();
        return new AttentionItem(id, title, string.Join(", ", servers.Select(ServerText.Name)), servers, null);
    }
}
