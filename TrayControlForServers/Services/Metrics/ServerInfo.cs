namespace TrayControlForServers.Services.Metrics;

/// <summary>A real network card.</summary>
/// <param name="IsUp">False only when the card says it has no link; some drivers don't say.</param>
/// <param name="LinkMegabits">Its link speed in each direction, or null when unknown (Wi-Fi, most virtual machines).</param>
public sealed record NetworkCard(string Name, bool IsUp, int? LinkMegabits)
{
    /// <summary>What kernels before 3.x report for "unknown", in 16 bits.</summary>
    private const int OldUnknownSpeed = 65535;

    /// <summary>Parse "eth0 up 1000". State and speed may be missing, and an unknown speed is -1.</summary>
    public static NetworkCard Parse(string line)
    {
        var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool isUp = fields.Length < 2 || fields[1] is not ("down" or "lowerlayerdown" or "notpresent" or "dormant");
        int? speed = fields.Length >= 3 && int.TryParse(fields[2], out int megabits) && megabits is > 0 and not OldUnknownSpeed ? megabits : null;
        return new NetworkCard(fields[0], isUp, speed);
    }
}

/// <summary>Facts about a server that hold for the life of a connection, read once after connecting.</summary>
/// <param name="System">What <c>uname -s</c> says; readings need "Linux".</param>
/// <param name="OsName">The distribution's full name ("Ubuntu 26.04.1 LTS"), or empty when it doesn't say.</param>
/// <param name="Cores">Logical processors, at least 1.</param>
/// <param name="IsContainer">True when CPU and disk must come from the control group, not from /proc.</param>
/// <param name="NetworkCards">Real network cards; empty in containers and some virtual machines.</param>
public sealed record ServerInfo(string System, string OsName, int Cores, bool IsContainer, IReadOnlyList<NetworkCard> NetworkCards)
{
    /// <summary>True when the server can be read: every counter comes from Linux's /proc.</summary>
    public bool HasReadings => string.Equals(System, "Linux", StringComparison.Ordinal);

    /// <summary>Parse the script's answer to <see cref="ProbeScript.InfoRequest"/>.</summary>
    public static ServerInfo Parse(IReadOnlyList<string> answer)
    {
        var sections = ProbeSections.Split(answer);
        int.TryParse(sections.First("cores"), out int cores);

        return new ServerInfo(
            sections.First("system"),
            OsNameFrom(sections.Lines("os")),
            Math.Max(1, cores),
            sections.First("container").Length > 0,
            [.. sections.Lines("nics").Where(l => !string.IsNullOrWhiteSpace(l)).Select(NetworkCard.Parse)]);
    }

    /// <summary>PRETTY_NAME from os-release, without its optional quotes.</summary>
    private static string OsNameFrom(IEnumerable<string> osRelease)
    {
        const string Key = "PRETTY_NAME=";
        string? line = osRelease.FirstOrDefault(l => l.StartsWith(Key, StringComparison.Ordinal));
        return line == null ? "" : line[Key.Length..].Trim().Trim('"', '\'');
    }
}
