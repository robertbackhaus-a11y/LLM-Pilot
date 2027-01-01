using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace LLM_Pilot.Core.Metrics;

/// <summary>Separator used by the EC06 CSV export.</summary>
public enum CsvSeparator
{
    /// <summary>Semicolon - the default, matches the German Excel list separator convention.</summary>
    Semicolon,
    /// <summary>Comma.</summary>
    Comma,
}

/// <summary>
/// EC06: builds the CSV export of the persisted energy history (EC03 store). The export is UTF-8 with a
/// byte-order mark (so Excel reads umlauts correctly), a header line that carries the unit of every column,
/// and one line per persisted period. Missing periods are not written at all - a hole in the history stays a
/// hole instead of becoming a row of zeros; the gap count is reported separately so the UI can say it.
/// </summary>
public static class EnergyCsvExporter
{
    /// <summary>Column headers of the export, each carrying its unit.</summary>
    public static IReadOnlyList<string> Headers { get; } = new[]
    {
        "period",        // day | week | month | year
        "key",           // period key: yyyy-MM-dd / yyyy-Www / yyyy-MM / yyyy
        "start",         // observation window start, local time, ISO-8601
        "end",           // observation window end, local time, ISO-8601
        "energy_wh",     // integrated GPU energy of the period, in Wh (GPU only)
        "cost",          // cost of the period in the entry's currency
        "currency",      // currency code of the cost column
        "price_per_kwh", // price that was in force for this energy
        "segments",      // number of price segments recorded inside the period
    };

    /// <summary>Character used to separate fields for the given separator setting.</summary>
    public static char CharFor(CsvSeparator separator) => separator == CsvSeparator.Comma ? ',' : ';';

    /// <summary>Renders one entry as a single CSV line (without line terminator).</summary>
    public static string FormatEntry(EnergyHistoryEntry entry, CsvSeparator separator = CsvSeparator.Semicolon)
    {
        if (entry is null) return string.Empty;
        var costs = EnergyCostAggregator.CostByCurrency(entry);
        // Several currencies are never blended: they are listed as "cost:EUR=...;cost:USD=..." pairs so the
        // export stays unambiguous. One currency uses the plain cost column.
        var costText = costs.Count switch
        {
            0 => "n/a",
            1 => costs.Values.First().ToString("0.000000", CultureInfo.InvariantCulture),
            _ => string.Join("|", costs.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => kv.Key + "=" + kv.Value.ToString("0.000000", CultureInfo.InvariantCulture))),
        };
        var currency = costs.Count == 1 ? costs.Keys.First() : string.Join("|", costs.Keys.OrderBy(k => k, StringComparer.Ordinal));
        var prices = entry.PriceSegments.Select(s => Math.Max(0, s.PricePerKwh)).ToList();
        var priceText = prices.Count == 0
            ? "n/a"
            : prices.Count == 1
                ? prices[0].ToString("0.000000", CultureInfo.InvariantCulture)
                : string.Join("|", prices.OrderBy(p => p).Select(p => p.ToString("0.000000", CultureInfo.InvariantCulture)));

        var fields = new[]
        {
            entry.Period.ToString(),
            entry.Key,
            entry.Start.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            entry.End.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            Math.Max(0, entry.EnergyWh).ToString("0.000000", CultureInfo.InvariantCulture),
            costText,
            currency.Length == 0 ? "n/a" : currency,
            priceText,
            Math.Max(0, entry.Segments.Count).ToString(CultureInfo.InvariantCulture),
        };
        return Line(fields, separator);
    }

    /// <summary>Renders the header line (units included).</summary>
    public static string FormatHeader(CsvSeparator separator = CsvSeparator.Semicolon)
        => Line(Headers, separator);

    /// <summary>
    /// Builds the complete CSV text: header line plus one line per entry of the requested period, oldest
    /// first. Only entries that exist are written; nothing is added for unobserved periods.
    /// </summary>
    public static string Build(EnergyHistoryDocument? document, EnergyPeriod period, CsvSeparator separator = CsvSeparator.Semicolon)
    {
        var sb = new StringBuilder();
        sb.AppendLine(FormatHeader(separator));
        foreach (var entry in EnergyHistoryStore.Select(document, period))
            sb.AppendLine(FormatEntry(entry, separator));
        return sb.ToString();
    }

    /// <summary>
    /// Writes the CSV export to <paramref name="path"/> as UTF-8 with BOM. The caller (UI) chooses the path
    /// through a SaveFileDialog; this method only writes what it is given.
    /// </summary>
    public static void Write(string path, EnergyHistoryDocument? document, EnergyPeriod period, CsvSeparator separator = CsvSeparator.Semicolon)
        => WriteText(path, Build(document, period, separator));

    /// <summary>Writes a CSV text as UTF-8 with BOM, so that Excel recognises the encoding.</summary>
    internal static void WriteText(string path, string csv)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(path, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    /// <summary>One CSV line (without line terminator) with quoted fields where necessary.</summary>
    internal static string Line(IEnumerable<string> fields, CsvSeparator separator)
        => string.Join(CharFor(separator), fields.Select(f => Quote(f, separator)));

    /// <summary>Quotes a CSV field when it contains the separator, a quote or a line break.</summary>
    private static string Quote(string field, CsvSeparator separator)
    {
        var sep = CharFor(separator);
        if (field.IndexOf(sep) < 0 && field.IndexOf('"') < 0 && field.IndexOf('\n') < 0 && field.IndexOf('\r') < 0)
            return field;
        return "\"" + field.Replace("\"", "\"\"") + "\"";
    }
}
