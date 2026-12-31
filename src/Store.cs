using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShutdownTimer;

/// <summary>The choices the app remembers between two starts.</summary>
public sealed class Settings
{
    public TriggerKind Trigger { get; set; } = TriggerKind.Countdown;
    public ActionKind Action { get; set; } = ActionKind.ShutDown;
    public int CountdownMinutes { get; set; } = 60;
    public int ClockHour { get; set; } = 23;
    public int ClockMinute { get; set; } = 30;
    public string ProgramName { get; set; } = "";
    public bool BackgroundPrograms { get; set; }
    public int LimitKilobytes { get; set; } = 500;
    public int QuietMinutes { get; set; } = 5;
    public LoadKind Load { get; set; } = LoadKind.Both;
    public int LimitPercent { get; set; } = 10;
    public int PcQuietMinutes { get; set; } = 10;
    public int WarningSeconds { get; set; } = 60;
    public bool ForceClose { get; set; }
    public bool TestMode { get; set; }
}

/// <summary>Reads and writes settings.json and history.log in %APPDATA%.</summary>
public static class Store
{
    static readonly string? TestFolder = Environment.GetEnvironmentVariable("SHUTDOWNTIMER_TEST_ROOT");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static bool IsTestRun { get; set; } = !string.IsNullOrEmpty(TestFolder);
    public static string Folder { get; } = !string.IsNullOrEmpty(TestFolder) ? TestFolder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Roos Works Shutdown Timer");
    /// <summary>Tests can replace the internet by a server on this PC; any other address is ignored.</summary>
    public static Uri? TestServer { get; } = IsTestRun && Uri.TryCreate(Environment.GetEnvironmentVariable("SHUTDOWNTIMER_TEST_SERVER"), UriKind.Absolute, out var u) && u.IsLoopback ? u : null;
    static string SettingsFile => Path.Combine(Folder, "settings.json");
    static string HistoryFile => Path.Combine(Folder, "history.log");

    public static Settings Load()
    {
        Settings s;
        try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsFile), Json) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { s = new(); } // missing or damaged: start with the defaults
        if (!Enum.IsDefined(s.Trigger)) s.Trigger = TriggerKind.Countdown;
        if (!Enum.IsDefined(s.Action)) s.Action = ActionKind.ShutDown;
        if (!Enum.IsDefined(s.Load)) s.Load = LoadKind.Both;
        s.CountdownMinutes = Math.Clamp(s.CountdownMinutes, 1, 23 * 60 + 59);
        s.ClockHour = Math.Clamp(s.ClockHour, 0, 23);
        s.ClockMinute = Math.Clamp(s.ClockMinute, 0, 59);
        s.ProgramName ??= "";
        return s;
    }

    public static void Save(Settings s) => Write(() => File.WriteAllText(SettingsFile, JsonSerializer.Serialize(s, Json)));

    public static void AddHistory(string text) => Write(() => File.AppendAllText(HistoryFile, $"{DateTime.Now:yyyy-MM-dd HH:mm}  {text}{Environment.NewLine}"));

    public static string? LastHistory()
    {
        try { return File.ReadLines(HistoryFile).LastOrDefault(l => l.Length > 0); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // A full disk or a locked file must never stop a plan.
    static void Write(Action write)
    {
        try { Directory.CreateDirectory(Folder); write(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
