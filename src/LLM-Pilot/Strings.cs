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
        ["Client connections (Windows TCP table)"] = new() { [UiLanguage.German] = new("Client-Verbindungen (Windows-TCP-Tabelle)"), [UiLanguage.English] = "Client connections (Windows TCP table)" },
        ["Live history"] = new() { [UiLanguage.German] = new("Live-Verlauf"), [UiLanguage.English] = "Live history" },
        ["Inference (requests triggered by LLM-PILOT only)"] = new() { [UiLanguage.German] = new("Inferenz (nur Anfragen von LLM-PILOT)"), [UiLanguage.English] = "Inference (requests triggered by LLM-PILOT only)" },
        ["Energy (GPU telemetry only)"] = new() { [UiLanguage.German] = new("Energie (nur GPU-Telemetrie)"), [UiLanguage.English] = "Energy (GPU telemetry only)" },
        ["Hardware"] = new() { [UiLanguage.German] = new("Hardware"), [UiLanguage.English] = "Hardware" },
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
                case Button button when button.Content is string buttonText:
                    if (Table.ContainsKey(buttonText)) button.Content = Get(buttonText);
                    break;
            }
        }
    }

    private static IEnumerable<DependencyObject> Enumerate(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Pop() is { } node)
        {
            yield return node;
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++) stack.Push(VisualTreeHelper.GetChild(node, i));
        }
    }
}
