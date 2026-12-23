using System;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LLM_Pilot.Core.Metrics;

namespace LLM_Pilot.Core.Hardware;

/// <summary>One reading of the external power meter. Watts is null when there is no usable value.</summary>
public sealed record PowerMeterReading(double? Watts, string? Error);

/// <summary>
/// Reads the whole-PC power of a metering plug from Home Assistant (GET /api/states/&lt;entity&gt;). Read only.
/// </summary>
public sealed class HomeAssistantPowerMeter : IDisposable
{
    private readonly HttpClient _http;
    private readonly Uri _uri;

    public HomeAssistantPowerMeter(string baseUrl, string entityId, string token, HttpMessageHandler? handler = null)
    {
        if (!Uri.TryCreate(baseUrl.Trim().TrimEnd('/') + "/api/states/" + Uri.EscapeDataString(entityId.Trim()), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("The Home Assistant address must start with http:// or https://.", nameof(baseUrl));
        _uri = uri;
        // No redirects: the token must only ever reach the configured address.
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(5) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<PowerMeterReading> ReadAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync(_uri, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new(null, (int)response.StatusCode switch
                {
                    401 or 403 => "token rejected",
                    404 => "entity not found",
                    var code => "HTTP " + code.ToString(CultureInfo.InvariantCulture),
                });
            return Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return new(null, "not reachable");
        }
    }

    /// <summary>Accepts only a power sensor; an energy sensor (kWh) would otherwise be read as watts.</summary>
    public static PowerMeterReading Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var state = doc.RootElement.GetProperty("state").GetString();
            var unit = doc.RootElement.TryGetProperty("attributes", out var attributes)
                       && attributes.TryGetProperty("unit_of_measurement", out var u) ? u.GetString() : null;
            double factor = unit switch { "W" => 1, "kW" => 1000, _ => 0 };
            if (factor == 0) return new(null, "unit is not W or kW: " + (unit ?? "none"));
            if (!double.TryParse(state, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value) || value < 0)
                return new(null, "no reading: " + state);
            return new(value * factor, null);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return new(null, "unexpected answer");
        }
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>Encrypts the access token for the current Windows user.</summary>
public static class TokenProtector
{
    public static string Protect(string token) => string.IsNullOrWhiteSpace(token)
        ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token.Trim()), null, DataProtectionScope.CurrentUser));

    /// <summary>Empty when nothing is stored or the value belongs to another user or PC.</summary>
    public static string Unprotect(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return ""; }
    }
}

/// <summary>Polls the external meter in the background and feeds its own power buffer.</summary>
public sealed class SystemPowerMonitor : IDisposable
{
    public const int IntervalSeconds = 5;

    private readonly HomeAssistantPowerMeter _meter;
    private readonly CancellationTokenSource _stop = new();
    private volatile PowerMeterReading _latest = new(null, null);

    public SystemPowerMonitor(HomeAssistantPowerMeter meter) => _meter = meter;

    public HistoryBuffer Power { get; } = new("PC power", "W", 3600 / IntervalSeconds, TimeSpan.FromHours(1));

    public PowerMeterReading Latest => _latest;

    public void Start() => _ = Task.Run(async () =>
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(IntervalSeconds));
            do
            {
                var reading = await _meter.ReadAsync(_stop.Token).ConfigureAwait(false);
                if (_stop.IsCancellationRequested) return;
                _latest = reading;
                if (reading.Watts is double watts) Power.Add(watts);
            }
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) { /* stopped */ }
    });

    public void Dispose()
    {
        _stop.Cancel();
        _meter.Dispose();
    }
}
