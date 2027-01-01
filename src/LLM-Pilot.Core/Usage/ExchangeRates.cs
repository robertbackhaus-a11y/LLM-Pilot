using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace LLM_Pilot.Core.Usage;

/// <summary>
/// Reference rates of the European Central Bank: units of a currency for one euro. The request contains nothing but
/// the program name.
/// </summary>
public sealed record ExchangeRates(DateOnly Day, IReadOnlyDictionary<string, double> PerEuro, DateTimeOffset FetchedAt)
{
    public const string Address = "https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml";

    /// <summary>Units of <paramref name="from"/> for one unit of <paramref name="to"/>; null when one of them has no rate.</summary>
    public double? Rate(string from, string to)
        => Euro(from) is { } source && Euro(to) is { } target ? source / target : null;

    private double? Euro(string currency)
        => currency == "EUR" ? 1 : PerEuro.TryGetValue(currency, out var rate) && rate > 0 ? rate : null;

    /// <summary>Null when the text is not the list of the ECB.</summary>
    public static ExchangeRates? Parse(string xml, DateTimeOffset now)
    {
        try
        {
            var day = XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "Cube" && e.Attribute("time") is not null);
            if (day is null) return null;
            var rates = day.Elements().ToDictionary(e => e.Attribute("currency")!.Value, e => double.Parse(e.Attribute("rate")!.Value, CultureInfo.InvariantCulture));
            return rates.Count == 0 ? null : new ExchangeRates(DateOnly.ParseExact(day.Attribute("time")!.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture), rates, now);
        }
        catch (Exception ex) when (ex is XmlException or FormatException or ArgumentException or NullReferenceException) { return null; }
    }
}

/// <summary>Keeps the last rates, also across restarts, and renews them twice a day.</summary>
public sealed class ExchangeRateMonitor
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(12), RetryInterval = TimeSpan.FromHours(1);
    private readonly string _path;
    private readonly HttpMessageHandler? _handler;
    private volatile ExchangeRates? _latest;
    private DateTimeOffset _triedAt;
    private int _reading;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", "exchange-rates.json");

    public ExchangeRateMonitor(string? path = null, HttpMessageHandler? handler = null)
    {
        (_path, _handler) = (path ?? DefaultPath, handler);
        try { _latest = File.Exists(_path) ? JsonSerializer.Deserialize<ExchangeRates>(File.ReadAllText(_path)) : null; }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException or UnauthorizedAccessException) { /* only a cache */ }
        if (_latest is { PerEuro: null }) _latest = null;
    }

    public ExchangeRates? Latest => _latest;

    /// <summary>Returns at once when the rates are young enough. After a failure the last rates stay.</summary>
    public async Task RefreshAsync(DateTimeOffset now)
    {
        if (_latest is { } known && now - known.FetchedAt < Interval && known.FetchedAt <= now) return;
        if (now - _triedAt < RetryInterval && _triedAt <= now) return;
        if (Interlocked.Exchange(ref _reading, 1) == 1) return;
        _triedAt = now;
        try
        {
            using var http = _handler is null ? new HttpClient() : new HttpClient(_handler, disposeHandler: false);
            http.Timeout = TimeSpan.FromSeconds(15);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LLM-Pilot");
            if (ExchangeRates.Parse(await http.GetStringAsync(ExchangeRates.Address).ConfigureAwait(false), now) is not { } rates) return;
            _latest = rates;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(rates));
            File.Move(_path + ".tmp", _path, overwrite: true);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException) { /* offline, or only the cache failed */ }
        finally { Volatile.Write(ref _reading, 0); }
    }
}
