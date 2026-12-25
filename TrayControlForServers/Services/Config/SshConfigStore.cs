using System.IO;
using System.Text;

namespace TrayControlForServers.Services.Config;

/// <summary>
/// The user's SSH config on disk. Reads the servers from it and from the files it includes, and applies
/// one edit at a time to the config itself: read again, change, then swap the file in one step, so an edit
/// made meanwhile in another program is kept and a crash never leaves half a file.
/// </summary>
public sealed class SshConfigStore
{
    /// <summary>ssh's own limit on Include inside Include.</summary>
    private const int MaxIncludeDepth = 16;

    /// <summary>UTF-8 that refuses bytes it can't represent, so an older encoding is noticed rather than damaged.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <param name="directory">The user's .ssh folder.</param>
    public SshConfigStore(string directory)
    {
        SshDirectory = directory;
        ConfigPath = Path.Combine(directory, "config");
    }

    public string SshDirectory { get; }

    public string ConfigPath { get; }

    /// <summary>The copy kept from before the app's last change.</summary>
    public string BackupPath => ConfigPath + ".before-tray-control";

    /// <summary>Every server, the config's own first. Empty when there is no config yet.</summary>
    /// <exception cref="IOException">The config exists but can't be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The config exists but may not be read.</exception>
    public IReadOnlyList<SshHost> ReadHosts()
    {
        var hosts = new List<SshHost>();
        ReadFile(ConfigPath, 0, hosts, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return [.. hosts.DistinctBy(h => h.Alias, StringComparer.Ordinal)];
    }

    public void Add(SshHostSettings settings) => Edit(document =>
    {
        document.Add(settings);
        return true;
    });

    /// <returns>False when the server is no longer in the config; nothing is written then.</returns>
    public bool Update(string alias, SshHostSettings settings) => Edit(document => document.Update(alias, settings));

    /// <returns>False when the server is not in the config; nothing is written then.</returns>
    public bool Remove(string alias) => Edit(document => document.Remove(alias));

    // ── Reading ─────────────────────────────────────────────────────────
    private void ReadFile(string path, int depth, List<SshHost> hosts, HashSet<string> visited)
    {
        if (depth > MaxIncludeDepth || !visited.Add(Path.GetFullPath(path)) || !File.Exists(path))
        {
            return;
        }

        var document = SshConfigDocument.Parse(ReadText(path).Text);
        hosts.AddRange(document.Hosts(path, editable: depth == 0));

        foreach (string include in document.Includes())
        {
            foreach (string file in FilesMatching(include))
            {
                try
                {
                    ReadFile(file, depth + 1, hosts, visited);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // One unreadable include must not hide every other server; ssh reports it when used.
                }
            }
        }
    }

    /// <summary>An Include value's files, in name order: relative to .ssh, "~" for home, wildcards in the file name.</summary>
    private IEnumerable<string> FilesMatching(string include)
    {
        string path = include.StartsWith("~/", StringComparison.Ordinal) || include.StartsWith("~\\", StringComparison.Ordinal)
            ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(SshDirectory))!, include[2..])
            : Path.Combine(SshDirectory, include);

        string name = Path.GetFileName(path);
        if (name.IndexOfAny(['*', '?']) < 0)
        {
            return [path];
        }

        string? folder = Path.GetDirectoryName(path);
        return folder != null && Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, name).Order(StringComparer.Ordinal)
            : [];
    }

    private static (string Text, Encoding Encoding) ReadText(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        try
        {
            return (StrictUtf8.GetString(bytes), StrictUtf8);
        }
        catch (DecoderFallbackException)
        {
            // Every byte is one Latin-1 character, so an unknown encoding is written back unchanged.
            return (Encoding.Latin1.GetString(bytes), Encoding.Latin1);
        }
    }

    // ── Writing ─────────────────────────────────────────────────────────
    private bool Edit(Func<SshConfigDocument, bool> change)
    {
        // A config kept elsewhere and linked here is changed where it really is, so the link survives.
        bool exists = File.Exists(ConfigPath);
        string path = exists ? File.ResolveLinkTarget(ConfigPath, returnFinalTarget: true)?.FullName ?? ConfigPath : ConfigPath;
        var (text, encoding) = exists ? ReadText(path) : ("", StrictUtf8);

        var document = SshConfigDocument.Parse(text);
        if (!change(document))
        {
            return false;
        }

        string edited = document.ToString();
        if (edited == text)
        {
            return true;
        }

        // A name the old encoding can't hold would be saved as "?"; the file is plain ASCII in practice.
        if (encoding == Encoding.Latin1 && edited.Any(c => c > 255))
        {
            encoding = StrictUtf8;
        }

        Replace(path, encoding.GetBytes(edited), exists);
        return true;
    }

    /// <summary>
    /// Swap in the new contents, keeping the old file as <see cref="BackupPath"/>. The file's permissions stay, as ssh
    /// checks them before it will use a config: on Windows File.Replace keeps them, elsewhere the new file gets them.
    /// </summary>
    private void Replace(string path, byte[] contents, bool exists)
    {
        CreatePrivateFolder(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            WriteAs(temp, contents, likeFile: exists ? path : null);
            if (exists)
            {
                File.Copy(path, BackupPath, overwrite: true);
                File.Replace(temp, path, destinationBackupFileName: null);
            }
            else
            {
                File.Move(temp, path);
            }
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>Make the folder if it isn't there. Where permissions are modes, ssh wants its folder closed to others.</summary>
    private static void CreatePrivateFolder(string folder)
    {
        if (OperatingSystem.IsWindows() || Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>Write a new file that nobody else can open at any moment, then give it the permissions of the one it replaces.</summary>
    /// <param name="likeFile">The file to copy permissions from, or null to leave it private.</param>
    private static void WriteAs(string path, byte[] contents, string? likeFile)
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllBytes(path, contents);
            return;
        }

        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite };
        using (var file = new FileStream(path, options))
        {
            file.Write(contents);
        }

        if (likeFile != null)
        {
            File.SetUnixFileMode(path, File.GetUnixFileMode(likeFile));
        }
    }
}
