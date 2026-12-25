using TrayControlForServers.Models;
using TrayControlForServers.Services.Ssh;

namespace TrayControlForServers.Core.Host;

/// <summary>
/// Starts the computer's own ssh for readings, so the user's config, keys, agent and jump servers work exactly as they do
/// in a terminal. This computer itself is read by the same script, in a shell started here.
/// </summary>
public sealed class LinuxLauncher : ISshLauncher
{
    public ISshChannel Open(string alias, string remoteCommand)
    {
        if (alias == Server.ThisPcAlias)
        {
            return new ProcessChannel(["/bin/sh", "-c", remoteCommand]);
        }

        string ssh = Programs.Find("ssh") ?? throw new SshMissingException();

        // "--" keeps a name from being read as an option.
        return new ProcessChannel([ssh, "-T", .. SshOptions.Background.SelectMany(o => new[] { "-o", o }), "--", alias, remoteCommand]);
    }
}
