using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ShutdownTimer;

/// <summary>
/// --selftest [file]  checks the logic with a fake clock, a fake network and a fake program.
/// --render [folder]  saves pictures of all screens in light and dark.
/// Neither can turn off the PC: the engine only reports, and PowerActions refuses during a test.
/// </summary>
static class SelfTest
{
    static readonly List<string> Lines = new();
    static int _failed;

    static void Check(string name, bool ok) { Lines.Add((ok ? "ok    " : "FAIL  ") + name); if (!ok) _failed++; }

    sealed class Rig
    {
        public DateTime Now = new(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc);
        public long? Speed = 0;
        public bool Running = true;
        public int Fired, Missed;
        public string Reason = "";
        public readonly PlanEngine E;
        public Rig()
        {
            E = new(() => Now, () => Speed, _ => Running);
            E.Fire += (_, r) => { Fired++; Reason = r; };
            E.Missed += _ => Missed++;
        }
        public void Run(double seconds) { for (double t = 0; t < seconds; t += .5) { Now = Now.AddSeconds(.5); E.Tick(); } }
        public Plan Timed(double minutes) => new() { Trigger = TriggerKind.Countdown, DueUtc = Now.AddMinutes(minutes), Warning = TimeSpan.FromSeconds(60) };
    }

    public static int Run(string file)
    {
        Store.IsTestRun = true;
        try
        {
            Logic();
            Text();
            LiveTheme();
        }
        catch (Exception e) { Check("no crash: " + e, false); }
        Lines.Add(_failed == 0 ? "ALL PASSED" : $"{_failed} FAILED");
        File.WriteAllLines(file, Lines);
        return _failed == 0 ? 0 : 1;
    }

    static void Logic()
    {
        var r = new Rig();
        r.E.Start(r.Timed(10));
        r.Run(8 * 60 + 59);
        Check("timer: no warning too early", r.E.Phase == Phase.Watching);
        r.Run(1);
        Check("timer: warning one minute before", r.E.Phase == Phase.Warning && r.Fired == 0);
        r.Run(59);
        Check("timer: nothing happens before the moment", r.Fired == 0);
        r.Run(1);
        Check("timer: acts exactly once, on time", r.Fired == 1 && r.E.Phase == Phase.Idle);
        r.Run(600);
        Check("timer: does not repeat", r.Fired == 1);

        r = new Rig();
        r.E.Start(r.Timed(.5));
        Check("short timer: warns at once", r.E.Phase == Phase.Warning);
        r.Run(29.5); Check("short timer: keeps its own length", r.Fired == 0);
        r.Run(.5); Check("short timer: acts on time", r.Fired == 1);

        r = new Rig();
        r.E.Start(r.Timed(2)); r.Run(90); r.E.Cancel(); r.Run(3600);
        Check("cancel during the warning stops it", r.Fired == 0 && r.E.Phase == Phase.Idle);

        r = new Rig();
        r.E.Start(r.Timed(2)); r.Run(90); r.E.Postpone(TimeSpan.FromMinutes(30));
        Check("+30 minutes goes back to waiting", r.E.Phase == Phase.Watching && r.E.Remaining == TimeSpan.FromMinutes(30) && r.E.RemainingShare == 1);
        r.Run(30 * 60 - .5); Check("+30 minutes: not too early", r.Fired == 0);
        r.Run(.5); Check("+30 minutes: acts on time", r.Fired == 1);

        r = new Rig();
        r.E.Start(r.Timed(10)); r.E.Postpone(TimeSpan.FromMinutes(30));
        Check("+30 minutes on a waiting timer adds up", r.E.Remaining == TimeSpan.FromMinutes(40));

        r = new Rig();
        r.E.Start(r.Timed(10)); r.Now = r.Now.AddHours(8); r.E.Tick(); r.Run(120);
        Check("asleep at the planned moment: skipped", r.Fired == 0 && r.Missed == 1 && r.E.Phase == Phase.Idle);

        r = new Rig();
        r.E.Start(r.Timed(10)); r.E.FireNow();
        Check("'now' acts at once", r.Fired == 1 && r.E.Phase == Phase.Idle);

        var program = new Plan { Trigger = TriggerKind.ProgramCloses, ProgramName = "x", ProgramLabel = "HandBrake", Warning = TimeSpan.FromSeconds(60) };
        r = new Rig();
        r.E.Start(program); r.Run(3600);
        Check("program: waits while it runs", r.E.Phase == Phase.Watching && r.E.Remaining is null);
        r.Running = false; r.Run(8); r.Running = true; r.Run(60);
        Check("program: a quick restart does not count", r.E.Phase == Phase.Watching);
        r.Running = false; r.Run(11);
        Check("program: warning after it closed", r.E.Phase == Phase.Warning);
        r.E.Postpone(TimeSpan.FromMinutes(30));
        Check("program: +30 minutes becomes a countdown", r.E.Plan!.Trigger == TriggerKind.Countdown && r.E.Remaining == TimeSpan.FromMinutes(30));
        r.E.Start(program); r.Run(72);
        Check("program: acts, and names the program", r.Fired == 1 && r.Reason.Contains("HandBrake"));

        var download = new Plan { Trigger = TriggerKind.DownloadDone, LimitBytesPerSecond = 500_000, QuietTime = TimeSpan.FromMinutes(5), Warning = TimeSpan.FromSeconds(60) };
        r = new Rig { Speed = 9_000_000 };
        r.E.Start(download); r.Run(7200);
        Check("download: waits while it is busy", r.E.Phase == Phase.Watching);
        r.Speed = 1000; r.Run(290); r.Speed = 800_000; r.Run(1); r.Speed = 1000; r.Run(290);
        Check("download: a new burst starts the wait again", r.E.Phase == Phase.Watching);
        r.Run(12); Check("download: warning after five quiet minutes", r.E.Phase == Phase.Warning);
        r = new Rig { Speed = null };
        r.E.Start(download); r.Run(7200);
        Check("download: no network is not 'done'", r.E.Phase == Phase.Watching);
        r = new Rig { Speed = 0 };
        r.E.Start(download); r.Run(200); r.Now = r.Now.AddHours(1); r.E.Tick(); r.Run(200);
        Check("download: time asleep does not count", r.E.Phase == Phase.Watching);

        bool blocked = false;
        try { PowerActions.Run(ActionKind.ShutDown, true); } catch (InvalidOperationException) { blocked = true; }
        Check("a test can never turn off the PC", blocked);
    }

    static void Text()
    {
        Check("text: clock", Words.Clock(TimeSpan.FromMinutes(90)) == "1:30:00" && Words.Clock(TimeSpan.FromSeconds(59.2)) == "1:00");
        Check("text: length", Words.Length(TimeSpan.FromMinutes(61)) == "1 hour 1 minute" && Words.Length(TimeSpan.FromMinutes(120)) == "2 hours");
        Check("text: Windows name", UsageReporting.OsName("Windows 10 Pro", "25H2", 26200) == "Windows 11 25H2" && UsageReporting.OsName("Windows Server 2025 Standard", "24H2", 26100) == "Windows Server 2025 24H2");
        const string good = """{"version":"1.2.0","file":"App-1.2.0.exe","sha256":"0000000000000000000000000000000000000000000000000000000000000000","notes":["a"]}""";
        Check("update: reads version.json", Updater.Parse(good) is { File: "App-1.2.0.exe", Notes.Count: 1 } u && u.Version == new Version(1, 2, 0));
        foreach (var bad in new[] { "", "null", "{}", good.Replace("App-", "../App-"), good.Replace("App-", "https://x/"), good.Replace("0000\"", "\"") })
        {
            bool refused = false;
            try { Updater.Parse(bad); } catch (UpdateException) { refused = true; }
            Check("update: refuses wrong data " + (bad.Length > 50 ? bad[20..50] : bad), refused);
        }
        Check("program list is not empty with background programs", Programs.List(true).Count > 0);
    }

    /// <summary>Uses its own registry key, so the Windows setting of the user stays as it is.</summary>
    static void LiveTheme()
    {
        const string key = @"Software\Roos Works Shutdown Timer Test";
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(key);
            k.SetValue("AppsUseLightTheme", 1);
            Theme.Start(key);
            Check("theme: starts light", !Theme.IsDark);
            k.SetValue("AppsUseLightTheme", 0); Broadcast(); Wait(1500);
            Check("theme: switches to dark while running", Theme.IsDark && ((SolidColorBrush)Application.Current.Resources["Bg"]).Color == Color.FromRgb(0x0E, 0x17, 0x26));
            k.SetValue("AppsUseLightTheme", 1); Broadcast(); Wait(1500);
            Check("theme: switches back to light", !Theme.IsDark);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(key, false); }
    }

    // The same signal Windows sends when you change light or dark in Settings.
    static void Broadcast() => SendMessageTimeout(new IntPtr(0xFFFF), 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 1000, out _);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, string l, int flags, int timeout, out IntPtr result);

    static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        var t = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        t.Stop();
    }

    // ---- Pictures ----

    public static int Render(string folder)
    {
        Store.IsTestRun = true;
        Directory.CreateDirectory(folder);
        try
        {
            ((App)Application.Current).RenderScreens((name, element, width, height) =>
            {
                Wait(400);
                var picture = new RenderTargetBitmap((int)(width * 1.5), (int)(height * 1.5), 144, 144, PixelFormats.Pbgra32);
                picture.Render(element);
                var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
                using var file = File.Create(Path.Combine(folder, name + ".png"));
                png.Save(file);
            });
            return 0;
        }
        catch (Exception e) { File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString()); return 1; }
    }
}
