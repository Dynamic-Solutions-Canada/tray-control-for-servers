using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIAppKit.Localization;
using WinUIAppKit.Windowing;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Presentation;

namespace TrayControlForServers.Controls;

/// <summary>The menu that starts, stops, restarts, recreates and removes containers and stacks, and the question some of it asks first.</summary>
public static class DockerActions
{
    /// <summary>The menu button of a stack.</summary>
    /// <param name="act">Carries out what the user picked.</param>
    /// <returns>Null when there is nothing to offer.</returns>
    public static Button? ForStack(Server server, DockerStack stack, Action<DockerAction> act) =>
        Build(server, stack.Name, stack.Name, DockerAction.Offered(stack, stack.Containers), verb => act(DockerAction.OnStack(verb, stack)), "StackMenu_" + stack.Name);

    /// <summary>The menu button of a container.</summary>
    /// <param name="act">Carries out what the user picked.</param>
    /// <returns>Null when there is nothing to offer.</returns>
    public static Button? ForContainer(Server server, DockerContainer container, Action<DockerAction> act) =>
        Build(server, container.Stack, container.FullName, DockerAction.Offered(null, [container]), verb => act(DockerAction.OnContainer(verb, container, server.Docker?.StackOf(container))), "ContainerMenu_" + container.Name);

    /// <summary>One action at a time per stack, so its items are unavailable while one runs.</summary>
    private static Button? Build(Server server, string stack, string name, IReadOnlyList<DockerVerb> verbs, Action<DockerVerb> act, string automationId)
    {
        if (verbs.Count == 0)
        {
            return null;
        }

        bool isBusy = server.DockerOperations.TryGetValue(stack, out var operation) && operation.IsUnderWay;
        var items = new List<MenuFlyoutItemBase>();
        foreach (var verb in verbs)
        {
            if (verb is DockerVerb.Recreate or DockerVerb.Down or DockerVerb.Remove)
            {
                items.Add(new MenuFlyoutSeparator());
            }

            items.Add(RowMenu.Item(DockerText.VerbKey(verb), verb + "Item", isBusy ? null : () => act(verb)));
        }

        return RowMenu.Button(name, automationId, items);
    }

    /// <summary>
    /// Ask before something is taken away, naming what is affected. True at once for the rest. No, without asking, while
    /// the window has a dialog open: the popup can ask for this at any time, and a window can't show two.
    /// </summary>
    public static async Task<bool> ConfirmAsync(Window window, DockerAction action)
    {
        if (!action.NeedsConfirmation)
        {
            return true;
        }

        if (FormDialog.IsOpen)
        {
            return false;
        }

        var (title, body, button) = DockerText.Confirmation(action, canKeep: true);
        return await ConfirmDialog.ConfirmAsync(window, title, body, button);
    }
}
