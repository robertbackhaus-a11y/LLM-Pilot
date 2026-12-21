# ST01 – UI/UX-Konsolidierung: Aufnahme und Abweichungen

Stand: v0.9.2, Branch `main`, HEAD `9254b40`. Diese Datei dokumentiert den Ist-Zustand der Aufnahme
(Audit) für ST01: einheitliche Navigation und Präsentation über alle Bereiche. Es ist bewusst **kein**
neues Navigationskonzept eingeführt; nur der vorhandene Stand wird beschrieben und die Abweichungen
gegenüber dem ST01-Ziel werden benannt.

Geprüfte Quellen: `src/LLM-Pilot/MainWindow.xaml`, `src/LLM-Pilot/SettingsWindow.xaml(.cs)`,
`src/LLM-Pilot/Themes/Dark.xaml`, `src/LLM-Pilot/Themes/Light.xaml`, `src/LLM-Pilot/Strings.cs`,
`src/LLM-Pilot/DashboardModels.cs` (Helfer `Fmt`), `src/LLM-Pilot.Core/Metrics/MetricsHistory.cs`,
`src/LLM-Pilot.Core/Models/AppConfig.cs`, `src/LLM-Pilot.Core/Metrics/EnergyMonitor.cs`,
`tests/LLM-Pilot.Tests/AnalyticsNavigationStringsTests.cs`.

Legende: **A** = Abweichung vom ST01-Ziel, offen · **O** = Ziel erfüllt, keine Abweichung.

---

## 1. Navigation

| Nr. | Befund | Status |
|-----|--------|--------|
| N1 | Die Zielbereiche umfassen **Overview, Backends, Analytics, Energy & Costs, Diagnostics, Settings**. Im Code existiert nur ein Teil davon als eigener Navigationsbereich: `MainWindow.xaml` enthält die Buttons `Overview`, `Energy & Costs`, `Diagnostics`, `Analytics`, `Settings` (Zeilen 53–66) plus einen `Back`-Button (Zeile 331). Alle sechs Zielbereiche haben einen Navigationseintrag: Zeile 64 ist `<Button x:Name="OllamaButton" Content="Backends" Click="OllamaView_Click"/>` und führt auf `DashboardView.Ollama` (Enum `MainWindow.xaml.cs:955`: `Overview, Energy, Analytics, Diagnostics, Ollama`). Backend-Verwaltung gibt es zusätzlich als `GroupBox` „Configured backends" in `SettingsWindow.xaml` untergebracht. | **A** – Abweichung: der Zielbereich „Backends" hat einen Navigationseintrag, ist aber in Name, Handler und Überschrift nicht einheitlich benannt (`OllamaButton`/`OllamaView_Click`/`DashboardView.Ollama` vs. `Content="Backends"`), und der Reihenfolge-Kommentar in Zeile 50 nennt nur vier Bereiche. |
| N2 | Die Navigation ist eine Button-Leiste in `MainWindow.xaml` mit `Click`-Handlern (`OverviewView_Click`, `EnergyView_Click`, `AnalyticsView_Click`, `DiagnosticsView_Click`, `Settings_Click`). Es gibt kein zentrales Navigationsmodell (kein ViewModel, keine Liste von Bereichen) – Reihenfolge und Sichtbarkeit werden je Handler gepflegt. | **A** – konsistent nur durch Konvention, nicht durch eine gemeinsame Quelle. |
| N3 | Die deutsche Reihenfolge der Buttons ist bewusst festgelegt (`Strings.cs`, Kommentar zu IA01: „Übersicht -> Energie & Kosten -> Analyse -> Ollama"), die Tooltips werden übersetzt. | **O** |

---

## 2. Abschnittsüberschriften und Karten-/Stil-Ressourcen

| Nr. | Befund | Status |
|-----|--------|--------|
| S1 | `StaticResource`-Fehlertyp wie in Commit `a3bef7d`: **keine** undefinierten Referenzen mehr. Commit `a3bef7d` („Fix startup crash: MainWindow.xaml Diagnostics header referenced undefined StaticResource CardHeaderStyle (use SectionTitleStyle)“) hat genau eine Zeile geändert. Abgleich über alle XAML-Dateien: 21 definierte `x:Key`-Werte, alle referenzierten `StaticResource`/`DynamicResource`-Schlüssel sind definiert (Liste der referenzierten: `BackendKindItems, CardGap, CardGapTight, CardStyle, DataGridStyle, ModelNameCellStyle, PrimaryButtonStyle, SectionTitleStyle` / `BorderBrush, ForegroundBrush, HoverBrush, MutedBrush, PanelBrush, WindowBackground`). | **O** – kein Fehlertyp mehr vorhanden. |
| S2 | Abschnittsüberschriften: `MainWindow.xaml` verwendet **7** `TextBlock` mit `Style="{StaticResource SectionTitleStyle}"` (Zeilen 80, 127, 182, 211, 252, 329, 382). `SettingsWindow.xaml` verwendet dagegen **6 `GroupBox`-Rahmen** und **kein** `SectionTitleStyle`. Die Präsentation ist damit zwischen Hauptfenster und Einstellungen unterschiedlich. | **A** – zwei Mechanismen für dieselbe Aufgabe. |
| S3 | `Strings.Apply` übersetzt `GroupBox.Header` **und** `TextBlock.Text`; beide Pfade koexistieren, weil S2 offen ist. | **A** – Folge von S2. |
| S4 | Ressourcendefinitionen: `Dark.xaml` und `Light.xaml` besitzen **identische Schlüsselmenge** (19 gemeinsame Schlüssel + `BackendKindItems`/`ModelNameCellStyle` viewspezifisch). Zwei Schlüssel sind in beiden Themes definiert, aber nirgends referenziert: **`OkBrush`, `WarnBrush`** (tote Ressourcen). | **A** – ungenutzte Ressourcen; Status-/Warnfarben der Karten werden stattdessen inline gesetzt. |
| S5 | `BackendKindItems` ist nur in `SettingsWindow.xaml` definiert, `ModelNameCellStyle` nur in `MainWindow.xaml` – Stilressourcen sind nicht vollständig in den Themes gebündelt. | **A** – geringe Inkonsistenz im Ressourcenort. |

---

## 3. Einheiten und Zahlenformate

Der ST01-Ziel verlangt, Einheiten und Zahlenformate an **einer** Stelle zu definieren. Es gibt einen
Helfer `Fmt` (`src/LLM-Pilot/DashboardModels.cs:195`), der aber **nicht** die einzige Stelle ist.

| Nr. | Befund | Status |
|-----|--------|--------|
| F1 | `Fmt` liefert: `Bytes` (`0.0 GiB` / `0 MiB`), `Count` (`N0`), `Rate` (`0.0%`), `Pct` (`0.1 %`), `Watts` (`0.0 W`), `Temp` (`0 C`), `Mhz` (`N0 MHz`), `Tps` (`0.#`, InvariantCulture), `Ms` (`0.#`, InvariantCulture), `Duration`. | **A** – Helfer existiert, wird aber umgangen. |
| F2 | Umgehung in `MainWindow.xaml.cs`: Zeile 423 und 427 formatieren den Strompreis mit `ToString("0.0000")` **ohne** explizite Kultur (also `CurrentCulture`), Zeile 788 formatiert denselben Betragstyp mit `ToString("0.0000", CultureInfo.InvariantCulture)`. identischer Wert, zwei Kulturwege. | **A** |
| F3 | `SettingsWindow.xaml.cs:47` nutzt `ToString("0.####")` für denselben Preis – eine dritte Nachkommastellenregel. | **A** |
| F4 | In `Fmt` selbst sind die Kulturen nicht einheitlich: `Tps`/`Ms` verwenden `InvariantCulture`, `Bytes`/`Count`/`Rate`/`Pct`/`Watts`/`Temp`/`Mhz` verwenden die CurrentCulture. | **A** |
| F5 | Einheit Temperatur: `Fmt.Temp` gibt `" C"` (ASCII, ohne Grad) aus, `MetricsHistory.cs:71` gibt `"°C"` aus, `LineChart.cs:44` dokumentiert `"°C"` als Achseneinheit. Dieselbe Größe wird unterschiedlich beschriftet. | **A** |
| F6 | Einheit Prozent: `Fmt.Pct` → `0.1 %` (Leerzeichen, 1 Stelle), `Fmt.Rate` → `0.0%` (ohne Leerzeichen, 1 Stelle). | **A** |
| F7 | Einheit Leistung: `Fmt.Watts` → `0.0 W`; `MetricsHistory.cs:72` → `"W"`. Konsistent in der Nachkommastellenfrage nicht genormt (Chart nutzt eigene Achsenlogik). | **A** (gering) |
| F8 | Währung: Währungscodes (`EUR, USD, CHF, GBP, SEK`) sind in `SettingsWindow.xaml.cs:70` hartkodiert; die Anzeige hängt den Code als Text an (`MainWindow.xaml.cs:423/427/788`). Es gibt keine zentrale Währungsformatierung und keine Lokalisierung des Codes. | **A** |
| F9 | Tokens/s: `Fmt.Tps` (1 Nachkommastelle) vs. `PerformanceStats.Describe(..., "t/s")` in `MainWindow.xaml.cs:380` – zwei Formate für dieselbe Einheit in derselben Ansicht. | **A** |

---

## 4. Lokalisierung DE/EN

| Nr. | Befund | Status |
|-----|--------|--------|
| L1 | `Strings.cs` enthält **104** Schlüssel, alle mit DE- und EN-Wert. Von den im Code per `Strings.Get("…")` verwendeten Schlüsseln sind **15 nicht in der Tabelle** – sie fallen deshalb immer auf den Schlüssel (=Englisch) zurück: `Background interval must be 500-120000 ms`, `Connection failed`, `Connection ok`, `Currency required`, `Endpoint required`, `Energy history retention must be 0-36500 days`, `Power limit`, `Price must be a non-negative number`, `Settings saved`, `Temperature`, `Testing connection...`, `Update interval must be 250-60000 ms`, `context basis: n/a - Ollama delivered no context[] for this request`, `context basis: measured context[] tokens vs. configured window`, `context basis: measured context[] tokens, window unknown (model not loaded)`. | **A** – unvollständige DE-Lokalisierung. |
| L2 | `MainWindow.xaml`: 75 verschiedene Literaltexte, davon sind 30 in der Tabelle, **45 nicht lokalisiert** (u. a. `Abort`, `Refresh`, `Export CSV`, `Local`, `Remote`, `Gen t/s`, `Prompt t/s`, `Ctx used`, `Ctx window`, `Quant`, `VRAM`, `Modified`, `Expires`, `Finding`, `Rule`, `Samples`, `Target`, `Total`, `Size`, `Context`, `n/a` sowie mehrere lange Hilfetexte). | **A** |
| L3 | `SettingsWindow.xaml`: 36 verschiedene Literaltexte, davon sind nur 4 in der Tabelle, **32 nicht lokalisiert** (u. a. `Endpoint`, `Save`, `Cancel`, `Name`, `Type`, `Currency`, `Price per kWh`, `Update interval (ms)`, `Background update interval (ms)`, `Energy history retention (days)`, `Start minimized`, `Minimize to tray`, `Windows autostart`, `Colour scheme`, `Appearance`, `Start-up`, `Update intervals`, `Energy`, `Client connections`, `Configured backends`, `Connection filter preset`). | **A** – der gesamte Einstellungsdialog bleibt im DE-UI englisch. |
| L4 | `Strings.Apply` durchläuft den Visual-Baum und übersetzt nur `GroupBox.Header`, `Button.Content`, `Button.ToolTip`, `TextBlock.Text`. **`DataGridColumn.Header`-Literale (29 in `MainWindow.xaml`, 9 in `SettingsWindow.xaml`, Vereinigung 38 distinct, z. B. `Model`, `State`, `Scope`, `Process`, `TTFT`, `Outcome`, `Result`, `Samples`, `Quant`, `Gen t/s`) werden nie übersetzt**, weil sie kein `string`-Header eines übersetzten Typs sind. | **A** – Tabellenspaltenköpfe bleiben englisch. |
| L5 | 68 Tabellenschlüssel werden nie per `Get()` verwendet; sie wirken nur, weil `Strings.Apply` sie aus XAML-Literalen auflöst. Der Schlüssel **ist** gleichzeitig der Quelltext – Schlüsseländerungen breiten sich still über XAML aus. | **A** – fragile Kopplung. |
| L6 | Sprachauswahl: `SettingsWindow.xaml.cs:61` setzt `LanguageBox.ItemsSource = new[] { "en", "de" }` (Codes, keine Anzeigenamen), obwohl `Strings.LangName()` existiert. | **A** (gering) |
| L7 | Testabdeckung: `tests/LLM-Pilot.Tests/AnalyticsNavigationStringsTests.cs` prüft nur Navigations- und Diagnose-Labels (4+4+4+1 Fälle). Keine Prüfung der 15 fehlenden Schlüssel (L1), der 45/32 nicht lokalisierten XAML-Literale (L2/L3) der Spaltenköpfe (L4) oder der Formate (F1–F9). | **A** |

---

## 5. Defaults für eine Erstinstallation

Aus `src/LLM-Pilot.Core/Models/AppConfig.cs` (Initialisierer = wirksame Defaults):

| Feld | Default | Bewertung |
|------|---------|-----------|
| `Language` | `"en"` | **A** – fest, nicht aus der Systemsprache abgeleitet; ein deutscher Erstnutzer startet englisch. |
| `Theme` | `Dark` | O – sinnvoll, identisch in beiden Themes definiert. |
| `UpdateIntervalMs` / `BackgroundUpdateIntervalMs` | `1000` / `5000` | O – im Einstellungsdialog validiert (250–60000 / 500–120000). |
| `PowerPricePerKwh` | `0.35` | **A** – ohne Herkunfts-/Belegangabe im UI; Währung `EUR` ist fest, das Land ist nicht Teil der Konfiguration. |
| `Currency` | `"EUR"` | **A** – fest kodiert, unabhängig von `Language`/Region. |
| `ChartWindowMinutes` | `5` | O |
| `DefaultKeepAliveSeconds` | `300` | O |
| `MinimizeToTray` | `true` | O |
| `EnergyHistoryEnabled` / `EnergyHistoryRetentionDays` | `true` / `365` | O |
| Diagnose-Schwellwerte (`Diagnostic*`) | dokumentiert (90/85/90/90/83 %, 5 min, 30 Samples …) | O – Werte sind in `docs/` dokumentiert. |

---

## 6. Zusammenfassung der offenen Abweichungen (ST01)

1. ~~**N1** – Zielbereich „Backends" ist intern inkonsistent benannt~~ – **behoben (v1.0.0)**: `OllamaButton`→`BackendsButton`, `OllamaView_Click`→`BackendsView_Click`, `DashboardView.Ollama`→`DashboardView.Backends`; der veraltete Reihenfolge-Kommentar in `MainWindow.xaml` nennt jetzt die tatsächliche Reihenfolge. Regressionssicherung: `tests\LLM-Pilot.Tests\NavigationNamingTests.cs` (4 Tests, Textparsen von XAML/Code-Behind). Verifikation: `dotnet build LLM-Pilot.sln -c Release` ohne Fehler, `dotnet test` 261 bestanden / 0 fehlgeschlagen.
2. **N2** – Navigation ohne gemeinsame Quelle (Handler je Bereich, Reihenfolge per Konvention).
3. **S2/S3** – zwei Mechanismen für Abschnittsüberschriften (`SectionTitleStyle` vs. `GroupBox`).
4. **S4/S5** – tote Ressourcen (`OkBrush`, `WarnBrush`), viewspezifische Stilressourcen außerhalb der Themes.
5. **F1–F9** – Zahlenformate und Einheiten an mehreren Stellen definiert; Kultur uneinheitlich;
   `°C` vs. ` C`; `%` mit/ohne Leerzeichen; drei Preis-Formate; zwei t/s-Formate; Währungscode hartkodiert.
6. **L1–L7** – DE/EN-Lokalisierung unvollständig: 15 fehlende Schlüssel, 45 (Hauptfenster) + 32
   (Einstellungen) nicht lokalisierte XAML-Literale, 38 unübersetzte Spaltenköpfe, keine Testabdeckung.
7. **Defaults** – `Language`/`Currency`/Preis sind fest vorgegeben und nicht an Region/Sprache gebunden.

**Keine Abweichung (erfüllt):** S1 – der `StaticResource`-Fehlertyp aus Commit `a3bef7d` ist beseitigt,
alle referenzierten Ressourcenschlüssel sind definiert.

---

## 7. Verifikation dieses Audits

- Ressourcengleichgewicht per Abgleich aller `x:Key`-Definitionen gegen alle `StaticResource`/`DynamicResource`-
  Referenzen über `src/**/*.xaml`: 21 definierte Schlüssel, 0 undefinierte Referenzen.
- Lokalisierungslücken per Abgleich `Strings.Get("…")`-Aufrufe gegen die `Strings.cs`-Tabelle:
  104 Tabellenschlüssel, 51 verwendete, 15 fehlend.
- Nicht lokalisierte XAML-Literale per Abgleich der Attribute `Content`/`Text`/`Header`/`ToolTip`
  gegen die Tabelle: 45 (MainWindow) bzw. 32 (SettingsWindow).
- Spaltenköpfe: 29 `Header=`-Literale in `MainWindow.xaml`, 9 in `SettingsWindow.xaml` (Vereinigung 38 distinct).
- Format-/Einheitenbefunde sind einzeln mit Datei:Zeile belegt (Abschnitt 3).

Nicht geprüft (outside scope dieser Aufnahme): Laufzeitverhalten der Anwendung, Rendering der Themes,
NVML-/WMI-Werte, Installationsartifact.