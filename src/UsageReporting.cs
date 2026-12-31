using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ShutdownTimer;

/// <summary>The check-ins of this app: the explanation, the installation number and what is sent.</summary>
internal static class UsageReporting
{
    /// <summary>The name in the back-end (Apps page). An unknown name is refused there.</summary>
    public const string AppName = "shutdown-timer";

    /// <summary>The fixed text from "App reporting.md". Always readable in About.</summary>
    public static readonly string[] Paragraphs =
    {
        "Shutdown Timer sends a small usage report to the developer, Roos Works (roos-works.com), when it starts and then every 24 hours while it is running. This is part of the app and can't be turned off.",
        "A report contains the name and version of the app, the name and version of your operating system, and a random number that belongs to this installation. We save these together with the date. We use them only to see how many installations are active and which versions are in use.",
        "A report doesn't contain your name, computer name, files, settings or anything you do in the app. Reports travel through Cloudflare, which sees your IP address in passing. We don't save IP addresses.",
        "We keep the reports and have no fixed date for deleting them, so that we can see how use of the app changes over the years.",
    };

    public static string Version { get; } = Updater.CurrentVersion.ToString(3);
    public static string Os { get; } = ReadOs();

    static RoosWorksReporting? _reporting;

    /// <summary>At every start of the app.</summary>
    public static void Start()
    {
        if (Store.IsTestRun && !RoosWorksReporting.Address.IsLoopback) return; // a test must never count in the real numbers
        // Without a saved number, send nothing: every start would count as a new installation.
        if (InstallId() is not { } id) return;
        _reporting = new RoosWorksReporting(AppName, Version, Os);
        _reporting.StartCheckins(id);
    }

    public static void Stop() { _reporting?.Dispose(); _reporting = null; }

    sealed record Installation(Guid Install);

    /// <summary>Random, and in its own file, so it never travels along with the settings.</summary>
    static Guid? InstallId()
    {
        var file = Path.Combine(Store.Folder, "installation.json");
        try
        {
            if (JsonSerializer.Deserialize<Installation>(File.ReadAllText(file)) is { } known && known.Install != Guid.Empty) return known.Install;
        }
        catch (Exception e) when (e is JsonException or FileNotFoundException or DirectoryNotFoundException) { } // none yet, or damaged: make a new one
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        try
        {
            var id = Guid.NewGuid();
            Directory.CreateDirectory(Store.Folder);
            File.WriteAllText(file, JsonSerializer.Serialize(new Installation(id)));
            return id;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static string ReadOs()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return OsName(key?.GetValue("ProductName") as string, key?.GetValue("DisplayVersion") as string, Environment.OSVersion.Version.Build);
    }

    /// <summary>Name and version only, such as "Windows 11 25H2". The registry still calls Windows 11 "Windows 10".</summary>
    internal static string OsName(string? product, string? display, int build)
    {
        var server = Regex.Match(product ?? "", @"^Windows Server \d{4}( R2)?");
        var name = server.Success ? server.Value : (product ?? "").StartsWith("Windows Server") ? "Windows Server" : build >= 22000 ? "Windows 11" : "Windows 10";
        return Regex.IsMatch(display ?? "", "^[A-Za-z0-9]{1,10}$") ? $"{name} {display}" : name;
    }
}
