using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;

namespace ShutdownTimer;

internal sealed record UpdateInfo(Version Version, string File, string Sha256, IReadOnlyList<string> Notes);

/// <summary>
/// Looks on GitHub for a newer version, downloads it and lets it take the place of this one.
/// Looking for updates sends nothing about the user; these are ordinary downloads.
/// </summary>
internal static class Updater
{
    /// <summary>The folder with version.json and the exe. This address is fixed inside every published exe: never rename the repo, branch or folder.</summary>
    internal static string BaseUrl = "https://raw.githubusercontent.com/roos-works/shutdown-timer/main/updates/";
    public const string HomePage = "https://github.com/roos-works/shutdown-timer";
    public const string ApplyArgument = "--apply-update";
    const string ProductName = "Roos Works Shutdown Timer";
    const string TempPrefix = "RoosWorksShutdownTimer-update-";

    static readonly HttpClient Http = new(new HttpClientHandler { DefaultProxyCredentials = CredentialCache.DefaultCredentials })
        { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 200 * 1024 * 1024 };

    public static Version CurrentVersion { get; } = Normalize(typeof(Updater).Assembly.GetName().Version!);
    static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    sealed record Manifest(string? Version, string? File, string? Sha256, List<string>? Notes);

    /// <summary>The newer version, or null when this one is up to date. Throws an UpdateException with readable text.</summary>
    public static async Task<UpdateInfo?> FindAsync()
    {
        string json;
        try { json = await Http.GetStringAsync(BaseUrl + "version.json"); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new UpdateException("Could not reach the update server. Try again later."); }
        var info = Parse(json);
        return info.Version > CurrentVersion ? info : null;
    }

    internal static UpdateInfo Parse(string json)
    {
        Manifest? m;
        try { m = JsonSerializer.Deserialize<Manifest>(json.TrimStart('\uFEFF'), new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { m = null; }
        if (m == null || !System.Version.TryParse(m.Version, out var v)
            // A plain file name only: the file may not point to another place.
            || m.File is not { Length: > 4 } file || !file.EndsWith(".exe") || !file.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
            || m.Sha256 is not { Length: 64 } sha || !sha.All(char.IsAsciiHexDigit))
            throw new UpdateException("The update information is not valid.");
        return new(Normalize(v), file, sha, (m.Notes ?? new()).Where(n => !string.IsNullOrWhiteSpace(n)).Take(8).ToList());
    }

    /// <summary>Downloads and checks the new version, and starts it. The caller must close the app right after this.</summary>
    public static async Task DownloadAndLaunchAsync(UpdateInfo info, Func<bool> mayRestart)
    {
        var target = Environment.ProcessPath!;
        if (!CanWriteNextTo(target))
            throw new UpdateException("No permission to change the app in this folder. Download the new version from GitHub.");

        byte[] data;
        try { data = await Http.GetByteArrayAsync(BaseUrl + info.File); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new UpdateException("The download failed. Try again later."); }
        if (!Convert.ToHexString(SHA256.HashData(data)).Equals(info.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new UpdateException("The download is damaged and was not used. Try again later.");

        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), TempPrefix + Guid.NewGuid().ToString("N"))).FullName;
            var exe = Path.Combine(folder, ProductName + ".exe");
            await File.WriteAllBytesAsync(exe, data);
            // With the wrong exe online, the app would offer the same update again and again.
            var file = FileVersionInfo.GetVersionInfo(exe);
            if (file.ProductName != ProductName || !System.Version.TryParse(file.FileVersion, out var v) || Normalize(v) != info.Version)
                throw new UpdateException("The published update has the wrong version and was not used.");
            if (!mayRestart()) throw new UpdateException("A plan is running. Update when it is done.");
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, ArgumentList = { ApplyArgument, target, Environment.ProcessId.ToString() } });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            throw new UpdateException("The update could not start: " + e.Message);
        }
    }

    static bool CanWriteNextTo(string exe)
    {
        try
        {
            using var _ = new FileStream(Path.Combine(Path.GetDirectoryName(exe)!, Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Runs inside the new version: wait until the old one has closed, take its place, and start from there.</summary>
    public static void Apply(string target, int oldProcess)
    {
        if (!File.Exists(target) || FileVersionInfo.GetVersionInfo(target).ProductName != ProductName) return;
        var backup = target + ".old";
        try
        {
            try { using var old = Process.GetProcessById(oldProcess); if (!old.WaitForExit(20000)) throw new IOException("The old version did not close."); }
            catch (ArgumentException) { } // already closed
            File.Copy(target, backup, true);
            try { Retry(() => File.Copy(Environment.ProcessPath!, target, true)); }
            catch { Retry(() => File.Copy(backup, target, true)); throw; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("The update did not work, so you keep the version you had.\n\n" + e.Message, ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        try { File.Delete(backup); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = false });
    }

    // A virus scanner can hold on to a file for a moment.
    static void Retry(Action action)
    {
        for (int i = 0; ; i++)
            try { action(); return; }
            catch (Exception e) when (i < 10 && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(500); }
    }

    /// <summary>Removes downloads of earlier updates.</summary>
    public static void CleanUp() => Task.Run(async () =>
    {
        await Task.Delay(3000);
        try
        {
            foreach (var folder in Directory.GetDirectories(Path.GetTempPath(), TempPrefix + "*"))
                // Another copy may be updating right now: leave recent ones that are in use.
                try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    });
}

internal sealed class UpdateException(string message) : Exception(message);
