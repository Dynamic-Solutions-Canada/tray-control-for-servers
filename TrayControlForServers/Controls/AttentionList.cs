using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Docker;

namespace TrayControlForServers.Controls;

/// <summary>
/// The part of the popup under the servers that names what needs the user: each failing container with its log
/// and what can be done about it one click away, then each nearly full partition. Image updates can wait, so they
/// only show beside their server. Shows nothing when there is nothing.
/// </summary>
/// <param name="panel">Filled by <see cref="Refresh"/>.</param>
/// <param name="servers">The servers to look at, read at every rebuild.</param>
/// <param name="onOpen">Runs when a line about one server is clicked.</param>
/// <param name="onOpenAll">Runs when a line about several servers is clicked.</param>
/// <param name="onLaunched">Runs after a log opened.</param>
/// <param name="act">Carries out what the user picked in a container's menu.</param>
public sealed class AttentionList(Panel panel, Func<IReadOnlyList<Server>> servers, Action<Server> onOpen, Action onOpenAll, Action onLaunched, Action<Server, DockerAction> act)
{
    /// <summary>The most containers, and the most partitions, named here; the rest are counted, so a server that is down hard can't fill the screen.</summary>
    private const int MostNamed = 5;

    public void Refresh()
    {
        panel.Children.Clear();
        var failing = servers().SelectMany(s => s.Docker?.Failing.Select(c => (Server: s, Container: c)) ?? []).ToList();
        var full = servers().SelectMany(s => s.NearlyFull.Select(p => (Server: s, Partition: p))).OrderByDescending(f => f.Partition.Percent).ToList();
        panel.Visibility = failing.Count + full.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (panel.Visibility == Visibility.Collapsed)
        {
            return;
        }

        panel.Children.Add(new TextBlock
        {
            Text = UiText.Get("attention.title"),
            Style = ServerVisuals.Style("BodyStrongTextBlockStyle"),
            Margin = new Thickness(10, 8, 10, 4),
        });

        foreach (var (server, container) in failing.Take(MostNamed))
        {
            AddLine(container.FullName, $"{ServerVisuals.Name(server)}  ·  {StateText(server, container)}",
                () => onOpen(server), [DockerVisuals.LogsButton(server, container, onLaunched), DockerActions.ForContainer(server, container, action => act(server, action))], $"Failing_{server.Alias}_{container.Name}");
        }

        if (failing.Count > MostNamed)
        {
            var rest = failing.Skip(MostNamed).Select(f => f.Server).Distinct().ToList();
            AddLine(UiText.Plural("docker.more-failing", failing.Count - MostNamed), Names(rest), OpenAction(rest), null, "MoreFailing");
        }

        foreach (var (server, partition) in full.Take(MostNamed))
        {
            AddLine(AttentionVisuals.FullText(partition),
                $"{ServerVisuals.Name(server)}  ·  {UiText.Format("disk.free", ("free", ServerVisuals.Size(partition.FreeBytes)))}",
                () => onOpen(server), null, $"Full_{server.Alias}_{partition.Path}");
        }

        if (full.Count > MostNamed)
        {
            var rest = full.Skip(MostNamed).Select(f => f.Server).Distinct().ToList();
            AddLine(UiText.Plural("disk.more-full", full.Count - MostNamed), Names(rest), OpenAction(rest), null, "MoreFull");
        }
    }

    /// <summary>What the user is having done to a container, or how that failed, before what is wrong with it.</summary>
    private static string StateText(Server server, DockerContainer container) =>
        server.DockerOperations.GetValueOrDefault(container.Stack) is { State: not OperationState.Done } operation && operation.Concerns(container)
            ? DockerVisuals.OperationText(operation)
            : DockerVisuals.StateText(container);

    private static string Names(IEnumerable<Server> some) => string.Join(", ", some.Select(ServerVisuals.Name));

    private Action OpenAction(List<Server> about) => about is [var only] ? () => onOpen(only) : onOpenAll;

    /// <param name="buttons">The icon buttons at the end; null, and null in it, for none.</param>
    private void AddLine(string title, string detail, Action onClick, Button?[]? buttons, string id)
    {
        var end = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var button in buttons?.OfType<Button>() ?? [])
        {
            end.Children.Add(button);
        }

        var texts = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock
                {
                    Text = detail,
                    Style = ServerVisuals.Style("CaptionTextBlockStyle"),
                    Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            },
        };
        Grid.SetColumn(texts, 1);
        var line = new Button
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),   // still highlights on hover
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 5, end.Children.Count == 0 ? 10 : (end.Children.Count * RowIconButton.Size) + 14, 5),   // leaves room for the buttons laid over it
            Content = new Grid
            {
                ColumnSpacing = 10,
                ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } },
                Children = { AttentionVisuals.Icon(isProblem: true, 16), texts },
            },
        };
        AutomationProperties.SetName(line, $"{title}, {detail}");
        AutomationProperties.SetAutomationId(line, id);
        line.Click += (_, _) => onClick();

        var row = new Grid { Children = { line } };
        if (end.Children.Count > 0)
        {
            end.Margin = new Thickness(0, 0, 10 - RowIconButton.Inset, 0);   // the last icon ends where the figures do
            row.Children.Add(end);
        }

        panel.Children.Add(row);
    }
}
