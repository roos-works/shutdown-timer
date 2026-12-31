using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace ShutdownTimer;

/// <summary>
/// The app always follows the Windows setting for light or dark; there is no button for it.
/// Every colour in the screens refers to a name such as "Accent". Switching replaces the colours behind those names.
/// </summary>
public static class Theme
{
    const string WindowsKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    static string _key = WindowsKey;

    // Colours from the Roos Works brand kit, plus tints of navy for lines and fields.
    static readonly Dictionary<string, (string Dark, string Light)> Colours = new()
    {
        ["Bg"]        = ("#0E1726", "#F4F7FB"),
        ["Panel"]     = ("#17233A", "#E6ECF5"),
        ["Field"]     = ("#17233A", "#FFFFFF"),
        ["FieldHover"]= ("#1F2E4B", "#EAF0F8"),
        ["Line"]      = ("#33466A", "#C3CFE0"),
        ["Track"]     = ("#33466A", "#BCC9DC"),
        ["Text"]      = ("#F4F7FB", "#0E1726"),
        ["Muted"]     = ("#A8B5CB", "#4D5C76"),
        ["Accent"]    = ("#FF4D6D", "#D81E46"),
        ["AccentHover"]=("#FF6B86", "#BC173B"),
        ["AccentSoft"]= ("#33233B", "#FBE4EA"),
        ["OnAccent"]  = ("#0E1726", "#FFFFFF"),
        ["Leaf"]      = ("#3DDC97", "#12805A"),
    };

    public static bool IsDark { get; private set; }
    public static event Action? Changed;

    public static void Start(string? testKey = null)
    {
        _key = testKey ?? WindowsKey;
        Refresh();
        SystemEvents.UserPreferenceChanged += (_, _) => Application.Current?.Dispatcher.BeginInvoke(Refresh);
    }

    static void Refresh()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_key);
        Apply(key?.GetValue("AppsUseLightTheme") is int light && light == 0);
    }

    public static void Apply(bool dark)
    {
        IsDark = dark;
        var resources = Application.Current.Resources;
        foreach (var (name, pair) in Colours)
        {
            var colour = SystemParameters.HighContrast ? HighContrast(name) : (Color)ColorConverter.ConvertFromString(dark ? pair.Dark : pair.Light);
            if (resources[name] is SolidColorBrush old && old.Color == colour) continue;
            var brush = new SolidColorBrush(colour);
            brush.Freeze();
            resources[name] = brush;
        }
        foreach (Window w in Application.Current.Windows) StyleFrame(w);
        Changed?.Invoke();
    }

    static Color HighContrast(string name) => name switch
    {
        "Bg" or "Panel" or "Field" or "FieldHover" or "AccentSoft" => SystemColors.WindowColor,
        "Accent" or "AccentHover" => SystemColors.HighlightColor,
        "OnAccent" => SystemColors.HighlightTextColor,
        _ => SystemColors.WindowTextColor,
    };

    /// <summary>Rounded corners and a matching border from Windows 11. Windows 10 ignores this.</summary>
    public static void StyleFrame(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return;
        int dark = IsDark ? 1 : 0, round = 2;
        var c = ((SolidColorBrush)Application.Current.Resources["Line"]).Color;
        int border = c.R | c.G << 8 | c.B << 16;
        DwmSetWindowAttribute(h, 20, ref dark, 4);
        DwmSetWindowAttribute(h, 33, ref round, 4);
        DwmSetWindowAttribute(h, 34, ref border, 4);
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
}
