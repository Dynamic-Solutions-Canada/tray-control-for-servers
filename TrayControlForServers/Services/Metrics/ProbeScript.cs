namespace TrayControlForServers.Services.Metrics;

/// <summary>
/// The one command the app runs on a server: a small POSIX shell loop that sends back the kernel's own
/// counters when asked. Nothing is installed or written there, and it ends when the connection closes.
/// <para>
/// The app asks by sending a line, so the PC sets the pace and an unwatched server does no work at all:
/// <see cref="InfoRequest"/> for facts that don't change while connected, <see cref="SampleRequest"/> for
/// one reading. Each answer is a set of <c>@name</c> sections ended by <see cref="EndOfAnswer"/>.
/// </para>
/// </summary>
/// <remarks>
/// The script travels as one ssh argument and runs under whatever login shell the account has, so it must
/// stay on one line and contain no single quote (it is wrapped in them), no double quote or backslash
/// (Windows command line quoting) and no exclamation mark (csh history). A test checks this.
/// </remarks>
public static class ProbeScript
{
    /// <summary>Printed once when the script starts; anything before it is a login message to skip.</summary>
    public const string Hello = "TCS1";

    public const string InfoRequest = "i";
    public const string SampleRequest = "s";
    public const string EndOfAnswer = ".";

    /// <summary>
    /// Finds out whether this is a container ($g is set). Inside one, /proc/stat and /proc/diskstats
    /// describe the machine it runs on, so the control group's own counters are sent as well.
    /// </summary>
    private const string DetectContainer =
        "g=; for f in /run/systemd/container /.dockerenv /run/.containerenv; do [ -e $f ] && g=1; done; "
        + "c=/sys/fs/cgroup; [ -r $c/cpu.stat ] || g=; ";

    /// <summary>System name, OS name, processor count, and network cards (as opposed to bridges
    /// and tunnels), each with its link state and speed when it has them.</summary>
    private const string Info =
        "echo @system; uname -s; echo @os; cat /etc/os-release 2>/dev/null; "
        + "echo @cores; nproc 2>/dev/null || grep -c ^processor /proc/cpuinfo; "
        + "echo @container; echo $g; "
        + "echo @nics; for n in /sys/class/net/*; do [ -e $n/device ] && echo ${n##*/} $(cat $n/operstate $n/speed 2>/dev/null); done ";

    /// <summary>
    /// One reading. The short files are read by the shell itself, so a reading starts only one other
    /// program (cat), or a few more in a container.
    /// </summary>
    private const string Sample =
        "echo @uptime; read -r l </proc/uptime; echo $l; "
        + "echo @cpu; read -r l </proc/stat; echo $l; "
        + "echo @memory; while read -r k v u; do echo $k $v; [ $k = Cached: ] && break; done </proc/meminfo; "
        + "echo @io; cat /proc/diskstats /proc/net/dev; "
        + "if [ $g ]; then echo @cgroup-cpu; cat $c/cpu.stat; echo @cgroup-cpu-max; cat $c/cpu.max; "
        + "echo @cgroup-io; cat $c/io.stat; echo @cgroup-memory; cat $c/memory.current $c/memory.max; "
        + "grep ^inactive_file $c/memory.stat; fi 2>/dev/null ";

    /// <summary>The complete remote command.</summary>
    public const string Command =
        "exec sh -c 'LC_ALL=C; export LC_ALL; " + DetectContainer
        + "echo " + Hello + "; while read -r q; do case $q in " + InfoRequest + ") " + Info + ";; "
        + SampleRequest + ") " + Sample + ";; esac; echo " + EndOfAnswer + "; done'";
}
