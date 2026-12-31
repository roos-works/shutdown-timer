using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ShutdownTimer;

/// <summary>The only place in the app that can really turn the PC off.</summary>
public static class PowerActions
{
    public static bool SleepAvailable => IsPwrSuspendAllowed() || ModernStandby;

    public static void Run(ActionKind action, bool force)
    {
        // Tests set this folder. A test must never turn off the PC, whatever else goes wrong.
        if (Store.IsTestRun) throw new InvalidOperationException("Blocked: this is a test run.");

        if (action == ActionKind.Sleep) Sleep();
        else ShutDown(action == ActionKind.Restart, force);
    }

    static void ShutDown(bool restart, bool force)
    {
        // With /t 0 and without /f, a program with unsaved work can still stop the shutdown.
        var exe = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
        using var p = Process.Start(new ProcessStartInfo(exe, (restart ? "/r" : "/s") + " /t 0" + (force ? " /f" : ""))
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true })!;
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new Win32Exception(p.ExitCode, error.Trim() is { Length: > 0 } text ? text : new Win32Exception(p.ExitCode).Message);
    }

    static void Sleep()
    {
        if (!IsPwrSuspendAllowed() && ModernStandby)
        {
            // Newer laptops have no classic sleep. They sleep by turning off the screen.
            PostMessage(new IntPtr(0xFFFF), 0x0112 /* WM_SYSCOMMAND */, new IntPtr(0xF170) /* SC_MONITORPOWER */, new IntPtr(2));
            return;
        }
        EnableShutdownPrivilege();
        if (!SetSuspendState(false, false, false)) throw new Win32Exception();
    }

    /// <summary>Keeps Windows from falling asleep by itself while a plan is running. The screen may still turn off.</summary>
    public static void KeepAwake(bool on) => SetThreadExecutionState(on ? 0x80000001 : 0x80000000);

    static bool ModernStandby
    {
        get
        {
            var caps = new byte[128];
            return GetPwrCapabilities(caps) && caps[20] != 0; // byte 20 = AoAc, "always on, always connected"
        }
    }

    static void EnableShutdownPrivilege()
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x28, out var token)) throw new Win32Exception();
        try
        {
            var tp = new TokenPrivileges { Count = 1, Attributes = 2 };
            if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out tp.Luid)
                || !AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero)
                || Marshal.GetLastWin32Error() != 0) throw new Win32Exception();
        }
        finally { CloseHandle(token); }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct TokenPrivileges { public int Count; public long Luid; public int Attributes; }

    [DllImport("powrprof.dll", SetLastError = true)] static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool deepSleep, [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool noWakeEvents);
    [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)] static extern bool IsPwrSuspendAllowed();
    [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)] static extern bool GetPwrCapabilities(byte[] caps);
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LookupPrivilegeValue(string? system, string name, out long luid);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivileges state, int length, IntPtr previous, IntPtr returnLength);
}
