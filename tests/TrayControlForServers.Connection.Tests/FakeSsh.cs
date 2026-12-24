using System.Threading.Channels;
using TrayControlForServers.Services.Metrics;
using TrayControlForServers.Services.Ssh;

namespace TrayControlForServers.Connection.Tests;

/// <summary>Stands in for ssh: each server either answers like the real script or fails with ssh's own words.</summary>
public sealed class FakeSsh : ISshLauncher
{
    /// <summary>Per server, ssh's error output for a connection that fails; absent means it works.</summary>
    public Dictionary<string, string> Errors { get; } = [];

    /// <summary>Every connection attempt, in order.</summary>
    public List<string> Attempts { get; } = [];

    /// <summary>Connections still open, by server.</summary>
    public Dictionary<string, FakeChannel> Open { get; } = [];

    /// <summary>What the servers say they run.</summary>
    public string System { get; set; } = "Linux";

    public bool IsMissing { get; set; }

    /// <summary>What a job answers, by a part of its script; null for one that never ends.</summary>
    public Func<string, string[]?> Job { get; set; } = _ => ["none"];

    /// <summary>Takes a job without answering, once, like a server that hangs for a while.</summary>
    public bool StallsOnJob { get; set; }

    ISshChannel ISshLauncher.Open(string alias, string remoteCommand)
    {
        if (IsMissing)
        {
            throw new SshMissingException();
        }

        lock (Attempts)
        {
            Attempts.Add(alias);
            var channel = new FakeChannel(this);
            if (Errors.TryGetValue(alias, out string? error))
            {
                channel.End(SshExit.ConnectionFailed, error);
            }
            else
            {
                channel.Say("Welcome to " + alias, ProbeScript.Hello);
                Open[alias] = channel;
            }

            return channel;
        }
    }
}

/// <summary>One fake connection.</summary>
public sealed class FakeChannel(FakeSsh ssh) : ISshChannel
{
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
    private readonly TaskCompletionSource<SshExit> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _uptime = 100;

    private readonly List<string> _late = [];

    public int Samples { get; private set; }

    /// <summary>Every job asked for, in order.</summary>
    public List<string> Jobs { get; } = [];

    public bool IsDisposed { get; private set; }

    public Task<SshExit> Ended => _ended.Task;

    public void Say(params string[] lines)
    {
        foreach (string line in lines)
        {
            _lines.Writer.TryWrite(line);
        }
    }

    public void End(int code, string error)
    {
        _lines.Writer.TryComplete();
        _ended.TrySetResult(new SshExit(code, error));
    }

    public Task SendLineAsync(string line, CancellationToken cancel)
    {
        if (line == ProbeScript.InfoRequest)
        {
            Say("@system", ssh.System, "@os", "PRETTY_NAME=Test", "@cores", "1", "@container", "", "@nics", ProbeScript.EndOfAnswer);
        }
        else if (line.StartsWith(ProbeScript.JobRequest, StringComparison.Ordinal))
        {
            // Its lines come only in the middle of a later answer, as a real job's can.
            string mark = line[line.LastIndexOf(ProbeScript.JobMark, StringComparison.Ordinal)..^1];
            Jobs.Add(line);
            if (ssh.StallsOnJob)
            {
                ssh.StallsOnJob = false;
                return Task.CompletedTask;
            }

            if (ssh.Job(line) is { } answer)
            {
                _late.AddRange([.. answer.Select(l => $"{mark} {l}"), mark + "."]);
            }

            Say(ProbeScript.EndOfAnswer);
        }
        else
        {
            Samples++;
            _uptime++;
            Say("@uptime", $"{_uptime} 0");
            Say([.. _late]);
            _late.Clear();
            Say("@cpu", $"cpu {_uptime * 50} 0 0 0 0 0 0 0", "@memory", "MemTotal: 100", "MemAvailable: 50", "@io", ProbeScript.EndOfAnswer);
        }

        return Task.CompletedTask;
    }

    public async Task<string?> ReadLineAsync(CancellationToken cancel) =>
        await _lines.Reader.WaitToReadAsync(cancel) && _lines.Reader.TryRead(out string? line) ? line : null;

    public void Dispose()
    {
        IsDisposed = true;
        End(0, "");
    }
}

/// <summary>Real time, but every wait is a hundred times shorter, so retry delays can be tested.</summary>
public sealed class FastTime : TimeProvider
{
    private const int Speed = 100;

    public override long TimestampFrequency => System.TimestampFrequency / Speed;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        System.CreateTimer(callback, state, dueTime > TimeSpan.Zero ? dueTime / Speed : dueTime, period);
}
