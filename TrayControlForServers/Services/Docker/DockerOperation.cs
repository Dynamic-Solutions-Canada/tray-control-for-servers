using System.Text.Json;

namespace TrayControlForServers.Services.Docker;

/// <summary>How far an action is, or how it ended.</summary>
public enum OperationState
{
    /// <summary>One of several updates, and another stack's comes first.</summary>
    Waiting,

    Running,
    Done,
    Failed,

    /// <summary>An image couldn't be downloaded, so nothing was changed.</summary>
    PullFailed,

    /// <summary>The compose files are gone or this account can't read them. Nothing was changed.</summary>
    NoFiles,

    /// <summary>The server's Docker has no compose. Nothing was changed.</summary>
    NoCompose,

    /// <summary>The compose files use variables that aren't set here, and containers would come out different. Nothing was changed.</summary>
    OtherVariables,

    /// <summary>The connection ended before its turn came. Nothing was changed.</summary>
    NotBegun,

    /// <summary>The connection ended first. The server finishes by itself.</summary>
    ConnectionLost,
}

/// <summary>What is happening to one image or container.</summary>
public enum StepPhase
{
    Waiting,
    Downloading,
    Extracting,
    Creating,
    Starting,
    Stopping,
    Restarting,
    Removing,
    Done,
    Failed,
}

/// <summary>One image, container, network or volume an action touches.</summary>
public sealed class OperationStep(string name, bool isImage)
{
    /// <summary>By layer, how much of it is done (0 to 1) and how many bytes have arrived.</summary>
    private readonly Dictionary<string, (double Share, double Bytes)> _layers = new(StringComparer.Ordinal);

    public string Name { get; } = name;

    public bool IsImage { get; } = isImage;

    public StepPhase Phase { get; internal set; } = StepPhase.Waiting;

    /// <summary>
    /// How much of an image is in place, or null when unknown. Every layer counts the same, as the size of one is only
    /// known once its turn comes; half of it is the download, half the extracting.
    /// </summary>
    public double? Percent => !IsImage || (_layers.Count == 0 && Phase != StepPhase.Done) ? null
        : Phase == StepPhase.Done ? 100
        : 100 * _layers.Values.Average(l => l.Share);

    /// <summary>What was downloaded so far.</summary>
    public double DownloadedBytes => _layers.Values.Sum(l => l.Bytes);

    /// <param name="fraction">How far its current phase is, when that is known.</param>
    /// <param name="bytes">What has arrived of it, or 0 when this line doesn't say.</param>
    internal void SetLayer(string id, string text, double fraction, double bytes)
    {
        double share = text switch
        {
            "Downloading" => fraction / 2,
            "Verifying Checksum" or "Download complete" => 0.5,
            "Extracting" => 0.5 + (fraction / 2),
            "Pull complete" or "Already exists" => 1,
            _ => 0,
        };

        // Docker repeats an earlier phase now and then; a bar never goes back.
        var before = _layers.GetValueOrDefault(id);
        _layers[id] = (Math.Max(before.Share, share), Math.Max(before.Bytes, bytes));
        Phase = _layers.Values.All(l => l.Share >= 0.5) ? StepPhase.Extracting : StepPhase.Downloading;
    }
}

/// <summary>
/// An action under way on a server, or how the last one ended. Lines arrive on any thread and wait until
/// <see cref="Refresh"/>; everything else is for the UI thread.
/// </summary>
/// <param name="isBatch">True for one of several updates, which wait for each other.</param>
public sealed class DockerOperation(DockerAction action, bool isBatch = false)
{
    /// <summary>The most warnings and other lines to keep, the latest ones.</summary>
    private const int MostMessages = 50;

    private readonly Queue<string> _arrived = new();
    private readonly List<OperationStep> _steps = [];
    private readonly List<string> _messages = [];

    /// <summary>What the script said last about how it went. Shown only after <see cref="End"/>, when the new list of containers is there too.</summary>
    private OperationState? _outcome;

    public DockerAction Action { get; } = action;

    public OperationState State { get; private set; } = isBatch ? OperationState.Waiting : OperationState.Running;

    public bool IsBatch { get; } = isBatch;

    public bool IsRunning => State == OperationState.Running;

    /// <summary>True until it has ended, so nothing else may be done to the stack.</summary>
    public bool IsUnderWay => State is OperationState.Waiting or OperationState.Running;

    public IReadOnlyList<OperationStep> Steps => _steps;

    /// <summary>Warnings, errors, and all that compose writes when it has no structured progress.</summary>
    public IReadOnlyList<string> Messages => _messages;

    /// <summary>
    /// True when the containers alone don't show how it went: images were pulled, or the compose files use variables
    /// that are blank here, so what was started may not work as it should.
    /// </summary>
    public bool HasMoreToTell => Action.Verb == DockerVerb.Recreate
        || (Action.Verb == DockerVerb.Up && _messages.Exists(m => m.Contains("variable is not set", StringComparison.Ordinal)));

    /// <summary>True when it is about this container, by itself or with its stack.</summary>
    public bool Concerns(DockerContainer container) => Action.Stack == container.Stack && Action.Containers.Any(c => c.Name == container.Name);

    /// <summary>Its turn has come.</summary>
    public void Begin() => State = OperationState.Running;

    /// <summary>Its turn never comes.</summary>
    public void GiveUp() => State = OperationState.NotBegun;

    /// <summary>Take a line from the server. Safe on any thread.</summary>
    public void Add(string line)
    {
        lock (_arrived)
        {
            _arrived.Enqueue(line);
        }
    }

    /// <summary>Work through the lines that arrived since the last time.</summary>
    public void Refresh()
    {
        string[] lines;
        lock (_arrived)
        {
            lines = [.. _arrived];
            _arrived.Clear();
        }

        foreach (string line in lines)
        {
            Read(line);
        }
    }

    /// <summary>Nothing more will come.</summary>
    /// <param name="wasLost">True when that is because the connection ended.</param>
    public void End(bool wasLost)
    {
        Refresh();
        if (IsRunning)
        {
            State = _outcome ?? (wasLost ? OperationState.ConnectionLost : OperationState.Failed);
        }
    }

    // ── Reading ─────────────────────────────────────────────────────────
    private void Read(string line)
    {
        OperationState? end = line switch
        {
            DockerActionScript.Done => OperationState.Done,
            DockerActionScript.Failed => OperationState.Failed,
            DockerActionScript.PullFailed => OperationState.PullFailed,
            DockerActionScript.NoFiles => OperationState.NoFiles,
            DockerActionScript.NoCompose => OperationState.NoCompose,
            DockerActionScript.OtherVariables => OperationState.OtherVariables,
            _ => null,
        };
        if (end is { } state)
        {
            _outcome = state;
        }
        else if (!TryReadProgress(line))
        {
            AddMessage(line.Trim());
        }
    }

    /// <summary>Read one of compose's JSON lines: a step, a layer of an image, a warning or an error.</summary>
    private bool TryReadProgress(string line)
    {
        if (!line.StartsWith('{'))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(line);
            var json = document.RootElement;
            string text = Text(json, "text"), id = Text(json, "id"), parent = Text(json, "parent_id");
            if (id.Length == 0)
            {
                AddMessage(Text(json, "msg") + Text(json, "message"));
            }
            else if (parent.Length > 0)
            {
                double current = Number(json, "current"), total = Number(json, "total");
                Step(parent).SetLayer(id, text, total > 0 ? Math.Min(1, current / total) : 0, text == "Downloading" ? current : 0);
            }
            else
            {
                Step(id).Phase = PhaseOf(text, Text(json, "status"));
                if (Text(json, "status") == "Error")
                {
                    AddMessage($"{id}: {text} {Text(json, "details")}".TrimEnd());
                }
            }

            return true;
        }
        catch (JsonException)
        {
            return false;   // cut off, or not compose's: shown as it is
        }
    }

    private static StepPhase PhaseOf(string text, string status)
    {
        if (status is "Error" or "Done")
        {
            return status == "Done" ? StepPhase.Done : StepPhase.Failed;
        }

        return text switch
        {
            "Pulling" => StepPhase.Downloading,
            "Creating" or "Recreate" or "Recreating" => StepPhase.Creating,
            "Starting" => StepPhase.Starting,
            "Stopping" => StepPhase.Stopping,
            "Restarting" => StepPhase.Restarting,
            "Removing" => StepPhase.Removing,
            "Error" => StepPhase.Failed,
            "Pulled" or "Created" or "Recreated" or "Started" or "Stopped" or "Removed" or "Running" or "Healthy" or "Exited" or "Skipped" => StepPhase.Done,
            _ => StepPhase.Waiting,
        };
    }

    /// <param name="id">Compose's name for it, such as "Container web-1" or "Image nginx:1".</param>
    private OperationStep Step(string id)
    {
        bool isImage = id.StartsWith("Image ", StringComparison.Ordinal);
        string name = isImage ? id["Image ".Length..] : id.StartsWith("Container ", StringComparison.Ordinal) ? id["Container ".Length..] : id;
        var step = _steps.Find(s => s.Name == name && s.IsImage == isImage);
        if (step == null)
        {
            step = new OperationStep(name, isImage);
            _steps.Add(step);
        }

        return step;
    }

    /// <summary>Compose repeats a warning with every command it runs; once is enough.</summary>
    private void AddMessage(string message)
    {
        if (message.Length == 0 || _messages.Contains(message))
        {
            return;
        }

        _messages.Add(message);
        if (_messages.Count > MostMessages)
        {
            _messages.RemoveAt(0);
        }
    }

    private static string Text(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static double Number(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;
}
