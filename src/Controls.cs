using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ShutdownTimer;

/// <summary>A box with corners cut at 45 degrees, as in the Roos Works style book.</summary>
public sealed class CutBorder : Decorator
{
    public static readonly DependencyProperty FillProperty = Prop(nameof(Fill), typeof(Brush), null);
    public static readonly DependencyProperty StrokeProperty = Prop(nameof(Stroke), typeof(Brush), null);
    public static readonly DependencyProperty StrokeThicknessProperty = Prop(nameof(StrokeThickness), typeof(double), 1.0);
    public static readonly DependencyProperty CutProperty = Prop(nameof(Cut), typeof(double), 6.0);
    static DependencyProperty Prop(string name, Type type, object? value) => DependencyProperty.Register(name, type, typeof(CutBorder),
        new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public double Cut { get => (double)GetValue(CutProperty); set => SetValue(CutProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double i = Stroke is null ? 0 : StrokeThickness / 2, w = ActualWidth - i, h = ActualHeight - i, c = Math.Min(Cut, Math.Min(w, h) / 2);
        if (w <= i || h <= i) return;
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new(i + c, i), true, true);
            x.PolyLineTo(new Point[] { new(w - c, i), new(w, i + c), new(w, h - c), new(w - c, h), new(i + c, h), new(i, h - c), new(i, i + c) }, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(Fill, Stroke is null ? null : new Pen(Stroke, StrokeThickness) { LineJoin = PenLineJoin.Round }, g);
    }
}

/// <summary>
/// The countdown dial: the octagon trace from the RW symbol, with the same gap and rings.
/// The rose line gets shorter as time runs out.
/// </summary>
public sealed class OctagonDial : FrameworkElement
{
    // Coordinates taken from the brand kit's rw-*.svg.
    static readonly Point[] Shape = { new(5.37, -6.4), new(12.6, -6.4), new(19.6, .6), new(19.6, 9.6), new(12.6, 16.6), new(4.4, 16.6), new(-2.6, 9.6), new(-2.6, .6), new(1.66, -3.66) };
    static readonly Point PadA = new(4.6, -6.4), PadB = new(2.2, -4.2);

    public static readonly DependencyProperty ShareProperty = Prop(nameof(Share), typeof(double), 1.0);
    public static readonly DependencyProperty TravelProperty = Prop(nameof(Travel), typeof(double), 0.0);
    public static readonly DependencyProperty TrackProperty = Prop(nameof(Track), typeof(Brush), Brushes.Gray);
    public static readonly DependencyProperty LineProperty = Prop(nameof(Line), typeof(Brush), Brushes.Red);
    public static readonly DependencyProperty ActiveProperty = Prop(nameof(Active), typeof(bool), false);
    public static readonly DependencyProperty WaitingProperty = DependencyProperty.Register(nameof(Waiting), typeof(bool), typeof(OctagonDial),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((OctagonDial)d).Animate()));
    static DependencyProperty Prop(string name, Type type, object value) => DependencyProperty.Register(name, type, typeof(OctagonDial),
        new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>1 = full line, 0 = empty.</summary>
    public double Share { get => (double)GetValue(ShareProperty); set => SetValue(ShareProperty, value); }
    public double Travel { get => (double)GetValue(TravelProperty); set => SetValue(TravelProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush Line { get => (Brush)GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public bool Active { get => (bool)GetValue(ActiveProperty); set => SetValue(ActiveProperty, value); }
    /// <summary>No known end time: a short piece of line travels along the trace.</summary>
    public bool Waiting { get => (bool)GetValue(WaitingProperty); set => SetValue(WaitingProperty, value); }

    void Animate()
    {
        Travel = .5; // shown when animations are turned off in Windows
        BeginAnimation(TravelProperty, Waiting && SystemParameters.ClientAreaAnimation
        ? new DoubleAnimation(0, 1, TimeSpan.FromSeconds(6)) { RepeatBehavior = RepeatBehavior.Forever } : null);
    }

    protected override void OnRender(DrawingContext dc)
    {
        // The shape is 22.2 by 23 units; keep room for the rings and the line width.
        double s = Math.Min(ActualWidth, ActualHeight) / 25.2;
        if (s <= 0) return;
        Point P(Point p) => new((p.X - 8.5) * s + ActualWidth / 2, (p.Y - 5.1) * s + ActualHeight / 2);
        Pen MakePen(Brush b, double width) => new(b, width * s) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

        var track = MakePen(Track, .42);
        var line = MakePen(Line, .62);
        Draw(dc, track, 0, 1, P);
        dc.DrawEllipse(null, track, P(PadB), .77 * s, .77 * s);
        if (Waiting)
        {
            double from = Travel * 1.18 - .18;
            Draw(dc, line, Math.Max(0, from), Math.Min(1, from + .18), P);
        }
        else if (Share > 0)
        {
            Draw(dc, line, 0, Share, P);
            if (Share >= .999) dc.DrawEllipse(null, line, P(PadB), .77 * s, .77 * s);
        }
        dc.DrawEllipse(null, Active || !Waiting ? line : track, P(PadA), .77 * s, .77 * s);
    }

    /// <summary>Draws the part of the octagon between two shares of its length.</summary>
    static void Draw(DrawingContext dc, Pen pen, double from, double to, Func<Point, Point> place)
    {
        double total = 0;
        for (int i = 1; i < Shape.Length; i++) total += (Shape[i] - Shape[i - 1]).Length;
        double a = from * total, b = to * total, done = 0;
        if (b - a < .01) return;
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            bool open = false;
            for (int i = 1; i < Shape.Length; i++)
            {
                var v = Shape[i] - Shape[i - 1];
                double len = v.Length, start = Math.Max(a - done, 0), end = Math.Min(b - done, len);
                if (end > start)
                {
                    if (!open) { x.BeginFigure(place(Shape[i - 1] + v * (start / len)), false, false); open = true; }
                    x.LineTo(place(Shape[i - 1] + v * (end / len)), true, true);
                }
                done += len;
            }
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }
}

/// <summary>Text whose digits all get the same width, so a running clock does not wobble.</summary>
public sealed class ClockText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(ClockText),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(ClockText),
        new FrameworkPropertyMetadata(46.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextBlock.ForegroundProperty.AddOwner(typeof(ClockText),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    FormattedText Make(string s) => new(s, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface((FontFamily)Application.Current.Resources["HeadingFont"], FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Size, Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    // Only clock-like text gets fixed widths; words keep their natural spacing.
    static bool IsClock(string s) => s.Length > 0 && s.All(c => char.IsDigit(c) || c == ':');

    protected override Size MeasureOverride(Size available)
    {
        var text = Make(Text);
        if (!IsClock(Text)) return new(text.WidthIncludingTrailingWhitespace, text.Height);
        double digit = DigitWidth(), colon = Make(":").Width;
        return new(Text.Sum(c => c == ':' ? colon : digit), text.Height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!IsClock(Text)) { dc.DrawText(Make(Text), default); return; }
        double x = 0, digit = DigitWidth(), colon = Make(":").Width;
        foreach (char c in Text)
        {
            var t = Make(c.ToString());
            double cell = c == ':' ? colon : digit;
            dc.DrawText(t, new(x + (cell - t.Width) / 2, 0));
            x += cell;
        }
    }

    double DigitWidth() => "0123456789".Max(c => Make(c.ToString()).Width);
}

/// <summary>A number with minus and plus. Typing, arrow keys and the mouse wheel work too.</summary>
public sealed class NumberBox : ContentControl
{
    readonly TextBox _box = new() { Width = 46, TextAlignment = TextAlignment.Center, MaxLength = 3 };
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(int), typeof(NumberBox),
        new FrameworkPropertyMetadata(0, (d, _) => ((NumberBox)d).OnValue()));

    public int Value { get => (int)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public int Minimum { get; set; }
    public int Maximum { get; set; } = 59;
    public int Step { get; set; } = 1;
    /// <summary>Past the end, start again (23 becomes 0).</summary>
    public bool Wrap { get; set; }
    public event Action? ValueChanged;

    public NumberBox()
    {
        Focusable = false;
        Loaded += (_, _) => AutomationProperties.SetName(_box, AutomationProperties.GetName(this));
        _box.SetResourceReference(StyleProperty, "NumberText");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(MakeButton("M0,5 H10", -1, "Less"));
        row.Children.Add(_box);
        row.Children.Add(MakeButton("M0,5 H10 M5,0 V10", 1, "More"));
        var frame = new CutBorder { Child = row, Cut = 6 };
        frame.SetResourceReference(CutBorder.FillProperty, "Field");
        frame.SetResourceReference(CutBorder.StrokeProperty, "Line");
        Content = frame;

        _box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsAsciiDigit);
        _box.TextChanged += (_, _) => { if (int.TryParse(_box.Text, out var n) && n >= Minimum && n <= Maximum) Value = n; };
        _box.LostKeyboardFocus += (_, _) => { if (int.TryParse(_box.Text, out var n)) Value = Math.Clamp(n, Minimum, Maximum); ShowValue(); };
        _box.GotKeyboardFocus += (_, _) => { _box.SelectAll(); frame.SetResourceReference(CutBorder.StrokeProperty, "Accent"); };
        _box.LostKeyboardFocus += (_, _) => frame.SetResourceReference(CutBorder.StrokeProperty, "Line");
        _box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Up or Key.Down) { Move(e.Key == Key.Up ? 1 : -1); e.Handled = true; }
        };
        MouseWheel += (_, e) => { Move(Math.Sign(e.Delta)); e.Handled = true; };
        ShowValue();
    }

    Button MakeButton(string icon, int direction, string name)
    {
        // The arrow keys do the same, so the buttons stay out of the Tab order.
        var b = new Button { Tag = Geometry.Parse(icon), IsTabStop = false };
        b.SetResourceReference(StyleProperty, "StepButton");
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => Move(direction);
        return b;
    }

    void Move(int direction)
    {
        int next = Step == 1 ? Value + direction : (direction > 0 ? Value / Step + 1 : (Value + Step - 1) / Step - 1) * Step;
        if (next > Maximum) next = Wrap ? Minimum : Maximum;
        if (next < Minimum) next = Wrap ? (Maximum + 1 - Step) / Step * Step : Minimum;
        Value = next;
        ShowValue();
    }

    void OnValue()
    {
        if (!_box.IsKeyboardFocused) ShowValue();
        ValueChanged?.Invoke();
    }

    void ShowValue() => _box.Text = Value.ToString("00");
}
