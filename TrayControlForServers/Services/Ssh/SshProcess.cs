using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using TrayControlForServers.Classes;

namespace TrayControlForServers.Services.Ssh;

/// <summary>
/// ssh.exe running without a window and at low priority, with its input and output connected to the app.
/// </summary>
/// <remarks>
/// <see cref="System.Diagnostics.Process"/> can't be used here. Windows' ssh.exe signs in over the plain
/// pipes it creates and then never passes any output on (seen with OpenSSH 9.5p2); its ends of the pipes
/// have to be opened for overlapped I/O, so this starts the process itself. Each process is given its own
/// three handles and no others: a copy of another connection's pipe would keep that one from ever ending.
/// </remarks>
internal sealed partial class SshProcess : ISshChannel
{
    /// <summary>Enough for every message ssh prints; a server's banner beyond that is dropped.</summary>
    private const int MaxErrorText = 16 * 1024;

    private readonly NamedPipeServerStream _input;
    private readonly NamedPipeServerStream _output;
    private readonly NamedPipeServerStream _error;
    private readonly StreamReader _reader;
    private readonly SafeProcessHandle _process;
    private readonly ProcessWaitHandle _exited;

    /// <param name="commandLine">The complete command line, starting with the quoted program.</param>
    /// <exception cref="Win32Exception">Windows couldn't start the program.</exception>
    public SshProcess(string program, string commandLine)
    {
        (_input, var childInput) = CreatePipe(PipeDirection.Out);
        (_output, var childOutput) = CreatePipe(PipeDirection.In);
        (_error, var childError) = CreatePipe(PipeDirection.In);

        // The child's ends are only needed here until it has its own copies. Keeping them open would hide
        // the end of its output.
        using (childInput)
        using (childOutput)
        using (childError)
        {
            try
            {
                _process = Start(program, commandLine, [childInput, childOutput, childError]);
                BackgroundPriority.Set(_process.DangerousGetHandle(), isBackground: true);
            }
            catch
            {
                _input.Dispose();
                _output.Dispose();
                _error.Dispose();
                throw;
            }
        }

        _reader = new StreamReader(_output, new UTF8Encoding(false));
        _exited = new ProcessWaitHandle(_process);
        Ended = WatchAsync();
    }

    public Task<SshExit> Ended { get; }

    public async Task SendLineAsync(string line, CancellationToken cancel)
    {
        try
        {
            await _input.WriteAsync(Encoding.ASCII.GetBytes(line + "\n"), cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // ssh is gone; the next read says so.
        }
    }

    public async Task<string?> ReadLineAsync(CancellationToken cancel)
    {
        try
        {
            return await _reader.ReadLineAsync(cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            return null;
        }
    }

    /// <summary>
    /// End the connection. Closing ssh's input ends the script on the server too; ending the process as
    /// well covers one that is still connecting and reads nothing.
    /// </summary>
    public void Dispose()
    {
        _input.Dispose();
        try
        {
            TerminateProcess(_process, 1);
        }
        catch (ObjectDisposedException)
        {
            // It had already ended, and WatchAsync released it.
        }

        _output.Dispose();
    }

    /// <summary>Collect ssh's messages until it exits, then release everything.</summary>
    private async Task<SshExit> WatchAsync()
    {
        var errorText = ReadErrorsAsync();
        await WaitForExitAsync().ConfigureAwait(false);

        // What ssh wrote last can still be in the pipe. A program it started (a ProxyCommand) could hold
        // the pipe open, so this doesn't wait forever.
        await Task.WhenAny(errorText, Task.Delay(TimeSpan.FromSeconds(1))).ConfigureAwait(false);
        string text = errorText.IsCompletedSuccessfully ? errorText.Result : "";

        int code = GetExitCodeProcess(_process, out uint exitCode) ? (int)exitCode : SshExit.ConnectionFailed;
        _exited.Dispose();
        _process.Dispose();
        _input.Dispose();
        _error.Dispose();
        return new SshExit(code, text);
    }

    private Task WaitForExitAsync()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ThreadPool.RegisterWaitForSingleObject(_exited, (_, _) => done.TrySetResult(), null, Timeout.Infinite, executeOnlyOnce: true);
        return done.Task;
    }

    private async Task<string> ReadErrorsAsync()
    {
        var text = new StringBuilder();
        var buffer = new byte[1024];
        try
        {
            int count;
            while ((count = await _error.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                if (text.Length < MaxErrorText)
                {
                    text.Append(Encoding.UTF8.GetString(buffer, 0, count));
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The pipe closed; what was read so far is the message.
        }

        return text.ToString();
    }

    // ── Pipes ───────────────────────────────────────────────────────────
    /// <summary>
    /// A pipe with our end and an inheritable, overlapped end for the child. The name is random and only
    /// one client may connect, which this method does itself before returning.
    /// </summary>
    /// <param name="direction">The direction as seen from this app.</param>
    private static (NamedPipeServerStream Ours, SafeFileHandle Child) CreatePipe(PipeDirection direction)
    {
        string name = "TrayControlForServers-" + Guid.NewGuid().ToString("N");
        var ours = new NamedPipeServerStream(name, direction, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance, 64 * 1024, 64 * 1024);

        var inheritable = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), InheritHandle = 1 };
        uint access = direction == PipeDirection.Out ? GenericRead : GenericWrite;
        var child = CreateFileW(@"\\.\pipe\" + name, access, 0, ref inheritable, OpenExisting, FileFlagOverlapped, 0);
        if (child.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            child.Dispose();
            ours.Dispose();
            throw new Win32Exception(error);
        }

        ours.WaitForConnection();
        return (ours, child);
    }

    // ── Starting ────────────────────────────────────────────────────────
    /// <summary>Start the program hidden, passing on exactly these handles as its input, output and error.</summary>
    private static SafeProcessHandle Start(string program, string commandLine, SafeFileHandle[] handles)
    {
        nint size = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref size);   // fails by design; it reports the size needed
        nint attributes = Marshal.AllocHGlobal(size);
        nint handleList = Marshal.AllocHGlobal(nint.Size * handles.Length);
        nint command = Marshal.StringToHGlobalUni(commandLine);   // Windows may write to it
        bool initialized = false;
        try
        {
            initialized = InitializeProcThreadAttributeList(attributes, 1, 0, ref size);
            for (int i = 0; i < handles.Length; i++)
            {
                Marshal.WriteIntPtr(handleList, i * nint.Size, handles[i].DangerousGetHandle());
            }

            if (!initialized || !UpdateProcThreadAttribute(attributes, 0, ProcThreadAttributeHandleList, handleList, nint.Size * handles.Length, 0, 0))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            var startup = new StartupInfoEx
            {
                Size = Marshal.SizeOf<StartupInfoEx>(),
                Flags = StartfUseStdHandles,
                StdInput = handles[0].DangerousGetHandle(),
                StdOutput = handles[1].DangerousGetHandle(),
                StdError = handles[2].DangerousGetHandle(),
                AttributeList = attributes,
            };

            if (!CreateProcessW(program, command, 0, 0, true, CreateNoWindow | ExtendedStartupInfoPresent, 0, null, ref startup, out var started))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            CloseHandle(started.Thread);
            return new SafeProcessHandle(started.Process, ownsHandle: true);
        }
        finally
        {
            if (initialized)
            {
                DeleteProcThreadAttributeList(attributes);
            }

            Marshal.FreeHGlobal(attributes);
            Marshal.FreeHGlobal(handleList);
            Marshal.FreeHGlobal(command);
        }
    }

    /// <summary>Lets the thread pool wait for a process without owning its handle.</summary>
    private sealed class ProcessWaitHandle : WaitHandle
    {
        public ProcessWaitHandle(SafeProcessHandle process) =>
            SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), ownsHandle: false);
    }

    // ── Windows ─────────────────────────────────────────────────────────
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;
    private const int StartfUseStdHandles = 0x100;
    private const uint CreateNoWindow = 0x08000000;
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const nint ProcThreadAttributeHandleList = 0x00020002;

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public nint SecurityDescriptor;
        public int InheritHandle;
    }

    /// <summary>STARTUPINFOEXW, with the fields this class doesn't use left zero.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2Size;
        public nint Reserved2, StdInput, StdOutput, StdError, AttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, ref SecurityAttributes security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessW(string program, nint commandLine, nint processSecurity, nint threadSecurity,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, nint environment, string? directory, ref StartupInfoEx startup, out ProcessInformation process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nint size, nint previous, nint returnSize);

    [LibraryImport("kernel32.dll")]
    private static partial void DeleteProcThreadAttributeList(nint list);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeProcessHandle process, out uint code);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(SafeProcessHandle process, uint code);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
