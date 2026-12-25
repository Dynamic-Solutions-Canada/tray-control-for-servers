namespace TrayControlForServers.Core.Host;

/// <summary>What the interface starts the core with, as pairs of arguments: a name and its value.</summary>
/// <param name="ConfigFolder">Where the settings are.</param>
/// <param name="SshFolder">The user's .ssh folder.</param>
/// <param name="Languages">The desktop's languages, most wanted first, such as "fr-CA".</param>
/// <param name="DecimalSign">What the user's region writes before decimals.</param>
public sealed record CoreOptions(string ConfigFolder, string SshFolder, IReadOnlyList<string> Languages, string DecimalSign)
{
    /// <exception cref="ArgumentException">An argument is unknown or has no value, or the settings folder is missing.</exception>
    public static CoreOptions Parse(string[] args)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var options = new CoreOptions("", Path.Combine(home, ".ssh"), [], ".");
        foreach (string[] pair in args.Chunk(2))
        {
            if (pair is not [var name, var value])
            {
                throw new ArgumentException($"{pair[0]} needs a value.");
            }

            options = name switch
            {
                "--config" => options with { ConfigFolder = value },
                "--ssh" => options with { SshFolder = value },
                "--languages" => options with { Languages = value.Split(',', StringSplitOptions.RemoveEmptyEntries) },
                "--decimal" when value.Length > 0 => options with { DecimalSign = value },
                _ => throw new ArgumentException($"Unknown argument {name}."),
            };
        }

        return options.ConfigFolder.Length > 0 ? options : throw new ArgumentException("--config is missing.");
    }
}
