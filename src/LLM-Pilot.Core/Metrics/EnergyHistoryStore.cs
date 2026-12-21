using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LLM_Pilot.Core.Metrics;

/// <summary>Aggregation period of a persisted energy entry (EC03).</summary>
public enum EnergyPeriod
{
    /// <summary>Local calendar day, key "yyyy-MM-dd".</summary>
    Day,
    /// <summary>ISO week, key "yyyy-Www".</summary>
    Week,
    /// <summary>Local calendar month, key "yyyy-MM".</summary>
    Month,
    /// <summary>Calendar year, key "yyyy".</summary>
    Year,
}

/// <summary>
/// One persisted aggregate: the energy that was actually observed inside a period, together with the
/// price and currency that were in force for that observation. Periods that were never observed are
/// simply absent - they are never filled with zero (requirement: missing = n/a, never 0).
/// </summary>
public sealed class EnergyHistoryEntry
{
    public EnergyPeriod Period { get; set; } = EnergyPeriod.Day;

    /// <summary>Stable period key used for identity, e.g. "2025-06-01", "2025-W22", "2025-06", "2025".</summary>
    public string Key { get; set; } = "";

    /// <summary>Inclusive observation window in local time.</summary>
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset End { get; set; }

    /// <summary>Integrated GPU energy of this period in Wh (measured/berechnet, GPU only).</summary>
    public double EnergyWh { get; set; }

    /// <summary>Price per kWh that was configured while this energy was observed (EC04 basis).</summary>
    public double PricePerKwh { get; set; }

    /// <summary>Currency code of <see cref="PricePerKwh"/>; never mixed inside one entry.</summary>
    public string Currency { get; set; } = "EUR";

    /// <summary>When this entry was last written (local time).</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// EC04: energy observed at each distinct price inside this period. A price change mid-period adds a
    /// new segment instead of repricing the energy that was already observed, so historical cost stays
    /// correct after a price change. When the list is empty the entry behaves as a single
    /// (PricePerKwh, Currency) segment, which keeps files written before EC04 readable.
    /// </summary>
    public List<EnergyPriceSegment> Segments { get; set; } = new();

    /// <summary>Segments of this entry, defaulting to the flat price/currency pair for legacy files.</summary>
    public IReadOnlyList<EnergyPriceSegment> PriceSegments =>
        Segments is { Count: > 0 } ? Segments : new[] { new EnergyPriceSegment(PricePerKwh, Currency, EnergyWh) };

    /// <summary>
    /// Cost of this entry, always Wh * price of the matching segment / 1000, per currency. Never mixes
    /// two currencies into one number.
    /// </summary>
    public Dictionary<string, double> CostByCurrency => EnergyCostAggregator.CostByCurrency(this);

    /// <summary>Cost of this entry in its own currency: Wh * price / 1000.</summary>
    public double Cost => EnergyWh / 1000.0 * PricePerKwh;

    /// <summary>One price segment: the energy observed while a given price/currency was in force.</summary>
    public sealed class EnergyPriceSegment
    {
        public EnergyPriceSegment() { }
        public EnergyPriceSegment(double pricePerKwh, string currency, double wh)
        {
            PricePerKwh = Math.Max(0, pricePerKwh);
            Currency = string.IsNullOrWhiteSpace(currency) ? "EUR" : currency;
            Wh = Math.Max(0, wh);
        }

        public double PricePerKwh { get; set; }
        public string Currency { get; set; } = "EUR";
        public double Wh { get; set; }
    }
}

/// <summary>Whole persisted file: schema version plus the entries keyed by period.</summary>
public sealed class EnergyHistoryDocument
{
    public int Version { get; set; } = EnergyHistoryStore.Version;
    public List<EnergyHistoryEntry> Entries { get; set; } = new();
}

/// <summary>
/// Persistent energy history (EC03) in %APPDATA%\LLM-Pilot\energy-history.json. Same conventions as
/// <see cref="LLM_Pilot.Core.Config.ConfigStore"/>: indented JSON, atomic write via a .tmp file and
/// <see cref="File.Move"/>, and a corrupt file is preserved as *.defekt instead of being overwritten.
/// </summary>
public static class EnergyHistoryStore
{
    public const int Version = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", "energy-history.json");

    /// <summary>
    /// Loads the history. A missing file yields an empty document; a file that cannot be parsed is kept
    /// as "&lt;path&gt;.defekt" and an empty document is returned - user data is never destroyed.
    /// </summary>
    public static EnergyHistoryDocument Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new EnergyHistoryDocument();
        try
        {
            var doc = JsonSerializer.Deserialize<EnergyHistoryDocument>(File.ReadAllText(path), Options);
            doc ??= new EnergyHistoryDocument();
            doc.Entries ??= new List<EnergyHistoryEntry>();
            doc.Entries.RemoveAll(e => e is null || string.IsNullOrWhiteSpace(e.Key));
            return doc;
        }
        catch (JsonException)
        {
            try { File.Copy(path, path + ".defekt", overwrite: true); } catch { }
            return new EnergyHistoryDocument();
        }
        catch (IOException)
        {
            return new EnergyHistoryDocument();
        }
    }

    /// <summary>Writes the document atomically; the previous file is replaced only after the tmp write succeeded.</summary>
    public static void Save(EnergyHistoryDocument document, string? path = null)
    {
        path ??= DefaultPath;
        document.Entries ??= new List<EnergyHistoryEntry>();
        document.Version = Version;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(document, Options));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>
    /// Adds or updates the entry for the given period. The stored price and currency are those of this
    /// observation, so a later price change never rewrites historical cost (EC04).
    /// </summary>
    public static void Observe(EnergyHistoryDocument document, EnergyHistoryEntry entry, DateTimeOffset now)
    {
        if (document is null || entry is null) return;
        document.Entries ??= new List<EnergyHistoryEntry>();
        entry.UpdatedAt = now;
        var existing = document.Entries.FirstOrDefault(e =>
            e.Period == entry.Period && string.Equals(e.Key, entry.Key, StringComparison.Ordinal));
        if (existing is null)
        {
            document.Entries.Add(entry);
            return;
        }
        // EC04: energy of an observed period accumulates, but each observation keeps the price that was
        // in force for it. A price change therefore adds a new segment instead of repricing the energy
        // that was already observed - historical cost stays correct after a price change.
        // Merge first: the segments are the cost basis, so the entry's energy must not already contain the
        // new observation when the legacy flat price is migrated into its first segment.
        MergeSegments(existing, entry);
        existing.EnergyWh = existing.Segments.Sum(s => Math.Max(0, s.Wh));
        existing.PricePerKwh = Math.Max(0, entry.PricePerKwh);
        existing.Currency = string.IsNullOrWhiteSpace(entry.Currency) ? existing.Currency : entry.Currency;
        existing.Start = entry.Start < existing.Start ? entry.Start : existing.Start;
        existing.End = entry.End > existing.End ? entry.End : existing.End;
        existing.UpdatedAt = now;
    }

    /// <summary>
    /// EC04: adds the observation's energy as a segment with its own price/currency. Segments with the same
    /// currency and price are merged; a different price creates a new segment, so the already-recorded
    /// energy keeps its original price. Legacy entries without segments are migrated on first merge.
    /// </summary>
    private static void MergeSegments(EnergyHistoryEntry existing, EnergyHistoryEntry entry)
    {
        existing.Segments ??= new List<EnergyHistoryEntry.EnergyPriceSegment>();
        if (existing.Segments.Count == 0)
        {
            // Legacy entry (written before EC04, or the first observation of this period): migrate its
            // flat price/currency pair into a segment so that energy keeps the price it was observed at.
            var legacyCurrency = string.IsNullOrWhiteSpace(existing.Currency) ? "EUR" : existing.Currency;
            existing.Segments.Add(new EnergyHistoryEntry.EnergyPriceSegment(existing.PricePerKwh, legacyCurrency, existing.EnergyWh));
        }
        AddSegment(existing, entry);
    }

    /// <summary>Adds one observation's energy to the segment matching its price/currency, or creates one.</summary>
    private static void AddSegment(EnergyHistoryEntry entry, EnergyHistoryEntry observation)
    {
        var currency = string.IsNullOrWhiteSpace(observation.Currency) ? entry.Currency : observation.Currency;
        var price = Math.Max(0, observation.PricePerKwh);
        var wh = Math.Max(0, observation.EnergyWh);
        var match = entry.Segments.FirstOrDefault(s =>
            string.Equals(s.Currency, currency, StringComparison.Ordinal) &&
            Math.Abs(s.PricePerKwh - price) < 1e-12);
        if (match is null)
            entry.Segments.Add(new EnergyHistoryEntry.EnergyPriceSegment(price, currency, wh));
        else
            match.Wh = Math.Max(0, match.Wh) + wh;
    }

    /// <summary>
    /// Retention: drops entries whose period ended before <paramref name="cutoff"/>. Only entries that are
    /// clearly older are removed; anything at or after the cutoff stays, and nothing is added or zeroed.
    /// </summary>
    public static int Prune(EnergyHistoryDocument document, DateTimeOffset cutoff)
    {
        if (document?.Entries is null) return 0;
        int before = document.Entries.Count;
        document.Entries.RemoveAll(e => e.End < cutoff);
        return before - document.Entries.Count;
    }

    /// <summary>Period key of a timestamp for the given period, in local time.</summary>
    public static string KeyFor(EnergyPeriod period, DateTimeOffset timestamp)
    {
        var local = timestamp.ToLocalTime();
        return period switch
        {
            EnergyPeriod.Day => local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            EnergyPeriod.Week => $"{local:yyyy}-W{ISOWeek(local.DateTime):00}",
            EnergyPeriod.Month => local.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            EnergyPeriod.Year => local.ToString("yyyy", CultureInfo.InvariantCulture),
            _ => local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>ISO-8601 week number (Monday-based week containing the Thursday of that week).</summary>
    public static int ISOWeek(DateTime local)
        => System.Globalization.ISOWeek.GetWeekOfYear(local.Date);

    /// <summary>Entries of one period, oldest first. Never synthesises missing periods.</summary>
    public static List<EnergyHistoryEntry> Select(EnergyHistoryDocument? document, EnergyPeriod period)
        => document?.Entries?.Where(e => e.Period == period)
            .OrderBy(e => e.Start)
            .ToList() ?? new List<EnergyHistoryEntry>();

    /// <summary>
    /// Cost of one entry, derived from the energy of each price segment times that segment's price.
    /// "n/a" when the entry has no basis; several currencies stay separated instead of being blended.
    /// </summary>
    public static string FormatCost(EnergyHistoryEntry? entry)
        => entry is null ? "n/a" : EnergyCostAggregator.FormatCost(new[] { entry });
}

