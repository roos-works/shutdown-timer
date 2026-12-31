using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace ShutdownTimer;

/// <summary>The main window: choose a plan, or see the plan that is running.</summary>
public partial class MainWindow : Window
{
    sealed record Choice(int Value, string Text) { public override string ToString() => Text; }

    readonly App _app;
    readonly bool _loading = true;
    bool _toldAboutTray, _listing;

    Settings S => _app.Settings;

    public MainWindow(App app)
    {
        _app = app;
        InitializeComponent();
        SourceInitialized += (_, _) => Theme.StyleFrame(this);

        Limit.ItemsSource = new Choice[] { new(100, "100 KB/s"), new(500, "500 KB/s"), new(1000, "1 MB/s"), new(5000, "5 MB/s") };
        Quiet.ItemsSource = new Choice[] { new(2, "2 minutes"), new(5, "5 minutes"), new(10, "10 minutes"), new(15, "15 minutes") };
        Load.ItemsSource = new Choice[] { new((int)LoadKind.Both, Words.Load(LoadKind.Both)), new((int)LoadKind.Cpu, Words.Load(LoadKind.Cpu)), new((int)LoadKind.Gpu, Words.Load(LoadKind.Gpu)) };
        Percent.ItemsSource = new Choice[] { new(5, "5%"), new(10, "10%"), new(15, "15%"), new(20, "20%"), new(30, "30%"), new(50, "50%") };
        PcQuiet.ItemsSource = new Choice[] { new(2, "2 minutes"), new(5, "5 minutes"), new(10, "10 minutes"), new(15, "15 minutes"), new(30, "30 minutes"), new(60, "1 hour") };
        WarningTime.ItemsSource = new Choice[] { new(30, "Warn 30 sec before"), new(60, "Warn 1 min before"), new(120, "Warn 2 min before"), new(300, "Warn 5 min before") };
        S.LimitKilobytes = Pick(Limit, S.LimitKilobytes, 1);
        S.QuietMinutes = Pick(Quiet, S.QuietMinutes, 1);
        S.Load = (LoadKind)Pick(Load, (int)S.Load, 0);
        S.LimitPercent = Pick(Percent, S.LimitPercent, 1);
        S.PcQuietMinutes = Pick(PcQuiet, S.PcQuietMinutes, 2);
        S.WarningSeconds = Pick(WarningTime, S.WarningSeconds, 1);
        Hours.Value = S.CountdownMinutes / 60;
        Minutes.Value = S.CountdownMinutes % 60;
        ClockHour.Value = S.ClockHour;
        ClockMinute.Value = S.ClockMinute;
        BackgroundBox.IsChecked = S.BackgroundPrograms;
        Force.IsChecked = S.ForceClose;
        Test.IsChecked = S.TestMode;
        SleepCard.IsEnabled = PowerActions.SleepAvailable;
        if (!SleepCard.IsEnabled) SleepCard.ToolTip = "This PC does not support sleep.";
        TriggerCards[(int)S.Trigger].IsChecked = true;
        ActionCards[(int)S.Action].IsChecked = true;
        foreach (var box in new[] { Hours, Minutes, ClockHour, ClockMinute }) box.ValueChanged += ReadOptions;
        _loading = false;

        ShowOptions();
        if (S.Trigger == TriggerKind.ProgramCloses) ListPrograms();
        Refresh();
    }

    RadioButton[] TriggerCards => new[] { CountdownCard, ClockCard, ProgramCard, DownloadCard, QuietCard };
    RadioButton[] ActionCards => new[] { ShutDownCard, SleepCard, RestartCard };

    static int Pick(ComboBox list, int value, int fallback)
    {
        var items = list.Items.Cast<Choice>().ToList();
        int i = items.FindIndex(c => c.Value == value);
        list.SelectedIndex = i < 0 ? fallback : i;
        return items[list.SelectedIndex].Value;
    }

    // ---- Reading the choices ----

    void OnTrigger(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.Trigger = (TriggerKind)Array.IndexOf(TriggerCards, (RadioButton)sender);
        ShowOptions();
        if (S.Trigger == TriggerKind.ProgramCloses) ListPrograms();
        Refresh();
    }

    void OnAction(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.Action = (ActionKind)Array.IndexOf(ActionCards, (RadioButton)sender);
        ShowOptions();
        Refresh();
    }

    void OnOption(object sender, RoutedEventArgs e) => ReadOptions();

    void ReadOptions()
    {
        if (_loading) return;
        S.CountdownMinutes = Hours.Value * 60 + Minutes.Value;
        S.ClockHour = ClockHour.Value;
        S.ClockMinute = ClockMinute.Value;
        S.LimitKilobytes = ((Choice)Limit.SelectedItem).Value;
        S.QuietMinutes = ((Choice)Quiet.SelectedItem).Value;
        S.Load = (LoadKind)((Choice)Load.SelectedItem).Value;
        S.LimitPercent = ((Choice)Percent.SelectedItem).Value;
        S.PcQuietMinutes = ((Choice)PcQuiet.SelectedItem).Value;
        S.WarningSeconds = ((Choice)WarningTime.SelectedItem).Value;
        S.ForceClose = Force.IsChecked == true;
        S.TestMode = Test.IsChecked == true;
        Refresh();
    }

    void OnPreset(object sender, RoutedEventArgs e)
    {
        int minutes = int.Parse((string)((Button)sender).Tag);
        Hours.Value = minutes / 60;
        Minutes.Value = minutes % 60;
    }

    void ShowOptions()
    {
        var options = new UIElement[] { CountdownOptions, ClockOptions, ProgramOptions, DownloadOptions, QuietOptions };
        for (int i = 0; i < options.Length; i++) options[i].Visibility = i == (int)S.Trigger ? Visibility.Visible : Visibility.Collapsed;
        Force.IsEnabled = S.Action != ActionKind.Sleep; // sleep keeps programs open
    }

    // ---- Program list ----

    void OnProgramsOpened(object? sender, EventArgs e) => ListPrograms();
    void OnBackground(object sender, RoutedEventArgs e) { S.BackgroundPrograms = BackgroundBox.IsChecked == true; ListPrograms(); }

    void OnProgram(object sender, SelectionChangedEventArgs e)
    {
        if (_listing) return;
        if (ProgramList.SelectedItem is ProgramItem p) S.ProgramName = p.Name;
        Refresh();
    }

    async void ListPrograms()
    {
        if (_listing) return;
        _listing = true;
        try
        {
            // Asking Windows for every program takes a moment, so do it next to the window, not in it.
            bool background = S.BackgroundPrograms;
            var items = await Task.Run(() => Programs.List(background));
            if (!items.SequenceEqual(ProgramList.Items.Cast<ProgramItem>()))
            {
                ProgramList.ItemsSource = items;
                ProgramList.SelectedItem = items.Find(i => i.Name.Equals(S.ProgramName, StringComparison.OrdinalIgnoreCase));
            }
        }
        finally { _listing = false; }
        Refresh();
    }

    // ---- Starting and stopping ----

    DateTime ClockUtc()
    {
        var t = DateTime.Today.AddHours(S.ClockHour).AddMinutes(S.ClockMinute);
        if (t <= DateTime.Now) t = DateTime.Today.AddDays(1).AddHours(S.ClockHour).AddMinutes(S.ClockMinute);
        return t.ToUniversalTime();
    }

    public Plan MakePlan()
    {
        var program = ProgramList.SelectedItem as ProgramItem;
        return new Plan
        {
            Trigger = S.Trigger,
            Action = S.Action,
            DueUtc = S.Trigger == TriggerKind.ClockTime ? ClockUtc() : DateTime.UtcNow.AddMinutes(S.CountdownMinutes),
            ProgramName = program?.Name ?? "",
            ProgramLabel = program?.Label ?? "",
            LimitBytesPerSecond = S.LimitKilobytes * 1000L,
            Load = S.Load,
            LimitPercent = S.LimitPercent,
            QuietTime = TimeSpan.FromMinutes(S.Trigger == TriggerKind.PcQuiet ? S.PcQuietMinutes : S.QuietMinutes),
            Warning = TimeSpan.FromSeconds(S.WarningSeconds),
            ForceClose = S.ForceClose && S.Action != ActionKind.Sleep,
            TestMode = S.TestMode,
        };
    }

    bool CanStart => S.Trigger switch
    {
        TriggerKind.Countdown => S.CountdownMinutes > 0,
        TriggerKind.ProgramCloses => ProgramList.SelectedItem is ProgramItem,
        TriggerKind.PcQuiet => _app.Usage.Of(S.Load) != null,
        _ => true,
    };

    void OnStart(object sender, RoutedEventArgs e) { if (CanStart) { _app.StartPlan(MakePlan()); CancelButton.Focus(); } }
    void OnCancel(object sender, RoutedEventArgs e) => _app.Engine.Cancel();
    void OnMore(object sender, RoutedEventArgs e) => _app.Engine.Postpone(TimeSpan.FromMinutes(30));
    void OnAbout(object sender, RoutedEventArgs e) => new InfoWindow(_app) { Owner = this }.ShowDialog();
    async void OnUpdate(object sender, RoutedEventArgs e) => await _app.InstallUpdateAsync();
    void OnMinimise(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_app.IsExiting) return;
        e.Cancel = true;
        if (_app.Engine.Phase == Phase.Idle) { Dispatcher.BeginInvoke(_app.Quit); return; }
        Hide(); // the plan continues in the tray
        if (!_toldAboutTray) _app.NotifyInTray();
        _toldAboutTray = true;
    }

    // ---- Showing the state ----

    public void Refresh()
    {
        if (_loading) return;
        var engine = _app.Engine;
        bool running = engine.Phase != Phase.Idle;
        ChoosePanel.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        RunPanel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        NoticeText.Text = running ? "Your PC stays awake while a plan is running." : _app.Notice;
        // Never offer an update during a plan: the app has to restart for it.
        UpdateButton.Visibility = _app.Update != null && !running ? Visibility.Visible : Visibility.Collapsed;
        if (_app.Update is { } update)
        {
            UpdateButton.Content = _app.Updating ? "Downloading…" : $"Update to {update.Version.ToString(3)}";
            UpdateButton.ToolTip = update.Notes.Count > 0 ? "New: " + string.Join("\n", update.Notes) : null;
            UpdateButton.IsEnabled = !_app.Updating;
        }
        if (running) ShowRunning(engine.Plan!, engine); else ShowPreview();
    }

    void ShowPreview()
    {
        SetDial(1, false);
        StartButton.IsEnabled = CanStart;
        ProgramHint.Visibility = ProgramList.SelectedItem is null ? Visibility.Visible : Visibility.Collapsed;
        StartButton.Content = S.TestMode ? "Start test" : "Start";
        switch (S.Trigger)
        {
            case TriggerKind.Countdown:
                SetText(Words.Clock(TimeSpan.FromMinutes(S.CountdownMinutes)), S.CountdownMinutes > 0
                    ? $"{Words.Does(S.Action)} {Words.Moment(DateTime.UtcNow.AddMinutes(S.CountdownMinutes))}" : "Choose at least 1 minute");
                break;
            case TriggerKind.ClockTime:
                var due = ClockUtc();
                SetText($"{S.ClockHour:00}:{S.ClockMinute:00}", $"{Words.Does(S.Action)} {(due.ToLocalTime().Date == DateTime.Today ? "today" : "tomorrow")}");
                var left = TimeSpan.FromMinutes(Math.Ceiling((due - DateTime.UtcNow).TotalMinutes));
                ClockHint.Text = $"That is in {Words.Length(left)}.";
                break;
            case TriggerKind.ProgramCloses:
                SetText(Words.Action(S.Action), ProgramList.SelectedItem is ProgramItem p ? $"after {p.Label} closes" : "");
                break;
            case TriggerKind.PcQuiet:
                ShowUsage(S.Load, "usage now");
                QuietHint.Text = _app.Usage.Cpu != null && _app.Usage.Of(S.Load) is null
                    ? "Windows gives no GPU usage on this PC. Choose CPU to use this trigger."
                    : "The average of the last 30 seconds counts, so a short peak doesn't matter. Watching a video can count as quiet too.";
                break;
            default:
                SetText(_app.Network.BytesPerSecond is { } speed ? Words.Speed(speed) : "Offline", "download speed now");
                break;
        }
    }

    void ShowRunning(Plan plan, PlanEngine engine)
    {
        var left = engine.Remaining;
        SetDial(engine.RemainingShare, left is null);
        bool warning = engine.Phase == Phase.Warning;
        RunState.Text = plan.TestMode ? "Test running" : warning ? "Almost time" : "Plan running";
        MoreButton.Visibility = plan.IsTimed || warning ? Visibility.Visible : Visibility.Collapsed;
        var lines = new List<string>();

        if (warning || plan.IsTimed)
        {
            SetText(Words.Clock(left!.Value), warning && !plan.IsTimed ? engine.Reason : "to go");
            RunTitle.Text = $"{Words.Does(plan.Action)} {Words.Moment(DateTime.UtcNow + left.Value)}";
        }
        else if (plan.Trigger == TriggerKind.ProgramCloses)
        {
            SetText("Waiting", $"for {plan.ProgramLabel} to close");
            RunTitle.Text = $"{Words.Does(plan.Action)} when {plan.ProgramLabel} closes";
        }
        else if (plan.Trigger == TriggerKind.PcQuiet)
        {
            if (left is { } quiet) SetText(Words.Clock(quiet), "until this counts as quiet");
            else ShowUsage(plan.Load, "still busy");
            RunTitle.Text = $"{Words.Does(plan.Action)} when the PC is quiet";
            lines.Add($"Quiet means: {Words.Load(plan.Load)} under {plan.LimitPercent}% for {Words.Length(plan.QuietTime)}.");
        }
        else
        {
            if (left is { } quiet) SetText(Words.Clock(quiet), "until this counts as done");
            else SetText(_app.Network.BytesPerSecond is { } speed ? Words.Speed(speed) : "Offline", _app.Network.BytesPerSecond is null ? "waiting for the network" : "still downloading");
            RunTitle.Text = $"{Words.Does(plan.Action)} when the download is done";
            lines.Add($"Done means: slower than {Words.Speed(plan.LimitBytesPerSecond)} for {Words.Length(plan.QuietTime)}.");
        }

        lines.Add(plan.IsTimed ? $"You get a warning {Words.Length(plan.Warning)} before." : $"You then get {Words.Length(plan.Warning)} to stop it.");
        if (plan.Action != ActionKind.Sleep)
            lines.Add(plan.ForceClose ? "Unsaved work will be lost." : $"A program with unsaved work can stop the {(plan.Action == ActionKind.Restart ? "restart" : "shutdown")}.");
        if (plan.TestMode) lines.Add("Test mode: the PC stays on.");
        RunDetails.Text = string.Join("\n", lines);
    }

    /// <summary>The usage that counts in the dial; with both, the highest is the one that has to go down.</summary>
    void ShowUsage(LoadKind load, string label)
    {
        var usage = _app.Usage;
        if (usage.Cpu is not { } cpu) SetText("...", "measuring");
        else if (usage.Of(load) is not { } counts) SetText("No GPU data", "choose CPU instead");
        else SetText($"{counts:0}%", load == LoadKind.Both ? $"CPU {cpu:0}%, GPU {usage.Gpu:0}%" : $"{Words.Load(load)} {label}");
    }

    void SetDial(double share, bool waiting)
    {
        if (Dial.Waiting != waiting) Dial.Waiting = waiting;
        Dial.Share = share;
    }

    void SetText(string big, string small)
    {
        DialText.Text = big;
        DialText.Size = big.Length > 8 ? 34 : 44;
        DialSub.Text = small;
    }
}
