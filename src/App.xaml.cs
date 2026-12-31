using System.Windows;
using System.Windows.Threading;

namespace ShutdownTimer;

/// <summary>Starts the app and connects the parts: engine, windows, tray icon and power actions.</summary>
public partial class App : Application
{
    Mutex? _single;
    MainWindow _main = null!;
    WarningWindow? _warning;
    Tray _tray = null!;
    DispatcherTimer _clock = null!;

    public NetworkMonitor Network { get; private set; } = null!;
    public UsageMonitor Usage { get; private set; } = null!;
    public PlanEngine Engine { get; private set; } = null!;
    public Settings Settings { get; private set; } = null!;
    /// <summary>What happened last, shown under the dial.</summary>
    public string Notice { get; private set; } = "";
    public bool IsExiting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 2 && e.Args[0] is "--selftest" or "--render")
        {
            Shutdown(e.Args[0] == "--render" ? SelfTest.Render(e.Args[1]) : SelfTest.Run(e.Args[1]));
            return;
        }

        if (e.Args.Length == 3 && e.Args[0] == Updater.ApplyArgument && int.TryParse(e.Args[2], out int oldProcess))
        {
            Updater.Apply(e.Args[1], oldProcess);
            Shutdown();
            return;
        }
        if (Store.TestServer is { } server)
        {
            Updater.BaseUrl = server + "updates/";
            RoosWorksReporting.Address = server;
        }

        // Only one copy at a time: a second start brings the first window to the front.
        var id = "RoosWorksShutdownTimer" + (Store.IsTestRun ? ".Test." + Path.GetFileName(Store.Folder) : "");
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, id + ".Show");
        _single = new Mutex(true, id, out bool first);
        if (!first) { show.Set(); Shutdown(); return; }
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Dispatcher.BeginInvoke(ShowMain), null, -1, false);

        Theme.Start();
        Settings = Store.Load();
        if (!PowerActions.SleepAvailable && Settings.Action == ActionKind.Sleep) Settings.Action = ActionKind.ShutDown;
        if (Store.LastHistory() is { } last) Notice = "Last time: " + last;

        Network = new NetworkMonitor();
        Usage = new UsageMonitor();
        Engine = new PlanEngine(() => DateTime.UtcNow, () => Network.BytesPerSecond, Programs.IsRunning, k => Usage.Of(k));
        Engine.Changed += OnPlanChanged;
        Engine.Fire += OnFire;
        Engine.Missed += plan => Report($"Skipped: the PC was asleep at the planned moment ({Words.Action(plan.Action).ToLower()})");

        _main = new MainWindow(this);
        _tray = new Tray(this);
        _clock = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal, (_, _) => OnClock(), Dispatcher);
        SessionEnding += (_, _) => IsExiting = true; // Windows is closing: do not hide in the tray, just stop
        _main.Show();
        UsageReporting.Start();
        Updater.CleanUp();
        if (!Store.IsTestRun || Store.TestServer != null) _ = CheckForUpdateAsync(); // silent: without internet nothing is shown
    }

    void OnClock()
    {
        MeasureWhenNeeded();
        Engine.Tick();
        if (_main.IsVisible) _main.Refresh();
        _warning?.Refresh();
        _tray.Refresh();
        if (DateTime.UtcNow - _lastUpdateCheck > TimeSpan.FromHours(24) && !Store.IsTestRun) _ = CheckForUpdateAsync();
    }

    /// <summary>Reading the GPU costs a little work, so only do it for a plan or a screen that uses it.</summary>
    void MeasureWhenNeeded() => Usage.Active = (Engine.Plan?.Trigger ?? (_main.IsVisible ? Settings.Trigger : null)) == TriggerKind.PcQuiet;

    void OnPlanChanged()
    {
        PowerActions.KeepAwake(Engine.Phase != Phase.Idle);
        MeasureWhenNeeded();
        if (Engine.Phase == Phase.Watching) Notice = "";
        if (Engine.Phase == Phase.Warning && _warning is null)
        {
            _warning = new WarningWindow(this);
            _warning.Closed += (_, _) => _warning = null;
            _warning.Show();
            System.Media.SystemSounds.Exclamation.Play();
        }
        else if (Engine.Phase != Phase.Warning) _warning?.Finish();
        _main.Refresh();
    }

    async void OnFire(Plan plan, string reason)
    {
        if (plan.TestMode || Store.IsTestRun)
        {
            Report($"Test: {Words.Action(plan.Action).ToLower()} would happen now. {reason}.");
            ShowMain();
            return;
        }
        Report($"{Words.Action(plan.Action)}: {reason}.");
        try { await Task.Run(() => PowerActions.Run(plan.Action, plan.ForceClose)); }
        catch (Exception e)
        {
            Report($"{Words.Action(plan.Action)} failed: {e.Message}");
            ShowMain();
        }
    }

    void Report(string text)
    {
        Notice = text;
        Store.AddHistory(text);
        _main.Refresh();
    }

    public void StartPlan(Plan plan)
    {
        Store.Save(Settings);
        Engine.Start(plan);
    }

    public void ShowMain()
    {
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    public void NotifyInTray() => _tray.Notify("Still running", "The plan continues here, next to the clock. Click the rose to open it.");

    /// <summary>Used by --render: walks through every screen, in light and dark, with an engine that only reports.</summary>
    internal void RenderScreens(Action<string, FrameworkElement, double, double> save)
    {
        Network = new NetworkMonitor();
        Usage = new UsageMonitor(23, 64);
        var now = DateTime.UtcNow;
        long? speed = 12_400_000;
        foreach (bool dark in new[] { true, false })
        {
            Theme.Apply(dark);
            var mode = dark ? "dark" : "light";
            Settings = new Settings();
            Engine = new PlanEngine(() => now, () => speed, _ => true, k => Usage.Of(k));
            var w = _main = new MainWindow(this) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, ShowInTaskbar = false, ShowActivated = false };
            w.Show();
            void Shot(string name) => save($"{name}-{mode}", (FrameworkElement)w.Content, w.ActualWidth, w.ActualHeight);
            foreach (var card in new[] { w.CountdownCard, w.ClockCard, w.ProgramCard, w.DownloadCard, w.QuietCard }) { card.IsChecked = true; Shot("choose-" + card.Name); }

            w.CountdownCard.IsChecked = true; w.Test.IsChecked = Settings.TestMode = true; w.Refresh(); Shot("choose-test"); w.Test.IsChecked = Settings.TestMode = false;
            var plan = new Plan { DueUtc = now.AddMinutes(90), Warning = TimeSpan.FromSeconds(60), ProgramName = "x", ProgramLabel = "HandBrake", LimitBytesPerSecond = 500_000, QuietTime = TimeSpan.FromMinutes(5), LimitPercent = 10 };
            Engine.Start(plan); now = now.AddMinutes(31); Engine.Tick(); w.Refresh(); Shot("run-timer");
            Engine.Start(plan with { Trigger = TriggerKind.ProgramCloses, Action = ActionKind.Restart }); w.Refresh(); Shot("run-program");
            Engine.Start(plan with { Trigger = TriggerKind.DownloadDone, TestMode = true }); w.Refresh(); Shot("run-download");
            Engine.Start(plan with { Trigger = TriggerKind.PcQuiet }); w.Refresh(); Shot("run-quiet-busy");
            Usage = new UsageMonitor(4, 2); Engine.Tick(); now = now.AddSeconds(20); Engine.Tick(); w.Refresh(); Shot("run-quiet-counting");
            Usage = new UsageMonitor(4, null); Engine.Cancel(); w.QuietCard.IsChecked = true; w.Refresh(); Shot("choose-quiet-nogpu"); w.CountdownCard.IsChecked = true; Usage = new UsageMonitor(23, 64);
            Engine.Start(plan with { DueUtc = now.AddSeconds(42), Action = ActionKind.Restart, TestMode = dark });
            var warning = new WarningWindow(this) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000 };
            warning.Show();
            save($"warning-{mode}", (FrameworkElement)warning.Content, warning.ActualWidth, warning.ActualHeight);
            warning.Finish();
            Engine.Cancel(); Update = new(new(1, 2, 0), "x.exe", "", new[] { "Example" }); w.Refresh(); Shot("update");
            {
                var info = new InfoWindow(this) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, ShowActivated = false };
                info.Show();
                save($"about-{mode}", (FrameworkElement)info.Content, info.ActualWidth, info.ActualHeight);
                info.Close();
            }
            Update = null;
            IsExiting = true; w.Close(); IsExiting = false;
        }
        Network.Dispose();
        Usage.Dispose();
    }

    // ---- Updates ----

    internal UpdateInfo? Update { get; private set; }
    public bool Updating { get; private set; }
    DateTime _lastUpdateCheck;

    /// <summary>Returns an error text, or null when the check worked. The result is in Update.</summary>
    public async Task<string?> CheckForUpdateAsync()
    {
        _lastUpdateCheck = DateTime.UtcNow;
        try { Update = await Updater.FindAsync(); }
        catch (UpdateException e) { return e.Message; }
        _main.Refresh();
        return null;
    }

    public async Task InstallUpdateAsync()
    {
        if (Update is not { } update || Updating) return;
        Updating = true;
        _main.Refresh();
        try
        {
            await Updater.DownloadAndLaunchAsync(update, () => Engine.Phase == Phase.Idle);
            Quit();
        }
        catch (UpdateException e) { Notice = e.Message; }
        finally { Updating = false; }
        _main.Refresh();
    }

    public void Quit()
    {
        IsExiting = true;
        Store.Save(Settings);
        Engine.Cancel();
        UsageReporting.Stop();
        _clock.Stop();
        _tray.Dispose();
        Network.Dispose();
        Usage.Dispose();
        Shutdown();
    }
}

/// <summary>Turns choices and numbers into readable text.</summary>
public static class Words
{
    public static string Action(ActionKind a) => a switch { ActionKind.Sleep => "Sleep", ActionKind.Restart => "Restart", _ => "Shut down" };

    /// <summary>"Shuts down", for "Shuts down at 23:30".</summary>
    public static string Does(ActionKind a) => a switch { ActionKind.Sleep => "Sleeps", ActionKind.Restart => "Restarts", _ => "Shuts down" };

    public static string Clock(TimeSpan t)
    {
        t = TimeSpan.FromSeconds(Math.Ceiling(t.TotalSeconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    public static string Length(TimeSpan t)
    {
        if (t < TimeSpan.FromMinutes(1)) return $"{(int)t.TotalSeconds} seconds";
        int h = (int)t.TotalHours, m = t.Minutes;
        var hours = h == 0 ? "" : h == 1 ? "1 hour" : $"{h} hours";
        var minutes = m == 0 ? "" : m == 1 ? "1 minute" : $"{m} minutes";
        return hours.Length > 0 && minutes.Length > 0 ? $"{hours} {minutes}" : hours + minutes;
    }

    public static string Moment(DateTime utc)
    {
        var t = utc.ToLocalTime();
        var time = t.ToString("HH':'mm");
        return t.Date == DateTime.Today ? $"at {time}" : t.Date == DateTime.Today.AddDays(1) ? $"tomorrow at {time}" : $"{t:d MMM} at {time}";
    }

    public static string Load(LoadKind k) => k switch { LoadKind.Cpu => "CPU", LoadKind.Gpu => "GPU", _ => "CPU and GPU" };

    public static string Speed(long bytes) => bytes >= 1_000_000 ? $"{bytes / 1e6:0.0} MB/s" : $"{bytes / 1000} KB/s";
}
