using System.IO;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Config;
using TrayControlForServers.Services.Docker;
using TrayControlForServers.Services.Ssh;
using TrayControlForServers.Services.Storage;
using TrayControlForServers.Services.ThisPc;

namespace TrayControlForServers.Services;

/// <summary>
/// Owns the server list and its connections. The list is the servers the user added, in their order, kept in
/// the app's own settings; what they are comes from the SSH config. Nothing else in that file is connected to.
/// The PC the app runs on can stand above them.
/// <para>All members must be used on the UI thread, where the events are raised too.</para>
/// </summary>
public sealed class ServerMonitorService : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>Editors save in several steps; wait for them to finish before reading.</summary>
    private static readonly TimeSpan FileSettleTime = TimeSpan.FromMilliseconds(500);

    private readonly SshConfigStore _config;
    private readonly ISshLauncher _launcher;
    private readonly Func<List<AddedServer>> _added;
    private readonly Action _saveSettings;
    private readonly IMachine? _machine;
    private readonly Func<bool> _showThisPc;
    private readonly Func<DockerChoice> _docker;
    private readonly Func<DiskLimits> _diskLimits;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, ServerConnection> _connections = new(StringComparer.Ordinal);
    private readonly HashSet<object> _viewers = [];

    /// <summary>Everything the SSH config lists, in its order.</summary>
    private IReadOnlyList<SshHost> _hosts = [];
    private List<Server> _servers = [];
    private ThisPcReader? _thisPcReader;
    private FileSystemWatcher? _watcher;
    private int _fileChange;

    /// <param name="added">The servers the user added, in their order, from the current settings.</param>
    /// <param name="saveSettings">Saves those settings after this service changed the list.</param>
    /// <param name="machine">
    /// The PC the app runs on, or null where it can be read like any server: the launcher then opens a shell on it for
    /// <see cref="Server.ThisPcAlias"/>.
    /// </param>
    /// <param name="showThisPc">Whether the user wants it in the list, from the current settings.</param>
    /// <param name="docker">What the user wants to see of containers, from the current settings.</param>
    /// <param name="diskLimits">When a partition counts as nearly full, from the current settings.</param>
    public ServerMonitorService(SshConfigStore config, ISshLauncher launcher, Func<List<AddedServer>> added, Action saveSettings,
        IMachine? machine, Func<bool> showThisPc, Func<DockerChoice> docker, Func<DiskLimits> diskLimits, TimeProvider? time = null)
    {
        _config = config;
        _launcher = launcher;
        _added = added;
        _saveSettings = saveSettings;
        _machine = machine;
        _showThisPc = showThisPc;
        _docker = docker;
        _diskLimits = diskLimits;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The list, a server's state or its details changed. Views rebuild on it.</summary>
    public event Action? Changed;

    /// <summary>A server has a new reading. Views update their figures in place.</summary>
    public event Action<Server>? ReadingChanged;

    /// <summary>The first window showing readings opened (true), or the last one closed (false).</summary>
    public event Action<bool>? WatchedChanged;

    /// <summary>The servers the user added, in their order.</summary>
    public IReadOnlyList<Server> Servers => _servers;

    /// <summary>The PC the app runs on, or null when the user hid it.</summary>
    public Server? ThisPc { get; private set; }

    /// <summary>What a list shows: this PC, then the servers.</summary>
    public IReadOnlyList<Server> Listed => ThisPc is { } pc ? [pc, .. _servers] : _servers;

    /// <summary>What the SSH config lists and the user hasn't added, in its order.</summary>
    public IReadOnlyList<SshHost> Available => [.. _hosts.Where(h => Find(h.Alias) == null)];

    /// <summary>Every name the SSH config lists, added or not.</summary>
    public IReadOnlyList<string> ConfigNames => [.. _hosts.Select(h => h.Alias)];

    /// <summary>True when the SSH config exists but couldn't be read; the last list is kept.</summary>
    public bool ConfigUnreadable { get; private set; }

    public SshConfigStore Config => _config;

    public Server? Find(string alias) => Listed.FirstOrDefault(s => s.Alias == alias);

    /// <summary>Read the config, connect to the added servers, and follow changes to the SSH files.</summary>
    public void Start()
    {
        Reload();
        WatchFiles();
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        foreach (var connection in _connections.Values)
        {
            connection.Dispose();
        }

        _connections.Clear();
        _thisPcReader?.Dispose();
    }

    // ── Watching ────────────────────────────────────────────────────────
    /// <summary>
    /// A window showing readings opened or closed. While there is one, readings come more
    /// often (<see cref="ReadingPace"/>). Opening one also tries unreachable servers again at once: the user is
    /// looking, so a wait would show stale news.
    /// </summary>
    public void SetViewerActive(object viewer, bool active)
    {
        bool before = _viewers.Count > 0;
        if (active)
        {
            _viewers.Add(viewer);
        }
        else
        {
            _viewers.Remove(viewer);
        }

        bool now = _viewers.Count > 0;
        if (before == now)
        {
            return;
        }

        WatchedChanged?.Invoke(now);
        foreach (var connection in _connections.Values)
        {
            connection.SetWatched(now);
        }

        _thisPcReader?.SetWatched(now);

        if (now)
        {
            RetryWhere(s => s.Failure?.RetriesItself == true);
        }
    }

    /// <summary>The user asked to try a server again.</summary>
    public void Retry(string alias) => RetryWhere(s => s.Alias == alias);

    /// <summary>The user asked whether a server's images have updates.</summary>
    public void CheckImages(string alias) => _connections.GetValueOrDefault(alias)?.CheckImages();

    /// <summary>The user asked to start, stop, restart or recreate containers, and confirmed it where that is needed.</summary>
    public void Act(string alias, DockerAction action) => _connections.GetValueOrDefault(alias)?.Act(action);

    /// <summary>The user picked containers to update.</summary>
    /// <param name="actions">One per stack; they are carried out one after another.</param>
    public void UpdateContainers(string alias, IReadOnlyList<DockerAction> actions) => _connections.GetValueOrDefault(alias)?.Update(actions);

    /// <summary>The user has seen how an action on a stack ended, or takes back an update whose turn hasn't come.</summary>
    public void CloseResult(string alias, string stack)
    {
        if (Find(alias)?.DockerOperations is { } operations && operations.TryGetValue(stack, out var operation) && !operation.IsRunning)
        {
            operations.Remove(stack);
            Changed?.Invoke();
        }
    }

    private void RetryWhere(Func<Server, bool> condition)
    {
        foreach (var server in Listed.Where(condition).ToList())
        {
            _connections.GetValueOrDefault(server.Alias)?.Retry();
        }
    }

    // ── The list ────────────────────────────────────────────────────────
    /// <summary>Put a server that is already in the SSH config at the end of the list, and connect to it.</summary>
    public void AddFromConfig(string alias) => ChangeList(list =>
    {
        if (PlaceOf(alias) < 0)
        {
            list.Add(new AddedServer(alias));
        }
    });

    /// <summary>Take a server off the list and disconnect it. The SSH config keeps it.</summary>
    public void RemoveFromList(string alias) => ChangeList(list => list.RemoveAll(s => s.Name == alias));

    /// <summary>
    /// Move a server next to another one. Only the app's list changes: in the SSH config the order can
    /// decide which options apply, so it is not the app's to rearrange.
    /// </summary>
    /// <param name="after">True to put it after <paramref name="target"/>, false before.</param>
    public void Move(string alias, string target, bool after)
    {
        int from = PlaceOf(alias);
        if (alias == target || from < 0 || PlaceOf(target) < 0)
        {
            return;
        }

        ChangeList(list =>
        {
            var moved = list[from];
            list.RemoveAt(from);
            list.Insert(PlaceOf(target) + (after ? 1 : 0), moved);
        });
    }

    /// <summary>The settings were changed or replaced (Reset settings): follow what they say now.</summary>
    public void SettingsChanged()
    {
        ApplyList();
        Changed?.Invoke();
    }

    private int PlaceOf(string alias) => _added().FindIndex(s => s.Name == alias);

    /// <summary>Change the saved list and follow it.</summary>
    private void ChangeList(Action<List<AddedServer>> change)
    {
        change(_added());
        _saveSettings();
        SettingsChanged();
    }

    // ── Editing the config ──────────────────────────────────────────────
    /// <summary>Write a new server to the SSH config and put it at the end of the list.</summary>
    /// <param name="displayName">What the app calls it, or null for its name in the SSH config.</param>
    /// <exception cref="IOException">The file couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be written.</exception>
    public void AddNew(SshHostSettings settings, string? displayName)
    {
        _config.Add(settings);

        // A name can still be on the list from an entry that was taken out of the file by hand.
        _added().RemoveAll(s => s.Name == settings.Alias);
        _added().Add(new AddedServer(settings.Alias, displayName));
        _saveSettings();
        Reload();

        // The first server may have created the .ssh folder.
        if (_watcher == null)
        {
            WatchFiles();
        }
    }

    /// <summary>
    /// Change what the app keeps about a server and its entry in the SSH config. The file is left alone when
    /// the entry is the same, and the server keeps its place under a new name.
    /// </summary>
    /// <param name="displayName">What the app calls it, or null for its name in the SSH config.</param>
    /// <param name="linkMegabits">Its network link speed, or null when the user didn't enter one.</param>
    /// <param name="showDocker">Whether to show its containers.</param>
    /// <param name="stackFolders">Where its compose stacks are, or null when the user didn't say.</param>
    /// <returns>False when the server had meanwhile been removed from the file.</returns>
    /// <inheritdoc cref="AddNew" path="/exception"/>
    public bool Update(string alias, SshHostSettings settings, string? displayName, int? linkMegabits, bool showDocker, string? stackFolders)
    {
        if (Find(alias) is not { Host: { } host } || (host.Settings != settings && !_config.Update(alias, settings)))
        {
            Reload();
            return false;
        }

        _added()[PlaceOf(alias)] = new AddedServer(settings.Alias, displayName, linkMegabits, showDocker, stackFolders);
        _saveSettings();
        Reload();
        return true;
    }

    /// <summary>Delete a server from the SSH config, and so from the list.</summary>
    /// <inheritdoc cref="AddNew" path="/exception"/>
    public void Delete(string alias)
    {
        _config.Remove(alias);
        _added().RemoveAll(s => s.Name == alias);
        _saveSettings();
        Reload();
    }

    // ── Following the files ─────────────────────────────────────────────
    /// <summary>
    /// Read the config again. A server whose details changed is reconnected, one that is gone is dropped,
    /// and the others keep their connection. A name missing from the file stays in the settings, so a
    /// server that comes back (another tool rewriting the file) is in the list again.
    /// </summary>
    public void Reload()
    {
        try
        {
            _hosts = _config.ReadHosts();
            ConfigUnreadable = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Warn(e, "Couldn't read the SSH config");
            ConfigUnreadable = true;
            ApplyThisPc();
            Changed?.Invoke();
            return;
        }

        ApplyList();
        Changed?.Invoke();
    }

    /// <summary>Make the servers and their connections what the settings and the config say.</summary>
    private void ApplyList()
    {
        ApplyThisPc();

        var servers = new List<Server>();
        foreach (var added in _added())
        {
            if (_hosts.FirstOrDefault(h => h.Alias == added.Name) is not { } host || servers.Exists(s => s.Alias == added.Name))
            {
                continue;
            }

            var server = Find(added.Name) ?? new Server(host);
            if (server.Host?.Settings != host.Settings || server.Host.OtherOptions != host.OtherOptions)
            {
                Disconnect(server);   // connected again below, with the new details
            }

            server.Host = host;
            server.DisplayName = added.DisplayName;
            server.LinkMegabits = added.LinkMegabits;
            server.ShowsDocker = added.ShowDocker;
            server.StackFolders = added.StackFolders;
            servers.Add(server);
        }

        foreach (var gone in _servers.Except(servers))
        {
            Disconnect(gone);
        }

        _servers = servers;
        foreach (var server in _servers)
        {
            Connect(server);
        }
    }

    /// <summary>Connect to a server that isn't connected to yet, and pass on what the settings say about it.</summary>
    private void Connect(Server server)
    {
        server.DiskLimits = _diskLimits();
        var docker = _docker();
        docker = docker with { Show = docker.Show && server.ShowsDocker, StackFolders = server.StackFolders };
        if (_connections.TryGetValue(server.Alias, out var connection))
        {
            connection.SetDocker(docker);
        }
        else
        {
            _connections[server.Alias] = new ServerConnection(server, _launcher, _time, _viewers.Count > 0, docker,
                () => Changed?.Invoke(), () => ReadingChanged?.Invoke(server));
        }
    }

    /// <summary>Show or hide this PC, as the settings say.</summary>
    private void ApplyThisPc()
    {
        if (_showThisPc() && ThisPc == null)
        {
            ThisPc = new Server(null);
            if (_machine != null)
            {
                var pc = ThisPc;
                _thisPcReader = new ThisPcReader(pc, _machine, _time, _viewers.Count > 0, () => ReadingChanged?.Invoke(pc), () => Changed?.Invoke());
            }
        }
        else if (!_showThisPc() && ThisPc != null)
        {
            Disconnect(ThisPc);
            _thisPcReader?.Dispose();
            _thisPcReader = null;
            ThisPc = null;
        }

        if (ThisPc is not { } shown)
        {
            return;
        }

        shown.DiskLimits = _diskLimits();
        if (_machine == null)
        {
            Connect(shown);
        }
    }

    private void Disconnect(Server server)
    {
        if (_connections.Remove(server.Alias, out var connection))
        {
            connection.Dispose();
        }

        server.State = ServerState.Connecting;
        server.Failure = null;
        server.ClearReadings();
    }

    /// <summary>
    /// Follow the .ssh folder: the config, and also known_hosts and the keys, because confirming a
    /// server's identity in a terminal or adding a key is what a stopped server is waiting for.
    /// </summary>
    private void WatchFiles()
    {
        if (!Directory.Exists(_config.SshDirectory))
        {
            return;
        }

        var ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Start needs the UI thread");
        void OnFileEvent(object sender, FileSystemEventArgs e) => ui.Post(_ => _ = OnFilesChangedAsync(), null);

        _watcher = new FileSystemWatcher(_config.SshDirectory)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        _watcher.Changed += OnFileEvent;
        _watcher.Created += OnFileEvent;
        _watcher.Deleted += OnFileEvent;
        _watcher.Renamed += OnFileEvent;
        try
        {
            _watcher.EnableRaisingEvents = true;
        }
        catch (IOException e)
        {
            // Linux allows each user a number of these, which editors and sync tools can use up. The app then only
            // knows of its own changes, and the next server the user adds tries again.
            Logger.Warn(e, "Can't follow changes to the .ssh folder");
            _watcher.Dispose();
            _watcher = null;
        }
    }

    private async Task OnFilesChangedAsync()
    {
        int change = ++_fileChange;
        await Task.Delay(FileSettleTime, _time);
        if (change != _fileChange)
        {
            return;   // more changes followed; the last one does the work
        }

        Reload();
        RetryWhere(s => s.Failure is { RetriesItself: false });
    }
}
