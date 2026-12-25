// Portable harness for what the app asks about a server's storage and when a partition counts as nearly full. The
// last scenario runs the real script with this machine's shells, against pretend mounts, df and zfs.
using System.Diagnostics;
using TrayControlForServers.Services.Metrics;
using TrayControlForServers.Services.Storage;
using static TrayControlForServers.Tests.Harness;

if (args is ["--dump"])
{
    // What the app sends, for trying it on a real machine: pipe it into the first line's command.
    Console.WriteLine(ProbeScript.Command);
    Console.WriteLine(ProbeScript.Job(1, StorageScript.Read));
    return 0;
}

return Run(
    ("the fullest comes first, and nonsense is skipped", Sync(Parsing)),
    ("a percentage is rounded up, as df does", Sync(Percentages)),
    ("nearly full needs both limits, and urgent 95% as well", Sync(Limits)),
    ("datasets sharing a pool's space are one", Sync(Datasets)),
    ("a few written bytes are no change", Sync(Sameness)),
    ("a disk is known by its model, and by what is on it alone", Sync(Disks)),
    ("the real script lists each device once, and only the server's own storage", RealScript));

static Partition Gigabytes(string path, long used, long free) => new(path, used * DiskLimits.Gigabyte, free * DiskLimits.Gigabyte);

static string Describe(IEnumerable<Partition> partitions) => string.Join(' ', partitions.Select(p => $"{p.Path}={p.Percent}%"));

static void Parsing()
{
    var parts = StorageScript.Parse(["m|ext4|/dev/a|10|90|/", "m|xfs|/dev/b|93|7|/srv/my|files", "z|tank|70|30", "m|ext4|/dev/c|0|0|/none", "m|ext4|/dev/d|-|1|/x", "hello"]).Partitions;
    Equal("/srv/my|files=93% tank=70% /=10%", Describe(parts), "partitions");
    Equal(93 * 1024L, parts[0].UsedBytes, "kilobytes");
    Equal(70L, parts[1].UsedBytes, "a pool's bytes");
}

static void Percentages()
{
    Equal(90, new Partition("/", 891, 109).Percent, "89.1%");
    Equal(100, new Partition("/", 5, 0).Percent, "full");
    Equal(0, new Partition("/", 0, 5).Percent, "empty");
}

static void Limits()
{
    var limits = DiskLimits.Default;
    Equal((90, 50), (limits.Percent, limits.FreeGigabytes), "defaults");
    Check(limits.IsNearlyFull(Gigabytes("/", 90, 10)), "both passed");
    Check(!limits.IsNearlyFull(Gigabytes("/", 89, 11)), "not full enough");
    Check(!limits.IsNearlyFull(Gigabytes("/srv", 3800, 280)), "a large drive with plenty left");
    Check(!limits.IsNearlyFull(Gigabytes("/srv", 950, 50)), "exactly the limit is not under it");
    Check(!limits.IsUrgent(Gigabytes("/", 94, 6)) && limits.IsUrgent(Gigabytes("/", 95, 5)), "urgent from 95%");
    Check(!limits.IsUrgent(Gigabytes("/srv", 9700, 300)), "never urgent when not nearly full");
    var late = new DiskLimits(97, 1000);
    Check(!late.IsUrgent(Gigabytes("/", 96, 4)) && late.IsUrgent(Gigabytes("/", 97, 3)), "the user's own later limit counts");
}

static void Datasets()
{
    var parts = StorageScript.Parse(["m|zfs|tank/a/b|10|80|/data/b", "m|zfs|tank/a|10|80|/data", "m|zfs|tank/small|9|1|/small", "m|zfs|other|50|80|/other"]).Partitions;
    Equal("/small=90% /other=39% /data=20%", Describe(parts), "partitions");
}

static void Sameness()
{
    Check(Partition.LookSame([Gigabytes("/", 10, 90)], [new Partition("/", 10 * DiskLimits.Gigabyte - 4096, 90 * DiskLimits.Gigabyte + 4096)]), "a few bytes");
    Check(!Partition.LookSame([Gigabytes("/", 10, 90)], [Gigabytes("/", 11, 89)]), "a gigabyte");
    Check(!Partition.LookSame([Gigabytes("/", 10, 90)], []), "gone");
}

static string DescribeDisks(IEnumerable<DiskFacts> disks) => string.Join("; ", disks.Select(d => $"{d.Name}={d.Model}/{d.Bytes}/{string.Join(',', d.Folders)}"));

static void Disks()
{
    var disks = StorageScript.Parse(["d|sda|4|WD Red ", "d|sdb|x|", "d|sdc|2|a|b", "o|sda |/srv/disk10", "o|sda |/srv/disk2", "o|sdb sdc |/pool", "o||/none", "o|vda |/gone"]).Disks;
    Equal("sda=WD Red/2048//srv/disk2,/srv/disk10; sdb=/0/; sdc=a|b/1024/", DescribeDisks(disks), "disks");
    Check(DiskFacts.AreSame(disks, [.. disks.Select(d => d with { Folders = [.. d.Folders] })]), "the same again");
    Check(!DiskFacts.AreSame(disks, [disks[0] with { Folders = ["/"] }, .. disks.Skip(1)]), "something else is mounted");
}

static async Task RealScript()
{
    string folder = Directory.CreateTempSubdirectory("storage-test").FullName;
    try
    {
        foreach (string name in new[] { "root", "my disk", "ro", "efi", "share", "merged", "again", "tank", "lost" })
        {
            Directory.CreateDirectory(Path.Combine(folder, name));
        }

        File.WriteAllText(Path.Combine(folder, "hosts"), "");
        File.WriteAllText(Path.Combine(folder, "mounts"), string.Join('\n',
            $"/dev/sda1 {folder}/hosts ext4 rw 0 0",
            $"/dev/sda1 {folder}/root ext4 rw,relatime 0 0",
            $"/dev/sda1 {folder}/again ext4 rw 0 0",
            $"{folder}/dev/my {folder}/my\\040disk xfs rw 0 0",
            $"/dev/sdc {folder}/ro ext4 ro,relatime 0 0",
            $"/dev/sdd /boot/efi vfat rw 0 0",
            $"tmpfs {folder}/share tmpfs rw 0 0",
            $"nas:/x {folder}/share nfs4 rw 0 0",
            $"overlay {folder}/merged overlay rw 0 0",
            $"tank/data {folder}/tank zfs rw 0 0",
            $"/dev/sde {folder}/lost ext4 rw 0 0") + "\n");
        MakeDisks();
        Program("df", """
            echo 'Filesystem 1024-blocks Used Available Capacity Mounted on'
            case "$2" in
              */root) echo "/dev/sda1   1000  350   650      35% $2";;
              */my*) echo "/dev/mapper/my 1000 930 70 93% $2";;
              */tank) echo "tank/data 1000 200 800 20% $2";;
              */lost) echo 'df: Permission denied' >&2; exit 1;;
              *) echo "/dev/other 1000 500 500 50% $2";;
            esac
            """);
        string script = StorageScript.Read.Replace("/proc/mounts", Path.Combine(folder, "mounts")).Replace("/sys/", folder + "/sys/");

        foreach (string shell in new[] { "sh", "dash", "bash" }.Where(s => File.Exists("/bin/" + s)))
        {
            File.Delete(Path.Combine(folder, "zfs"));
            Equal($"{folder}/my disk=93% {folder}/root=35% {folder}/tank=20%", Describe((await Ask(shell, script)).Partitions), shell + " without the zfs program");
            Equal(3, (await Ask(shell, "timeout() { return 127; }; " + script)).Partitions.Count, shell + " without a timeout it can use");
            Program("zfs", "printf 'tank\\t800\\t200\\nrpool\\t100\\t900\\n'");
            Equal($"{folder}/my disk=93% tank=80% {folder}/root=35% rpool=10%", Describe((await Ask(shell, script)).Partitions), shell + " with it");
            Equal($"nvme0n1=/0/; sda=Red 8/1024/{folder}/root; sdb=Red 8/1024/{folder}/my disk; sdc=Red 8/1024/", DescribeDisks((await Ask(shell, script)).Disks), shell + ": the disks");

            // The same volume across two disks, then as one of a btrfs with two.
            Directory.CreateDirectory(Path.Combine(folder, "sys/class/block/dm-0/slaves/sdc"));
            Check((await Ask(shell, script)).Disks.All(d => !d.Folders.Contains($"{folder}/my disk")), shell + ": a volume on two disks");
            Directory.Delete(Path.Combine(folder, "sys/class/block/dm-0/slaves/sdc"));
            Directory.CreateDirectory(Path.Combine(folder, "sys/fs/btrfs/id/devices/sdc"));
            Check((await Ask(shell, script)).Disks.All(d => !d.Folders.Contains($"{folder}/tank")), shell + ": something without a device isn't on the btrfs disk");
            Directory.CreateDirectory(Path.Combine(folder, "sys/fs/btrfs/id/devices/dm-0"));
            Check((await Ask(shell, script)).Disks.All(d => !d.Folders.Contains($"{folder}/my disk")), shell + ": a file system on two disks");
            Directory.Delete(Path.Combine(folder, "sys/fs"), recursive: true);
        }
    }
    finally
    {
        Directory.Delete(folder, recursive: true);
    }

    // sda has a partition, sdb one with an encrypted volume on it, sdc nothing, and the last says nothing about itself.
    void MakeDisks()
    {
        string blocks = Path.Combine(folder, "sys/class/block");
        Directory.CreateDirectory(Path.Combine(folder, "dev"));
        File.WriteAllText(Path.Combine(folder, "dev/dm-0"), "");
        File.CreateSymbolicLink(Path.Combine(folder, "dev/my"), "dm-0");
        foreach (string disk in new[] { "nvme0n1", "sda", "sdb", "sdc" })
        {
            string device = Path.Combine(folder, "sys/devices", disk);
            Directory.CreateDirectory(Path.Combine(device, "device"));
            Directory.CreateDirectory(Path.Combine(folder, "sys/block"));
            Directory.CreateDirectory(blocks);
            File.CreateSymbolicLink(Path.Combine(folder, "sys/block", disk), device);
            File.CreateSymbolicLink(Path.Combine(blocks, disk), device);
            if (disk.StartsWith("sd"))
            {
                File.WriteAllText(Path.Combine(device, "device/model"), "Red 8           \n");
                File.WriteAllText(Path.Combine(device, "size"), "2\n");
                string partition = Path.Combine(device, disk + "1");
                Directory.CreateDirectory(partition);
                File.WriteAllText(Path.Combine(partition, "partition"), "1\n");
                File.CreateSymbolicLink(Path.Combine(blocks, disk + "1"), partition);
            }
        }

        Directory.CreateDirectory(Path.Combine(folder, "sys/block/loop0"));   // no device: not a disk
        Directory.CreateDirectory(Path.Combine(blocks, "dm-0/slaves/sdb1"));
    }

    async Task<StorageLook> Ask(string shell, string script)
    {
        var start = new ProcessStartInfo("/bin/" + shell) { ArgumentList = { "-c", ProbeScript.Command }, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["PATH"] = folder + ":" + Environment.GetEnvironmentVariable("PATH");
        using var process = Process.Start(start)!;
        await process.StandardInput.WriteAsync(ProbeScript.Job(1, script) + "\n");
        await process.StandardInput.FlushAsync();
        var lines = new List<string>();
        while (await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)) is { } line && line != ProbeScript.JobMark + "1.")
        {
            if (line.StartsWith(ProbeScript.JobMark + "1 "))
            {
                lines.Add(line[(ProbeScript.JobMark.Length + 2)..]);
            }
        }

        process.StandardInput.Close();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Equal("", await process.StandardError.ReadToEndAsync(), shell + " errors");
        return StorageScript.Parse(lines);
    }

    void Program(string name, string body)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
#pragma warning disable CA1416   // the harness runs on Linux
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
#pragma warning restore CA1416
    }
}
