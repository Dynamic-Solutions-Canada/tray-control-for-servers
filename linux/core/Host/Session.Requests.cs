using System.Text.Json;
using TrayControlForServers.Core.Protocol;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Config;
using TrayControlForServers.Services.Docker;
using WinUIAppKit.Localization;

namespace TrayControlForServers.Core.Host;

// What the interface can ask for.
public sealed partial class Session
{
    /// <summary>The fastest link speed the form takes, in Mbit/s (1 Tbit/s), as on Windows; more is a typing mistake.</summary>
    private const int MaxLinkMegabits = 1_000_000;

    /// <summary>Do what a line from the interface says, and answer when it has an id.</summary>
    public void Handle(string line)
    {
        try
        {
            var request = new Request(line);
            string? error = Do(request);
            if (request.Id is { } id)
            {
                SendViews();   // so what it changed is there before its answer
                _writer.Send(new ReplyMessage(id, error));
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
        {
            Logger.Error(e, "A request that makes no sense");
        }
    }

    /// <returns>Why it wasn't done, to show the user, or null.</returns>
    private string? Do(Request request)
    {
        switch (request.Command)
        {
            // Windows
            case "viewer": SetViewer(request.Text("viewer"), request.Flag("isOpen") == true); return null;
            case "openPage": OpenPage(request); return null;
            case "closePage": _page = null; return null;

            // The list
            case "retry": _service.Retry(request.Text("alias")); return null;
            case "addFromConfig": _service.AddFromConfig(request.Text("alias")); return null;
            case "addNew": return AddNew(request);
            case "update": return Update(request);
            case "remove": _service.RemoveFromList(request.Text("alias")); return null;
            case "delete": return Write(() => { _service.Delete(request.Text("alias")); return true; });
            case "move": _service.Move(request.Text("alias"), request.Text("target"), request.Flag("isAfter") == true); return null;

            // Containers
            case "checkImages": _service.CheckImages(request.Text("alias")); return null;
            case "act": Act(request); return null;
            case "updateContainers": UpdateContainers(request); return null;
            case "closeResult": _service.CloseResult(request.Text("alias"), request.Text("stack")); return null;

            // Settings
            case "changeSettings": ChangeSettings(request); return null;
            case "reset": Reset(); return null;

            default: throw new ArgumentException($"Unknown command {request.Command}");
        }
    }

    // ── Windows ─────────────────────────────────────────────────────────
    private void SetViewer(string viewer, bool isOpen)
    {
        if (isOpen ? _viewers.Add(viewer) : _viewers.Remove(viewer))
        {
            _service.SetViewerActive(viewer, isOpen);
            if (isOpen)
            {
                SendViews();   // figures aren't sent while nobody looks, so catch up
            }
        }
    }

    /// <summary>Show a server's page, or change what is looked for on the open one.</summary>
    private void OpenPage(Request request)
    {
        var show = Choice(request, "show", StackShow.All);
        _page = (request.Text("alias"), new StackFilter(request.TextOrNull("text") ?? "", show));
        SendViews();
    }

    // ── The list ────────────────────────────────────────────────────────
    private string? AddNew(Request request)
    {
        var host = request.Host();
        return Problem(host, _service.ConfigNames)
            ?? Write(() => { _service.AddNew(host, request.TextOrNull("displayName")); return true; });
    }

    /// <summary>Save what the Edit form says. An entry that can't be edited here stays as it is, whatever the request says.</summary>
    private string? Update(Request request)
    {
        string alias = request.Text("alias");
        if (_service.Find(alias)?.Host is not { } entry)
        {
            return UiText.Get("editor.gone");
        }

        if (LinkSpeed(request, out int? megabits) is { } problem)
        {
            return problem;
        }

        string? folders = request.TextOrNull("stackFolders");
        if (StackFolders.Problem(folders) is { } key)
        {
            return UiText.Get(key);
        }

        // An entry the user left alone isn't checked: ssh may accept what this form wouldn't.
        var host = entry.CanEdit ? request.Host() : entry.Settings;
        return (host == entry.Settings ? null : Problem(host, _service.ConfigNames.Where(name => name != alias)))
            ?? Write(() => _service.Update(alias, host, request.TextOrNull("displayName"), megabits, request.Flag("showDocker") ?? true, folders));
    }

    private static string? LinkSpeed(Request request, out int? megabits)
    {
        megabits = null;
        if (request.TextOrNull("linkSpeed") is not { } text)
        {
            return null;
        }

        if (!int.TryParse(text, System.Globalization.NumberStyles.None, null, out int number) || number is < 1 or > MaxLinkMegabits)
        {
            return UiText.Get("editor.link-speed-invalid");
        }

        megabits = number;
        return null;
    }

    private static string? Problem(SshHostSettings host, IEnumerable<string> taken) =>
        SshHostRules.Problem(host, taken) is { } key ? UiText.Get(key) : null;

    /// <summary>Change the SSH config.</summary>
    /// <param name="write">Does it; false when the server is no longer in the file.</param>
    private static string? Write(Func<bool> write)
    {
        try
        {
            return write() ? null : UiText.Get("editor.gone");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Warn(e, "Couldn't write the SSH config");
            return UiText.Format("editor.write-failed", ("detail", e.Message));
        }
    }

    // ── Containers ──────────────────────────────────────────────────────
    /// <summary>Start, stop, recreate or remove a container or, without one named, a whole stack. The interface has asked first where needed.</summary>
    private void Act(Request request)
    {
        var verb = Enum.Parse<DockerVerb>(request.Text("verb"), ignoreCase: true);
        if (_service.Find(request.Text("alias")) is not { Docker: { } docker } server)
        {
            return;
        }

        // What it is about may be gone, or be in another state than when the menu was opened.
        if (request.TextOrNull("container") is { } name)
        {
            if (docker.Containers.FirstOrDefault(c => c.Name == name) is { } container && DockerAction.Offered(null, [container]).Contains(verb))
            {
                _service.Act(server.Alias, DockerAction.OnContainer(verb, container, docker.StackOf(container)));
            }
        }
        else if (docker.Stacks.FirstOrDefault(s => s.Name == request.Text("stack")) is { } stack && DockerAction.Offered(stack, stack.Containers).Contains(verb))
        {
            _service.Act(server.Alias, DockerAction.OnStack(verb, stack));
        }
    }

    private void UpdateContainers(Request request)
    {
        if (_service.Find(request.Text("alias")) is { Docker: { } docker } server)
        {
            var names = request.Texts("containers").ToHashSet();
            var picked = docker.Containers.Where(c => names.Contains(c.Name) && DockerAction.CanUpdate(c));
            _service.UpdateContainers(server.Alias, DockerAction.Updates(picked));
        }
    }
}
