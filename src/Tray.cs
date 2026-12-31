using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace ShutdownTimer;

/// <summary>The rose next to the clock, with a menu in the style of the app.</summary>
public sealed class Tray : IDisposable
{
    readonly App _app;
    readonly Forms.NotifyIcon _icon;

    public Tray(App app)
    {
        _app = app;
        using var file = Application.GetResourceStream(new Uri("pack://application:,,,/app.ico")).Stream;
        _icon = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(file, Forms.SystemInformation.SmallIconSize), Visible = true };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) _app.ShowMain();
            else if (e.Button == Forms.MouseButtons.Right) OpenMenu();
        };
        _icon.BalloonTipClicked += (_, _) => _app.ShowMain();
        Refresh();
    }

    public void Refresh()
    {
        var e = _app.Engine;
        var text = "Shutdown Timer: no plan";
        if (e.Plan is { } p)
            text = e.Remaining is { } left && (p.IsTimed || e.Phase == Phase.Warning)
                ? $"{Words.Action(p.Action)} in {Words.Clock(left)}"
                : $"{Words.Action(p.Action)}: waiting";
        if (_icon.Text != text) _icon.Text = text;
    }

    public void Notify(string title, string text) => _icon.ShowBalloonTip(5000, title, text, Forms.ToolTipIcon.None);

    void OpenMenu() 
    {
        var menu = BuildMenu();
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        // Without this the menu stays open when you click somewhere else.
        menu.Opened += (_, _) => { if (PresentationSource.FromVisual(menu) is HwndSource h) SetForegroundWindow(h.Handle); };
        menu.IsOpen = true;
    }

    public ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        void Add(string text, Action run) { var i = new MenuItem { Header = text }; i.Click += (_, _) => run(); menu.Items.Add(i); }
        Add("Open", _app.ShowMain);
        if (_app.Engine.Plan is { } plan)
        {
            if (plan.IsTimed || _app.Engine.Phase == Phase.Warning) Add("+30 minutes", () => _app.Engine.Postpone(TimeSpan.FromMinutes(30)));
            Add("Cancel plan", _app.Engine.Cancel);
        }
        else
            foreach (int minutes in new[] { 30, 60, 120 })
                Add($"{(_app.Settings.TestMode ? "Test: " : "")}{Words.Action(_app.Settings.Action)} in {Words.Length(TimeSpan.FromMinutes(minutes))}", () => _app.StartPlan(new Plan
                {
                    Trigger = TriggerKind.Countdown,
                    Action = _app.Settings.Action,
                    DueUtc = DateTime.UtcNow.AddMinutes(minutes),
                    Warning = TimeSpan.FromSeconds(_app.Settings.WarningSeconds),
                    ForceClose = _app.Settings.ForceClose && _app.Settings.Action != ActionKind.Sleep,
                    TestMode = _app.Settings.TestMode,
                }));
        Add("Exit", _app.Quit);
        return menu;
    }

    public void Dispose() { _icon.Visible = false; _icon.Dispose(); }

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
}
