namespace TrayControlForServers.Services.Config;

/// <summary>
/// What the editor accepts. Beyond catching typing mistakes, this keeps a value from meaning something
/// else to ssh: a line break would add an option, and a leading dash would be read as one.
/// </summary>
public static class SshHostRules
{
    /// <summary>
    /// The first problem with these settings, as an interface text key, or null when they can be saved.
    /// </summary>
    /// <param name="otherAliases">Names already taken by other servers.</param>
    public static string? Problem(SshHostSettings settings, IEnumerable<string> otherAliases)
    {
        string alias = settings.Alias;
        if (alias.Length == 0)
        {
            return "editor.name-missing";
        }

        if (alias[0] == '-' || alias.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || "*?!#\"',;=".Contains(c)))
        {
            return "editor.name-invalid";
        }

        if (otherAliases.Contains(alias, StringComparer.OrdinalIgnoreCase))
        {
            return "editor.name-taken";
        }

        if (settings.HostName is not { Length: > 0 } address)
        {
            return "editor.address-missing";
        }

        if (!IsPlainWord(address))
        {
            return "editor.address-invalid";
        }

        if (settings.Port is < 1 or > 65535)
        {
            return "editor.port-invalid";
        }

        if (settings.User is { } user && !IsSafe(user))
        {
            return "editor.user-invalid";
        }

        if (settings.IdentityFile is { } key && !IsSafe(key))
        {
            return "editor.key-invalid";
        }

        return settings.ProxyJump is { } jump && !IsPlainWord(jump) ? "editor.jump-invalid" : null;
    }

    private static bool IsPlainWord(string value) => IsSafe(value) && !value.Any(char.IsWhiteSpace) && !value.Contains('#');

    private static bool IsSafe(string value) => value[0] != '-' && !value.Contains('"') && !value.Any(char.IsControl);
}
