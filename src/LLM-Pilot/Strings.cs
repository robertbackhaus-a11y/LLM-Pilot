using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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
        // Notifications, model downloads and the VRAM estimate
        ["Alerts"] = new() { [UiLanguage.German] = "Benachrichtigungen", [UiLanguage.English] = "Alerts" },
        ["Notify when the GPU is too hot"] = new() { [UiLanguage.German] = "Melden, wenn die GPU zu heiß ist", [UiLanguage.English] = "Notify when the GPU is too hot" },
        ["Temperature limit (°C)"] = new() { [UiLanguage.German] = "Temperaturgrenze (°C)", [UiLanguage.English] = "Temperature limit (°C)" },
        ["Notify when the VRAM is almost full"] = new() { [UiLanguage.German] = "Melden, wenn der VRAM fast voll ist", [UiLanguage.English] = "Notify when the VRAM is almost full" },
        ["VRAM limit (%)"] = new() { [UiLanguage.German] = "VRAM-Grenze (%)", [UiLanguage.English] = "VRAM limit (%)" },
        ["Notify when the active backend stops responding"] = new() { [UiLanguage.German] = "Melden, wenn das aktive Backend nicht mehr antwortet", [UiLanguage.English] = "Notify when the active backend stops responding" },
        ["Notify at 80 % and 100 % of the monthly budget"] = new() { [UiLanguage.German] = "Melden bei 80 % und 100 % des Monatsbudgets", [UiLanguage.English] = "Notify at 80 % and 100 % of the monthly budget" },
        ["The limits apply to the average of the last minutes and are also used by the diagnostics."] = new() { [UiLanguage.German] = "Die Grenzen gelten für den Durchschnitt der letzten Minuten und auch für die Diagnose.", [UiLanguage.English] = "The limits apply to the average of the last minutes and are also used by the diagnostics." },
        ["Temperature limit must be 40-110 °C"] = new() { [UiLanguage.German] = "Temperaturgrenze muss zwischen 40 und 110 °C liegen", [UiLanguage.English] = "Temperature limit must be 40-110 °C" },
        ["VRAM limit must be 10-100 %"] = new() { [UiLanguage.German] = "VRAM-Grenze muss zwischen 10 und 100 % liegen", [UiLanguage.English] = "VRAM limit must be 10-100 %" },
        ["alert.temperature"] = new() { [UiLanguage.German] = "GPU zu heiß: im Schnitt {0} in den letzten {1} Minuten (Grenze {2}).", [UiLanguage.English] = "GPU too hot: {0} on average over the last {1} minutes (limit {2})." },
        ["alert.throttled"] = new() { [UiLanguage.German] = "GPU zu heiß: Der Treiber bremst sie wegen der Temperatur.", [UiLanguage.English] = "GPU too hot: the driver slows it down because of its temperature." },
        ["alert.vram"] = new() { [UiLanguage.German] = "VRAM fast voll: im Schnitt {0} in den letzten {1} Minuten belegt.", [UiLanguage.English] = "VRAM almost full: {0} used on average over the last {1} minutes." },
        ["alert.outage"] = new() { [UiLanguage.German] = "Ollama antwortet nicht mehr: {0}", [UiLanguage.English] = "Ollama no longer responds: {0}" },
        ["alert.budget.near"] = new() { [UiLanguage.German] = "Strombudget fast erreicht: {0} von {1} in diesem Monat.", [UiLanguage.English] = "Electricity budget almost reached: {0} of {1} this month." },
        ["alert.budget.reached"] = new() { [UiLanguage.German] = "Strombudget erreicht: {0} von {1} in diesem Monat.", [UiLanguage.English] = "Electricity budget reached: {0} of {1} this month." },
        ["Download model"] = new() { [UiLanguage.German] = "Modell herunterladen", [UiLanguage.English] = "Download model" },
        ["Download"] = new() { [UiLanguage.German] = "Herunterladen", [UiLanguage.English] = "Download" },
        ["Cancel download"] = new() { [UiLanguage.German] = "Abbrechen", [UiLanguage.English] = "Cancel" },
        ["Model name as listed on ollama.com/library, for example qwen3:8b"] = new() { [UiLanguage.German] = "Modellname wie auf ollama.com/library, zum Beispiel qwen3:8b", [UiLanguage.English] = "Model name as listed on ollama.com/library, for example qwen3:8b" },
        ["Enter a model name, for example qwen3:8b."] = new() { [UiLanguage.German] = "Bitte einen Modellnamen eingeben, zum Beispiel qwen3:8b.", [UiLanguage.English] = "Enter a model name, for example qwen3:8b." },
        ["Another download is still running."] = new() { [UiLanguage.German] = "Es läuft noch ein anderer Download.", [UiLanguage.English] = "Another download is still running." },
        ["Download failed"] = new() { [UiLanguage.German] = "Download fehlgeschlagen", [UiLanguage.English] = "Download failed" },
        ["{0} was downloaded."] = new() { [UiLanguage.German] = "{0} wurde heruntergeladen.", [UiLanguage.English] = "{0} was downloaded." },
        ["{0} is already up to date."] = new() { [UiLanguage.German] = "{0} ist bereits aktuell.", [UiLanguage.English] = "{0} is already up to date." },
        ["{0} was updated."] = new() { [UiLanguage.German] = "{0} wurde aktualisiert.", [UiLanguage.English] = "{0} was updated." },
        ["Download of {0} cancelled. It continues from here when you start it again."] = new() { [UiLanguage.German] = "Download von {0} abgebrochen. Beim nächsten Start geht es an dieser Stelle weiter.", [UiLanguage.English] = "Download of {0} cancelled. It continues from here when you start it again." },
        ["checking the download"] = new() { [UiLanguage.German] = "Download wird geprüft", [UiLanguage.English] = "checking the download" },
        ["connecting"] = new() { [UiLanguage.German] = "Verbindung wird aufgebaut", [UiLanguage.English] = "connecting" },
        ["Update this model"] = new() { [UiLanguage.German] = "Dieses Modell aktualisieren", [UiLanguage.English] = "Update this model" },
        ["Delete model"] = new() { [UiLanguage.German] = "Modell löschen", [UiLanguage.English] = "Delete model" },
        ["models.confirmDelete"] = new() { [UiLanguage.German] = "{0} ({1}) von der Festplatte löschen? Zum erneuten Nutzen muss das Modell wieder heruntergeladen werden.", [UiLanguage.English] = "Delete {0} ({1}) from disk? To use the model again it has to be downloaded again." },
        ["{0} was deleted."] = new() { [UiLanguage.German] = "{0} wurde gelöscht.", [UiLanguage.English] = "{0} was deleted." },
        ["Deleting failed"] = new() { [UiLanguage.German] = "Löschen fehlgeschlagen", [UiLanguage.English] = "Deleting failed" },
        ["The connection ended before the download was complete."] = new() { [UiLanguage.German] = "Die Verbindung endete, bevor der Download fertig war.", [UiLanguage.English] = "The connection ended before the download was complete." },
        ["LLM-PILOT {0} is available. Version {1} is installed."] = new() { [UiLanguage.German] = "LLM-PILOT {0} ist verfügbar. Installiert ist Version {1}.", [UiLanguage.English] = "LLM-PILOT {0} is available. Version {1} is installed." },
        ["Open download page"] = new() { [UiLanguage.German] = "Download-Seite öffnen", [UiLanguage.English] = "Open download page" },
        ["Hide"] = new() { [UiLanguage.German] = "Ausblenden", [UiLanguage.English] = "Hide" },
        ["Check for new versions once a day"] = new() { [UiLanguage.German] = "Einmal am Tag nach neuen Versionen suchen", [UiLanguage.English] = "Check for new versions once a day" },
        ["Asks GitHub for the newest version. Nothing is downloaded or installed."] = new() { [UiLanguage.German] = "Fragt GitHub nach der neuesten Version. Es wird nichts heruntergeladen oder installiert.", [UiLanguage.English] = "Asks GitHub for the newest version. Nothing is downloaded or installed." },
        ["vram.Fits"] = new() { [UiLanguage.German] = "passt", [UiLanguage.English] = "fits" },
        ["vram.FitsAfterUnload"] = new() { [UiLanguage.German] = "passt nach Entladen", [UiLanguage.English] = "fits after unloading" },
        ["vram.TooLarge"] = new() { [UiLanguage.German] = "zu groß", [UiLanguage.English] = "too large" },
        ["vram.detail"] = new() { [UiLanguage.German] = "Schätzung für {0} Token Kontext: Modell {1} + Kontext {2} + Arbeitsspeicher {3} auf der GPU. Verfügbar, auch durch Entladen: {4}.", [UiLanguage.English] = "Estimate for {0} tokens of context: model {1} + context {2} + working memory {3} on the GPU. Available, including by unloading: {4}." },
        ["vram.largest"] = new() { [UiLanguage.German] = "Ganz auf die GPU passt höchstens ein Kontext von {0} Token.", [UiLanguage.English] = "A context of up to {0} tokens fits completely on the GPU." },
        ["vram.partial"] = new() { [UiLanguage.German] = "Das Modell passt nicht ganz auf die GPU und läuft teilweise auf der CPU, also deutlich langsamer.", [UiLanguage.English] = "The model does not fit completely on the GPU and runs partly on the CPU, which is much slower." },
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
        ["ACTIVE"] = new() { [UiLanguage.German] = "AKTIV", [UiLanguage.English] = "ACTIVE" },
        ["not probed yet"] = new() { [UiLanguage.German] = "noch nicht geprüft", [UiLanguage.English] = "not probed yet" },
        ["Active backend: {0}"] = new() { [UiLanguage.German] = "Aktives Backend: {0}", [UiLanguage.English] = "Active backend: {0}" },
        ["Click to use this backend for the dashboard and analytics"] = new() { [UiLanguage.German] = "Klicken, um dieses Backend für Dashboard und Analyse zu verwenden", [UiLanguage.English] = "Click to use this backend for the dashboard and analytics" },
        ["Add Ollama"] = new() { [UiLanguage.German] = "Ollama hinzufügen", [UiLanguage.English] = "Add Ollama" },
        ["Add Basalt"] = new() { [UiLanguage.German] = "Basalt hinzufügen", [UiLanguage.English] = "Add Basalt" },
        ["Browse..."] = new() { [UiLanguage.German] = "Durchsuchen...", [UiLanguage.English] = "Browse..." },
        ["Basalt runs on another computer"] = new() { [UiLanguage.German] = "Basalt läuft auf einem anderen Rechner", [UiLanguage.English] = "Basalt runs on another computer" },
        ["no local Basalt process found"] = new() { [UiLanguage.German] = "kein lokaler Basalt-Prozess gefunden", [UiLanguage.English] = "no local Basalt process found" },
        ["No Basalt server answers at this address."] = new() { [UiLanguage.German] = "Unter dieser Adresse antwortet kein Basalt-Server.", [UiLanguage.English] = "No Basalt server answers at this address." },
        ["The answer ended early."] = new() { [UiLanguage.German] = "Die Antwort ist vorzeitig abgebrochen.", [UiLanguage.English] = "The answer ended early." },
        ["Parallel requests bring hardly any extra speed: Basalt probably works through them one after another (max-running)."] = new() { [UiLanguage.German] = "Parallele Anfragen bringen kaum zusätzliches Tempo: Basalt arbeitet sie vermutlich nacheinander ab (max-running).", [UiLanguage.English] = "Parallel requests bring hardly any extra speed: Basalt probably works through them one after another (max-running)." },
        ["Basalt folder, for starting the server (contains bin\\basalt.exe and basalt_config.json)"] = new() { [UiLanguage.German] = "Basalt-Ordner zum Starten des Servers (enthält bin\\basalt.exe und basalt_config.json)", [UiLanguage.English] = "Basalt folder, for starting the server (contains bin\\basalt.exe and basalt_config.json)" },
        ["server.BasaltFolder"] = new() { [UiLanguage.German] = "In den Einstellungen fehlt der Basalt-Ordner mit bin\\basalt.exe und basalt_config.json.", [UiLanguage.English] = "Set the Basalt folder with bin\\basalt.exe and basalt_config.json in the settings." },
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
        ["Show the analytics view: own inference requests, sample size, n/a rules"] =
            new() { [UiLanguage.German] = new("Analyse anzeigen: eigene Inferenzanfragen, Stichprobengröße, n/a-Regeln"), [UiLanguage.English] = "Show the analytics view: own inference requests, sample size, n/a rules" },
        ["Show the hardware overview: KPIs, live history and client connections"] =
            new() { [UiLanguage.German] = new("Übersicht anzeigen: KPIs, Live-Verlauf und Client-Verbindungen"), [UiLanguage.English] = "Show the hardware overview: KPIs, live history and client connections" },
        // IA01: the inference table moved to the Analytics area, so this tooltip no longer mentions it.
        ["Show the connection status and the model tables"] =
            new() { [UiLanguage.German] = new("Verbindungsstatus und Modelltabellen anzeigen"), [UiLanguage.English] = "Show the connection status and the model tables" },
        ["Energy today"] = new() { [UiLanguage.German] = new("Energie heute"), [UiLanguage.English] = "Energy today" },
        ["Tokens today"] = new() { [UiLanguage.German] = "Tokens heute", [UiLanguage.English] = "Tokens today" },
        ["input"] = new() { [UiLanguage.German] = "Eingabe", [UiLanguage.English] = "input" },
        ["output"] = new() { [UiLanguage.German] = "Ausgabe", [UiLanguage.English] = "output" },
        ["plus from cache"] = new() { [UiLanguage.German] = "dazu aus dem Cache", [UiLanguage.English] = "plus from cache" },
        ["the model activity cannot be observed"] = new() { [UiLanguage.German] = "die Modellaktivität ist nicht beobachtbar", [UiLanguage.English] = "the model activity cannot be observed" },
        ["reading the logs..."] = new() { [UiLanguage.German] = "Protokolle werden gelesen...", [UiLanguage.English] = "reading the logs..." },
        ["no logs on this computer"] = new() { [UiLanguage.German] = "keine Protokolle auf diesem PC", [UiLanguage.English] = "no logs on this computer" },
        ["Show tokens of Claude Code and Codex"] = new() { [UiLanguage.German] = "Tokens von Claude Code und Codex anzeigen", [UiLanguage.English] = "Show tokens of Claude Code and Codex" },
        ["Reads the counters in the session logs of both programs on this computer. Nothing is sent."] = new() { [UiLanguage.German] = "Liest die Zähler in den Sitzungsprotokollen beider Programme auf diesem PC. Es wird nichts gesendet.", [UiLanguage.English] = "Reads the counters in the session logs of both programs on this computer. Nothing is sent." },
        ["tokens.local.tooltip"] = new() { [UiLanguage.German] = "Ollama oder Basalt auf diesem PC, alle Programme, solange LLM-PILOT läuft. Mindestwert: Sehr kurze Anfragen können fehlen.", [UiLanguage.English] = "Ollama or Basalt on this computer, all programs, while LLM-PILOT is running. At least this many: very short requests can be missed." },
        // Tokens and costs by source
        ["Anthropic"] = new() { [UiLanguage.German] = "Anthropic", [UiLanguage.English] = "Anthropic" },
        ["OpenAI"] = new() { [UiLanguage.German] = "OpenAI", [UiLanguage.English] = "OpenAI" },
        ["Today"] = new() { [UiLanguage.German] = "Heute", [UiLanguage.English] = "Today" },
        ["Month"] = new() { [UiLanguage.German] = "Monat", [UiLanguage.English] = "Month" },
        ["costs of all keys"] = new() { [UiLanguage.German] = "Kosten aller Schlüssel", [UiLanguage.English] = "costs of all keys" },
        ["usage.perproject"] = new() { [UiLanguage.German] = "Der Anbieter nennt die Kosten hier nur je Projekt. Sie stehen beim Schlüssel, wenn nur dieser das Modell an dem Tag genutzt hat, sonst beim Projekt.", [UiLanguage.English] = "The provider only reports the costs per project here. They are shown at the key if only that key used the model on that day, otherwise at the project." },
        ["Current month"] = new() { [UiLanguage.German] = "Aktueller Monat", [UiLanguage.English] = "Current month" },
        ["Last month"] = new() { [UiLanguage.German] = "Letzter Monat", [UiLanguage.English] = "Last month" },
        ["All time"] = new() { [UiLanguage.German] = "Gesamt", [UiLanguage.English] = "All time" },
        ["recorded since"] = new() { [UiLanguage.German] = "aufgezeichnet seit", [UiLanguage.English] = "recorded since" },
        ["older months are still missing"] = new() { [UiLanguage.German] = "ältere Monate fehlen noch", [UiLanguage.English] = "older months are still missing" },
        ["Day"] = new() { [UiLanguage.German] = "Tag", [UiLanguage.English] = "Day" },
        ["Program"] = new() { [UiLanguage.German] = "Programm", [UiLanguage.English] = "Program" },
        ["Backend"] = new() { [UiLanguage.German] = "Backend", [UiLanguage.English] = "Backend" },
        ["Group by"] = new() { [UiLanguage.German] = "Gruppieren nach", [UiLanguage.English] = "Group by" },
        ["Input"] = new() { [UiLanguage.German] = "Eingabe", [UiLanguage.English] = "Input" },
        ["Output"] = new() { [UiLanguage.German] = "Ausgabe", [UiLanguage.English] = "Output" },
        ["From cache"] = new() { [UiLanguage.German] = "Aus Cache", [UiLanguage.English] = "From cache" },
        ["Costs"] = new() { [UiLanguage.German] = "Kosten", [UiLanguage.English] = "Costs" },
        ["Local models"] = new() { [UiLanguage.German] = "Lokale Modelle", [UiLanguage.English] = "Local models" },
        ["Billed through the API"] = new() { [UiLanguage.German] = "Über die API abgerechnet", [UiLanguage.English] = "Billed through the API" },
        ["Program (API key)"] = new() { [UiLanguage.German] = "Programm (API-Schlüssel)", [UiLanguage.English] = "Program (API key)" },
        ["Project folder"] = new() { [UiLanguage.German] = "Projektordner", [UiLanguage.English] = "Project folder" },
        ["without an API key"] = new() { [UiLanguage.German] = "ohne API-Schlüssel", [UiLanguage.English] = "without an API key" },
        ["other"] = new() { [UiLanguage.German] = "Sonstiges", [UiLanguage.English] = "other" },
        ["not split up"] = new() { [UiLanguage.German] = "nicht aufgeteilt", [UiLanguage.English] = "not split up" },
        ["unknown folder"] = new() { [UiLanguage.German] = "unbekannter Ordner", [UiLanguage.English] = "unknown folder" },
        ["unknown model"] = new() { [UiLanguage.German] = "unbekanntes Modell", [UiLanguage.English] = "unknown model" },
        ["electricity (GPU only)"] = new() { [UiLanguage.German] = "Strom (nur GPU)", [UiLanguage.English] = "electricity (GPU only)" },
        ["read at"] = new() { [UiLanguage.German] = "abgerufen um", [UiLanguage.English] = "read at" },
        ["figures of the provider up to"] = new() { [UiLanguage.German] = "Stand beim Anbieter", [UiLanguage.English] = "figures of the provider up to" },
        ["days in UTC"] = new() { [UiLanguage.German] = "Tage in UTC", [UiLanguage.English] = "days in UTC" },
        ["from the logs on this computer"] = new() { [UiLanguage.German] = "aus den Protokollen auf diesem PC", [UiLanguage.English] = "from the logs on this computer" },
        ["reading the usage..."] = new() { [UiLanguage.German] = "Verbrauch wird abgerufen...", [UiLanguage.English] = "reading the usage..." },
        ["the stored admin key cannot be read, please enter it again"] = new() { [UiLanguage.German] = "der gespeicherte Admin-Schlüssel ist nicht lesbar, bitte neu eingeben", [UiLanguage.English] = "the stored admin key cannot be read, please enter it again" },
        ["admin key missing"] = new() { [UiLanguage.German] = "Admin-Schlüssel fehlt", [UiLanguage.English] = "admin key missing" },
        ["the admin key is not valid"] = new() { [UiLanguage.German] = "der Admin-Schlüssel ist ungültig", [UiLanguage.English] = "the admin key is not valid" },
        ["admin key rejected"] = new() { [UiLanguage.German] = "Admin-Schlüssel abgelehnt", [UiLanguage.English] = "admin key rejected" },
        ["the key may not read the usage; an admin key is needed"] = new() { [UiLanguage.German] = "der Schlüssel darf den Verbrauch nicht lesen, nötig ist ein Admin-Schlüssel", [UiLanguage.English] = "the key may not read the usage; an admin key is needed" },
        ["too many requests, next try later"] = new() { [UiLanguage.German] = "zu viele Anfragen, nächster Versuch später", [UiLanguage.English] = "too many requests, next try later" },
        ["{0} API keys with usage this month"] = new() { [UiLanguage.German] = "{0} API-Schlüssel mit Verbrauch in diesem Monat", [UiLanguage.English] = "{0} API keys with usage this month" },
        ["The key is removed when you save. Delete it at the provider as well if you no longer need it."] = new() { [UiLanguage.German] = "Der Schlüssel wird beim Speichern entfernt. Lösche ihn auch beim Anbieter, wenn du ihn nicht mehr brauchst.", [UiLanguage.English] = "The key is removed when you save. Delete it at the provider as well if you no longer need it." },
        ["Anthropic and OpenAI (API usage and costs)"] = new() { [UiLanguage.German] = "Anthropic und OpenAI (Verbrauch und Kosten der API)", [UiLanguage.English] = "Anthropic and OpenAI (API usage and costs)" },
        ["Optional. An admin key reads the usage of your organization per API key and model. It can do more than that, so give it an expiry date. It is stored encrypted for your Windows user and is only sent to its provider."] = new() { [UiLanguage.German] = "Optional. Ein Admin-Schlüssel liest den Verbrauch deiner Organisation je API-Schlüssel und Modell. Er darf mehr als das, gib ihm deshalb ein Ablaufdatum. Er wird für deinen Windows-Benutzer verschlüsselt gespeichert und nur an seinen Anbieter gesendet.", [UiLanguage.English] = "Optional. An admin key reads the usage of your organization per API key and model. It can do more than that, so give it an expiry date. It is stored encrypted for your Windows user and is only sent to its provider." },
        ["Anthropic admin key (empty = keep)"] = new() { [UiLanguage.German] = "Anthropic-Admin-Schlüssel (leer = behalten)", [UiLanguage.English] = "Anthropic admin key (empty = keep)" },
        ["OpenAI admin key (empty = keep)"] = new() { [UiLanguage.German] = "OpenAI-Admin-Schlüssel (leer = behalten)", [UiLanguage.English] = "OpenAI admin key (empty = keep)" },
        ["Test"] = new() { [UiLanguage.German] = "Testen", [UiLanguage.English] = "Test" },
        ["Claude Code uses an API key instead of a plan"] = new() { [UiLanguage.German] = "Claude Code läuft über einen API-Schlüssel statt im Abo", [UiLanguage.English] = "Claude Code uses an API key instead of a plan" },
        ["Codex uses an API key instead of a plan"] = new() { [UiLanguage.German] = "Codex läuft über einen API-Schlüssel statt im Abo", [UiLanguage.English] = "Codex uses an API key instead of a plan" },
        ["The figures of the provider then already contain the program, so its logs are not added to the sum."] = new() { [UiLanguage.German] = "Die Werte des Anbieters enthalten das Programm dann schon, deshalb zählen seine Protokolle nicht zur Summe.", [UiLanguage.English] = "The figures of the provider then already contain the program, so its logs are not added to the sum." },
        ["usage.nokey"] = new() { [UiLanguage.German] = "Hier stehen Tokens und Kosten je API-Schlüssel und Modell, sobald in den Einstellungen ein Admin-Schlüssel eingetragen ist. Hat jedes Programm einen eigenen API-Schlüssel, ist das die Aufteilung nach Programm.", [UiLanguage.English] = "Tokens and costs per API key and model appear here once an admin key is entered in the settings. If every program has its own API key, this is the split by program." },
        ["usage.local.note"] = new() { [UiLanguage.German] = "Gezählt werden alle Programme, solange LLM-PILOT läuft. Welches Programm gefragt hat, melden die Backends nicht. Ältere Tage aus Version 1.5.0 sind nicht nach Modell aufgeteilt.", [UiLanguage.English] = "All programs are counted while LLM-PILOT is running. The backends do not report which program asked. Older days from version 1.5.0 are not split by model." },
        ["usage.logs.plan"] = new() { [UiLanguage.German] = "Über das Abo genutzt, deshalb ohne Kosten. Zusätzlich gekaufte Credits weist das Protokoll nicht aus.", [UiLanguage.English] = "Used through the plan, therefore without costs. The log does not show credits bought on top." },
        ["usage.logs.api"] = new() { [UiLanguage.German] = "Schon in den Werten der API oben enthalten und nicht zusätzlich gezählt.", [UiLanguage.English] = "Already contained in the API figures above and not counted again." },
        ["tokens.anthropic.tooltip"] = new() { [UiLanguage.German] = "API: Werte von Anthropic für den heutigen UTC-Tag, meist einige Stunden verzögert. Claude Code: aus den Protokollen auf diesem PC. Claude im Browser und in der App ist nicht enthalten.", [UiLanguage.English] = "API: figures of Anthropic for the current UTC day, usually a few hours behind. Claude Code: from the logs on this computer. Claude in the browser and in the app is not included." },
        ["tokens.openai.tooltip"] = new() { [UiLanguage.German] = "API: Werte von OpenAI für den heutigen UTC-Tag. Codex: aus den Protokollen auf diesem PC. ChatGPT im Browser und in der App ist nicht enthalten.", [UiLanguage.English] = "API: figures of OpenAI for the current UTC day. Codex: from the logs on this computer. ChatGPT in the browser and in the app is not included." },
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
        ["A TCP connection is not a running inference - it only shows an open socket to the backend's port."] =
            new() { [UiLanguage.German] = new("Eine TCP-Verbindung ist keine laufende Inferenz - sie zeigt nur einen offenen Socket zum Port des Backends."), [UiLanguage.English] = "A TCP connection is not a running inference - it only shows an open socket to the backend's port." },
        ["Shown are TCP connections to the backend's port, not running inferences. Inferences are counted separately below."] =
            new() { [UiLanguage.German] = new("Angezeigt werden TCP-Verbindungen zum Port des Backends, keine laufenden Inferenzen. Inferenzen werden separat gezählt."), [UiLanguage.English] = "Shown are TCP connections to the backend's port, not running inferences. Inferences are counted separately below." },
        ["Connection filter"] = new() { [UiLanguage.German] = new("Verbindungsfilter"), [UiLanguage.English] = "Connection filter" },
        ["Back"] = new() { [UiLanguage.German] = new("Zurück"), [UiLanguage.English] = "Back" },
        ["Diagnostics"] = new() { [UiLanguage.German] = new("Diagnose"), [UiLanguage.English] = "Diagnostics" },
        ["diag.state.confirmed"] = new() { [UiLanguage.German] = "auffällig", [UiLanguage.English] = "issue found" },
        ["diag.state.suspected"] = new() { [UiLanguage.German] = "Verdacht", [UiLanguage.English] = "suspected issue" },
        ["diag.state.n"] = new() { [UiLanguage.German] = "nicht prüfbar", [UiLanguage.English] = "cannot be checked" },
        ["diag.state.notmet"] = new() { [UiLanguage.German] = "unauffällig", [UiLanguage.English] = "no issue" },
        ["diag.condition.notmet"] = new() { [UiLanguage.German] = "Die Messwerte bleiben unter der Grenze.", [UiLanguage.English] = "The measurements stay below the limit." },
        ["diag.condition.met"] = new() { [UiLanguage.German] = "Die Messwerte überschreiten die Grenze.", [UiLanguage.English] = "The measurements exceed the limit." },
        ["diag.not.determineable"] = new() { [UiLanguage.German] = "Zu wenige Messwerte.", [UiLanguage.English] = "Too few samples." },
        ["diag.overview.none"] = new() { [UiLanguage.German] = "keine Befunde", [UiLanguage.English] = "no finding" },
        ["diag.overview.count"] = new() { [UiLanguage.German] = "Auffällig: {0} von {1} Prüfungen", [UiLanguage.English] = "Issues found: {0} of {1} checks" },
        ["diag.overview.tooltip"] = new() { [UiLanguage.German] = "Anzahl der auffälligen Prüfungen; Einzelheiten stehen unter „Diagnose“.", [UiLanguage.English] = "Number of checks that found an issue; details are in the Diagnostics view." },
        ["diag.overview.suspected"] = new() { [UiLanguage.German] = "Verdacht: {0}", [UiLanguage.English] = "Suspected: {0}" },
        ["diag.backend.hidden"] = new() { [UiLanguage.German] = "Ausgeblendet, weil offline und nicht aktiv: {0}", [UiLanguage.English] = "Hidden because offline and not active: {0}" },
        ["diag.rule.DG02.compute"] = new() { [UiLanguage.German] = "GPU-Auslastung", [UiLanguage.English] = "GPU load" },
        ["diag.rule.DG02.memory"] = new() { [UiLanguage.German] = "Auslastung der VRAM-Anbindung", [UiLanguage.English] = "VRAM interface load" },
        ["diag.rule.DG02.throttle.power"] = new() { [UiLanguage.German] = "Drosselung durch Power-Limit", [UiLanguage.English] = "Slowdown by power limit" },
        ["diag.rule.DG02.throttle.thermal"] = new() { [UiLanguage.German] = "Drosselung durch Temperatur", [UiLanguage.English] = "Slowdown by temperature" },
        ["diag.rule.DG02.vram"] = new() { [UiLanguage.German] = "Belegter VRAM", [UiLanguage.English] = "VRAM in use" },
        ["diag.rule.DG02.thermal"] = new() { [UiLanguage.German] = "GPU-Temperatur", [UiLanguage.English] = "GPU temperature" },
        ["diag.rule.DG03.ram"] = new() { [UiLanguage.German] = "Belegter RAM", [UiLanguage.English] = "RAM in use" },
        ["diag.rule.DG03.paging"] = new() { [UiLanguage.German] = "RAM und Auslagerungsdatei", [UiLanguage.English] = "RAM and page file" },
        ["diag.rule.DG04.thrashing"] = new() { [UiLanguage.German] = "Häufiges Laden und Entladen", [UiLanguage.English] = "Frequent loading and unloading" },
        ["diag.rule.DG04.unused.vram"] = new() { [UiLanguage.German] = "Ungenutzte Modelle im VRAM", [UiLanguage.English] = "Unused models in VRAM" },
        ["diag.rule.DG05.backend.availability"] = new() { [UiLanguage.German] = "Erreichbarkeit", [UiLanguage.English] = "Availability" },
        ["diag.rule.DG05.backend.latency"] = new() { [UiLanguage.German] = "Antwortzeit", [UiLanguage.English] = "Response time" },
        ["diag.value.mean"] = new() { [UiLanguage.German] = "Im Mittel {0}, Grenze {1}", [UiLanguage.English] = "Average {0}, limit {1}" },
        ["diag.value.throttled"] = new() { [UiLanguage.German] = "{0} der Zeit gedrosselt, Grenze {1}", [UiLanguage.English] = "Slowed down {0} of the time, limit {1}" },
        ["diag.value.transitions"] = new() { [UiLanguage.German] = "{0} Wechsel bei einem Modell, Grenze {1}", [UiLanguage.English] = "Changes of one model: {0}, limit {1}" },
        ["diag.value.availability"] = new() { [UiLanguage.German] = "{0} der Abfragen beantwortet, mindestens {1} erwartet", [UiLanguage.English] = "{0} of the polls answered, at least {1} expected" },
        ["Check"] = new() { [UiLanguage.German] = "Prüfung", [UiLanguage.English] = "Check" },
        ["diag.backend.group"] = new() { [UiLanguage.German] = new("Backend"), [UiLanguage.English] = "Backend" },
        ["diag.backend.findings"] = new() { [UiLanguage.German] = new("Backend-Befunde (pro Backend getrennt)"), [UiLanguage.English] = "Backend findings (kept per backend)" },
        ["diag.backend.none"] = new() { [UiLanguage.German] = "kein Backend beobachtet", [UiLanguage.English] = "no backend observed" },
        ["Temperature"] = new() { [UiLanguage.German] = new("Temperatur"), [UiLanguage.English] = "Temperature" },
        ["Power limit"] = new() { [UiLanguage.German] = new("Leistungslimit"), [UiLanguage.English] = "Power limit" },
        ["Start server"] = new() { [UiLanguage.German] = new("Server starten"), [UiLanguage.English] = "Start server" },
        ["Stop server"] = new() { [UiLanguage.German] = new("Server stoppen"), [UiLanguage.English] = "Stop server" },
        ["Start the Ollama server on this computer"] = new() { [UiLanguage.German] = new("Ollama-Server auf diesem Computer starten"), [UiLanguage.English] = "Start the Ollama server on this computer" },
        ["Stop the Ollama server on this computer and free its memory"] = new() { [UiLanguage.German] = new("Ollama-Server auf diesem Computer stoppen und seinen Speicher freigeben"), [UiLanguage.English] = "Stop the Ollama server on this computer and free its memory" },
        ["Starting the Ollama server..."] = new() { [UiLanguage.German] = new("Ollama-Server wird gestartet..."), [UiLanguage.English] = "Starting the Ollama server..." },
        ["Stopping the Ollama server..."] = new() { [UiLanguage.German] = new("Ollama-Server wird gestoppt..."), [UiLanguage.English] = "Stopping the Ollama server..." },
        ["server.confirmStop"] = new() { [UiLanguage.German] = new("Ollama-Server unter {0} stoppen?\n\nGeladene Modelle: {1}. Laufende Anfragen aller verbundenen Programme werden abgebrochen."), [UiLanguage.English] = "Stop the Ollama server at {0}?\n\nLoaded models: {1}. Running requests from all connected programs are aborted." },
        ["server.Started"] = new() { [UiLanguage.German] = new("Ollama-Server gestartet."), [UiLanguage.English] = "Ollama server started." },
        ["server.Stopped"] = new() { [UiLanguage.German] = new("Ollama-Server gestoppt."), [UiLanguage.English] = "Ollama server stopped." },
        ["server.AlreadyRunning"] = new() { [UiLanguage.German] = new("Der Ollama-Server läuft bereits."), [UiLanguage.English] = "The Ollama server is already running." },
        ["server.NotRunning"] = new() { [UiLanguage.German] = new("Unter diesem Endpunkt läuft kein Ollama-Server."), [UiLanguage.English] = "No Ollama server is running at this endpoint." },
        ["server.NotLocal"] = new() { [UiLanguage.German] = new("Nur für einen Ollama-Server auf diesem Computer verfügbar (http://localhost oder 127.0.0.1)."), [UiLanguage.English] = "Only available for an Ollama server on this computer (http://localhost or 127.0.0.1)." },
        ["server.NotInstalled"] = new() { [UiLanguage.German] = new("Ollama wurde auf diesem Computer nicht gefunden."), [UiLanguage.English] = "Ollama was not found on this computer." },
        ["server.PortOwnedByOther"] = new() { [UiLanguage.German] = new("Der Port wird von {0} verwendet, nicht von Ollama. Es wurde nichts geändert."), [UiLanguage.English] = "The port is used by {0}, not by Ollama. Nothing was changed." },
        ["server.NotResponding"] = new() { [UiLanguage.German] = new("Ollama antwortet nicht. Server stoppen und erneut starten."), [UiLanguage.English] = "Ollama does not respond. Stop the server and start it again." },
        ["server.RestartedByOther"] = new() { [UiLanguage.German] = new("Ollama läuft noch oder wurde von einem anderen Programm neu gestartet, z. B. von einem Windows-Dienst."), [UiLanguage.English] = "Ollama is still running or was restarted by another program, e.g. a Windows service." },
        ["server.Failed"] = new() { [UiLanguage.German] = new("Serveraktion fehlgeschlagen: {0}"), [UiLanguage.English] = "Server action failed: {0}" },
        ["Settings saved"] = new() { [UiLanguage.German] = new("Einstellungen gespeichert"), [UiLanguage.English] = "Settings saved" },
        ["Endpoint required"] = new() { [UiLanguage.German] = new("Endpunkt erforderlich"), [UiLanguage.English] = "Endpoint required" },
        ["Price must be a non-negative number"] = new() { [UiLanguage.German] = new("Preis muss eine nicht-negative Zahl sein"), [UiLanguage.English] = "Price must be a non-negative number" },
        ["Update interval must be 250-60000 ms"] = new() { [UiLanguage.German] = new("Aktualisierungsintervall muss 250-60000 ms sein"), [UiLanguage.English] = "Update interval must be 250-60000 ms" },
        ["Background interval must be 500-120000 ms"] = new() { [UiLanguage.German] = new("Hintergrundintervall muss 500-120000 ms sein"), [UiLanguage.English] = "Background interval must be 500-120000 ms" },
        ["Energy history retention must be 0-36500 days"] = new() { [UiLanguage.German] = new("Energiehistorie-Aufbewahrung muss 0-36500 Tage sein"), [UiLanguage.English] = "Energy history retention must be 0-36500 days" },
        ["Connection ok"] = new() { [UiLanguage.German] = new("Verbindung ok"), [UiLanguage.English] = "Connection ok" },
        ["Connection failed"] = new() { [UiLanguage.German] = new("Verbindung fehlgeschlagen"), [UiLanguage.English] = "Connection failed" },
        ["Testing connection..."] = new() { [UiLanguage.German] = new("Verbindung wird getestet..."), [UiLanguage.English] = "Testing connection..." },
        ["context basis: n/a - Ollama delivered no context[] for this request"] = new() { [UiLanguage.German] = new("Kontextbasis: n/a - Ollama hat fuer diese Anfrage keine context[] geliefert"), [UiLanguage.English] = "context basis: n/a - Ollama delivered no context[] for this request" },
        ["context basis: measured context[] tokens vs. configured window"] = new() { [UiLanguage.German] = new("Kontextbasis: gemessene context[]-Tokens vs. konfiguriertes Fenster"), [UiLanguage.English] = "context basis: measured context[] tokens vs. configured window" },
        ["context basis: measured context[] tokens, window unknown (model not loaded)"] = new() { [UiLanguage.German] = new("Kontextbasis: gemessene context[]-Tokens, Fenster unbekannt (Modell nicht geladen)"), [UiLanguage.English] = "context basis: measured context[] tokens, window unknown (model not loaded)" },
        ["Settings"] = new() { [UiLanguage.German] = new("Einstellungen"), [UiLanguage.English] = "Settings" },
        ["Overview"] = new() { [UiLanguage.German] = new("Übersicht"), [UiLanguage.English] = "Overview" },
        ["Backends"] = new() { [UiLanguage.German] = new("Backends"), [UiLanguage.English] = "Backends" },
        ["Analytics"] = new() { [UiLanguage.German] = new("Analyse"), [UiLanguage.English] = "Analytics" },
        ["Diagnostics"] = new() { [UiLanguage.German] = new("Diagnose"), [UiLanguage.English] = "Diagnostics" },
        ["Exit"] = new() { [UiLanguage.German] = new("Beenden"), [UiLanguage.English] = "Exit" },
        ["Refresh"] = new() { [UiLanguage.German] = new("Aktualisieren"), [UiLanguage.English] = "Refresh" },
        ["Models"] = new() { [UiLanguage.German] = new("Modelle"), [UiLanguage.English] = "Models" },
        ["Live history"] = new() { [UiLanguage.German] = new("Live-Verlauf"), [UiLanguage.English] = "Live history" },
        ["Client connections (Windows TCP table)"] = new() { [UiLanguage.German] = new("Client-Verbindungen (Windows-TCP-Tabelle)"), [UiLanguage.English] = "Client connections (Windows TCP table)" },
        ["Analytics (own requests only)"] = new() { [UiLanguage.German] = new("Analyse (nur eigene Anfragen)"), [UiLanguage.English] = "Analytics (own requests only)" },
        ["Energy (GPU telemetry only)"] = new() { [UiLanguage.German] = new("Energie (nur GPU-Telemetrie)"), [UiLanguage.English] = "Energy (GPU telemetry only)" },
        ["Energy & Costs"] = new() { [UiLanguage.German] = new("Energie & Kosten"), [UiLanguage.English] = "Energy & Costs" },
        ["Model"] = new() { [UiLanguage.German] = new("Modell"), [UiLanguage.English] = "Model" },
        ["State"] = new() { [UiLanguage.German] = new("Status"), [UiLanguage.English] = "State" },
        ["Size"] = new() { [UiLanguage.German] = new("Größe"), [UiLanguage.English] = "Size" },
        ["VRAM"] = new() { [UiLanguage.German] = new("VRAM"), [UiLanguage.English] = "VRAM" },
        ["Quant"] = new() { [UiLanguage.German] = new("Quant."), [UiLanguage.English] = "Quant" },
        ["Params"] = new() { [UiLanguage.German] = new("Parameter"), [UiLanguage.English] = "Params" },
        ["Context"] = new() { [UiLanguage.German] = new("Kontext"), [UiLanguage.English] = "Context" },
        ["Expires"] = new() { [UiLanguage.German] = new("Läuft ab"), [UiLanguage.English] = "Expires" },
        ["Modified"] = new() { [UiLanguage.German] = new("Geändert"), [UiLanguage.English] = "Modified" },
        ["Scope"] = new() { [UiLanguage.German] = new("Bereich"), [UiLanguage.English] = "Scope" },
        ["Local"] = new() { [UiLanguage.German] = new("Lokal"), [UiLanguage.English] = "Local" },
        ["Remote"] = new() { [UiLanguage.German] = new("Gegenstelle"), [UiLanguage.English] = "Remote" },
        ["Process"] = new() { [UiLanguage.German] = new("Prozess"), [UiLanguage.English] = "Process" },
        ["Note"] = new() { [UiLanguage.German] = new("Hinweis"), [UiLanguage.English] = "Note" },
        ["Result"] = new() { [UiLanguage.German] = new("Status"), [UiLanguage.English] = "Result" },
        ["Ctx used"] = new() { [UiLanguage.German] = new("Kontext"), [UiLanguage.English] = "Ctx used" },
        ["Ctx window"] = new() { [UiLanguage.German] = new("Fenster"), [UiLanguage.English] = "Ctx window" },
        ["Ctx util"] = new() { [UiLanguage.German] = new("Auslast."), [UiLanguage.English] = "Ctx util" },
        ["Outcome"] = new() { [UiLanguage.German] = new("Ergebnis"), [UiLanguage.English] = "Outcome" },
        ["Prompt t/s"] = new() { [UiLanguage.German] = new("Prompt t/s"), [UiLanguage.English] = "Prompt t/s" },
        ["Gen t/s"] = new() { [UiLanguage.German] = new("Gen. t/s"), [UiLanguage.English] = "Gen t/s" },
        ["TTFT"] = new() { [UiLanguage.German] = new("TTFT"), [UiLanguage.English] = "TTFT" },
        ["Load"] = new() { [UiLanguage.German] = new("Laden"), [UiLanguage.English] = "Load" },
        ["Total"] = new() { [UiLanguage.German] = new("Gesamt"), [UiLanguage.English] = "Total" },
        ["Target"] = new() { [UiLanguage.German] = new("Ziel"), [UiLanguage.English] = "Target" },
        ["Finding"] = new() { [UiLanguage.German] = new("Befund"), [UiLanguage.English] = "Finding" },
        ["Samples"] = new() { [UiLanguage.German] = new("Stichproben"), [UiLanguage.English] = "Samples" },
        ["Configured backends"] = new() { [UiLanguage.German] = new("Konfigurierte Backends"), [UiLanguage.English] = "Configured backends" },
        ["Name"] = new() { [UiLanguage.German] = new("Name"), [UiLanguage.English] = "Name" },
        ["Type"] = new() { [UiLanguage.German] = new("Typ"), [UiLanguage.English] = "Type" },
        ["Endpoint"] = new() { [UiLanguage.German] = new("Endpunkt"), [UiLanguage.English] = "Endpoint" },
        ["Remove"] = new() { [UiLanguage.German] = new("Entfernen"), [UiLanguage.English] = "Remove" },
        ["Test connection"] = new() { [UiLanguage.German] = new("Verbindung testen"), [UiLanguage.English] = "Test connection" },
        ["Default keep-alive for Ollama (e.g. 5m, 30s, 1h)"] = new() { [UiLanguage.German] = new("Standard-Keep-Alive für Ollama (z.B. 5m, 30s, 1h)"), [UiLanguage.English] = "Default keep-alive for Ollama (e.g. 5m, 30s, 1h)" },
        ["Update intervals"] = new() { [UiLanguage.German] = new("Aktualisierungsintervalle"), [UiLanguage.English] = "Update intervals" },
        ["Update interval (ms)"] = new() { [UiLanguage.German] = new("Aktualisierungsintervall (ms)"), [UiLanguage.English] = "Update interval (ms)" },
        ["Background update interval (ms)"] = new() { [UiLanguage.German] = new("Hintergrund-Intervall (ms)"), [UiLanguage.English] = "Background update interval (ms)" },
        ["Default chart window (minutes)"] = new() { [UiLanguage.German] = new("Standard-Chartfenster (Minuten)"), [UiLanguage.English] = "Default chart window (minutes)" },
        ["Client connections"] = new() { [UiLanguage.German] = new("Client-Verbindungen"), [UiLanguage.English] = "Client connections" },
        ["Show own connections"] = new() { [UiLanguage.German] = new("Eigene Verbindungen anzeigen"), [UiLanguage.English] = "Show own connections" },
        ["Show non-established connections"] = new() { [UiLanguage.German] = new("Nicht etablierte Verbindungen anzeigen"), [UiLanguage.English] = "Show non-established connections" },
        ["Connection filter preset"] = new() { [UiLanguage.German] = new("Verbindungsfilter-Voreinstellung"), [UiLanguage.English] = "Connection filter preset" },
        ["Appearance"] = new() { [UiLanguage.German] = new("Erscheinungsbild"), [UiLanguage.English] = "Appearance" },
        ["Colour scheme"] = new() { [UiLanguage.German] = new("Farbschema"), [UiLanguage.English] = "Colour scheme" },
        ["Tray display"] = new() { [UiLanguage.German] = new("Tray-Anzeige"), [UiLanguage.English] = "Tray display" },
        ["Windows autostart"] = new() { [UiLanguage.German] = new("Windows-Autostart"), [UiLanguage.English] = "Windows autostart" },
        ["Start-up"] = new() { [UiLanguage.German] = new("Startverhalten"), [UiLanguage.English] = "Start-up" },
        ["Start minimized"] = new() { [UiLanguage.German] = new("Minimiert starten"), [UiLanguage.English] = "Start minimized" },
        ["Minimize to tray"] = new() { [UiLanguage.German] = new("In Tray minimieren"), [UiLanguage.English] = "Minimize to tray" },
        ["Energy"] = new() { [UiLanguage.German] = new("Energie"), [UiLanguage.English] = "Energy" },
        ["Price per kWh"] = new() { [UiLanguage.German] = new("Preis pro kWh"), [UiLanguage.English] = "Price per kWh" },
        ["Currency"] = new() { [UiLanguage.German] = new("Währung"), [UiLanguage.English] = "Currency" },
        ["Keep energy history"] = new() { [UiLanguage.German] = new("Energiehistorie speichern"), [UiLanguage.English] = "Keep energy history" },
        ["Today (GPU)"] = new() { [UiLanguage.German] = "Heute (GPU)", [UiLanguage.English] = "Today (GPU)" },
        ["This month"] = new() { [UiLanguage.German] = "Dieser Monat", [UiLanguage.English] = "This month" },
        ["Forecast for the month"] = new() { [UiLanguage.German] = "Prognose für den Monat", [UiLanguage.English] = "Forecast for the month" },
        ["Budget"] = new() { [UiLanguage.German] = "Budget", [UiLanguage.English] = "Budget" },
        ["can be set in Settings"] = new() { [UiLanguage.German] = "in den Einstellungen festlegbar", [UiLanguage.English] = "can be set in Settings" },
        ["needs one day of data"] = new() { [UiLanguage.German] = "braucht einen Tag Messdaten", [UiLanguage.English] = "needs one day of data" },
        ["of"] = new() { [UiLanguage.German] = "von", [UiLanguage.English] = "of" },
        ["forecast exceeds the budget"] = new() { [UiLanguage.German] = "Prognose über Budget", [UiLanguage.English] = "forecast exceeds the budget" },
        ["whole PC"] = new() { [UiLanguage.German] = "ganzer PC", [UiLanguage.English] = "whole PC" },
        ["GPU only"] = new() { [UiLanguage.German] = "nur GPU", [UiLanguage.English] = "GPU only" },
        ["GPU power"] = new() { [UiLanguage.German] = "GPU-Leistung", [UiLanguage.English] = "GPU power" },
        ["Session"] = new() { [UiLanguage.German] = "Sitzung", [UiLanguage.English] = "Session" },
        ["Loaded but idle (month)"] = new() { [UiLanguage.German] = "Geladen, aber untätig (Monat)", [UiLanguage.English] = "Loaded but idle (month)" },
        ["loaded but idle"] = new() { [UiLanguage.German] = "geladen, aber untätig", [UiLanguage.English] = "loaded but idle" },
        ["without a model"] = new() { [UiLanguage.German] = "ohne Modell", [UiLanguage.English] = "without a model" },
        ["computing"] = new() { [UiLanguage.German] = "rechnet", [UiLanguage.English] = "computing" },
        ["GPU energy this month"] = new() { [UiLanguage.German] = "GPU-Energie diesen Monat", [UiLanguage.English] = "GPU energy this month" },
        ["unused for"] = new() { [UiLanguage.German] = "ungenutzt seit", [UiLanguage.English] = "unused for" },
        ["running all year this would cost"] = new() { [UiLanguage.German] = "dauerhaft wären das im Jahr", [UiLanguage.English] = "running all year this would cost" },
        ["Whole PC today"] = new() { [UiLanguage.German] = "Ganzer PC heute", [UiLanguage.English] = "Whole PC today" },
        ["now"] = new() { [UiLanguage.German] = "jetzt", [UiLanguage.English] = "now" },
        ["metering plug can be set in Settings"] = new() { [UiLanguage.German] = "Messsteckdose in den Einstellungen festlegbar", [UiLanguage.English] = "metering plug can be set in Settings" },
        ["access token missing"] = new() { [UiLanguage.German] = "Zugriffstoken fehlt", [UiLanguage.English] = "access token missing" },
        ["Please check the price"] = new() { [UiLanguage.German] = "Bitte Preis prüfen", [UiLanguage.English] = "Please check the price" },
        ["Cost per request: start a probe or a benchmark in Analytics to measure it."] = new() { [UiLanguage.German] = "Kosten pro Anfrage: zum Messen unter Analyse eine Probe oder einen Benchmark starten.", [UiLanguage.English] = "Cost per request: start a probe or a benchmark in Analytics to measure it." },
        ["Own requests"] = new() { [UiLanguage.German] = "Eigene Anfragen", [UiLanguage.English] = "Own requests" },
        ["including idle"] = new() { [UiLanguage.German] = "mit Leerlauf", [UiLanguage.English] = "including idle" },
        ["without idle"] = new() { [UiLanguage.German] = "ohne Leerlauf", [UiLanguage.English] = "without idle" },
        ["(including idle)"] = new() { [UiLanguage.German] = "(mit Leerlauf)", [UiLanguage.English] = "(including idle)" },
        ["(without idle)"] = new() { [UiLanguage.German] = "(ohne Leerlauf)", [UiLanguage.English] = "(without idle)" },
        ["Find economical power limit"] = new() { [UiLanguage.German] = "Sparsames Power-Limit finden", [UiLanguage.English] = "Find economical power limit" },
        ["Power limit measurement"] = new() { [UiLanguage.German] = "Power-Limit-Messung", [UiLanguage.English] = "Power limit measurement" },
        ["Enter a model for the power limit measurement."] = new() { [UiLanguage.German] = "Bitte ein Modell für die Power-Limit-Messung eintragen.", [UiLanguage.English] = "Enter a model for the power limit measurement." },
        ["Most economical limit with at most 5 % less speed"] = new() { [UiLanguage.German] = "Sparsamstes Limit bei höchstens 5 % weniger Tempo", [UiLanguage.English] = "Most economical limit with at most 5 % less speed" },
        ["Ended early"] = new() { [UiLanguage.German] = "Vorzeitig beendet", [UiLanguage.English] = "Ended early" },
        ["The GPU power limit is lowered step by step (never above the default) and restored at the end. The GPU is busy for several minutes, and other Ollama requests would distort the result. Start now?"] = new() { [UiLanguage.German] = "Das Power-Limit der GPU wird schrittweise gesenkt (nie über den Standardwert) und am Ende zurückgestellt. Die GPU ist mehrere Minuten ausgelastet, andere Ollama-Anfragen würden das Ergebnis verfälschen. Jetzt starten?", [UiLanguage.English] = "The GPU power limit is lowered step by step (never above the default) and restored at the end. The GPU is busy for several minutes, and other Ollama requests would distort the result. Start now?" },
        ["Windows only allows administrators to change the power limit. Exit LLM-PILOT and start it with \"Run as administrator\" for this measurement."] = new() { [UiLanguage.German] = "Nur Administratoren dürfen das Power-Limit ändern. LLM-PILOT dafür beenden und mit „Als Administrator ausführen“ starten.", [UiLanguage.English] = "Windows only allows administrators to change the power limit. Exit LLM-PILOT and start it with \"Run as administrator\" for this measurement." },
        ["The original power limit could not be restored. Restart the PC to reset it."] = new() { [UiLanguage.German] = "Das ursprüngliche Power-Limit konnte nicht wiederhergestellt werden. Ein Neustart des PCs setzt es zurück.", [UiLanguage.English] = "The original power limit could not be restored. Restart the PC to reset it." },
        ["The GPU power limit was restored after an interrupted measurement."] = new() { [UiLanguage.German] = "Das Power-Limit der GPU wurde nach einer unterbrochenen Messung zurückgestellt.", [UiLanguage.English] = "The GPU power limit was restored after an interrupted measurement." },
        ["The GPU power limit is still changed from an interrupted measurement. Start LLM-PILOT as administrator once, or restart the PC."] = new() { [UiLanguage.German] = "Das Power-Limit der GPU ist nach einer unterbrochenen Messung noch verändert. Bitte LLM-PILOT einmal als Administrator starten oder den PC neu starten.", [UiLanguage.English] = "The GPU power limit is still changed from an interrupted measurement. Start LLM-PILOT as administrator once, or restart the PC." },
        ["Monthly budget (0 = none)"] = new() { [UiLanguage.German] = "Monatsbudget (0 = keines)", [UiLanguage.English] = "Monthly budget (0 = none)" },
        ["Cheaper night rate"] = new() { [UiLanguage.German] = "Günstigerer Nachttarif", [UiLanguage.English] = "Cheaper night rate" },
        ["Night rate per kWh"] = new() { [UiLanguage.German] = "Nachtpreis pro kWh", [UiLanguage.English] = "Night rate per kWh" },
        ["Night rate from (HH:mm)"] = new() { [UiLanguage.German] = "Nachttarif ab (HH:mm)", [UiLanguage.English] = "Night rate from (HH:mm)" },
        ["Night rate until (HH:mm)"] = new() { [UiLanguage.German] = "Nachttarif bis (HH:mm)", [UiLanguage.English] = "Night rate until (HH:mm)" },
        ["Whole PC (metering plug in Home Assistant)"] = new() { [UiLanguage.German] = "Ganzer PC (Messsteckdose in Home Assistant)", [UiLanguage.English] = "Whole PC (metering plug in Home Assistant)" },
        ["Address (http://...:8123)"] = new() { [UiLanguage.German] = "Adresse (http://...:8123)", [UiLanguage.English] = "Address (http://...:8123)" },
        ["Power sensor (entity in W)"] = new() { [UiLanguage.German] = "Leistungssensor (Entität in W)", [UiLanguage.English] = "Power sensor (entity in W)" },
        ["Access token (empty = keep)"] = new() { [UiLanguage.German] = "Zugriffstoken (leer = behalten)", [UiLanguage.English] = "Access token (empty = keep)" },
        ["Test power sensor"] = new() { [UiLanguage.German] = "Leistungssensor testen", [UiLanguage.English] = "Test power sensor" },
        ["{0} per kWh is unusually high. Click Save again to keep it."] = new() { [UiLanguage.German] = "{0} pro kWh ist ungewöhnlich hoch. Zum Übernehmen noch einmal speichern.", [UiLanguage.English] = "{0} per kWh is unusually high. Click Save again to keep it." },
        ["Budget must be a non-negative number"] = new() { [UiLanguage.German] = "Budget muss eine nicht-negative Zahl sein", [UiLanguage.English] = "Budget must be a non-negative number" },
        ["Night rate needs a price and times such as 22:00"] = new() { [UiLanguage.German] = "Nachttarif braucht einen Preis und Uhrzeiten wie 22:00", [UiLanguage.English] = "Night rate needs a price and times such as 22:00" },
        ["GPU values come from the NVIDIA driver and exclude CPU, display and other devices. Whole-PC values need a metering plug in Home Assistant. Charts show GPU values and only observed periods; a dashed marker marks a period without data."] = new() { [UiLanguage.German] = "GPU-Werte kommen vom NVIDIA-Treiber und enthalten weder CPU noch Bildschirm oder andere Geräte. Werte für den ganzen PC brauchen eine Messsteckdose in Home Assistant. Diagramme zeigen GPU-Werte und nur gemessene Zeiträume; eine gestrichelte Linie markiert Zeiträume ohne Daten.", [UiLanguage.English] = "GPU values come from the NVIDIA driver and exclude CPU, display and other devices. Whole-PC values need a metering plug in Home Assistant. Charts show GPU values and only observed periods; a dashed marker marks a period without data." },
        ["Energy history retention (days)"] = new() { [UiLanguage.German] = new("Aufbewahrung der Energiehistorie (Tage)"), [UiLanguage.English] = "Energy history retention (days)" },
        ["Cancel"] = new() { [UiLanguage.German] = new("Abbrechen"), [UiLanguage.English] = "Cancel" },
        ["Save"] = new() { [UiLanguage.German] = new("Speichern"), [UiLanguage.English] = "Save" },
        ["Probe (streaming)"] = new() { [UiLanguage.German] = new("Probe (Streaming)"), [UiLanguage.English] = "Probe (streaming)" },
        ["Probe generation"] = new() { [UiLanguage.German] = new("Probe-Generierung"), [UiLanguage.English] = "Probe generation" },
        ["Run model benchmark"] = new() { [UiLanguage.German] = new("Modell-Benchmark starten"), [UiLanguage.English] = "Run model benchmark" },
        ["Abort"] = new() { [UiLanguage.German] = new("Abbrechen"), [UiLanguage.English] = "Abort" },
        ["Export CSV"] = new() { [UiLanguage.German] = new("CSV exportieren"), [UiLanguage.English] = "Export CSV" },
        ["Export CSV (comma)"] = new() { [UiLanguage.German] = new("CSV exportieren (Komma)"), [UiLanguage.English] = "Export CSV (comma)" },
        ["Back"] = new() { [UiLanguage.German] = new("Zurück"), [UiLanguage.English] = "Back" },
        ["Reset session"] = new() { [UiLanguage.German] = new("Sitzung zurücksetzen"), [UiLanguage.English] = "Reset session" },
        ["Unload"] = new() { [UiLanguage.German] = new("Entladen"), [UiLanguage.English] = "Unload" },
        ["Unload all loaded models"] = new() { [UiLanguage.German] = new("Alle geladenen Modelle entladen"), [UiLanguage.English] = "Unload all loaded models" },
        ["Language"] = new() { [UiLanguage.German] = new("Sprache"), [UiLanguage.English] = "Language" },
        ["Count to 20 using short words."] = new() { [UiLanguage.German] = new("Zähle bis 20 mit kurzen Wörtern."), [UiLanguage.English] = "Count to 20 using short words." },
        ["Derived from NVML GPU power only - it is not the whole-system power draw. CPU, display and other devices are excluded. Whole-PC energy is not available from NVML (see docs/DATA-SOURCES.md). Charts show only observed periods; a dashed marker marks a period that was never observed (never interpolated)."] = new() { [UiLanguage.German] = new("Nur aus der NVML-GPU-Leistung abgeleitet - nicht die Gesamtleistung des Systems. CPU, Anzeige und andere Geräte sind ausgenommen. Die Gesamtleistung des PCs ist über NVML nicht verfügbar (siehe docs/DATA-SOURCES.md). Diagramme zeigen nur beobachtete Zeiträume; ein gestrichelter Markierer kennzeichnet einen nie beobachteten Zeitraum (wird nie interpoliert)."), [UiLanguage.English] = "Derived from NVML GPU power only - it is not the whole-system power draw. CPU, display and other devices are excluded. Whole-PC energy is not available from NVML (see docs/DATA-SOURCES.md). Charts show only observed periods; a dashed marker marks a period that was never observed (never interpolated)." },
        ["Only requests issued by LLM-PILOT are measured; client traffic to the server is not intercepted (see docs/DATA-SOURCES.md)."] = new() { [UiLanguage.German] = new("Es werden nur Anfragen gemessen, die LLM-PILOT selbst stellt; Client-Verkehr zum Server wird nicht abgefangen (siehe docs/DATA-SOURCES.md)."), [UiLanguage.English] = "Only requests issued by LLM-PILOT are measured; client traffic to the server is not intercepted (see docs/DATA-SOURCES.md)." },
        ["Start behaviour (start minimized, minimize to tray, autostart) is applied from the next start of LLM-PILOT."] = new() { [UiLanguage.German] = new("Das Startverhalten (minimiert starten, in Tray minimieren, Autostart) gilt ab dem nächsten Start von LLM-PILOT."), [UiLanguage.English] = "Start behaviour (start minimized, minimize to tray, autostart) is applied from the next start of LLM-PILOT." },
        ["diag.backend.count"] = new() { [UiLanguage.German] = "Geprüfte Backends: {0}", [UiLanguage.English] = "Backends checked: {0}" },
        ["Bottlenecks and details"] = new() { [UiLanguage.German] = "Engpässe und Details", [UiLanguage.English] = "Bottlenecks and details" },
        ["History"] = new() { [UiLanguage.German] = "Verlauf", [UiLanguage.English] = "History" },
        ["Live"] = new() { [UiLanguage.German] = "Live", [UiLanguage.English] = "Live" },
        ["24 hours"] = new() { [UiLanguage.German] = "24 Stunden", [UiLanguage.English] = "24 hours" },
        ["7 days"] = new() { [UiLanguage.German] = "7 Tage", [UiLanguage.English] = "7 days" },
        ["30 days"] = new() { [UiLanguage.German] = "30 Tage", [UiLanguage.English] = "30 days" },
        ["90 days"] = new() { [UiLanguage.German] = "90 Tage", [UiLanguage.English] = "90 days" },
        ["no data yet"] = new() { [UiLanguage.German] = "noch keine Daten", [UiLanguage.English] = "no data yet" },
        ["On CPU"] = new() { [UiLanguage.German] = "Auf CPU", [UiLanguage.English] = "On CPU" },
        ["A model runs partly on the CPU and is therefore much slower."] = new() { [UiLanguage.German] = "Ein Modell läuft teilweise auf der CPU und ist deshalb deutlich langsamer.", [UiLanguage.English] = "A model runs partly on the CPU and is therefore much slower." },
        ["GPU slowed down by"] = new() { [UiLanguage.German] = "GPU gebremst durch", [UiLanguage.English] = "GPU slowed down by" },
        ["last {0} min: power {1}, temperature {2} of the time"] = new() { [UiLanguage.German] = "letzte {0} min: Power-Limit {1}, Temperatur {2} der Zeit", [UiLanguage.English] = "last {0} min: power {1}, temperature {2} of the time" },
        ["power limit"] = new() { [UiLanguage.German] = "Power-Limit", [UiLanguage.English] = "power limit" },
        ["temperature"] = new() { [UiLanguage.German] = "Temperatur", [UiLanguage.English] = "temperature" },
        ["hardware protection"] = new() { [UiLanguage.German] = "Hardware-Schutz", [UiLanguage.English] = "hardware protection" },
        ["clock setting"] = new() { [UiLanguage.German] = "Takteinstellung", [UiLanguage.English] = "clock setting" },
        ["nothing"] = new() { [UiLanguage.German] = "nichts", [UiLanguage.English] = "nothing" },
        ["Model activity (all programs)"] = new() { [UiLanguage.German] = "Modellaktivität (alle Programme)", [UiLanguage.English] = "Model activity (all programs)" },
        ["idle"] = new() { [UiLanguage.German] = "untätig", [UiLanguage.English] = "idle" },
        ["busy (own request)"] = new() { [UiLanguage.German] = "rechnet (eigene Anfrage)", [UiLanguage.English] = "busy (own request)" },
        ["busy (other program)"] = new() { [UiLanguage.German] = "rechnet (anderes Programm)", [UiLanguage.English] = "busy (other program)" },
        ["prompt tokens"] = new() { [UiLanguage.German] = "Prompt-Tokens", [UiLanguage.English] = "prompt tokens" },
        ["at least {0} requests since start"] = new() { [UiLanguage.German] = "mindestens {0} Anfragen seit Start", [UiLanguage.English] = "at least {0} requests since start" },
        ["not observed yet"] = new() { [UiLanguage.German] = "noch nicht beobachtet", [UiLanguage.English] = "not observed yet" },
        ["Ollama runs on another computer"] = new() { [UiLanguage.German] = "Ollama läuft auf einem anderen Rechner", [UiLanguage.English] = "Ollama runs on another computer" },
        ["no local Ollama process found"] = new() { [UiLanguage.German] = "kein lokaler Ollama-Prozess gefunden", [UiLanguage.English] = "no local Ollama process found" },
        ["this model's runner does not report its activity"] = new() { [UiLanguage.German] = "der Runner dieses Modells meldet seine Aktivität nicht", [UiLanguage.English] = "this model's runner does not report its activity" },
        ["the model runner did not report its activity"] = new() { [UiLanguage.German] = "der Modell-Runner hat seine Aktivität nicht gemeldet", [UiLanguage.English] = "the model runner did not report its activity" },
        ["Memory controller"] = new() { [UiLanguage.German] = "Speichercontroller", [UiLanguage.English] = "Memory controller" },
        ["load of the VRAM interface"] = new() { [UiLanguage.German] = "Auslastung der VRAM-Anbindung", [UiLanguage.English] = "load of the VRAM interface" },
        ["to GPU"] = new() { [UiLanguage.German] = "zur GPU", [UiLanguage.English] = "to GPU" },
        ["from GPU"] = new() { [UiLanguage.German] = "von der GPU", [UiLanguage.English] = "from GPU" },
        ["GPU fan"] = new() { [UiLanguage.German] = "GPU-Lüfter", [UiLanguage.English] = "GPU fan" },
        ["of maximum speed"] = new() { [UiLanguage.German] = "der Höchstdrehzahl", [UiLanguage.English] = "of maximum speed" },
        ["Ollama RAM"] = new() { [UiLanguage.German] = "Ollama-RAM", [UiLanguage.English] = "Ollama RAM" },
        ["processes"] = new() { [UiLanguage.German] = "Prozesse", [UiLanguage.English] = "processes" },
        ["reserved"] = new() { [UiLanguage.German] = "reserviert", [UiLanguage.English] = "reserved" },
        ["Page file"] = new() { [UiLanguage.German] = "Auslagerungsdatei", [UiLanguage.English] = "Page file" },
        ["committed memory"] = new() { [UiLanguage.German] = "zugesicherter Speicher", [UiLanguage.English] = "committed memory" },
        ["Model drive"] = new() { [UiLanguage.German] = "Modelllaufwerk", [UiLanguage.English] = "Model drive" },
        ["read speed"] = new() { [UiLanguage.German] = "Lesetempo", [UiLanguage.English] = "read speed" },
        ["free of"] = new() { [UiLanguage.German] = "frei von", [UiLanguage.English] = "free of" },
        ["Board temperature (ACPI)"] = new() { [UiLanguage.German] = "Board-Temperatur (ACPI)", [UiLanguage.English] = "Board temperature (ACPI)" },
        ["this PC reports none; CPU core temperature needs a driver"] = new() { [UiLanguage.German] = "dieser PC meldet keine; die CPU-Kerntemperatur braucht einen Treiber", [UiLanguage.English] = "this PC reports none; CPU core temperature needs a driver" },
        ["board sensor, not the CPU core temperature"] = new() { [UiLanguage.German] = "Board-Sensor, nicht die CPU-Kerntemperatur", [UiLanguage.English] = "board sensor, not the CPU core temperature" },
        ["GPU utilisation"] = new() { [UiLanguage.German] = "GPU-Auslastung", [UiLanguage.English] = "GPU utilisation" },
        ["VRAM used"] = new() { [UiLanguage.German] = "VRAM belegt", [UiLanguage.English] = "VRAM used" },
        ["GPU temperature"] = new() { [UiLanguage.German] = "GPU-Temperatur", [UiLanguage.English] = "GPU temperature" },
        ["CPU utilisation"] = new() { [UiLanguage.German] = "CPU-Auslastung", [UiLanguage.English] = "CPU utilisation" },
        ["RAM used"] = new() { [UiLanguage.German] = "RAM belegt", [UiLanguage.English] = "RAM used" },
        ["PCIe throughput"] = new() { [UiLanguage.German] = "PCIe-Durchsatz", [UiLanguage.English] = "PCIe throughput" },
        ["Model busy"] = new() { [UiLanguage.German] = "Modell rechnet", [UiLanguage.English] = "Model busy" },
        ["Load test"] = new() { [UiLanguage.German] = "Lasttest", [UiLanguage.English] = "Load test" },
        ["A measurement is already running."] = new() { [UiLanguage.German] = "Es läuft bereits eine Messung.", [UiLanguage.English] = "A measurement is already running." },
        ["Enter a model for the load test."] = new() { [UiLanguage.German] = "Bitte ein Modell für den Lasttest eintragen.", [UiLanguage.English] = "Enter a model for the load test." },
        ["The load test sends up to 4 requests at once and prompts of growing length. The GPU is busy for several minutes, and requests of other programs have to wait. Start now?"] = new() { [UiLanguage.German] = "Der Lasttest schickt bis zu 4 Anfragen gleichzeitig und immer längere Prompts. Die GPU ist mehrere Minuten ausgelastet, Anfragen anderer Programme müssen warten. Jetzt starten?", [UiLanguage.English] = "The load test sends up to 4 requests at once and prompts of growing length. The GPU is busy for several minutes, and requests of other programs have to wait. Start now?" },
        ["Measures speed and waiting time of the first model named here with 1, 2 and 4 parallel requests and with growing prompts."] = new() { [UiLanguage.German] = "Misst Tempo und Wartezeit des ersten hier genannten Modells bei 1, 2 und 4 gleichzeitigen Anfragen und bei wachsender Prompt-Länge.", [UiLanguage.English] = "Measures speed and waiting time of the first model named here with 1, 2 and 4 parallel requests and with growing prompts." },
        ["together"] = new() { [UiLanguage.German] = "zusammen", [UiLanguage.English] = "together" },
        ["per request"] = new() { [UiLanguage.German] = "je Anfrage", [UiLanguage.English] = "per request" },
        ["Parallel requests bring hardly any extra speed: Ollama probably works through them one after another (OLLAMA_NUM_PARALLEL)."] = new() { [UiLanguage.German] = "Parallele Anfragen bringen kaum zusätzliches Tempo: Ollama arbeitet sie wahrscheinlich nacheinander ab (OLLAMA_NUM_PARALLEL).", [UiLanguage.English] = "Parallel requests bring hardly any extra speed: Ollama probably works through them one after another (OLLAMA_NUM_PARALLEL)." },
        ["Parallel requests raise the total speed."] = new() { [UiLanguage.German] = "Parallele Anfragen erhöhen das Gesamttempo.", [UiLanguage.English] = "Parallel requests raise the total speed." },
        ["diag.memory.met"] = new() { [UiLanguage.German] = "VRAM-Anbindung ist der Engpass", [UiLanguage.English] = "The VRAM interface is the bottleneck" },
        ["diag.throttle.power.met"] = new() { [UiLanguage.German] = "Das Power-Limit bremst die GPU", [UiLanguage.English] = "The power limit slows the GPU down" },
        ["diag.throttle.thermal.met"] = new() { [UiLanguage.German] = "Die Temperatur bremst die GPU", [UiLanguage.English] = "The temperature slows the GPU down" },
        ["Active"] = new() { [UiLanguage.German] = "Aktiv", [UiLanguage.English] = "Active" },
        ["Use this backend for the dashboard and analytics"] = new() { [UiLanguage.German] = "Dieses Backend für Dashboard und Analyse verwenden", [UiLanguage.English] = "Use this backend for the dashboard and analytics" },
        ["Dark"] = new() { [UiLanguage.German] = "Dunkel", [UiLanguage.English] = "Dark" },
        ["Light"] = new() { [UiLanguage.German] = "Hell", [UiLanguage.English] = "Light" },
        ["Same as Windows"] = new() { [UiLanguage.German] = "Wie Windows", [UiLanguage.English] = "Same as Windows" },
        ["Backend status"] = new() { [UiLanguage.German] = "Backend-Status", [UiLanguage.English] = "Backend status" },
        ["All connections"] = new() { [UiLanguage.German] = "Alle Verbindungen", [UiLanguage.English] = "All connections" },
        ["Recommended (no own or inactive)"] = new() { [UiLanguage.German] = "Empfohlen (ohne eigene, inaktive)", [UiLanguage.English] = "Recommended (no own or inactive)" },
        ["External, established only"] = new() { [UiLanguage.German] = "Nur externe, verbundene", [UiLanguage.English] = "External, established only" },
        ["diag.paging.met"] = new() { [UiLanguage.German] = "RAM und Auslagerungsdatei sind fast vollständig vergeben", [UiLanguage.English] = "RAM and page file are almost completely committed" },
        // Texts outside the settings window: status lines, tray, charts, analytics, diagnostics and tooltips.
        ["Power draw"] = new() { [UiLanguage.German] = "Leistungsaufnahme", [UiLanguage.English] = "Power draw" },
        ["{0} loaded"] = new() { [UiLanguage.German] = "{0} geladen", [UiLanguage.English] = "{0} loaded" },
        ["{0} installed"] = new() { [UiLanguage.German] = "{0} installiert", [UiLanguage.English] = "{0} installed" },
        ["no self-triggered request yet"] = new() { [UiLanguage.German] = "noch keine eigene Anfrage", [UiLanguage.English] = "no self-triggered request yet" },
        ["no streaming request yet"] = new() { [UiLanguage.German] = "noch keine Streaming-Anfrage", [UiLanguage.English] = "no streaming request yet" },
        ["Context utilisation: measured for {0} of {1} requests, context window known for {2}. Without a measurement the value stays n/a."] = new() { [UiLanguage.German] = "Kontextauslastung: bei {0} von {1} Anfragen gemessen, Kontextfenster bei {2} bekannt. Ohne Messung bleibt der Wert n/a.", [UiLanguage.English] = "Context utilisation: measured for {0} of {1} requests, context window known for {2}. Without a measurement the value stays n/a." },
        ["total"] = new() { [UiLanguage.German] = "gesamt", [UiLanguage.English] = "total" },
        ["cold"] = new() { [UiLanguage.German] = "kalt", [UiLanguage.English] = "cold" },
        ["warm"] = new() { [UiLanguage.German] = "warm", [UiLanguage.English] = "warm" },
        ["kept for at most {0} days and {1} requests"] = new() { [UiLanguage.German] = "höchstens {0} Tage und {1} Anfragen aufbewahrt", [UiLanguage.English] = "kept for at most {0} days and {1} requests" },
        ["Stored own requests"] = new() { [UiLanguage.German] = "Gespeicherte eigene Anfragen", [UiLanguage.English] = "Stored own requests" },
        ["cold or warm unknown: {0}"] = new() { [UiLanguage.German] = "kalt oder warm unbekannt: {0}", [UiLanguage.English] = "cold or warm unknown: {0}" },
        ["Energy per day (GPU only)"] = new() { [UiLanguage.German] = "Energie pro Tag (nur GPU)", [UiLanguage.English] = "Energy per day (GPU only)" },
        ["Energy per week (GPU only)"] = new() { [UiLanguage.German] = "Energie pro Woche (nur GPU)", [UiLanguage.English] = "Energy per week (GPU only)" },
        ["Energy per month (GPU only)"] = new() { [UiLanguage.German] = "Energie pro Monat (nur GPU)", [UiLanguage.English] = "Energy per month (GPU only)" },
        ["Cost per day"] = new() { [UiLanguage.German] = "Kosten pro Tag", [UiLanguage.English] = "Cost per day" },
        ["Cost per week"] = new() { [UiLanguage.German] = "Kosten pro Woche", [UiLanguage.English] = "Cost per week" },
        ["Cost per month"] = new() { [UiLanguage.German] = "Kosten pro Monat", [UiLanguage.English] = "Cost per month" },
        ["Energy history is switched off"] = new() { [UiLanguage.German] = "Energiehistorie ist ausgeschaltet", [UiLanguage.English] = "Energy history is switched off" },
        ["{0} gaps"] = new() { [UiLanguage.German] = "{0} Lücken", [UiLanguage.English] = "{0} gaps" },
        ["Recorded periods"] = new() { [UiLanguage.German] = "Erfasste Zeiträume", [UiLanguage.English] = "Recorded periods" },
        ["Days"] = new() { [UiLanguage.German] = "Tage", [UiLanguage.English] = "Days" },
        ["Weeks"] = new() { [UiLanguage.German] = "Wochen", [UiLanguage.English] = "Weeks" },
        ["Months"] = new() { [UiLanguage.German] = "Monate", [UiLanguage.English] = "Months" },
        ["All files"] = new() { [UiLanguage.German] = "Alle Dateien", [UiLanguage.English] = "All files" },
        ["{0} days exported to {1}"] = new() { [UiLanguage.German] = "{0} Tage nach {1} exportiert", [UiLanguage.English] = "{0} days exported to {1}" },
        ["CSV export failed"] = new() { [UiLanguage.German] = "CSV-Export fehlgeschlagen", [UiLanguage.English] = "CSV export failed" },
        ["No model available for a probe request."] = new() { [UiLanguage.German] = "Kein Modell für eine Testanfrage vorhanden.", [UiLanguage.English] = "No model available for a probe request." },
        ["Probe with {0}: {1} tokens in {2}"] = new() { [UiLanguage.German] = "Test mit {0}: {1} Tokens in {2}", [UiLanguage.English] = "Probe with {0}: {1} tokens in {2}" },
        ["Probe with {0} failed"] = new() { [UiLanguage.German] = "Test mit {0} fehlgeschlagen", [UiLanguage.English] = "Probe with {0} failed" },
        ["Streaming probe with {0}: TTFT {1}, total {2}"] = new() { [UiLanguage.German] = "Streaming-Test mit {0}: TTFT {1}, gesamt {2}", [UiLanguage.English] = "Streaming probe with {0}: TTFT {1}, total {2}" },
        ["Enter a model for the benchmark."] = new() { [UiLanguage.German] = "Bitte ein Modell für den Benchmark eintragen.", [UiLanguage.English] = "Enter a model for the benchmark." },
        ["Benchmark running..."] = new() { [UiLanguage.German] = "Benchmark läuft...", [UiLanguage.English] = "Benchmark running..." },
        ["Benchmark aborted after {0} measured requests."] = new() { [UiLanguage.German] = "Benchmark nach {0} gemessenen Anfragen abgebrochen.", [UiLanguage.English] = "Benchmark aborted after {0} measured requests." },
        ["Benchmark finished: {0} models, {1} measured requests."] = new() { [UiLanguage.German] = "Benchmark fertig: {0} Modelle, {1} gemessene Anfragen.", [UiLanguage.English] = "Benchmark finished: {0} models, {1} measured requests." },
        ["Benchmark failed"] = new() { [UiLanguage.German] = "Benchmark fehlgeschlagen", [UiLanguage.English] = "Benchmark failed" },
        ["Aborting..."] = new() { [UiLanguage.German] = "Wird abgebrochen...", [UiLanguage.English] = "Aborting..." },
        ["parameters"] = new() { [UiLanguage.German] = "Parameter", [UiLanguage.English] = "parameters" },
        ["comparable"] = new() { [UiLanguage.German] = "vergleichbar", [UiLanguage.English] = "comparable" },
        ["NOT COMPARABLE"] = new() { [UiLanguage.German] = "NICHT VERGLEICHBAR", [UiLanguage.English] = "NOT COMPARABLE" },
        ["{0} warm-up requests not counted, {1} failed"] = new() { [UiLanguage.German] = "{0} Aufwärmanfragen nicht gezählt, {1} fehlgeschlagen", [UiLanguage.English] = "{0} warm-up requests not counted, {1} failed" },
        ["free VRAM"] = new() { [UiLanguage.German] = "freier VRAM", [UiLanguage.English] = "free VRAM" },
        ["t/s per GiB"] = new() { [UiLanguage.German] = "t/s pro GiB", [UiLanguage.English] = "t/s per GiB" },
        ["Cost"] = new() { [UiLanguage.German] = "Kosten", [UiLanguage.English] = "Cost" },
        ["{0} models ran under the same conditions and can be compared, {1} cannot."] = new() { [UiLanguage.German] = "{0} Modelle liefen unter gleichen Bedingungen und sind vergleichbar, {1} nicht.", [UiLanguage.English] = "{0} models ran under the same conditions and can be compared, {1} cannot." },
        ["Fewer than two comparable models, so there is no comparison."] = new() { [UiLanguage.German] = "Weniger als zwei vergleichbare Modelle, daher kein Vergleich.", [UiLanguage.English] = "Fewer than two comparable models, so there is no comparison." },
        ["Session reset. Stored requests and the energy history are kept."] = new() { [UiLanguage.German] = "Sitzung zurückgesetzt. Gespeicherte Anfragen und die Energiehistorie bleiben erhalten.", [UiLanguage.English] = "Session reset. Stored requests and the energy history are kept." },
        ["unknown error"] = new() { [UiLanguage.German] = "unbekannter Fehler", [UiLanguage.English] = "unknown error" },
        ["unknown"] = new() { [UiLanguage.German] = "unbekannt", [UiLanguage.English] = "unknown" },
        ["error"] = new() { [UiLanguage.German] = "Fehler", [UiLanguage.English] = "error" },
        ["clock"] = new() { [UiLanguage.German] = "Takt", [UiLanguage.English] = "clock" },
        ["memory"] = new() { [UiLanguage.German] = "Speicher", [UiLanguage.English] = "memory" },
        ["{0} logical cores"] = new() { [UiLanguage.German] = "{0} logische Kerne", [UiLanguage.English] = "{0} logical cores" },
        ["{0} of {1} VRAM used by models"] = new() { [UiLanguage.German] = "{0} von {1} VRAM durch Modelle belegt", [UiLanguage.English] = "{0} of {1} VRAM used by models" },
        ["Refreshing..."] = new() { [UiLanguage.German] = "Wird aktualisiert...", [UiLanguage.English] = "Refreshing..." },
        ["Loaded: {0}"] = new() { [UiLanguage.German] = "Geladen: {0}", [UiLanguage.English] = "Loaded: {0}" },
        ["Unloaded: {0}"] = new() { [UiLanguage.German] = "Entladen: {0}", [UiLanguage.English] = "Unloaded: {0}" },
        ["{0} models unloaded"] = new() { [UiLanguage.German] = "{0} Modelle entladen", [UiLanguage.English] = "{0} models unloaded" },
        ["{0} failed"] = new() { [UiLanguage.German] = "{0} fehlgeschlagen", [UiLanguage.English] = "{0} failed" },
        ["{0} VRAM freed"] = new() { [UiLanguage.German] = "{0} VRAM freigegeben", [UiLanguage.English] = "{0} VRAM freed" },
        ["{0} VRAM taken"] = new() { [UiLanguage.German] = "{0} VRAM belegt", [UiLanguage.English] = "{0} VRAM taken" },
        ["no VRAM change measured"] = new() { [UiLanguage.German] = "keine VRAM-Änderung gemessen", [UiLanguage.English] = "no VRAM change measured" },
        ["currency changed this month"] = new() { [UiLanguage.German] = "Währung in diesem Monat gewechselt", [UiLanguage.English] = "currency changed this month" },
        ["Open dashboard"] = new() { [UiLanguage.German] = "Dashboard öffnen", [UiLanguage.English] = "Open dashboard" },
        ["Show status"] = new() { [UiLanguage.German] = "Status anzeigen", [UiLanguage.English] = "Show status" },
        ["LLM-PILOT is already running."] = new() { [UiLanguage.German] = "LLM-PILOT läuft bereits.", [UiLanguage.English] = "LLM-PILOT is already running." },
        ["Autostart now points at {0}"] = new() { [UiLanguage.German] = "Autostart zeigt jetzt auf {0}", [UiLanguage.English] = "Autostart now points at {0}" },
        ["host"] = new() { [UiLanguage.German] = "dieser PC", [UiLanguage.English] = "host" },
        ["too few samples: {0} of at least {1}"] = new() { [UiLanguage.German] = "zu wenige Messwerte: {0} von mindestens {1}", [UiLanguage.English] = "too few samples: {0} of at least {1}" },
        ["no per-model usage telemetry exists; 'unused' is not determinable from /api/ps alone"] = new() { [UiLanguage.German] = "Das Backend meldet nicht, wann ein Modell zuletzt benutzt wurde", [UiLanguage.English] = "The backend does not report when a model was last used" },
        ["rule declined to evaluate this window"] = new() { [UiLanguage.German] = "für diesen Zeitraum nicht auswertbar", [UiLanguage.English] = "rule declined to evaluate this window" },
        ["No model name given."] = new() { [UiLanguage.German] = "Kein Modellname angegeben.", [UiLanguage.English] = "No model name given." },
        ["Keep-alive must be positive to keep a model loaded."] = new() { [UiLanguage.German] = "Das Keep-Alive muss größer als 0 sein, damit ein Modell geladen bleibt.", [UiLanguage.English] = "Keep-alive must be positive to keep a model loaded." },
        ["Cannot read /api/ps"] = new() { [UiLanguage.German] = "/api/ps ist nicht lesbar", [UiLanguage.English] = "Cannot read /api/ps" },
        ["No model is loaded - nothing to unload."] = new() { [UiLanguage.German] = "Kein Modell geladen, nichts zu entladen.", [UiLanguage.English] = "No model is loaded - nothing to unload." },
        ["Request timed out / cancelled"] = new() { [UiLanguage.German] = "Zeitüberschreitung oder abgebrochen", [UiLanguage.English] = "Request timed out / cancelled" },
        ["request failed"] = new() { [UiLanguage.German] = "Anfrage fehlgeschlagen", [UiLanguage.English] = "request failed" },
        ["token rejected"] = new() { [UiLanguage.German] = "Token abgelehnt", [UiLanguage.English] = "token rejected" },
        ["entity not found"] = new() { [UiLanguage.German] = "Entität nicht gefunden", [UiLanguage.English] = "entity not found" },
        ["not reachable"] = new() { [UiLanguage.German] = "nicht erreichbar", [UiLanguage.English] = "not reachable" },
        ["unit is not W or kW"] = new() { [UiLanguage.German] = "Einheit ist nicht W oder kW", [UiLanguage.English] = "unit is not W or kW" },
        ["no reading"] = new() { [UiLanguage.German] = "kein Messwert", [UiLanguage.English] = "no reading" },
        ["unexpected answer"] = new() { [UiLanguage.German] = "unerwartete Antwort", [UiLanguage.English] = "unexpected answer" },
        ["The Home Assistant address must start with http:// or https://."] = new() { [UiLanguage.German] = "Die Home-Assistant-Adresse muss mit http:// oder https:// beginnen.", [UiLanguage.English] = "The Home Assistant address must start with http:// or https://." },
        ["not polled yet"] = new() { [UiLanguage.German] = "noch nicht abgefragt", [UiLanguage.English] = "not polled yet" },
        ["warm-up"] = new() { [UiLanguage.German] = "Aufwärmen", [UiLanguage.English] = "warm-up" },
        ["the driver reports no power limits"] = new() { [UiLanguage.German] = "der Treiber meldet keine Power-Limits", [UiLanguage.English] = "the driver reports no power limits" },
        ["the request was too short to measure its energy"] = new() { [UiLanguage.German] = "die Anfrage war zu kurz für eine Energiemessung", [UiLanguage.English] = "the request was too short to measure its energy" },
        ["End reason"] = new() { [UiLanguage.German] = "Endgrund", [UiLanguage.English] = "End reason" },
        ["Select a backend first"] = new() { [UiLanguage.German] = "Bitte zuerst ein Backend markieren", [UiLanguage.English] = "Select a backend first" },
        ["{0} is not supported"] = new() { [UiLanguage.German] = "{0} wird nicht unterstützt", [UiLanguage.English] = "{0} is not supported" },
        ["Ollama and Basalt are supported. An entry of another type from an older configuration delivers no values. Test connection checks the marked row."] = new() { [UiLanguage.German] = "Unterstützt werden Ollama und Basalt. Ein Eintrag anderen Typs aus einer älteren Konfiguration liefert keine Werte. „Verbindung testen“ prüft die markierte Zeile.", [UiLanguage.English] = "Ollama and Basalt are supported. An entry of another type from an older configuration delivers no values. Test connection checks the marked row." },
        ["Aborts the running benchmark. Samples collected until then are kept and marked as aborted."] = new() { [UiLanguage.German] = "Bricht die laufende Messung ab. Bis dahin gemessene Werte bleiben erhalten und werden als abgebrochen markiert.", [UiLanguage.English] = "Aborts the running benchmark. Samples collected until then are kept and marked as aborted." },
        ["Endpoint, intervals, language, theme, tray, autostart, energy and filters"] = new() { [UiLanguage.German] = "Endpunkt, Intervalle, Sprache, Farbschema, Tray, Autostart, Energie und Filter", [UiLanguage.English] = "Endpoint, intervals, language, theme, tray, autostart, energy and filters" },
        ["Export the persisted energy history as UTF-8 CSV (comma separated)"] = new() { [UiLanguage.German] = "Gespeicherte Energiehistorie als UTF-8-CSV exportieren (Komma als Trennzeichen)", [UiLanguage.English] = "Export the persisted energy history as UTF-8 CSV (comma separated)" },
        ["Export the persisted energy history as UTF-8 CSV (semicolon separated)"] = new() { [UiLanguage.German] = "Gespeicherte Energiehistorie als UTF-8-CSV exportieren (Semikolon als Trennzeichen)", [UiLanguage.English] = "Export the persisted energy history as UTF-8 CSV (semicolon separated)" },
        ["Exports the persisted benchmark runs (%APPDATA%\\LLM-Pilot\\benchmarks.json) as UTF-8 CSV, same separator convention as the energy export."] = new() { [UiLanguage.German] = "Exportiert die gespeicherten Benchmarks (%APPDATA%\\LLM-Pilot\\benchmarks.json) als UTF-8-CSV.", [UiLanguage.English] = "Exports the persisted benchmark runs (%APPDATA%\\LLM-Pilot\\benchmarks.json) as UTF-8 CSV, same separator convention as the energy export." },
        ["Measures speed and energy of the first model named here at 100, 90, 80, 70 and 60 % of the default power limit and restores the original limit. Needs administrator rights."] = new() { [UiLanguage.German] = "Misst Tempo und Energie des ersten hier genannten Modells bei 100, 90, 80, 70 und 60 % des Standard-Power-Limits und stellt das ursprüngliche Limit wieder her. Braucht Administratorrechte.", [UiLanguage.English] = "Measures speed and energy of the first model named here at 100, 90, 80, 70 and 60 % of the default power limit and restores the original limit. Needs administrator rights." },
        ["Model used for the probe request (leave empty for the default)"] = new() { [UiLanguage.German] = "Modell für die Testanfrage (leer = geladenes Modell)", [UiLanguage.English] = "Model used for the probe request (leave empty for the default)" },
        ["Models to compare, comma separated. Models that did not run under the same conditions are marked 'not comparable' and are not compared directly."] = new() { [UiLanguage.German] = "Zu vergleichende Modelle, durch Komma getrennt. Modelle, die nicht unter gleichen Bedingungen liefen, werden als „nicht vergleichbar“ markiert und nicht direkt verglichen.", [UiLanguage.English] = "Models to compare, comma separated. Models that did not run under the same conditions are marked 'not comparable' and are not compared directly." },
        ["Per model: sample size, p50/p95 for total duration and TTFT, generation tokens/s, tokens/s per GiB free VRAM, energy and cost. Models marked 'not comparable' are listed separately and never compared directly."] = new() { [UiLanguage.German] = "Je Modell: Stichprobe, p50/p95 für Gesamtdauer und TTFT, Tokens/s, Tokens/s pro GiB freiem VRAM, Energie und Kosten. Nicht vergleichbare Modelle stehen getrennt.", [UiLanguage.English] = "Per model: sample size, p50/p95 for total duration and TTFT, generation tokens/s, tokens/s per GiB free VRAM, energy and cost. Models marked 'not comparable' are listed separately and never compared directly." },
        ["Persisted own-request samples (%APPDATA%\\LLM-Pilot\\inference-samples.json): sample size, retention limit, p50/p95 for request duration and generation tokens/s, cold and warm kept apart."] = new() { [UiLanguage.German] = "Gespeicherte eigene Anfragen (%APPDATA%\\LLM-Pilot\\inference-samples.json): Stichprobe, Aufbewahrung, p50/p95 für Dauer und Tokens/s, kalt und warm getrennt.", [UiLanguage.English] = "Persisted own-request samples (%APPDATA%\\LLM-Pilot\\inference-samples.json): sample size, retention limit, p50/p95 for request duration and generation tokens/s, cold and warm kept apart." },
        ["Run one non-streaming probe request. Non-streaming calls have no time to first token, so TTFT stays n/a."] = new() { [UiLanguage.German] = "Startet eine Testanfrage ohne Streaming. Dabei gibt es keine Zeit bis zum ersten Token, TTFT bleibt n/a.", [UiLanguage.English] = "Run one non-streaming probe request. Non-streaming calls have no time to first token, so TTFT stays n/a." },
        ["Run one streaming probe request (stream:true) to measure the time to the first content chunk (TTFT). Only triggered by an explicit click."] = new() { [UiLanguage.German] = "Startet eine Testanfrage mit Streaming und misst die Zeit bis zum ersten Token (TTFT). Läuft nur auf Klick.", [UiLanguage.English] = "Run one streaming probe request (stream:true) to measure the time to the first content chunk (TTFT). Only triggered by an explicit click." },
        ["Runs the fixed prompt set against the models named below (comma separated) with fixed parameters. Only an explicit click starts a benchmark; nothing runs at start-up or in the background."] = new() { [UiLanguage.German] = "Lässt feste Prompts mit festen Parametern gegen die unten genannten Modelle laufen (durch Komma getrennt). Startet nur auf Klick.", [UiLanguage.English] = "Runs the fixed prompt set against the models named below (comma separated) with fixed parameters. Only an explicit click starts a benchmark; nothing runs at start-up or in the background." },
        ["Runtime diagnostics: confirmed state, suspected cause or not determineable (N)"] = new() { [UiLanguage.German] = "Laufzeitdiagnose: bestätigt, vermutete Ursache oder nicht ermittelbar (N)", [UiLanguage.English] = "Runtime diagnostics: confirmed state, suspected cause or not determineable (N)" },
        // The caveats of a benchmark are stored in German.
        ["Parameter-Weichendurchgang: nicht unter gleichen Bedingungen (anderer Parameter-Fingerprint)."] = new() { [UiLanguage.German] = "Parameter-Weichendurchgang: nicht unter gleichen Bedingungen (anderer Parameter-Fingerprint).", [UiLanguage.English] = "Not run under the same conditions (different parameters)." },
        ["Fremde GPU-Last beobachtet - Werte nicht unter gleichen Bedingungen."] = new() { [UiLanguage.German] = "Fremde GPU-Last beobachtet - Werte nicht unter gleichen Bedingungen.", [UiLanguage.English] = "Other programs used the GPU, so the conditions were not the same." },
        ["Keine gemessene Stichprobe (n=0)."] = new() { [UiLanguage.German] = "Keine gemessene Stichprobe (n=0).", [UiLanguage.English] = "No measured request (n=0)." },
        ["Freier VRAM nicht messbar - tokens/s pro GiB ist n/a."] = new() { [UiLanguage.German] = "Freier VRAM nicht messbar - tokens/s pro GiB ist n/a.", [UiLanguage.English] = "Free VRAM not measurable, so tokens/s per GiB is n/a." },
    };

    public static UiLanguage Current { get; private set; } = UiLanguage.English;

    public static string Get(string key) =>
        Table.TryGetValue(key, out var byLang) && byLang.TryGetValue(Current, out var value) ? value : key;

    /// <summary>All known source texts.</summary>
    public static IEnumerable<string> Keys => Table.Keys;

    /// <summary>Text with placeholders; numbers follow the UI language.</summary>
    public static string Get(string key, params object?[] values)
        => string.Format(LLM_Pilot.Core.Formatting.Format.Culture, Get(key), values);

    /// <summary>
    /// Translates a message of the core library. Details behind a colon ("no reading: unavailable") stay as they are.
    /// </summary>
    public static string Message(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var colon = text.IndexOf(": ", StringComparison.Ordinal);
        return IsKnown(text) || colon < 0 ? Get(text) : Get(text[..colon]) + text[colon..];
    }

    public static bool IsKnown(string key) => Table.ContainsKey(key);

    public static string LangName() => Current == UiLanguage.German ? "Deutsch" : "English";

    public static string Parse(string? configured)
    {
        var target = string.Equals(configured, "de", StringComparison.OrdinalIgnoreCase) ? UiLanguage.German : UiLanguage.English;
        Set(target);
        return target == UiLanguage.German ? "de" : "en";
    }

    /// <summary>
    /// ST01: switching the UI language also switches the culture used by every rendered number, so
    /// the language and the number format have a single source.
    /// </summary>
    public static void Set(UiLanguage language)
    {
        Current = language;
        LLM_Pilot.Core.Formatting.Format.SetLanguage(language == UiLanguage.German ? "de" : "en");
        LLM_Pilot.Core.Formatting.Format.OffText = () => language == UiLanguage.German ? "aus" : "off";
    }

    /// <summary>
    /// Key and last shown text per element and property. After the first translation the element no longer holds
    /// its English source text, so without this a switch from German back to English would find nothing.
    /// </summary>
    private static readonly ConditionalWeakTable<object, Dictionary<string, (string Key, string Shown)>> Applied = new();

    /// <summary>Text for the current language, or null when there is nothing to change.</summary>
    public static string? Retranslate(object element, string slot, object? current)
    {
        if (current is not string text) return null;
        var slots = Applied.GetOrCreateValue(element);
        string key;
        if (slots.TryGetValue(slot, out var known) && known.Shown == text) key = known.Key;
        else if (Table.ContainsKey(text)) key = text;
        else return null;
        var translated = Get(key);
        slots[slot] = (key, translated);
        return translated == text ? null : translated; // an assignment would needlessly replace a binding
    }

    /// <summary>
    /// Ersetzt bekannte statische Texte im sichtbaren Baum (GroupBox-Header, Button-Inhalt). Der Baum entsteht
    /// erst mit dem Layout, deshalb ab <see cref="FrameworkElement.Loaded"/> aufrufen, nicht im Konstruktor.
    /// </summary>
    public static void Apply(DependencyObject root)
    {
        foreach (var element in Enumerate(root))
        {
            if (element is FrameworkElement { ToolTip: string } tipped && Retranslate(tipped, "ToolTip", tipped.ToolTip) is string tip)
                tipped.ToolTip = tip;
            switch (element)
            {
                case GroupBox box:
                    if (Retranslate(box, "Header", box.Header) is string header) box.Header = header;
                    break;
                // ST01: Button and CheckBox captions come from the XAML.
                case System.Windows.Controls.Primitives.ButtonBase button:
                    if (Retranslate(button, "Content", button.Content) is string caption) button.Content = caption;
                    break;
                // UX01: section titles are plain TextBlocks. The ones a ContentPresenter creates follow their owner.
                case System.Windows.Controls.TextBlock { TemplatedParent: not ContentPresenter } text:
                    // Keeps the binding of a KPI tile; a plain assignment would freeze the tile at this text.
                    if (Retranslate(text, "Text", text.Text) is string shown)
                        text.SetCurrentValue(System.Windows.Controls.TextBlock.TextProperty, shown);
                    break;
                // ST01: DataGrid columns are not visual children, they are reachable only through the grid's
                // Columns collection.
                case System.Windows.Controls.DataGrid grid:
                    foreach (var column in grid.Columns)
                        if (Retranslate(column, "Header", column.Header) is string columnHeader) column.Header = columnHeader;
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
