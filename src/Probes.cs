using System.Diagnostics;
using System.Net.NetworkInformation;

namespace ShutdownTimer;

/// <summary>Measures the download speed once per second, averaged over five seconds.</summary>
public sealed class NetworkMonitor : IDisposable
{
    readonly object _lock = new();
    readonly Dictionary<string, Queue<(long Time, long Bytes)>> _samples = new();
    readonly System.Threading.Timer _timer;
    long _speed = -1;
    int _busy;

    public NetworkMonitor() => _timer = new(_ => Sample(), null, 0, 1000);

    /// <summary>Bytes per second, or null when there is no network.</summary>
    public long? BytesPerSecond => Interlocked.Read(ref _speed) is var s && s < 0 ? null : s;

    void Sample()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            lock (_lock)
            {
                long now = Stopwatch.GetTimestamp(), best = -1;
                var seen = new HashSet<string>();
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up
                        || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                    var ip = nic.GetIPProperties();
                    if (ip.GatewayAddresses.Count == 0) continue;
                    long bytes = nic.GetIPStatistics().BytesReceived;
                    seen.Add(nic.Id);
                    if (!_samples.TryGetValue(nic.Id, out var q)) _samples[nic.Id] = q = new();
                    if (q.Count > 0 && (bytes < q.Last().Bytes || Stopwatch.GetElapsedTime(q.Last().Time, now).TotalSeconds > 10)) q.Clear();
                    q.Enqueue((now, bytes));
                    while (q.Count > 6) q.Dequeue();
                    if (q.Count < 2) continue;
                    var first = q.Peek();
                    var speed = (long)((bytes - first.Bytes) / Stopwatch.GetElapsedTime(first.Time, now).TotalSeconds);
                    // The fastest connection counts. Adding them up would count VPN traffic twice.
                    best = Math.Max(best, speed);
                }
                foreach (var gone in _samples.Keys.Where(k => !seen.Contains(k)).ToList()) _samples.Remove(gone);
                Interlocked.Exchange(ref _speed, best);
            }
        }
        catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException or InvalidOperationException)
        {
            Interlocked.Exchange(ref _speed, -1);
        }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    public void Dispose() => _timer.Dispose();
}

public sealed record ProgramItem(string Name, string Label)
{
    public string Detail => Name + ".exe";
    public override string ToString() => Label;
}

public static class Programs
{
    // Always running, so waiting for these to close makes no sense.
    static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase)
        { "explorer", "ApplicationFrameHost", "TextInputHost", "SystemSettings", "ShellExperienceHost", "SearchHost", "StartMenuExperienceHost", "Idle", "System" };

    public static bool IsRunning(string name)
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    public static List<ProgramItem> List(bool includeBackground)
    {
        var result = new Dictionary<string, ProgramItem>(StringComparer.OrdinalIgnoreCase);
        using var self = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                try
                {
                    if (p.Id == self.Id || p.SessionId != self.SessionId || Hidden.Contains(p.ProcessName) || result.ContainsKey(p.ProcessName)) continue;
                    if (!includeBackground && (p.MainWindowHandle == IntPtr.Zero || p.MainWindowTitle.Length == 0)) continue;
                    result[p.ProcessName] = new(p.ProcessName, Describe(p));
                }
                catch (InvalidOperationException) { } // closed while we were looking
            }
        return result.Values.OrderBy(i => i.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static string Describe(Process p)
    {
        try
        {
            var text = p.MainModule?.FileVersionInfo.FileDescription?.Trim();
            if (!string.IsNullOrEmpty(text)) return text;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException) { } // no access: use the file name
        return p.ProcessName;
    }
}
