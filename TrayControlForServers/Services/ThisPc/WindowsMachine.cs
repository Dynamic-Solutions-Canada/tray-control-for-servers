using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using TrayControlForServers.Services.Metrics;
using TrayControlForServers.Services.Storage;

namespace TrayControlForServers.Services.ThisPc;

/// <summary>
/// This PC's counters straight from Windows, in the servers' shape, so every rate is worked out by the same
/// code. None of it needs administrator rights, starts a process, or keeps anything open between readings.
/// </summary>
public sealed partial class WindowsMachine : IMachine
{
    /// <summary>Windows counts processor and disk time in units of 100 ns.</summary>
    private const double UnitsPerSecond = 10_000_000, UnitsPerMillisecond = 10_000;

    public ServerInfo Info() => new("Windows", WindowsName(), Environment.ProcessorCount, IsContainer: false, NetworkCards: []);

    public ServerSample Sample()
    {
        double cpuBusy = CpuBusySeconds();
        var (memoryUsed, memoryTotal) = Memory();
        var disks = Disks();
        var cards = NetworkCards();

        return new ServerSample(
            Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency,
            cpuBusy,
            Environment.ProcessorCount,
            memoryUsed,
            memoryTotal,
            disks.Sum(d => d.Counters.BytesRead),
            disks.Sum(d => d.Counters.BytesWritten),
            cards.Sum(c => c.ReceivedBytes),
            cards.Sum(c => c.SentBytes))
        {
            Disks = [.. disks.Select(d => new DiskCounters(d.Name, d.Counters.BytesRead, d.Counters.BytesWritten, (d.Counters.QueryTime - d.Counters.IdleTime) / UnitsPerMillisecond))],
            Links = [.. cards.Select(c => new LinkCounters(c.Name, c.LinkMegabits, c.ReceivedBytes, c.SentBytes))],
        };
    }

    /// <summary>"Windows 11 25H2". Windows 11 still calls itself 10 in the registry, so the build number decides.</summary>
    private static string WindowsName()
    {
        const int FirstWindows11Build = 22000;
        string name = Environment.OSVersion.Version.Build >= FirstWindows11Build ? "Windows 11" : "Windows 10";
        string? version = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion", null) as string;
        return version == null ? name : $"{name} {version}";
    }

    // ── CPU and memory ──────────────────────────────────────────────────
    private static double CpuBusySeconds()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user))
        {
            throw new Win32Exception();
        }

        return (kernel - idle + user) / UnitsPerSecond;   // Windows counts idle time as kernel time too
    }

    private static (long Used, long Total) Memory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status))
        {
            throw new Win32Exception();
        }

        return ((long)(status.TotalPhysical - status.AvailablePhysical), (long)status.TotalPhysical);
    }

    // ── Disks ───────────────────────────────────────────────────────────
    /// <summary>
    /// How many disk numbers to try. Windows numbers disks from 0 and leaves gaps where one was unplugged;
    /// trying a number that isn't there costs next to nothing.
    /// </summary>
    private const int DiskNumbers = 32;

    /// <summary>Each disk by its number, with Windows' counters.</summary>
    private static List<(string Name, PerformanceCounters Counters)> Disks()
    {
        var disks = new List<(string, PerformanceCounters)>();
        for (int number = 0; number < DiskNumbers; number++)
        {
            using var disk = Open("PhysicalDrive" + number);
            if (!disk.IsInvalid && !IsDiskImage(disk)
                && DeviceIoControl(disk, DiskPerformance, 0, 0, out PerformanceCounters counters, Marshal.SizeOf<PerformanceCounters>(), out _, 0))
            {
                disks.Add((number.ToString(CultureInfo.InvariantCulture), counters));
            }
        }

        return disks;
    }

    /// <summary>Open a disk or drive. Asking for no access is enough here, and never keeps it from being ejected.</summary>
    private static SafeFileHandle Open(string device) =>
        CreateFileW(@"\\.\" + device, access: 0, ShareReadWrite, security: 0, OpenExisting, flags: 0, template: 0);

    /// <summary>True for a mounted image file, whose traffic the disk holding the file counts already.</summary>
    private static bool IsDiskImage(SafeFileHandle disk)
    {
        const int BusIsFileBacked = 15;
        var query = default(PropertyQuery);   // all zeros asks for the device's standard description
        return DeviceIoControl(disk, StorageQueryProperty, ref query, Marshal.SizeOf<PropertyQuery>(), out DeviceDescription device, Marshal.SizeOf<DeviceDescription>(), out _, 0)
            && device.BusType == BusIsFileBacked;
    }

    public StorageLook Storage()
    {
        var partitions = Partitions();
        var drives = partitions.Select(p => (p.Path, Disk: DiskOf(p.Path))).ToList();
        return new StorageLook(partitions,
            [.. Disks().Select(d => Describe(d.Name, [.. drives.Where(drive => drive.Disk == d.Name).Select(drive => drive.Path).Order(PathOrder.Instance)]))]);
    }

    /// <summary>The number of the disk a drive ("C:") is on, or null when it is spread over several.</summary>
    private static string? DiskOf(string drive)
    {
        using var volume = Open(drive);
        return !volume.IsInvalid && DeviceIoControl(volume, StorageGetDeviceNumber, 0, 0, out DeviceNumber number, Marshal.SizeOf<DeviceNumber>(), out _, 0)
            ? number.Number.ToString(CultureInfo.InvariantCulture)
            : null;
    }

    /// <summary>A disk's model and size, as far as it says.</summary>
    private static DiskFacts Describe(string number, IReadOnlyList<string> drives)
    {
        const int Room = 1024;   // for the fixed part and the texts after it
        string model = "";
        long bytes = 0;
        using var disk = Open("PhysicalDrive" + number);
        if (!disk.IsInvalid)
        {
            var query = default(PropertyQuery);
            byte[] answer = new byte[Room];
            if (DeviceIoControl(disk, StorageQueryProperty, ref query, Marshal.SizeOf<PropertyQuery>(), answer, Room, out int length, 0))
            {
                model = TextAt(answer.AsSpan(0, length), ProductNameAt);
            }

            if (DeviceIoControl(disk, DiskGetGeometry, 0, 0, out DiskGeometry geometry, Marshal.SizeOf<DiskGeometry>(), out _, 0))
            {
                bytes = geometry.Bytes;
            }
        }

        return new DiskFacts(number, model, bytes, drives);
    }

    /// <summary>A text in a STORAGE_DEVICE_DESCRIPTOR, whose place is written at <paramref name="at"/>; empty when it has none.</summary>
    private static string TextAt(ReadOnlySpan<byte> descriptor, int at)
    {
        int start = descriptor.Length >= at + sizeof(int) ? BitConverter.ToInt32(descriptor[at..]) : 0;
        if (start <= 0 || start >= descriptor.Length)
        {
            return "";
        }

        var text = descriptor[start..];
        int end = text.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end < 0 ? text : text[..end]).Trim();
    }

    private static IReadOnlyList<Partition> Partitions()
    {
        var found = new List<Partition>();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            try
            {
                long free = drive.AvailableFreeSpace;
                found.Add(new Partition(drive.Name.TrimEnd('\\'), drive.TotalSize - free, free));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Locked by BitLocker, not formatted, or just unplugged.
            }
        }

        return StorageScript.Sorted(found);
    }

    // ── Network ─────────────────────────────────────────────────────────
    /// <param name="LinkMegabits">Its speed, or null when it has none to measure against.</param>
    private sealed record Card(string Name, int? LinkMegabits, long ReceivedBytes, long SentBytes);

    /// <summary>The real cards that are connected. VPNs, virtual switches and filters repeat a real card's traffic.</summary>
    private static List<Card> NetworkCards()
    {
        const int Up = 1;
        int error = GetIfTable2(out nint table);
        if (error != 0)
        {
            throw new Win32Exception(error);
        }

        try
        {
            var cards = new List<Card>();
            int count = Marshal.ReadInt32(table);
            for (int i = 0; i < count; i++)
            {
                // The rows follow the count, aligned to 8 bytes.
                var row = Marshal.PtrToStructure<InterfaceRow>(table + 8 + i * Marshal.SizeOf<InterfaceRow>());
                if (row.IsHardware && row.OperationalStatus == Up)
                {
                    cards.Add(new Card(row.Id.ToString(), row.LinkMegabits, (long)row.ReceivedBytes, (long)row.SentBytes));
                }
            }

            return cards;
        }
        finally
        {
            FreeMibTable(table);
        }
    }

    // ── Windows calls ───────────────────────────────────────────────────
    private const uint ShareReadWrite = 3, OpenExisting = 3;
    private const uint DiskPerformance = 0x70020, StorageQueryProperty = 0x2D1400, StorageGetDeviceNumber = 0x2D1080, DiskGetGeometry = 0x700A0;

    /// <summary>Where a STORAGE_DEVICE_DESCRIPTOR says its ProductId starts.</summary>
    private const int ProductNameAt = 16;

    /// <summary>MEMORYSTATUSEX.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    /// <summary>DISK_PERFORMANCE; only the fields used here.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 88)]
    private struct PerformanceCounters
    {
        [FieldOffset(0)] public long BytesRead;
        [FieldOffset(8)] public long BytesWritten;
        [FieldOffset(32)] public long IdleTime;
        [FieldOffset(56)] public long QueryTime;
    }

    /// <summary>STORAGE_PROPERTY_QUERY.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyQuery
    {
        public int PropertyId, QueryType, AdditionalParameters;
    }

    /// <summary>The fixed part of STORAGE_DEVICE_DESCRIPTOR; only the field used here.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct DeviceDescription
    {
        [FieldOffset(28)] public int BusType;
    }

    /// <summary>STORAGE_DEVICE_NUMBER.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceNumber
    {
        public int DeviceType, Number, PartitionNumber;
    }

    /// <summary>DISK_GEOMETRY_EX; only the field used here. Windows may add partition details after it.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct DiskGeometry
    {
        [FieldOffset(24)] public long Bytes;
    }

    /// <summary>MIB_IF_ROW2; only the fields used here.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 1352)]
    private struct InterfaceRow
    {
        [FieldOffset(0)] public ulong Id;
        [FieldOffset(1128)] public int Type;
        [FieldOffset(1152)] public byte Flags;
        [FieldOffset(1156)] public int OperationalStatus;
        [FieldOffset(1192)] public ulong LinkBits;
        [FieldOffset(1208)] public ulong ReceivedBytes;
        [FieldOffset(1280)] public ulong SentBytes;

        /// <summary>A real card, and not a filter driver on top of one.</summary>
        public readonly bool IsHardware => (Flags & 0b11) == 0b01;

        /// <summary>
        /// The link speed, or null: a card can say "unknown" with zero or all ones, and Wi-Fi's advertised
        /// speed is far above what it carries, so a share of it would mislead (servers don't report it either).
        /// </summary>
        public readonly int? LinkMegabits
        {
            get
            {
                const int WiFi = 71;
                ulong megabits = LinkBits / 1_000_000;
                return Type != WiFi && megabits is > 0 and < int.MaxValue ? (int)megabits : null;
            }
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idle, out long kernel, out long user);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, nint input, int inputSize, out PerformanceCounters output, int outputSize, out int returned, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, ref PropertyQuery input, int inputSize, out DeviceDescription output, int outputSize, out int returned, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, ref PropertyQuery input, int inputSize, [Out] byte[] output, int outputSize, out int returned, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, nint input, int inputSize, out DeviceNumber output, int outputSize, out int returned, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, nint input, int inputSize, out DiskGeometry output, int outputSize, out int returned, nint overlapped);

    [LibraryImport("iphlpapi.dll")]
    private static partial int GetIfTable2(out nint table);

    [LibraryImport("iphlpapi.dll")]
    private static partial void FreeMibTable(nint table);
}
