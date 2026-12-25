using System.Text.Json;
using TrayControlForServers.Services.Config;

namespace TrayControlForServers.Core.Protocol;

/// <summary>A line from the interface: what to do, with its details, and an id when it wants an answer.</summary>
/// <param name="line">One JSON object. Only the app's own interface writes these, so anything unexpected is a mistake there.</param>
/// <exception cref="JsonException">It isn't one.</exception>
public sealed class Request(string line)
{
    private readonly JsonElement _json = JsonDocument.Parse(line).RootElement;

    /// <summary>What to do.</summary>
    public string Command => Text("command");

    /// <summary>What the answer is to say, or null for no answer.</summary>
    public int? Id => Number("id");

    /// <exception cref="KeyNotFoundException">There is no such detail.</exception>
    public string Text(string name) => _json.GetProperty(name).GetString() ?? "";

    /// <summary>A text, or null when it is missing or empty.</summary>
    public string? TextOrNull(string name) => Has(name) && Text(name) is { Length: > 0 } text ? text : null;

    /// <summary>A whole number, or null when it is missing.</summary>
    public int? Number(string name) => Has(name) ? _json.GetProperty(name).GetInt32() : null;

    /// <summary>True or false, or null when it is missing.</summary>
    public bool? Flag(string name) => Has(name) ? _json.GetProperty(name).GetBoolean() : null;

    public IReadOnlyList<string> Texts(string name) => [.. _json.GetProperty(name).EnumerateArray().Select(e => e.GetString() ?? "")];

    /// <summary>True when the detail is there, even as null.</summary>
    public bool Mentions(string name) => _json.TryGetProperty(name, out _);

    /// <summary>The fields of the Add and Edit forms. A port that isn't a number becomes 0, which the rules refuse.</summary>
    public SshHostSettings Host()
    {
        string? port = TextOrNull("port");
        return new SshHostSettings(Text("name"), TextOrNull("address"), TextOrNull("user"),
            port == null ? null : int.TryParse(port, out int number) ? number : 0,
            TextOrNull("key"), TextOrNull("jump"));
    }

    private bool Has(string name) => _json.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;
}
