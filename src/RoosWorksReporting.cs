using System.Net;
using System.Net.Http;
using System.Net.Http.Json;

namespace ShutdownTimer;

internal enum SendResult { Sent, TooMany, Refused, Unavailable }

/// <summary>
/// Everything the app sends to roos-works.com goes through here. It contains nothing about this one app,
/// so another app can use the same file. The rules are in "Roos Works website\docs\App reporting.md".
/// </summary>
internal sealed class RoosWorksReporting(string app, string version, string os) : IDisposable
{
    /// <summary>A release uses the live address, a development build the test address. Never the other way around.</summary>
#if DEBUG
    internal const string BuildAddress = "https://api-test.roos-works.com";
#else
    internal const string BuildAddress = "https://api.roos-works.com";
#endif

    /// <summary>Only tests change this, to a receiver on this PC.</summary>
    internal static Uri Address = new(BuildAddress);

    static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false, DefaultProxyCredentials = CredentialCache.DefaultCredentials })
        { Timeout = TimeSpan.FromSeconds(10) };
    CancellationTokenSource? _stop;

    /// <summary>One check-in now and then every 24 hours, in the background.</summary>
    public void StartCheckins(Guid install)
    {
        if (_stop != null) return;
        _stop = new CancellationTokenSource();
        var off = _stop.Token;
        _ = Task.Run(() => RunAsync(install, off));
    }

    async Task RunAsync(Guid install, CancellationToken off)
    {
        try
        {
            // Looks at the clock every 10 minutes instead of waiting 24 hours, so sleep does not matter.
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
            DateTime? last = null;
            do
            {
                if (last != null && DateTime.UtcNow - last < Interval) continue;
                last = DateTime.UtcNow; // also after a failure: no retries, the next one comes by itself
                await SendAsync("/v1/checkin", new { app, install, version, os }, off);
            } while (await timer.WaitForNextTickAsync(off));
        }
        catch (OperationCanceledException) { }
    }

    async Task<SendResult> SendAsync(string path, object message, CancellationToken cancel)
    {
        try
        {
            using var answer = await _http.PostAsJsonAsync(new Uri(Address, path), message, cancel);
            return (int)answer.StatusCode switch
            {
                204 => SendResult.Sent,
                429 => SendResult.TooMany,
                >= 400 and < 500 => SendResult.Refused, // a mistake in the app
                _ => SendResult.Unavailable,
            };
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !cancel.IsCancellationRequested) { return SendResult.Unavailable; }
    }

    public void Dispose() { _stop?.Cancel(); _stop = null; _http.Dispose(); }
}
