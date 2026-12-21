using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LLM_Pilot;

public enum UiLanguage { English, German }

/// <summary>
/// Zweisprachige UI-Texte (Deutsch/Englisch). Quelle ist der englische Originaltext, der in
/// XAML steht; <see cref="Apply"/> ersetzt zur Laufzeit bekannte Texte (GroupBox-Header, Button-
/// Inhalte, Fenstertitel, Statuszeilen). Unbekannte Texte bleiben unverändert, damit keine
/// Messwerte oder Modellnamen "übersetzt" werden. Sprache liegt in AppConfig.Language.
/// </summary>
public static class Strings
{
    private static readonly Dictionary<string, Dictionary<UiLanguage, string>> Table = new()
    {
        ["Ollama"] = new() { [UiLanguage.German] = new("Ollama-Server"), [UiLanguage.English] = "Ollama" },
        ["Loaded models"] = new() { [UiLanguage.German] = new("Geladene Modelle"), [UiLanguage.English] = "Loaded models" },
        ["Installed models (/api/tags)"] = new() { [UiLanguage.German] = new("Installierte Modelle (/api/tags)"), [UiLanguage.English] = "Installed models (/api/tags)" },
        ["Model actions"] = new() { [UiLanguage.German] = new("Modellaktionen"), [UiLanguage.English] = "Model actions" },
        ["Models"] = new() { [UiLanguage.German] = new("Modelle"), [UiLanguage.English] = "Models" },
        ["loaded"] = new() { [UiLanguage.German] = new("geladen"), [UiLanguage.English] = "loaded" },
        ["not loaded"] = new() { [UiLanguage.German] = new("nicht geladen"), [UiLanguage.English] = "not loaded" },
        ["Client connections (Windows TCP table)"] = new() { [UiLanguage.German] = new("Client-Verbindungen (Windows-TCP-Tabelle)"), [UiLanguage.English] = "Client connections (Windows TCP table)" },
        ["Live history"] = new() { [UiLanguage.German] = new("Live-Verlauf"), [UiLanguage.English] = "Live history" },
        ["Inference (requests triggered by LLM-PILOT only)"] = new() { [UiLanguage.German] = new("Inferenz (nur Anfragen von LLM-PILOT)"), [UiLanguage.English] = "Inference (requests triggered by LLM-PILOT only)" },
        ["Energy (GPU telemetry only)"] = new() { [UiLanguage.German] = new("Energie (nur GPU-Telemetrie)"), [UiLanguage.English] = "Energy (GPU telemetry only)" },
        // UX05: the navigation tab that used to be labelled "Hardware" is now "Übersicht" / "Overview".
        ["Overview"] = new() { [UiLanguage.German] = new("Übersicht"), [UiLanguage.English] = "Overview" },
        ["Back to the overview"] = new() { [UiLanguage.German] = new("Zurück zur Übersicht"), [UiLanguage.English] = "Back to the overview" },
        // EC01: "Energy & Costs" navigation area and the two compact overview KPIs.
        ["Energy & Costs"] = new() { [UiLanguage.German] = new("Energie & Kosten"), [UiLanguage.English] = "Energy & Costs" },
        // IA01: "Analytics" navigation area - own inference requests, sample size (n) and the n/a rules.
        ["Analytics"] = new() { [UiLanguage.German] = new("Analyse"), [UiLanguage.English] = "Analytics" },
        ["Analytics (own requests only)"] = new() { [UiLanguage.German] = new("Analyse (nur eigene Anfragen)"), [UiLanguage.English] = "Analytics (own requests only)" },
        ["Sample size"] = new() { [UiLanguage.German] = new("Stichprobe"), [UiLanguage.English] = "Sample size" },
        ["Backends"] = new() { [UiLanguage.German] = new("Backends"), [UiLanguage.English] = "Backends" },
        ["Backend source"] = new() { [UiLanguage.German] = new("Backend-Quelle"), [UiLanguage.English] = "Backend source" },
        ["Backend type"] = new() { [UiLanguage.German] = new("Art"), [UiLanguage.English] = "Type" },
        ["Backend endpoint"] = new() { [UiLanguage.German] = new("Endpunkt"), [UiLanguage.English] = "Endpoint" },
        ["Backend active"] = new() { [UiLanguage.German] = new("Aktiv"), [UiLanguage.English] = "Active" },
        ["Add backend"] = new() { [UiLanguage.German] = new("Hinzufügen"), [UiLanguage.English] = "Add" },
        ["Remove backend"] = new() { [UiLanguage.German] = new("Entfernen"), [UiLanguage.English] = "Remove" },
        ["No backend configured"] = new() { [UiLanguage.German] = new("Kein Backend konfiguriert"), [UiLanguage.English] = "No backend configured" },
        ["Backend not supported (N)"] = new() { [UiLanguage.German] = new("Backend nicht unterstützt (N)"), [UiLanguage.English] = "Backend not supported (N)" },
        // IA04: inference outcomes (done_reason) - truncation rate and error rate per model, each with n.
        ["Truncation rate"] = new() { [UiLanguage.German] = new("Abbruchquote (Längenlimit)"), [UiLanguage.English] = "Truncation rate" },
        ["Error rate"] = new() { [UiLanguage.German] = new("Fehlerquote"), [UiLanguage.English] = "Error rate" },
        ["Inference outcome per model"] = new() { [UiLanguage.German] = new("Inferenz-Ergebnis je Modell"), [UiLanguage.English] = "Inference outcome per model" },
        ["Outcome"] = new() { [UiLanguage.German] = new("Ergebnis"), [UiLanguage.English] = "Outcome" },
        // IA06: time to first token - only streaming requests have one; non-streaming stays "n/a".
        ["TTFT"] = new() { [UiLanguage.German] = new("Zeit bis zum ersten Token (TTFT)"), [UiLanguage.English] = "Time to first token (TTFT)" },
        ["TTFT (streaming only)"] = new() { [UiLanguage.German] = new("TTFT (nur Streaming)"), [UiLanguage.English] = "TTFT (streaming only)" },
        ["No streaming request yet"] = new() { [UiLanguage.German] = new("noch keine Streaming-Anfrage") , [UiLanguage.English] = "no streaming request yet" },
        ["done_reason"] = new() { [UiLanguage.German] = new("done_reason"), [UiLanguage.English] = "done_reason" },
        ["Show the analytics view: own inference requests, sample size, n/a rules"] =
            new() { [UiLanguage.German] = new("Analyse anzeigen: eigene Inferenzanfragen, Stichprobengröße, n/a-Regeln"), [UiLanguage.English] = "Show the analytics view: own inference requests, sample size, n/a rules" },
        ["Show the hardware overview: KPIs, live history and client connections"] =
            new() { [UiLanguage.German] = new("Übersicht anzeigen: KPIs, Live-Verlauf und Client-Verbindungen"), [UiLanguage.English] = "Show the hardware overview: KPIs, live history and client connections" },
        // IA01: the inference table moved to the Analytics area, so this tooltip no longer mentions it.
        ["Show the Ollama connection status and the model tables"] =
            new() { [UiLanguage.German] = new("Ollama-Verbindungsstatus und Modelltabellen anzeigen"), [UiLanguage.English] = "Show the Ollama connection status and the model tables" },
        ["Energy today"] = new() { [UiLanguage.German] = new("Energie heute"), [UiLanguage.English] = "Energy today" },
        ["Cost today"] = new() { [UiLanguage.German] = new("Kosten heute"), [UiLanguage.English] = "Cost today" },
        ["GPU telemetry only"] = new() { [UiLanguage.German] = new("nur GPU-Telemetrie"), [UiLanguage.English] = "GPU telemetry only" },
        // EC05: efficiency figures over own requests; every GPU-derived number is labelled "GPU only".
        ["Efficiency (GPU only)"] = new() { [UiLanguage.German] = new("Effizienz (nur GPU)"), [UiLanguage.English] = "Efficiency (GPU only)" },
        ["Wh per request"] = new() { [UiLanguage.German] = new("Wh pro Anfrage"), [UiLanguage.English] = "Wh per request" },
        ["Wh per 1k tokens"] = new() { [UiLanguage.German] = new("Wh pro 1.000 Token"), [UiLanguage.English] = "Wh per 1k tokens" },
        ["Tokens per kWh"] = new() { [UiLanguage.German] = new("Token pro kWh"), [UiLanguage.English] = "Tokens per kWh" },
        ["Cost per 1k tokens"] = new() { [UiLanguage.German] = new("Kosten pro 1.000 Token"), [UiLanguage.English] = "Cost per 1k tokens" },
        ["Cost per 1M tokens"] = new() { [UiLanguage.German] = new("Kosten pro 1 Mio. Token"), [UiLanguage.English] = "Cost per 1M tokens" },
        ["measured requests"] = new() { [UiLanguage.German] = new("gemessene Anfragen"), [UiLanguage.English] = "measured requests" },
        ["no basis yet"] = new() { [UiLanguage.German] = new("keine Basis"), [UiLanguage.English] = "no basis yet" },
        ["efficiency (GPU only)"] = new() { [UiLanguage.German] = new("Effizienzkennzahlen (nur GPU)"), [UiLanguage.English] = "efficiency (GPU only)" },
        ["caveat: other processes hold GPU memory"] = new() { [UiLanguage.German] = new("Hinweis: andere Prozesse belegen GPU-Speicher"), [UiLanguage.English] = "caveat: other processes hold GPU memory" },
        ["Show the energy and cost view"] = new() { [UiLanguage.German] = new("Energie- und Kostenansicht anzeigen"), [UiLanguage.English] = "Show the energy and cost view" },
        ["Unload all loaded models"] = new() { [UiLanguage.German] = new("Alle geladenen Modelle entladen"), [UiLanguage.English] = "Unload all loaded models" },
        ["Probe generation"] = new() { [UiLanguage.German] = new("Testerzeugung starten"), [UiLanguage.English] = "Probe generation" },
        ["Reset session"] = new() { [UiLanguage.German] = new("Sitzung zurücksetzen"), [UiLanguage.English] = "Reset session" },
        ["Theme"] = new() { [UiLanguage.German] = new("Thema"), [UiLanguage.English] = "Theme" },
        ["Tray display"] = new() { [UiLanguage.German] = new("Tray-Anzeige"), [UiLanguage.English] = "Tray display" },
        ["Language"] = new() { [UiLanguage.German] = new("Sprache"), [UiLanguage.English] = "Language" },
        ["Autostart"] = new() { [UiLanguage.German] = new("Autostart"), [UiLanguage.English] = "Autostart" },
        ["Exit"] = new() { [UiLanguage.German] = new("Beenden"), [UiLanguage.English] = "Exit" },
        ["Load"] = new() { [UiLanguage.German] = new("Laden"), [UiLanguage.English] = "Load" },
        ["Unload"] = new() { [UiLanguage.German] = new("Entladen"), [UiLanguage.English] = "Unload" },
        ["Ollama offline"] = new() { [UiLanguage.German] = new("Ollama offline"), [UiLanguage.English] = "Ollama offline" },
        ["Offline / not probed yet"] = new() { [UiLanguage.German] = new("Offline / noch nicht geprüft"), [UiLanguage.English] = "Offline / not probed yet" },
        ["OFFLINE"] = new() { [UiLanguage.German] = new("OFFLINE"), [UiLanguage.English] = "OFFLINE" },
        ["No model is loaded."] = new() { [UiLanguage.German] = new("Kein Modell geladen."), [UiLanguage.English] = "No model is loaded." },
        ["GPU telemetry unavailable"] = new() { [UiLanguage.German] = new("GPU-Telemetrie nicht verfügbar"), [UiLanguage.English] = "GPU telemetry unavailable" },
        ["GPU: none detected"] = new() { [UiLanguage.German] = new("GPU: keine erkannt"), [UiLanguage.English] = "GPU: none detected" },
        ["no probe yet"] = new() { [UiLanguage.German] = new("noch keine Prüfung"), [UiLanguage.English] = "no probe yet" },
        ["Window"] = new() { [UiLanguage.German] = new("Fenster"), [UiLanguage.English] = "Window" },
        ["Model"] = new() { [UiLanguage.German] = new("Modell"), [UiLanguage.English] = "Model" },
        ["Result"] = new() { [UiLanguage.German] = new("Ergebnis"), [UiLanguage.English] = "Result" },
        ["State"] = new() { [UiLanguage.German] = new("Zustand"), [UiLanguage.English] = "State" },
        ["Scope"] = new() { [UiLanguage.German] = new("Bereich"), [UiLanguage.English] = "Scope" },
        ["Process"] = new() { [UiLanguage.German] = new("Prozess"), [UiLanguage.English] = "Process" },
        ["Note"] = new() { [UiLanguage.German] = new("Hinweis"), [UiLanguage.English] = "Note" },
        ["Local address"] = new() { [UiLanguage.German] = new("Lokale Adresse"), [UiLanguage.English] = "Local address" },
        ["Remote address"] = new() { [UiLanguage.German] = new("Remote-Adresse"), [UiLanguage.English] = "Remote address" },
        ["local"] = new() { [UiLanguage.German] = new("lokal"), [UiLanguage.English] = "local" },
        ["private network"] = new() { [UiLanguage.German] = new("privates Netz"), [UiLanguage.English] = "private network" },
        ["remote"] = new() { [UiLanguage.German] = new("entfernt"), [UiLanguage.English] = "remote" },
        ["Established"] = new() { [UiLanguage.German] = new("verbunden"), [UiLanguage.English] = "Established" },
        ["Inactive TCP state"] = new() { [UiLanguage.German] = new("inaktiv (TCP)"), [UiLanguage.English] = "inactive TCP state" },
        ["own LLM-PILOT connection - not an inference"] = new() { [UiLanguage.German] = new("eigene LLM-PILOT-Verbindung - keine Inferenz"), [UiLanguage.English] = "own LLM-PILOT connection - not an inference" },
        ["TCP connection only - not a running inference"] = new() { [UiLanguage.German] = new("nur TCP-Verbindung - keine laufende Inferenz"), [UiLanguage.English] = "TCP connection only - not a running inference" },
        ["Connection table unavailable: "] = new() { [UiLanguage.German] = new("Verbindungstabelle nicht verfügbar: "), [UiLanguage.English] = "Connection table unavailable: " },
        ["No client connections."] = new() { [UiLanguage.German] = new("Keine Client-Verbindungen."), [UiLanguage.English] = "No client connections." },
        ["{0} connection(s) to port {1} · {2} shown · {3} hidden ({4} own, {5} not established) · {6} established · {7} with process name"] =
            new() { [UiLanguage.German] = new("{0} Verbindung(en) zu Port {1} · {2} angezeigt · {3} ausgeblendet ({4} eigene, {5} nicht verbunden) · {6} verbunden · {7} mit Prozessname"), [UiLanguage.English] = "{0} connection(s) to port {1} · {2} shown · {3} hidden ({4} own, {5} not established) · {6} established · {7} with process name" },
        ["A TCP connection is not a running inference - it only shows an open socket to the Ollama port."] =
            new() { [UiLanguage.German] = new("Eine TCP-Verbindung ist keine laufende Inferenz - sie zeigt nur einen offenen Socket zum Ollama-Port."), [UiLanguage.English] = "A TCP connection is not a running inference - it only shows an open socket to the Ollama port." },
        ["Shown are TCP connections to the Ollama port, not running inferences. Inferences are counted separately below."] =
            new() { [UiLanguage.German] = new("Angezeigt werden TCP-Verbindungen zum Ollama-Port, keine laufenden Inferenzen. Inferenzen werden separat gezählt."), [UiLanguage.English] = "Shown are TCP connections to the Ollama port, not running inferences. Inferences are counted separately below." },
        ["Connection filter"] = new() { [UiLanguage.German] = new("Verbindungsfilter"), [UiLanguage.English] = "Connection filter" },
        ["Back"] = new() { [UiLanguage.German] = new("Zurück"), [UiLanguage.English] = "Back" },
        ["Diagnostics"] = new() { [UiLanguage.German] = new("Diagnose"), [UiLanguage.English] = "Diagnostics" },
        ["diag.state.confirmed"] = new() { [UiLanguage.German] = new("bestätigt"), [UiLanguage.English] = "confirmed" },
        ["diag.state.suspected"] = new() { [UiLanguage.German] = new("vermutete Ursache"), [UiLanguage.English] = "suspected cause" },
        ["diag.state.n"] = new() { [UiLanguage.German] = new("nicht ermittelbar (N)"), [UiLanguage.English] = "not determineable (N)" },
        ["diag.condition.met"] = new() { [UiLanguage.German] = new("Bedingung erfüllt: Messwerte im Fenster überschreiten den dokumentierten Schwellwert."), [UiLanguage.English] = "Rule condition met: samples in the window exceed the documented threshold." },
        ["diag.not.determineable"] = new() { [UiLanguage.German] = new("Nicht ermittelbar: zu wenige Messwerte im Fenster."), [UiLanguage.English] = "Not determineable: too few samples in the window." },
        ["diag.overview.none"] = new() { [UiLanguage.German] = new("keine Diagnose"), [UiLanguage.English] = "no finding" },
        ["diag.overview.count"] = new() { [UiLanguage.German] = new("bestätigt / Befunde"), [UiLanguage.English] = "confirmed / findings" },
        ["diag.overview.tooltip"] = new() { [UiLanguage.German] = new("Nur der aggregierte Befund; Details in der Diagnose-Ansicht."), [UiLanguage.English] = "Aggregate only; details are in the Diagnostics view." },
        ["diag.backend.group"] = new() { [UiLanguage.German] = new("Backend"), [UiLanguage.English] = "Backend" },
        ["diag.backend.findings"] = new() { [UiLanguage.German] = new("Backend-Befunde (pro Backend getrennt)"), [UiLanguage.English] = "Backend findings (kept per backend)" },
        ["diag.backend.none"] = new() { [UiLanguage.German] = new("kein Backend beobachtet – Befunde bleiben N"), [UiLanguage.English] = "no backend observed – findings stay N" },
        ["diag.backend.count"] = new() { [UiLanguage.German] = new("Backends mit Befunden"), [UiLanguage.English] = "backends with findings" },
    };

    public static UiLanguage Current { get; private set; } = UiLanguage.English;

    public static string Get(string key) =>
        Table.TryGetValue(key, out var byLang) && byLang.TryGetValue(Current, out var value) ? value : key;

    public static string LangName() => Current == UiLanguage.German ? "Deutsch" : "English";

    public static string Parse(string? configured)
    {
        var target = string.Equals(configured, "de", StringComparison.OrdinalIgnoreCase) ? UiLanguage.German : UiLanguage.English;
        Current = target;
        return target == UiLanguage.German ? "de" : "en";
    }

    public static void Set(UiLanguage language) => Current = language;

    /// <summary>Ersetzt bekannte statische Texte im sichtbaren Baum (GroupBox-Header, Button-Inhalt).</summary>
    public static void Apply(DependencyObject root)
    {
        foreach (var element in Enumerate(root))
        {
            switch (element)
            {
                case GroupBox box when box.Header is string headerText:
                    if (Table.ContainsKey(headerText)) box.Header = Get(headerText);
                    break;
                // IA01: navigation tooltips are translated like the button captions, so the German UI
                // keeps the fixed order "Übersicht -> Energie & Kosten -> Analyse -> Ollama".
                case Button button when button.ToolTip is string tooltipText && Table.ContainsKey(tooltipText):
                    button.ToolTip = Get(tooltipText);
                    break;
                case Button button when button.Content is string buttonText:
                    if (Table.ContainsKey(buttonText)) button.Content = Get(buttonText);
                    break;
                // UX01: section titles are plain TextBlocks now (GroupBox frames were removed).
                case System.Windows.Controls.TextBlock text when text.Text is string caption && Table.ContainsKey(caption):
                    text.Text = Get(caption);
                    break;
            }
        }
    }

    private static IEnumerable<DependencyObject> Enumerate(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++) stack.Push(VisualTreeHelper.GetChild(node, i));
        }
    }
}
