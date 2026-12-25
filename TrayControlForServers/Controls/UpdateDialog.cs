using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Presentation;

namespace TrayControlForServers.Controls;

/// <summary>
/// Picking which of a server's containers to update: those with a newer image, under their stacks. It is the
/// question too, so nothing asks again afterwards.
/// </summary>
public static class UpdateDialog
{
    /// <summary>How tall the list gets before it scrolls.</summary>
    private const double MostListHeight = 380;

    /// <returns>One action per stack; none when the user cancelled.</returns>
    public static async Task<IReadOnlyList<DockerAction>> AskAsync(Window window, Server server)
    {
        var stacks = UpdateChoice.ByStack(server.Docker, stack => server.DockerOperations.TryGetValue(stack, out var operation) && operation.IsUnderWay);
        if (stacks.Count == 0 || FormDialog.Create(window, UiText.Format("update.title", ("name", ServerText.Name(server)))) is not { } dialog)
        {
            return [];
        }

        var all = new List<Choice>();
        var groups = new List<(CheckBox Box, List<Choice> Choices)>();
        var list = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 16, 0) };   // room for the scroll bar
        CheckBox AddGroup(Panel panel, string text, List<Choice> choices, string automationId)
        {
            var box = new CheckBox { Content = new TextBlock { Text = text, Style = ServerVisuals.Style("BodyStrongTextBlockStyle"), TextTrimming = TextTrimming.CharacterEllipsis } };
            AutomationProperties.SetName(box, text);
            AutomationProperties.SetAutomationId(box, automationId);
            box.Click += (_, _) =>
            {
                Pick(choices, !choices.Where(c => c.Box.IsEnabled).All(c => c.Box.IsChecked == true));
                Show();
            };
            groups.Add((box, choices));
            panel.Children.Add(box);
            return box;
        }

        void Show()
        {
            foreach (var (box, choices) in groups)
            {
                ShowGroup(box, choices);
            }

            int picked = all.Where(c => c.Box.IsChecked == true).Sum(c => c.Containers.Count);
            dialog.PrimaryButtonText = UiText.Plural("update.confirm", picked);
            dialog.IsPrimaryButtonEnabled = picked > 0;
        }

        var top = new StackPanel { Spacing = 8 };
        top.Children.Add(new TextBlock { Text = UiText.Get("update.body"), TextWrapping = TextWrapping.Wrap });
        AddGroup(top, UiText.Get("update.select-all"), all, "UpdateAll");
        foreach (var (stack, offered) in stacks)
        {
            var choices = offered.Select(BuildChoice).ToList();
            AddGroup(list, stack.Name.Length > 0 ? stack.Name : UiText.Get("docker.no-stack"), choices, "UpdateStack_" + stack.Name).Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 10, 0, 0);
            foreach (var choice in choices)
            {
                choice.Box.Click += (_, _) => Show();
                list.Children.Add(choice.Box);
                all.Add(choice);
            }
        }

        top.Children.Add(new ScrollViewer { Content = list, MaxHeight = MostListHeight });
        dialog.Content = top;
        Show();
        return await FormDialog.ShowAsync(window, dialog) == ContentDialogResult.Primary
            ? DockerAction.Updates(all.Where(c => c.Box.IsChecked == true).SelectMany(c => c.Containers))
            : [];
    }

    /// <summary>The check box of one choice, with its image and what there is to know about it.</summary>
    private static Choice BuildChoice(UpdateChoice choice)
    {
        string note = choice.NoteKey == null ? "" : UiText.Get(choice.NoteKey);
        var texts = new StackPanel { Children = { new TextBlock { Text = choice.Title, TextTrimming = TextTrimming.CharacterEllipsis }, Caption(choice.Image) } };
        if (note.Length > 0)
        {
            texts.Children.Add(Caption(note));
        }

        var box = new CheckBox { Content = texts, IsEnabled = choice.CanPick, IsChecked = choice.IsPicked, Margin = new Thickness(28, 0, 0, 0) };
        AutomationProperties.SetName(box, string.Join(", ", new[] { choice.FullName, choice.Image, note }.Where(t => t.Length > 0)));
        AutomationProperties.SetAutomationId(box, "Update_" + choice.Id);
        return new Choice(choice.Containers, box);
    }

    private static void Pick(IEnumerable<Choice> choices, bool pick)
    {
        foreach (var choice in choices.Where(c => c.Box.IsEnabled))
        {
            choice.Box.IsChecked = pick;
        }
    }

    /// <summary>Ticked when all of its containers are, a dash when only some are.</summary>
    private static void ShowGroup(CheckBox box, List<Choice> choices)
    {
        var possible = choices.Where(c => c.Box.IsEnabled).ToList();
        int picked = possible.Count(c => c.Box.IsChecked == true);
        box.IsEnabled = possible.Count > 0;
        box.IsChecked = picked == 0 ? false : picked == possible.Count ? true : null;
    }

    private static TextBlock Caption(string text) => new()
    {
        Text = text,
        Style = ServerVisuals.Style("CaptionTextBlockStyle"),
        Foreground = ServerVisuals.Brush("TextFillColorSecondaryBrush"),
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>A service's containers and their check box.</summary>
    private sealed record Choice(IReadOnlyList<DockerContainer> Containers, CheckBox Box);
}
