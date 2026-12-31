using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ShutdownTimer;

/// <summary>
/// Measures how busy the processor and the graphics card are: once per second, averaged over 30 seconds, so a short peak hardly counts.
/// It only measures while Active is on.
/// </summary>
public sealed class UsageMonitor : IDisposable
{
    static readonly TimeSpan Window = TimeSpan.FromSeconds(30);

    readonly object _lock = new();
    readonly Queue<(long Time, double Cpu, double? Gpu)> _samples = new();
    readonly System.Threading.Timer? _timer;
    (long Idle, long Total)? _lastCpu;
    long _lastTime;
    IntPtr _query, _gpuCounter;
    bool _active, _disposed;
    double? _cpu, _gpu;

    public UsageMonitor() => _timer = new(_ => Sample());
    /// <summary>Fixed numbers, for the pictures.</summary>
    internal UsageMonitor(double? cpu, double? gpu) => (_cpu, _gpu) = (cpu, gpu);

    /// <summary>Percent, or null when it is not known yet.</summary>
    public double? Cpu { get { lock (_lock) return _cpu; } }
    /// <summary>Percent, or null when Windows can't tell. With Cpu known, that means this PC has no usable GPU numbers.</summary>
    public double? Gpu { get { lock (_lock) return _gpu; } }

    /// <summary>The number that has to be under the limit; for both that is the highest. Null when one of them is unknown.</summary>
    public double? Of(LoadKind kind)
    {
        lock (_lock) return kind switch { LoadKind.Cpu => _cpu, LoadKind.Gpu => _gpu, _ => _cpu is { } c && _gpu is { } g ? Math.Max(c, g) : null };
    }

    public bool Active
    {
        get => _active;
        set
        {
            if (_timer is null || _active == value) return;
            lock (_lock) { _active = value; Forget(); }
            _timer.Change(value ? 0 : Timeout.Infinite, 1000);
        }
    }

    void Forget() { _samples.Clear(); _lastCpu = null; _cpu = _gpu = null; }

    void Sample()
    {
        if (!Monitor.TryEnter(_lock)) return; // the previous one is still busy
        try
        {
            if (!_active || _disposed) return;
            long now = Stopwatch.GetTimestamp();
            if (_lastCpu != null && Stopwatch.GetElapsedTime(_lastTime, now).TotalSeconds > 10) Forget(); // the PC slept
            _lastTime = now;
            var gpu = ReadGpu();
            if (!GetSystemTimes(out long idle, out long kernel, out long user)) return;
            var cpuNow = (Idle: idle, Total: kernel + user); // "kernel" includes the idle time
            var before = _lastCpu;
            _lastCpu = cpuNow;
            if (before is not { } b || cpuNow.Total <= b.Total) return;
            var cpu = Math.Clamp(100 - 100.0 * (cpuNow.Idle - b.Idle) / (cpuNow.Total - b.Total), 0, 100);
            _samples.Enqueue((now, cpu, gpu));
            while (Stopwatch.GetElapsedTime(_samples.Peek().Time, now) > Window) _samples.Dequeue();
            _cpu = _samples.Average(s => s.Cpu);
            _gpu = gpu is null ? null : _samples.Average(s => s.Gpu); // skips the seconds without a number
        }
        finally { Monitor.Exit(_lock); }
    }

    /// <summary>
    /// The busiest part of the graphics card, the way Task Manager counts it. Windows gives a number per program and per part
    /// (3D, video and so on), so add up the programs and take the highest part.
    /// </summary>
    double? ReadGpu()
    {
        if (_query == IntPtr.Zero)
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; return null; }
            if (PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _gpuCounter) != 0) _gpuCounter = IntPtr.Zero;
        }
        if (_gpuCounter == IntPtr.Zero || PdhCollectQueryData(_query) != 0) return null;
        const int asDouble = 0x200, noCap = 0x8000, moreData = unchecked((int)0x800007D2);
        int size = 0;
        if (PdhGetFormattedCounterArray(_gpuCounter, asDouble | noCap, ref size, out _, IntPtr.Zero) != moreData) return null;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (PdhGetFormattedCounterArray(_gpuCounter, asDouble | noCap, ref size, out int count, buffer) != 0) return null;
            var parts = new Dictionary<string, double>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<PdhItem>(buffer + i * Marshal.SizeOf<PdhItem>());
                if (item.Status is not (0 or 1)) continue; // a program that just started has no number yet
                var name = Marshal.PtrToStringUni(item.Name) ?? "";
                int at = name.IndexOf("luid_", StringComparison.Ordinal);
                var part = at < 0 ? name : name[at..];
                parts[part] = parts.GetValueOrDefault(part) + item.Value;
            }
            return parts.Count == 0 ? null : Math.Clamp(parts.Values.Max(), 0, 100);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        lock (_lock)
        {
            _disposed = true;
            if (_query != IntPtr.Zero) PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PdhItem { public IntPtr Name; public int Status; public double Value; }

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")] static extern int PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")] static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")] static extern int PdhGetFormattedCounterArray(IntPtr counter, int format, ref int size, out int count, IntPtr items);
    [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr query);
}
