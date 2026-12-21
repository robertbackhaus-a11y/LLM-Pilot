# Aufgabenplanungsprompt – LLM-PILOT v1.0.0 „Konsolidierung & Stabilisierung“

> **Status: GEPLANT, NICHT BEENDET.** Die Aufgaben ST01–ST04 sind noch nicht umgesetzt.
> Abnahmekriterien stehen in Abschnitt 5; erst wenn dort alles erfüllt ist, wird diese Datei auf
> „ABGESCHLOSSEN“ gesetzt, `ROADMAP.md` nachgezogen und der CHANGELOG-Eintrag ergänzt.

> Verwendung: Diesen Prompt als einzige Anweisung an einen Coding-Agenten übergeben.
> Grundlage: `ROADMAP.md` (Abschnitt v1.0.0, IDs ST01–ST04), `docs/DATA-SOURCES.md`,
> `docs/PERFORMANCE.md`, abgeschlossener Stand v0.9.2.

> **Ist-Zustand, verifiziert am Repo (Commit `9254b40`, Version 0.9.2).**
> - Versionsstand steht an drei Stellen: `src\LLM-Pilot\LLM-Pilot.csproj` (`<Version>0.9.2</Version>`),
>   `src\LLM-Pilot.Core\LLM-Pilot.Core.csproj` (`<Version>0.9.2</Version>`),
>   `installer\LLM-Pilot.iss` (`#define MyAppVersion "0.9.2"`).
> - Die Diagnose-Schicht existiert in `src\LLM-Pilot.Core\Diagnostics\` (`DiagnosticEngine`,
>   `DiagnosticRules`, `RuntimeDiagnosticRules`, `DiagnosticModels`, `DiagnosticHistoryStore`,
>   `BackendDiagnosticScope`) und ist in `MainWindow.xaml.cs` bereits verdrahtet.
> - `ROADMAP.md` kennzeichnet DG04 und DG05 als „Core only – not wired into the UI yet“.
> - Offene Carry-over-Punkte (unscheduled): HW04 Throttling-Gründe, HW05 PCIe, HW06 Prozessspeicher,
>   Paging (`TotalPageFile`/`AvailPageFile` nicht in `CpuRamSnapshot` gemappt), RT01 Modell-Lebenszyklus,
>   RT02 Backend-Verfügbarkeits-Historie, MB02 LM Studio (kein Server live geprüft), MB04 llama.cpp,
>   Aggregation über Backends hinweg.
>
> **Diese Aufgabe ist bewusst KEINE Funktionsausbaustufe.** v1.0.0 konsolidiert, misst und stabilisiert
> das Vorhandene. Neue Datenquellen werden nur nachgerüstet, wenn ein Carry-over-Punkt ohne neuen
> Treiber, ohne neuen Dienst und ohne Eingriff in die bestehende KI-Infrastruktur lösbar ist – und dann
> ehrlich als [EVAL] mit Nachweis geführt, nicht als Zusage.

---

## 1. Rolle und Auftrag

Du arbeitest an **LLM-PILOT**, einer nativen Windows-WPF-Anwendung (.NET 10, WinExe, kein Konsolenfenster)
für Monitoring, Performance-Analyse und Ressourcenmanagement lokaler KI-Infrastruktur.
Arbeitsverzeichnis: `C:\tools\src\LLM-Pilot`.

Auftrag: **Plane und setze die Zielversion v1.0.0 „Konsolidierung & Stabilisierung“ um** und arbeite sie
in der Reihenfolge von Abschnitt 4 ab. Liefere am Ende eine gebaute, getestete Version mit Release-
Artefakten und finalisierten Dokumenten.

Ziel der Version: **Eine stabile, ressourceneffiziente Windows-Anwendung.** Die Funktionsfläche ist
friedlich; jede Änderung muss nachweisbar weniger Ressourcen, weniger Fehlerzustände oder weniger
Verwirrung im UI erzeugen. Was nicht messbar besser ist, wird nicht geändert.

## 2. Verbindliche Rahmenbedingungen

- Native WPF-Architektur beibehalten; kein neues UI-Framework, keine externe Plot-/Reporting-Bibliothek,
  keine Datenbank, kein Webserver/Reverse-Proxy, kein zusätzlicher Hintergrunddienst, kein verpflichtender Treiber.
- Persistenz ausschließlich als lokale JSON-Datei(en) unter `%APPDATA%\LLM-Pilot`, konsistent zu
  `ConfigStore`, `EnergyHistoryStore`, `InferenceSampleStore`, `BenchmarkStore`, `MetricsHistory`,
  `DiagnosticHistoryStore`.
- **Abwärtskompatibilität ist bindend und ist hier das Herzstück von v1.0.0:** eine Config aus v0.9.x
  (inkl. v0.8.0-Backend-Migration) muss ohne Datenverlust und ohne Exception lesbar sein; unbekannte Felder
  werden erhalten oder igniniert; ein Downgrade auf v0.9.2 darf nicht dazu führen, dass die Anwendung startet,
  aber Daten verwirft.
- Datenqualitätsregeln aus `docs/DATA-SOURCES.md` sind für **jede** Aufgabe bindend: fehlende Messwerte als
  `n/a` (nie als `0`); gemessene, berechnete und abgeleitete Werte unterscheiden; GPU-Leistung nie als
  Systemleistung; TCP-Verbindungen nie als aktive Inferenzen; eigene Test-Inferenzen getrennt von fremdem
  Client-Verkehr; unbeobachtete Zeiträume nie als Messhistorie; vermutete Ursachen nie als bestätigte Diagnose.
- **Keine neuen Funktionen, die nicht messbar sind.** Jede Änderung an Poll-Intervallen, Caching oder
  Historien-Retention wird mit einer Vorher-/Nachher-Messung dokumentiert (Abschnitt 5, ST02).
- **Keine automatischen Korrekturmaßnahmen:** keine Modell-Entladung, kein Backend-Wechsel, kein
  Power-Limit-/Clock-Eingriff.
- Bereits implementierte Funktionen werden wiederverwendet, nicht neu entwickelt: `IBackendClient`,
  `OllamaBackend`, `BackendFactory`, `BackendMonitor`, `BackendErrors`, `ConnectionMonitor`, `InferenceTracker`,
  `InferenceSampleStore`, `PerformanceStats`, `ContextUsage`, `BenchmarkRunner`, `EnergyMonitor`,
  `EnergyHistoryStore`, `EnergyCsvExporter`, `MetricsHistory`, `HistoryBuffer`, `DiagnosticEngine`,
  `DiagnosticRules`, `DiagnosticHistoryStore`, `DiagnosticCsvExporter`, `KpiTile`, `LineChart`, `Strings.cs`.
- UI-Sprachen (de/en) vollständig; alle neuen Labels, Tooltips und Diagnosätze in `Strings.cs` pflegen.
- Bestehende Tests müssen grün bleiben (`dotnet test`); geändertes Verhalten erhält Tests.
- Kein leerer Navigationsbereich für noch nicht implementierte Funktionen.

## 3. Zu bearbeitende Aufgaben (aus ROADMAP.md, IDs sind verbindlich)

| ID | Aufgabe | Marker | Abhängig von (Ist-Zustand) |
|---|---|---|---|
| ST01 | UI/UX-Konsolidierung | [IMPL] | v0.9.2 (vorhanden) |
| ST02 | Ressourceneffizienz | [IMPL] | ST01, `docs/PERFORMANCE.md` |
| ST03 | Windows-Integration | [IMPL] | ST02 |
| ST04 | Dokumentation & Release | [IMPL] | ST01–ST03 |

**Carry-over-Prüfpunkte (kein Zusatzauftrag, aber zu entscheiden und zu dokumentieren):** HW04, HW05, HW06,
Paging-Mapping, RT01, RT02, MB02 (LM Studio), MB04 (llama.cpp), Aggregation über Backends hinweg.
Für jeden dieser Punkte ist das Ergebnis genau einer von drei Einträgen: *in v1.0.0 gelöst (mit Nachweis)*,
*bewusst nicht gelöst (mit Begründung)* oder *nach v1.0.0 verschoben (mit konkretem Voraussetzungstext)*.

## 4. Geordnete Arbeitsreihenfolge

Bearbeite die Schritte strikt in dieser Reihenfolge. Melde nach jedem Schritt, was geändert wurde und
welcher Check gelaufen ist.

1. **Ausgangslage erfassen** – lies `src\LLM-Pilot\MainWindow.xaml(.cs)`, `SettingsWindow.xaml(.cs)`,
   `Strings.cs`, `Controls\*`, `Themes\*`, `src\LLM-Pilot.Core\Config\ConfigStore.cs`,
   `Models\AppConfig.cs`, `Hardware\*`, `Metrics\*`, `Diagnostics\*`, `Backends\*` sowie die Tests in
   `tests\LLM-Pilot.Tests`. Notiere in `docs\ANALYSIS.md` einen Abschnitt „v1.0.0 Ausgangslage“:
   vorhandene Navigationsbereiche, duplicates KPIs, inkonsistente Einheiten/Formatierung, fehlende EN-Strings,
   und die Ist-Kosten (CPU/RAM/VRAM der Anwendung im Leerlauf und unter Last).
2. **Baseline messen, bevor etwas geändert wird** – dokumentiere in `docs\PERFORMANCE.md` einen Abschnitt
   „v1.0.0 Baseline“: CPU-Zeit, private Bytes und GPU-Speicher der Anwendung im Ruhezustand, nach 10 min
   sichtbarem Fenster, nach 10 min minimiert im Tray, sowie Anzahl der Backend-/NVML-/WMI-Abfragen pro Minute.
   Ohne diese Zahl ist ST02 nicht bewertbar und darf nicht behauptet werden, etwas verbessert zu haben.
3. **ST01 – UI/UX-Konsolidierung** – einheitliche Navigation und Präsentation über alle Bereiche
   (Overview, Backends, Analytics, Energy & Costs, Diagnostics, Settings): gleiche Abschnittsüberschriften,
   gleiche Karten-/Stil-Ressourcen (kein `StaticResource`-Fehlertyp wie in Commit `a3bef7d`), konsistente
   Einheiten und Zahlenformate (Trennzeichen, Nachkommastellen, °C, W, %, tokens/s) an **einer** Stelle
   definiert und von dort verwendet, vollständige DE/EN-Lokalisierung ohne hartkodierte Texte, sinnvolle
   Defaults für eine Erstinstallation. Kein neues Navigationskonzept, nur Konsolidierung des Vorhandenen.
4. **ST01 – Diagnostics-Sichtbarkeit abschließen** – DG04/DG05 sind laut `ROADMAP.md` nur in Core vorhanden.
   Entscheide und dokumentiere: entweder werden die Befunde in den bestehenden Bereich „Diagnostics“
   gerendert (je Backend getrennt, keine Vermischung) oder der Bereich bleibt bewusst kompakt – in beiden
   Fällen muss `ROADMAP.md` danach den echten Stand zeigen, nicht „Core only“.
5. **ST02 – Ressourceneffizienz** – Poll-Intervalle und Hintergrundaktivität optimieren: keine unnötigen
   Abfragen im minimierten Zustand (Tray), Abfragen bündeln statt vervielfachen, Hardware-Telemetry bleibt
   einmal global erhoben und wird nicht pro Backend dupliziert, Historien sind retention-begrenzt
   (`HistoryBuffer`, `MetricsHistory`, `EnergyHistoryStore`, `InferenceSampleStore`, `BenchmarkStore`,
   `DiagnosticHistoryStore`), Timer laufen nur bei sichtbarem Fenster bzw. mit reduziertem Takt im Tray.
   Jede Änderung mit Messung gegen die Baseline aus Schritt 2; Verschlechterungen werden zurückgenommen
   und begründet.
6. **ST03 – Windows-Integration** – Tray, Einzelinstanz, Autostart end-to-end prüfen (Start, Neustart,
   Abmeldung, Anmelden), Installer- und Portable-Paket bauen, Upgrade behält die vorhandene Config
   (Backends, Energiepreise, Overview-Slots, Theme, Sprache) nachweislich bei. Der in v0.9.2 behobene
   Fehler „Setup startet die Anwendung mehrfach“ wird mit einem Regressionstest/Check gegen die
   `[Run]`-Sektion in `installer\LLM-Pilot.iss` abgesichert, damit er nicht zurückkehrt.
7. **Carry-over-Entscheidungen dokumentieren** – pro Prüfpunkt aus Abschnitt 3: Entscheidung, Nachweis
   (Datei, Feld, Zeile) oder Begründung. Nichts wird als gelöst geführt, ohne Nachweis.
8. **ST04 – Dokumentation & Release** – siehe Abschnitt 5.

## 5. Abnahme- und Verifikationskriterien

- `dotnet build LLM-Pilot.sln -c Release` läuft ohne Fehler durch.
- `dotnet test` ist vollständig grün; bestehende Tests unverändert bestanden. Neue Tests mindestens für:
  Migration einer v0.9.x-Config ohne Datenverlust (inkl. v0.8.0-Herkunft), unbekannte Felder ohne Exception,
  Zahlenformat-/Einheitenformatierung (de vs. en, null/NaN → `n/a` nie `0`), Retention der Historien
  (Grenze erreicht, älteste Einträge fallen raus, Lücken werden nicht interpoliert), Einzelinstanz-/Tray-Logik
  wo testbar, Diagnose-Kennzeichnung bestätigt/vermutet/**N** unverändert korrekt.
- **ST02 ist nur bestanden, wenn die Messung in `docs\PERFORMANCE.md` belegt ist:** CPU-Zeit, private Bytes
  und VRAM der Anwendung nach der Änderung ≤ Baseline, und die Abfragen pro Minute sind nachweislich nicht
  gestiegen. Fehlt die Messung, gilt ST02 als offen.
- Manuell geprüft und dokumentiert: alle Navigationsbereiche sehen gleich aus, jedes Feld zeigt einen Wert
  oder einen Begründungstext (nie einen stillen Leerstring), DE und EN sind vollständig, ein Upgrade über
  die vorhandene Config hinweg verändert keine Einstellungen, das Setup startet die Anwendung genau einmal.
- `docs\DATA-SOURCES.md` um die unter ST01–ST03 geänderten Quellen/Grenzen ergänzt; nicht stützbare Werte
  bleiben als **N** mit Nachweis geführt.
- `docs\ANALYSIS.md` um „v1.0.0 Ausgangslage“, die Carry-over-Entscheidungstabelle und die Messwerte ergänzt.
- `docs\PERFORMANCE.md` um die Baseline- und die Nachher-Messung ergänzt.
- `ROADMAP.md`: ST01–ST04 als abgeschlossen gekennzeichnet, Carry-over-Punkte mit Entscheidung gepflegt.
- `CHANGELOG.md` erhält einen v1.0.0-Eintrag; `README.md` erhält Screenshots und die Liste der unterstützten
  Backends/Metriken mit den technisch offenen Grenzen im Klartext.
- Versionsstand an allen drei Stellen gesetzt: `src\LLM-Pilot\LLM-Pilot.csproj`,
  `src\LLM-Pilot.Core\LLM-Pilot.Core.csproj`, `installer\LLM-Pilot.iss`.
- Release-Artefakte erzeugt (portable ZIP + Inno-Setup-Installer) und benannt wie in v0.9.x.

## 6. Berichtspflicht und Definition of Done

Melde nach jedem Arbeitsschritt: geänderte Dateien, laufender Check und Ergebnis. Beende die Arbeit erst,
wenn (a) Build und Tests grün sind, (b) die ST02-Messung vorliegt, (c) alle Carry-over-Punkte eine
 dokumentierte Entscheidung haben und (d) `ROADMAP.md`, `CHANGELOG.md`, `README.md` und die
 Versionszeichen auf v1.0.0 stehen. Nicht Umgesetztes wird als offen geführt – nicht als erledigt.

**Nicht in v1.0.0:** neue Backend-Typen, KI-basierte Diagnose, automatische Korrekturmaßnahmen,
neue Pflichtdienste oder Treiber, Umbau der Architektur.
