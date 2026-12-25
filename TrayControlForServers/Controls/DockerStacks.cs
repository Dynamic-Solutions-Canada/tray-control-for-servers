using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Presentation;

namespace TrayControlForServers.Controls;

/// <summary>
/// A server's containers on its page: one expander per compose stack, open where a container fails or an action
/// shows until the user says otherwise. Updates can wait, so the count in the header is enough for those.
/// </summary>
/// <param name="panel">Filled by <see cref="Refresh"/>.</param>
/// <param name="filter">What the user is looking for, read at every rebuild.</param>
/// <param name="sort">The order they chose, read at every rebuild.</param>
/// <param name="act">Carries out what the user picked in a menu.</param>
/// <param name="closeResult">Puts away how the last action on a stack ended.</param>
public sealed class DockerStacks(Panel panel, Func<StackFilter> filter, Func<StackSort> sort, Action<DockerAction> act, Action<string> closeResult)
{
    /// <summary>The stacks the user opened or closed, by name. Kept through rebuilds, for as long as the page.</summary>
    private readonly Dictionary<string, bool> _chosen = new(StringComparer.Ordinal);

    /// <summary>
    /// The same during a search, which opens the stacks with a match inside. Kept apart, so that ending the search brings
    /// back how the list was, and forgotten when the text changes.
    /// </summary>
    private readonly Dictionary<string, bool> _chosenInSearch = new(StringComparer.Ordinal);
    private string _searched = "";

    /// <summary>The stacks shown now, by name.</summary>
    private readonly Dictionary<string, Expander> _shown = new(StringComparer.Ordinal);

    /// <summary>The actions shown now.</summary>
    private readonly List<DockerOperationView> _operations = [];

    /// <summary>Show how far the actions under way are, without rebuilding anything.</summary>
    public void ShowProgress() => _operations.ForEach(view => view.Refresh());

    /// <summary>The user opened or closed a stack.</summary>
    public event Action? OpenChanged;

    /// <summary>True when every stack that is shown is open.</summary>
    public bool AreAllOpen => _shown.Count > 0 && _shown.Values.All(e => e.IsExpanded);

    /// <summary>Open or close every stack that is shown; those a search or filter hides stay as they are. Shows at the next refresh.</summary>
    public void SetAllOpen(bool open)
    {
        var choices = Choices;
        foreach (string name in _shown.Keys)
        {
            choices[name] = open;
        }
    }

    /// <summary>What the user opened and closed in the list as it is now.</summary>
    private Dictionary<string, bool> Choices => _searched.Length > 0 ? _chosenInSearch : _chosen;

    public void Refresh(Server server)
    {
        panel.Children.Clear();
        _operations.Clear();
        _shown.Clear();
        if (server.Docker is not { } docker)
        {
            return;
        }

        // An action that failed halfway can leave its stack without containers; its result still matters.
        foreach (string stack in server.DockerOperations.Keys.Where(name => docker.Stacks.All(s => s.Name != name)))
        {
            panel.Children.Add(BuildOperation(server, stack)!);
        }

        string? message = docker.Access switch
        {
            DockerAccess.Denied => "docker.no-access",
            DockerAccess.NotRunning => "docker.not-answering",
            _ => docker.Stacks.Count == 0 ? "docker.empty" : null,
        };
        if (message != null)
        {
            ShowMessage(message);
            return;
        }

        var wanted = filter();
        if (wanted.Text != _searched)
        {
            _searched = wanted.Text;
            _chosenInSearch.Clear();
        }

        var stacks = wanted.Apply(docker.Stacks, sort(), server.DockerOperations.ContainsKey);
        bool isGrouped = sort() == StackSort.Status && docker.Stacks.Count > 1;   // a heading over a single stack says nothing new
        StackStatus? group = null;
        foreach (var stack in stacks)
        {
            if (isGrouped && stack.Status != group)
            {
                group = stack.Status;
                panel.Children.Add(BuildHeading(stack.Status, stacks.Count(s => s.Status == group), isFirst: panel.Children.Count == 0));
            }

            panel.Children.Add(BuildStack(server, stack, wanted.IsInside(stack)));
        }

        if (stacks.Count == 0)
        {
            ShowMessage("stacks.no-match");
        }
    }

    /// <summary>What the stacks under it have in common, and how many there are.</summary>
    private static TextBlock BuildHeading(StackStatus status, int count, bool isFirst)
    {
        string text = UiText.Get(status switch
        {
            StackStatus.Failing => "stacks.show-failing",
            StackStatus.Updates => "stacks.show-updates",
            StackStatus.Healthy => "stacks.healthy",
            _ => "stacks.show-stopped",
        });
        var heading = Caption($"{text}  ·  {count}");
        heading.Margin = new Thickness(2, isFirst ? 4 : 10, 0, 2);
        AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level3);
        return heading;
    }

    private void ShowMessage(string key) => panel.Children.Add(new Border
    {
        Style = ServerVisuals.Style("CardBorderStyle"),
        Child = new TextBlock
        {
            Text = UiText.Get(key),
            TextWrapping = TextWrapping.Wrap,
            Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush"),
        },
    });

    /// <summary>What the user had done to a stack, or null when there is nothing to tell.</summary>
    private Border? BuildOperation(Server server, string stack)
    {
        if (!server.DockerOperations.TryGetValue(stack, out var operation))
        {
            return null;
        }

        var view = new DockerOperationView(operation, () => closeResult(stack));
        _operations.Add(view);
        return view.Element;
    }

    /// <param name="hasMatchInside">True when the search found something in it, which opens it.</param>
    private Expander BuildStack(Server server, DockerStack stack, bool hasMatchInside)
    {
        var choices = Choices;
        var underWay = server.DockerOperations.GetValueOrDefault(stack.Name) is { IsUnderWay: true } last ? last : null;
        string name = stack.Name.Length > 0 ? stack.Name : UiText.Get("docker.no-stack");
        string summary = DockerText.Summary(stack.Failing, stack.Updates);
        bool needsUser = summary.Length > 0;
        if (!needsUser)
        {
            int running = stack.Containers.Count(c => c.IsRunning);
            summary = running > 0 ? UiText.Plural("docker.running-count", running) : UiText.Get("docker.stopped");
        }

        if (underWay != null)
        {
            summary = DockerText.OperationText(underWay);   // the stack may be closed
        }

        var header = Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto);
        Add(header, new TextBlock { Text = name, Style = ServerVisuals.Style("BodyStrongTextBlockStyle"), TextTrimming = TextTrimming.CharacterEllipsis }, 0);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Caption(summary) } };
        if (needsUser && underWay == null)
        {
            right.Children.Insert(0, AttentionVisuals.Icon(stack.Failing > 0, 14));
        }

        Add(header, right, 1);
        if (DockerActions.ForStack(server, stack, Act) is { } menu)
        {
            Add(header, menu, 2);
        }

        var rows = new StackPanel { Spacing = 8 };
        var operation = BuildOperation(server, stack.Name);
        if (operation != null)
        {
            rows.Children.Add(operation);
        }

        foreach (var container in stack.Containers)
        {
            rows.Children.Add(BuildContainer(server, container));
        }

        var expander = new Expander
        {
            Header = header,
            Content = rows,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsExpanded = choices.TryGetValue(stack.Name, out bool chosen) ? chosen : hasMatchInside || stack.Failing > 0 || (operation != null && underWay?.State != OperationState.Waiting),
        };
        expander.Expanding += (_, _) => choices[stack.Name] = true;
        expander.Collapsed += (_, _) => choices[stack.Name] = false;
        AutomationProperties.SetName(expander, $"{name}, {summary}");
        AutomationProperties.SetAutomationId(expander, "Stack_" + stack.Name);
        expander.RegisterPropertyChangedCallback(Expander.IsExpandedProperty, (_, _) => OpenChanged?.Invoke());
        _shown[stack.Name] = expander;
        return expander;
    }

    /// <summary>Open the stack, where the progress shows, and do it.</summary>
    private void Act(DockerAction action)
    {
        _chosen[action.Stack] = _chosenInSearch[action.Stack] = true;
        act(action);
    }

    /// <summary>One container: its name over its image, what it is doing, its log, and what can be done to it.</summary>
    private Grid BuildContainer(Server server, DockerContainer container)
    {
        var row = Columns(new GridLength(3, GridUnitType.Star), new GridLength(2, GridUnitType.Star), GridLength.Auto);
        Add(row, new StackPanel
        {
            Children = { new TextBlock { Text = container.ShortName, TextTrimming = TextTrimming.CharacterEllipsis }, Caption(container.Image) },
        }, 0);

        var states = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        states.Children.Add(StateLine(DockerText.StateText(container), container.Problem != ContainerProblem.None ? AttentionVisuals.Icon(isProblem: true, 12) : null));
        if (container.HasUpdate)
        {
            states.Children.Add(StateLine(UiText.Get("docker.update-available"), AttentionVisuals.Icon(isProblem: false, 12)));
        }

        Add(row, states, 1);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { DockerVisuals.LogsButton(server, container, null) } };
        if (DockerActions.ForContainer(server, container, Act) is { } menu)
        {
            buttons.Children.Add(menu);
        }

        Add(row, buttons, 2);
        return row;
    }

    /// <summary>What a container is doing, after its icon when it has one. Long wordings wrap, so none is cut off.</summary>
    private static Grid StateLine(string text, FontIcon? icon)
    {
        var line = Columns(GridLength.Auto, new GridLength(1, GridUnitType.Star));
        line.ColumnSpacing = icon == null ? 0 : 6;
        if (icon != null)
        {
            Add(line, icon, 0);
        }

        var caption = Caption(text);
        caption.TextWrapping = TextWrapping.Wrap;
        Add(line, caption, 1);
        return line;
    }

    // ── Building blocks ─────────────────────────────────────────────────
    private static TextBlock Caption(string text)
    {
        var caption = new TextBlock
        {
            Text = text,
            Style = ServerVisuals.Style("CaptionTextBlockStyle"),
            Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(caption, text);   // image names are often longer than their column
        return caption;
    }

    private static Grid Columns(params GridLength[] widths)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        foreach (var width in widths)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        }

        return grid;
    }

    private static void Add(Grid grid, FrameworkElement part, int column)
    {
        Grid.SetColumn(part, column);
        grid.Children.Add(part);
    }
}
