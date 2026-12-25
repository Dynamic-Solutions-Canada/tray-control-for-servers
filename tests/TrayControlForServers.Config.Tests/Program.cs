// Portable harness for the SSH config editor. The promise under test: a line the user didn't change
// through the app comes back exactly as it was.
using TrayControlForServers.Services.Config;
using static TrayControlForServers.Tests.Harness;

const string Sample = """
    # My servers
    Host home
        HostName home.example.com
        User deploy

    Host "store"   # the shop
      hostname=shop.example.com
      Port 2222
      ForwardAgent yes

    # Test VMs, reached through a tunnel
    Host win11
        HostName 127.0.0.1
        User "Jane Doe"
        IdentityFile "~/.ssh/my key"
        ProxyJump home,store

    # Everything else
    Host *
        User nobody
    """;

return Run(
    ("an unedited file comes back byte for byte", Sync(RoundTrip)),
    ("servers are read with quotes, equals signs, comments and any capitalisation", Sync(Reads)),
    ("patterns, Match and option-like names are not servers", Sync(SkipsPatterns)),
    ("changing one value touches only that line", Sync(ChangesOneLine)),
    ("options are added and removed inside the right section", Sync(AddsAndRemovesOptions)),
    ("a rename is carried into ProxyJump", Sync(Renames)),
    ("a new server goes above the first pattern section and its comment", Sync(AddsAbovePatterns)),
    ("a new server goes at the end when there are no patterns, and into an empty file", Sync(AddsAtEnd)),
    ("removing a server keeps the comments that introduce the next one", Sync(Removes)),
    ("Windows line endings are kept and used for new lines", Sync(WindowsLineEndings)),
    ("values that could mean something else to ssh are refused", Sync(Rules)),
    ("the store follows Include, reads those files only, and lists each name once", Sync(Includes)),
    ("the store keeps a backup, other programs' edits, and unusual encodings", Sync(StoreEdits)),
    ("the store edits the real file behind a link", Sync(FollowsLinks)),
    ("a saved config keeps its permissions, and a new one is private", Sync(Permissions)));

static SshHost Get(SshConfigDocument d, string alias) => d.Hosts("config", true).Single(h => h.Alias == alias);

static SshConfigDocument Doc() => SshConfigDocument.Parse(Sample);

static void RoundTrip()
{
    foreach (string text in new[] { Sample, Sample + "\n", "", "\n\n", "Host a\r\n  User b\nPort 3\r\n", "\uFEFFHost x" })
    {
        Equal(text, SshConfigDocument.Parse(text).ToString(), "round trip");
    }
}

static void Reads()
{
    var hosts = Doc().Hosts("config", true);
    Equal("home,store,win11", string.Join(',', hosts.Select(h => h.Alias)), "names");
    Equal(new SshHostSettings("store", "shop.example.com", Port: 2222), hosts[1].Settings, "store");
    Equal(1, hosts[1].OtherOptions, "store's other options");
    Equal(new SshHostSettings("win11", "127.0.0.1", "Jane Doe", null, "~/.ssh/my key", "home,store"), hosts[2].Settings, "win11");
    Check(hosts.All(h => h.CanEdit), "all editable");
}

static void SkipsPatterns()
{
    var doc = SshConfigDocument.Parse("Host a b\n User x\nHost *.lan !c web?\nMatch host d\n User y\nHost -oProxyCommand=calc\nHost a\n Port 9\n");
    var hosts = doc.Hosts("config", true);
    Equal("a,b", string.Join(',', hosts.Select(h => h.Alias)), "names");
    Check(hosts.All(h => !h.CanEdit), "servers sharing a section are read-only");
}

static void ChangesOneLine()
{
    var doc = Doc();
    Check(doc.Update("store", Get(doc, "store").Settings with { HostName = "10.0.0.5" }), "found");
    Equal(Sample.Replace("hostname=shop.example.com", "hostname=10.0.0.5"), doc.ToString(), "file");

    doc = Doc();
    doc.Update("win11", Get(doc, "win11").Settings with { User = "admin" });
    Equal(Sample.Replace("\"Jane Doe\"", "admin"), doc.ToString(), "file");
}

static void AddsAndRemovesOptions()
{
    var doc = Doc();
    doc.Update("store", new SshHostSettings("store", "shop.example.com", "me", null, "C:\\keys\\a key"));
    Equal(Sample.Replace("  Port 2222\n  ForwardAgent yes", "  ForwardAgent yes\n  User me\n  IdentityFile \"C:\\keys\\a key\""), doc.ToString(), "file");
    Check(!doc.Update("gone", new SshHostSettings("gone", "x")), "a missing server is reported");
}

static void Renames()
{
    var doc = Doc();
    doc.Update("store", Get(doc, "store").Settings with { Alias = "shop" });
    Equal(Sample.Replace("Host \"store\"", "Host shop").Replace("home,store", "home,shop"), doc.ToString(), "file");
}

static void AddsAbovePatterns()
{
    var doc = Doc();
    doc.Add(new SshHostSettings("new", "new.example.com", "jane doe", 22));
    Equal(Sample.Replace("# Everything else", "Host new\n    HostName new.example.com\n    User \"jane doe\"\n    Port 22\n\n# Everything else"), doc.ToString(), "file");
}

static void AddsAtEnd()
{
    var settings = new SshHostSettings("new", "new.example.com");
    string block = "Host new\n    HostName new.example.com\n";

    var empty = SshConfigDocument.Parse("");
    empty.Add(settings);
    Equal(block.Replace("\n", Environment.NewLine), empty.ToString(), "empty file");

    foreach (string start in new[] { "Host a\n  User b", "Host a\n  User b\n", "Host a\n  User b\n\n\n" })
    {
        var doc = SshConfigDocument.Parse(start);
        doc.Add(settings);
        Equal("Host a\n  User b\n\n" + block, doc.ToString(), "file");
    }

    // An option added to a last section that has no final line break.
    var open = SshConfigDocument.Parse("Host a\n  HostName b");
    open.Update("a", new SshHostSettings("a", "b", "me"));
    Equal("Host a\n  HostName b\n  User me", open.ToString(), "file");
}

static void Removes()
{
    var doc = Doc();
    Check(doc.Remove("store"), "found");
    string text = doc.ToString();
    Equal(Sample.Replace("Host \"store\"   # the shop\n  hostname=shop.example.com\n  Port 2222\n  ForwardAgent yes\n\n", ""), text, "file");

    doc = Doc();
    doc.Remove("home");
    Check(doc.ToString().StartsWith("# My servers\n\nHost \"store\"") || doc.ToString().StartsWith("# My servers\nHost \"store\""), "the first comment stays");
    Check(!doc.Remove("home"), "a second removal finds nothing");
}

static void WindowsLineEndings()
{
    string windows = Sample.Replace("\n", "\r\n");
    var doc = SshConfigDocument.Parse(windows);
    doc.Update("home", Get(doc, "home").Settings with { HostName = "h", Port = 5 });
    doc.Add(new SshHostSettings("new", "n"));
    string text = doc.ToString();
    Equal(text.Count(c => c == '\n'), text.Split("\r\n").Length - 1, "every line break is a Windows one");
    Check(text.Contains("    HostName h\r\n    User deploy\r\n    Port 5\r\n"), "the edit");
}

static void Rules()
{
    static string? Problem(SshHostSettings s) => SshHostRules.Problem(s, ["taken"]);
    var good = new SshHostSettings("ok-1.home", "fe80::1%eth0", "Jane Doe", 22, "C:\\my keys\\id", "me@jump:22,other");

    Equal(null, Problem(good), "good settings");
    Equal("editor.name-missing", Problem(good with { Alias = "" }), "no name");
    foreach (string bad in new[] { "-oProxyCommand=x", "a b", "a*", "!a", "a;b", "a\nb", "#a" })
    {
        Equal("editor.name-invalid", Problem(good with { Alias = bad }), bad);
    }

    Equal("editor.name-taken", Problem(good with { Alias = "Taken" }), "taken name");
    Equal("editor.address-missing", Problem(good with { HostName = null }), "no address");
    Equal("editor.address-invalid", Problem(good with { HostName = "a b" }), "address");
    Equal("editor.port-invalid", Problem(good with { Port = 70000 }), "port");
    Equal("editor.user-invalid", Problem(good with { User = "a\nProxyCommand x" }), "a line break in the user");
    Equal("editor.key-invalid", Problem(good with { IdentityFile = "a\"b" }), "key");
    Equal("editor.jump-invalid", Problem(good with { ProxyJump = "a b" }), "jump");
}

static string NewHome()
{
    string ssh = Path.Combine(Directory.CreateTempSubdirectory("ssh-config-test").FullName, ".ssh");
    Directory.CreateDirectory(ssh);
    return ssh;
}

static void Includes()
{
    string ssh = NewHome();
    Directory.CreateDirectory(Path.Combine(ssh, "conf.d"));
    File.WriteAllText(Path.Combine(ssh, "config"), "Include conf.d/*.conf ~/.ssh/more missing\nHost main\n HostName m\nHost both\n HostName mine\n");
    File.WriteAllText(Path.Combine(ssh, "conf.d", "b.conf"), "Host two\nHost both\n HostName theirs\n");
    File.WriteAllText(Path.Combine(ssh, "conf.d", "a.conf"), "Host one\nInclude config\n");
    File.WriteAllText(Path.Combine(ssh, "more"), "Host three\n");

    var hosts = new SshConfigStore(ssh).ReadHosts();
    Equal("main,both,one,two,three", string.Join(',', hosts.Select(h => h.Alias)), "names");
    Equal("main,both", string.Join(',', hosts.Where(h => h.CanEdit).Select(h => h.Alias)), "editable");
    Equal(0, new SshConfigStore(Path.Combine(ssh, "nothing-here")).ReadHosts().Count, "no config");
}

static void StoreEdits()
{
    string ssh = NewHome();
    var store = new SshConfigStore(ssh);
    store.Add(new SshHostSettings("a", "1"));
    Check(!File.Exists(store.BackupPath), "a new file has nothing to back up");

    // Another program appends a section, with a byte that isn't valid UTF-8 in a comment.
    using (var file = File.Open(store.ConfigPath, FileMode.Append))
    {
        file.Write([(byte)'#', 0xE9, (byte)'\n']);
    }

    byte[] before = File.ReadAllBytes(store.ConfigPath);
    Check(store.Update("a", new SshHostSettings("a", "2")), "updated");
    Check(File.ReadAllBytes(store.BackupPath).SequenceEqual(before), "the backup is the file from before");
    byte[] after = File.ReadAllBytes(store.ConfigPath);
    Check(after.Contains((byte)0xE9) && after.Length == before.Length, "the odd byte survives");

    Check(!store.Remove("missing"), "nothing to remove");
    Check(File.ReadAllBytes(store.ConfigPath).SequenceEqual(after), "nothing was written");
    Equal(2, Directory.GetFiles(ssh).Length, "files left (config and backup)");
}

static void FollowsLinks()
{
    string ssh = NewHome();
    string real = Path.Combine(Path.GetDirectoryName(ssh)!, "dotfiles-config");
    File.WriteAllText(real, "Host a\n HostName 1\n");
    var store = new SshConfigStore(ssh);
    File.CreateSymbolicLink(store.ConfigPath, real);

    store.Update("a", new SshHostSettings("a", "2"));
    Equal("Host a\n HostName 2\n", File.ReadAllText(real), "the real file");
    Check(new FileInfo(store.ConfigPath).LinkTarget != null, "the link is still a link");
}

static void Permissions()
{
    if (OperatingSystem.IsWindows())
    {
        return;   // access lists there, which File.Replace keeps
    }

    const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    string home = Directory.CreateTempSubdirectory("config-test").FullName;
    var store = new SshConfigStore(Path.Combine(home, ".ssh"));
    store.Add(new SshHostSettings("a", "1"));
    Equal(Private | UnixFileMode.UserExecute, File.GetUnixFileMode(store.SshDirectory), "a new .ssh folder");
    Equal(Private, File.GetUnixFileMode(store.ConfigPath), "a new config");

    var readable = Private | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    File.SetUnixFileMode(store.ConfigPath, readable);
    store.Update("a", new SshHostSettings("a", "2"));
    Equal(readable, File.GetUnixFileMode(store.ConfigPath), "a config others may read");
}
