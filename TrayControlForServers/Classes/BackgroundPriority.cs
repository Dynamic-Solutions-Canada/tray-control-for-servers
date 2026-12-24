using System.Runtime.InteropServices;

namespace TrayControlForServers.Classes;

/// <summary>
/// Tells Windows that a process's work can wait: anything else that wants the processor, such as a game, goes
/// first, and Windows may run it on the efficient cores at a lower speed (what Task Manager calls efficiency mode).
/// </summary>
/// <remarks>
/// Below normal rather than the lowest priority: a connection starved of all processor time on a fully busy PC
/// would look lost.
/// </remarks>
internal static partial class BackgroundPriority
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private const uint BelowNormal = 0x4000, Normal = 0x20;
    private const int PowerThrottling = 4;
    private const uint ExecutionSpeed = 1;

    /// <summary>Set this app's own priority.</summary>
    public static void SetForThisApp(bool isBackground) => Set(GetCurrentProcess(), isBackground);

    /// <summary>Lower or restore a process's priority. Failing only costs the courtesy, so it is logged and ignored.</summary>
    /// <param name="isBackground">True for work that can wait, false for Windows' usual treatment.</param>
    public static void Set(nint process, bool isBackground)
    {
        // Naming no part of the throttling hands the choice back to Windows.
        uint throttled = isBackground ? ExecutionSpeed : 0;
        var state = new ThrottlingState { Version = 1, ControlMask = throttled, StateMask = throttled };
        if (!SetPriorityClass(process, isBackground ? BelowNormal : Normal)
            || !SetProcessInformation(process, PowerThrottling, ref state, Marshal.SizeOf<ThrottlingState>()))
        {
            Logger.Warn("Couldn't change a process's priority (error {Error})", Marshal.GetLastPInvokeError());
        }
    }

    /// <summary>PROCESS_POWER_THROTTLING_STATE.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ThrottlingState
    {
        public uint Version, ControlMask, StateMask;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetPriorityClass(nint process, uint priority);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessInformation(nint process, int kind, ref ThrottlingState state, int size);
}
