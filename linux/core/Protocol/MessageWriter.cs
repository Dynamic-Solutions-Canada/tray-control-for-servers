using System.Text.Json;

namespace TrayControlForServers.Core.Protocol;

/// <summary>Sends messages to the interface, one JSON object per line. Used on the main thread only.</summary>
/// <param name="onBroken">Called when nobody reads them any more.</param>
public sealed class MessageWriter(TextWriter output, Action onBroken)
{
    public void Send(Message message)
    {
        try
        {
            output.WriteLine(JsonSerializer.Serialize(message, MessageJson.Default.Message));
            output.Flush();
        }
        catch (IOException)
        {
            onBroken();
        }
    }
}
