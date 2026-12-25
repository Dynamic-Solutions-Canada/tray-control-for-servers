using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TrayControlForServers.Tests;

/// <summary>
/// The core as the interface runs it: a process of its own, lines in and out. Its home folder is a temporary one, and
/// its ssh is a script that runs what it is given in a shell here, so no server is ever contacted.
/// </summary>
internal sealed class CoreProcess : IDisposable
{
    private const string FakeSsh = """
        #!/bin/sh
        # Skip the options up to "--"; then come the server's name and the command.
        while [ "$1" != "--" ]; do shift; done
        case "$2" in
            refused) echo "ssh: connect to host refused port 22: Connection refused" >&2; exit 255 ;;
            *) exec sh -c "$3" ;;
        esac
        """;

    private const string PlantedProgram = """
        #!/bin/sh
        touch "$0.ran"
        """;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly Process _process;
    private readonly BlockingCollection<JsonNode> _messages = [];
    private readonly List<string> _log = [];
    private int _lastId;

    /// <param name="home">Its home folder, from <see cref="NewHome"/>.</param>
    /// <param name="languages">The desktop's languages.</param>
    public CoreProcess(string home, string languages = "en-US", string decimalSign = ".")
    {
        Home = home;
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = home,
        };

        // Started with "dotnet x.dll" this program is dotnet, which needs to know what to run.
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
        {
            start.ArgumentList.Add(typeof(CoreProcess).Assembly.Location);
        }

        foreach (string argument in new[] { "core", "--config", Path.Combine(home, "config"), "--ssh", Path.Combine(home, ".ssh"), "--languages", languages, "--decimal", decimalSign })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["PATH"] = $"{Path.Combine(home, "bin")}:{Environment.GetEnvironmentVariable("PATH")}";
        _process = Process.Start(start)!;
        _process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                _messages.Add(JsonNode.Parse(e.Data)!);
            }
        };
        _process.ErrorDataReceived += (_, e) =>
        {
            lock (_log)
            {
                _log.Add(e.Data ?? "");
            }
        };
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    public string Home { get; }

    public string SettingsPath => Path.Combine(Home, "config", "settings.json");

    public string ConfigPath => Path.Combine(Home, ".ssh", "config");

    /// <summary>What the core logged until now.</summary>
    public string Log
    {
        get
        {
            lock (_log)
            {
                return string.Join('\n', _log);
            }
        }
    }

    /// <summary>A home folder with the fake ssh and the given SSH config.</summary>
    public static string NewHome(string config)
    {
        string home = Directory.CreateTempSubdirectory("core-tests").FullName;
        Directory.CreateDirectory(Path.Combine(home, ".ssh"));
        File.WriteAllText(Path.Combine(home, ".ssh", "config"), config);
        WriteProgram(Path.Combine(Directory.CreateDirectory(Path.Combine(home, "bin")).FullName, "ssh"), FakeSsh);
        return home;
    }

    /// <summary>Put a program in the core's current folder, as if it came with a download. It leaves a file when it runs.</summary>
    /// <returns>The file it leaves.</returns>
    public static string PlantProgram(string home, string name)
    {
        string path = Path.Combine(home, name);
        WriteProgram(path, PlantedProgram);
        return path + ".ran";
    }

    private static void WriteProgram(string path, string script)
    {
        File.WriteAllText(path, script + "\n");
#pragma warning disable CA1416 // these tests run on Linux only
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
#pragma warning restore CA1416
    }

    /// <summary>Send a request, given as an anonymous object with a "command".</summary>
    public void Send(object request) => _process.StandardInput.WriteLine(JsonSerializer.Serialize(request));

    public void SendLine(string line) => _process.StandardInput.WriteLine(line);

    /// <summary>Send a request and wait for its answer.</summary>
    /// <returns>Why it wasn't done, or null.</returns>
    public string? Ask(JsonObject request)
    {
        int id = ++_lastId;
        request["id"] = id;
        SendLine(request.ToJsonString());
        return (string?)Next("reply", m => (int)m["id"]! == id)["error"];
    }

    /// <summary>The next message of a type that also fits. Those before it are skipped.</summary>
    public JsonNode Next(string type, Func<JsonNode, bool>? fits = null)
    {
        var until = DateTime.UtcNow + Patience;
        while (_messages.TryTake(out var message, Max(until - DateTime.UtcNow)))
        {
            if ((string?)message["type"] == type && (fits == null || fits(message)))
            {
                return message;
            }
        }

        throw new TimeoutException($"No such \"{type}\" message came. The core's log:\n{Log}");
    }

    /// <summary>Close the core's input, as when the interface ends, and wait for it to follow.</summary>
    public int End()
    {
        _process.StandardInput.Close();
        if (!_process.WaitForExit(Patience))
        {
            throw new TimeoutException("The core didn't end.");
        }

        return _process.ExitCode;
    }

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
            _process.WaitForExit();
        }

        _process.Dispose();
        Directory.Delete(Home, recursive: true);
    }

    private static TimeSpan Max(TimeSpan time) => time > TimeSpan.Zero ? time : TimeSpan.Zero;
}
