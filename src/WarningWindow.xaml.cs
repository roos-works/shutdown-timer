using System.ComponentModel;
using System.Windows;

namespace ShutdownTimer;

/// <summary>
/// The last warning. It stays on top, but does not take over the keyboard:
/// someone who is typing must not press a button by accident.
/// </summary>
public partial class WarningWindow : Window
{
    readonly App _app;
    bool _finished;

    public WarningWindow(App app)
    {
        _app = app;
        InitializeComponent();
        SourceInitialized += (_, _) => Theme.StyleFrame(this);
        var plan = app.Engine.Plan!;
        TitleText.Text = plan.Action switch
        {
            ActionKind.Sleep => "Going to sleep soon",
            ActionKind.Restart => "Restarting soon",
            _ => "Shutting down soon",
        };
        ReasonText.Text = plan.Trigger switch
        {
            TriggerKind.Countdown => "Your timer is almost done.",
            TriggerKind.ClockTime => "It is almost the time you set.",
            _ => app.Engine.Reason + ".",
        };
        HintText.Text = plan.TestMode ? "Test mode: the PC stays on."
            : plan.Action == ActionKind.Sleep ? "Your programs stay open."
            : plan.ForceClose ? "Save your work now. Unsaved work will be lost." : "Save your work now.";
        NowButton.Content = Words.Action(plan.Action) + " now";
        KeepButton.Content = plan.Action == ActionKind.Restart ? "Don't restart" : "Keep PC on";
        Refresh();
    }

    public void Refresh()
    {
        if (_app.Engine.Phase != Phase.Warning) return;
        Dial.Share = _app.Engine.RemainingShare;
        DialText.Text = Words.Clock(_app.Engine.Remaining!.Value);
    }

    void OnCancel(object sender, RoutedEventArgs e) => _app.Engine.Cancel();
    void OnMore(object sender, RoutedEventArgs e) => _app.Engine.Postpone(TimeSpan.FromMinutes(30));
    void OnNow(object sender, RoutedEventArgs e) => _app.Engine.FireNow();

    public void Finish()
    {
        if (_finished) return;
        _finished = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_finished || _app.IsExiting) return;
        // Closed with Alt+F4: the user wants the warning gone, so keep the PC on.
        _finished = true;
        _app.Engine.Cancel();
    }
}
