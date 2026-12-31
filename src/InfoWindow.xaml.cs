using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace ShutdownTimer;

/// <summary>
/// About: version, licence, usage reporting and checking for updates.
/// </summary>
public partial class InfoWindow : Window
{
    readonly App _app;

    public InfoWindow(App app)
    {
        _app = app;
        InitializeComponent();
        SourceInitialized += (_, _) => Theme.StyleFrame(this);
        VersionText.Text = $"Version {UsageReporting.Version}, made by Roos Works";
        foreach (var text in UsageReporting.Paragraphs)
            NoticePart.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("Quiet"), Margin = new Thickness(0, 8, 0, 0) });
    }

    void OnMain(object sender, RoutedEventArgs e)
    {
        Close();
    }

    async void OnOther(object sender, RoutedEventArgs e)
    {
        OtherAnswer.IsEnabled = false;
        Status.Text = "Checking…";
        Status.Text = await _app.CheckForUpdateAsync() ?? (_app.Update is { } u ? $"Version {u.Version.ToString(3)} is available. Close this window to update." : "You have the newest version.");
        OtherAnswer.IsEnabled = true;
    }

    void OnHomePage(object sender, RoutedEventArgs e) => Process.Start(new ProcessStartInfo(Updater.HomePage) { UseShellExecute = true });
}
