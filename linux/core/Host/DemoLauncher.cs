#if DEMO
using System.Text.Json;
using TrayControlForServers.Models;
using TrayControlForServers.Services.Ssh;

namespace TrayControlForServers.Core.Host;

/// <summary>Pretend servers from a fixture file, and this computer as it is. Only in builds made with Demo=true.</summary>
internal sealed class DemoLauncher(DemoFixture fixture) : ISshLauncher
{
    /// <summary>The environment variable that names the fixture file.</summary>
    private const string Variable = "TRAY_CONTROL_DEMO";

    private readonly LinuxLauncher _real = new();
    private readonly DemoSshLauncher _pretend = new(fixture);

    /// <returns>Null when no fixture is named.</returns>
    public static DemoLauncher? TryLoad() => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } path
        ? new DemoLauncher(JsonSerializer.Deserialize<DemoFixture>(File.ReadAllText(path), JsonSerializerOptions.Web)!)
        : null;

    public ISshChannel Open(string alias, string remoteCommand) =>
        alias == Server.ThisPcAlias ? _real.Open(alias, remoteCommand) : _pretend.Open(alias, remoteCommand);
}
#endif
