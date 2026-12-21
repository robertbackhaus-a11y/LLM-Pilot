# Aufgabenplanungsprompt – LLM-PILOT v0.9.0 „Runtime Diagnostics"

> **Status: GEPLANT, NICHT BEENDET.** Die Aufgaben DG01–DG06 sind noch nicht umgesetzt.
> Abnahmekriterien stehen in Abschnitt 5; erst wenn dort alles erfüllt ist, wird diese Datei auf
> „ABGESCHLOSSEN" gesetzt, `ROADMAP.md` nachgezogen und der CHANGELOG-Eintrag ergänzt.

> Verwendung: Diesen Prompt als einzige Anweisung an einen Coding-Agenten übergeben.
> Grundlage: `ROADMAP.md` (Abschnitt v0.9.0, IDs DG01–DG06), `docs/DATA-SOURCES.md`,
> abgeschlossener Stand v0.8.0 (`IBackendClient`, `BackendFactory`/`BackendKinds`, `BackendMonitor`,
> `AppConfig.BackendEndpointConfig`, `ConfigStore.MigrateBackends`, `PerformanceStats.ByBackend`).

> **Wichtige Vorbemerkung zu den Abhängigkeiten.** DG02 verweist auf HW04 (Throttling-Gründe), DG03 auf
> HW05 (PCIe) und HW06 (Prozessspeicher), DG04 auf RT01 (Modell-Lebenszyklus) und DG05 auf RT02
> (Backend-Verfügbarkeits-Historie). **Diese v0.5.0-Aufgaben sind im Repository nicht umgesetzt**
> (Stand: keine NVML-Deklarationen für `ClocksEventReasons`/`GetCurrentClocksThrottleReasons`/
> `PcieThroughput`/`PcieLink*`, keine Prozessspeicher- und keine Verfügbarkeits-/Lebenszyklus-Historie).
> Abschnitt 4 behandelt sie deshalb nicht als fertige Voraussetzung, sondern prüft sie zuerst und
> kennzeichnet jede Diagnose anschließend ehrlich als *gestützt* oder *nicht stützbar* (**N**).

---

## 1. Rolle und Auftrag

Du arbeitest an **LLM-PILOT**, einer nativen Windows-WPF-Anwendung (.NET 10, WinExe, kein Konsolenfenster)
für Monitoring, Performance-Analyse und Ressourcenmanagement lokaler KI-Infrastruktur.
Arbeitsverzeichnis: `C:\tools\src\LLM-Pilot`.

Auftrag: **Plane und setze die Zielversion v0.9.0 „Runtime Diagnostics" um** und arbeite sie in der
Reihenfolge ab, die in Abschnitt 4 vorgegeben ist. Liefere am Ende eine vollständige, gebaute, getestete
Version sowie aktualisierte Dokumente.

Ziel der Version: **Vorhandene Messungen werden zu nachvollziehbaren Betriebsdiagnosen** – deterministische
Regeln, keine KI-Basis-Diagnose, keine automatische Änderung an Backend, Modell oder Hardware.
Diagnosen sind trennscharf als **bestätigter Zustand**, **vermutete Ursache** und **nicht ermittelbar (N)**
gekennzeichnet.

## 2. Verbindliche Rahmenbedingungen

- Native WPF-Architektur beibehalten; kein neues UI-Framework, keine externe Plot-/Reporting-Bibliothek,
  keine Datenbank, kein Webserver/Reverse-Proxy, kein zusätzlicher Hintergrunddienst, kein verpflichtender Treiber.
- Persistenz ausschließlich als lokale Datei(en) unter `%APPDATA%\LLM-Pilot` (JSON), konsistent zu
  `ConfigStore`, `EnergyHistoryStore`, `InferenceSampleStore`, `BenchmarkStore`, `MetricsHistory`/`HistoryBuffer`.
- Abwärtskompatibilität ist bindend: eine bestehende Config-Datei aus v0.8.0 darf nicht ungültig werden
  (Migration statt Datenverlust; unbekannte Felder erhalten/ignorieren ohne Exception).
- Datenqualitätsregeln aus `docs/DATA-SOURCES.md` sind für **jede** Aufgabe bindend:
  fehlende Messwerte als `n/a` (nie als `0`); gemessene, berechnete und abgeleitete Werte unterscheiden;
  GPU-Leistung nie als Systemleistung; TCP-Verbindungen nie als aktive Inferenzen;
  eigene Test-Inferenzen getrennt von fremdem Client-Verkehr; unbeobachtete Zeiträume nie als Messhistorie;
  vermutete Ursachen nie als bestätigte Diagnose.
- **Diagnose-Regeln sind deterministisch, versioniert und nachvollziehbar:** jede Regel hat eine dokumentierte
  Bedingung (Schwellwert, Fensterlänge, Mindeststichprobe), einen Klartext-Befund und eine Kennzeichnung
  (bestätigt / vermutet / N). Keine versteckte Gewichtung, keine „Blackbox-Score" ohne Formel in den Docs.
- **Keine automatischen Korrekturmaßnahmen:** keine Modell-Entladung, kein Backend-Wechsel, kein
  Power-Limit-/Clock-Eingriff, kein keep-alive-Setting wird verändert. Diagnose empfiehlt höchstens, auszuführen wird nichts.
- Hardware-Telemetry wird einmal global erhoben (`HardwareMonitor`, `NvmlGpuBackend`) und nicht pro Backend dupliziert.
- Bereits implementierte Funktionen werden wiederverwendet, nicht neu entwickelt:
  `IBackendClient`, `OllamaBackend`, `BackendFactory`, `BackendMonitor`, `BackendErrors`, `ConnectionMonitor`,
  `InferenceTracker`, `InferenceSampleStore`, `PerformanceStats`, `ContextUsage`, `BenchmarkRunner`,
  `EnergyMonitor`, `EnergyHistoryStore`, `EnergyCsvExporter`, `MetricsHistory`, `HistoryBuffer`,
  `KpiTile`, `LineChart`, `Strings.cs`.
- Kein leerer Navigationsbereich für noch nicht implementierte Funktionen: der Bereich „Diagnostics" wird erst
  sichtbar, wenn mindestens eine Regel tatsächlich liefert; sonst bleibt der Navigationspunkt verborgen und
  der Grund in `docs/ANALYSIS.md` dokumentiert.
- UI-Sprachen (de/en) vollständig; alle neuen Labels, Tooltips und Diagnosätze in `Strings.cs` pflegen.
- Bestehende Tests müssen grün bleiben (`dotnet test`); neue Verhalten erhalten Tests.

## 3. Zu bearbeitende Aufgaben (aus ROADMAP.md, IDs sind verbindlich)

| ID | Aufgabe | Marker | Abhängig von (Ist-Zustand) |
|---|---|---|---|
| DG01 | „Diagnostics"-Navigationsbereich + kompakte Zusammenfassung im Overview | [IMPL] | v0.8.0 (vorhanden) |
| DG02 | GPU-Flaschenhals-Erkennung | [IMPL] | HW04 (**nicht umgesetzt**), DG01 |
| DG03 | System-Ressourcen-Diagnose | [IMPL] | HW05/HW06 (**nicht umgesetzt**), DG01 |
| DG04 | Modell-Lebenszyklus-Diagnose | [IMPL] | RT01 (**nicht umgesetzt**), DG01 |
| DG05 | Backend-Gesundheit | [IMPL] | RT02 (**nicht umgesetzt**), DG01 |
| DG06 | Historische Diagnose | [IMPL] | DG02–DG05 |

## 4. Geordnete Arbeitsreihenfolge

Bearbeite die Schritte strikt in dieser Reihenfolge. Melde nach jedem Schritt, was geändert wurde und
welcher Check gelaufen ist.

1. **Ausgangslage erfassen** – lies `src\LLM-Pilot.Core\Hardware\NvmlGpuBackend.cs`,
   `Hardware\Native\NvmlNative.cs`, `Hardware\HardwareModels.cs`, `Hardware\HardwareMonitor.cs`,
   `Metrics\MetricsHistory.cs`, `Metrics\HistoryBuffer.cs`, `Metrics\PerformanceStats.cs`,
   `Metrics\InferenceTracker.cs`, `Metrics\InferenceSampleStore.cs`, `Metrics\EnergyMonitor.cs`,
   `Backends\BackendModels.cs`, `Backends\BackendMonitor.cs`, `Config\ConfigStore.cs`, `Models\AppConfig.cs`,
   `src\LLM-Pilot\MainWindow.xaml(.cs)`, `Strings.cs`, `docs\DATA-SOURCES.md` und die Tests in
   `tests\LLM-Pilot.Tests`. Notiere in `docs\ANALYSIS.md` einen Abschnitt „v0.9.0 Ausgangslage":
   welche Signale heute überhaupt Zeitverlauf haben (und wo nur Momentaufnahmen existieren) und welche der
   Abhängigkeiten HW04/HW05/HW06/RT01/RT02 fehlen.
2. **Datengrundlage ehrlich bestimmen (Vorbedingung klären)** – pro Diagnose-Signal festhalten: vorhanden /
   nur Momentaufnahme / nicht vorhanden, mit Nachweis (Datei, Feld, Zeile). Daraus eine Tabelle in
   `docs\ANALYSIS.md`: *Diagnose → benötigtes Signal → Ist-Zustand → Kennzeichnung (gestützt / vermutet / N)*.
   Nichts als Diagnose behaupten, dessen Signal fehlt; fehlende Signale werden als **N** mit Nachweis geführt
   und ggf. als carried over nach `ROADMAP.md` eingetragen.
3. **DG01 – Navigationsbereich „Diagnostics"** – eigener Navigationsbereich analog zu „Analytics"
   (`MainWindow.xaml.cs`, `DashboardView`, `Strings.cs`), kompakte Diagnos-Zusammenfassung im Overview
   (nur aggregierter Befund + Anzahl bestätigter Diagnosen, keine Duplizierung der Detailwerte).
   Der Bereich erscheint erst, wenn mindestens eine Regel liefert; sonst verborgen und begründet.
4. **Regel-Engine** – zentrale, testbare Auswertung in `LLM-Pilot.Core` (z. B. `Diagnostics\`:
   `DiagnosticRule`, `DiagnosticFinding` mit Zustand/vermutet/N, `DiagnosticEngine`,
   `DiagnosticThresholds` aus `AppConfig`). Regeln rein (Eingabe: Zeitreihenfenster, Ausgabe: Befund),
   keine UI- und keine I/O-Abhängigkeit, damit sie ohne GUI testbar sind. Jede Regel dokumentiert
   Bedingung, Fensterlänge und Mindeststichprobe; bei Stichprobe < Mindestwert → **N**, nicht „unauffällig".
5. **DG02 – GPU-Flaschenhals** – Compute- vs. Speicherbandbreiten-Flaschenhals vs. VRAM-Druck getrennt,
   auf Basis von GPU-Auslastung, Memory-Controller-Auslastung (`MemoryControllerUtilizationPercent`),
   VRAM und – falls HW04 nachweislich verfügbar – Throttling-Gründen. Thermal und Power-Limiting getrennt.
   Fehlt HW04, wird das als **N** gekennzeichnet und die Diagnose nur als *vermutete Ursache* geführt.
6. **DG03 – System-Ressourcen** – RAM-Druck und Paging aus vorhandenen OS-Daten; PCIe (HW05) und
   Prozessspeicher (HW06) nur, wenn nachweislich erhoben. CPU-Offload-Hinweise ausschließlich aus
   tatsächlich vorhandenen Daten ableiten (z. B. VRAM-Auslastung + System-RAM + eigene Inferenzwerte),
   sonst **N**. GPU-Leistung nie als Systemleistung bezeichnen.
7. **DG04 – Modell-Lebenszyklus** – erst RT01-Grundlage schaffen oder als fehlend kennzeichnen:
   beobachtete Load-/Unload-Ereignisse (Zeitstempel, Modell, VRAM-Delta, Dauer) aus `/api/ps`-Polling;
   darauf aufsetzend Thrashing-Erkennung (häufige Ent-/Ladungen, keep-alive-Konflikt) und
   „ungenuftes Modell mit hohem VRAM-Anteil". Polling-Grenzen dokumentieren (eine Entladung unterhalb des
   Intervalls ist unsichtbar).
8. **DG05 – Backend-Gesundheit** – erst RT02-Grundlage schaffen oder kennzeichnen: Verfügbarkeits-
   und Antwortzeit-Historie je Backend aus `BackendMonitor`; Ausfälle, erhöhte Antwortzeiten und
   Fehlerhistorie (`BackendErrors`) je Backend getrennt auswerten. Werte mehrerer Backends werden **nicht**
   zu einer Historie verschmolzen (konsistent zu `PerformanceStats.ByBackend`).
9. **DG06 – Historische Diagnose** – Zustandswechsel als lokale Datei persistieren (Beginn/Ende, Dauer,
   auslösende Messwerte, Regel-ID, Kennzeichnung), retention-begrenzt, Lücken nie als Messwert,
   Neustart überlebt; CSV-Export analog `EnergyCsvExporter`/Benchmark-Export. Keine automatische Änderung.
10. **Konfiguration und Migration** – `AppConfig` um Diagnose-Schwellwerte/Fensterlänge/Retention
    erweitern; Migration idempotent, verliert keine vorhandenen Einstellungen (Backend-Liste, Energiepreise,
    Overview-Slots, Theme, Sprache). Unbekannte Felder führen nicht zu einer Exception.
11. **Auswirkungen auf Analytics prüfen** – `InferenceTracker`, `PerformanceStats`, `ContextUsage` und
    `BenchmarkRunner` müssen die Diagnose-Herkunft korrekt einordnen: Diagnosen sind einem Backend zuzuordnen;
    Werte aus verschiedenen Backends werden nicht zu einer Stichprobe vereinigt; nicht vergleichbare
    Bedingungen bleiben gekennzeichnet.
12. **Abschluss und Verifikation** – siehe Abschnitt 5.

## 5. Abnahme- und Verifikationskriterien

- `dotnet build LLM-Pilot.sln -c Release` läuft ohne Fehler durch.
- `dotnet test` ist vollständig grün; bestehende Tests unverändert bestanden. Neue Tests mindestens für:
  Regel-Engine mit synthetischen Zeitreihen (Flaschenhals, Thrashing, Ausfall, zu kleine Stichprobe → **N**;
  Lücken werden nicht interpoliert), Grenzwerte/Edge-Cases (leere Historie, ein einzelner Sample, NaN/`null`),
  Migration einer v0.8.0-Config ohne Datenverlust, Kennzeichnung bestätigt/vermutet/**N**, keine Vermischung
  über Backends hinweg, Persistenz/Retention der Diagnosehistorie (Neustart, korrupte Datei).
- Manuell geprüft und dokumentiert: der Bereich „Diagnostics" zeigt nur Diagnosen mit nachweisbarer
  Grundlage; eine fehlende Quelle erscheint als **N** mit Begründung statt als „okay"; ein Backend-Ausfall
  ändert nichts an den Werten eines anderen; keine Aktion verändert Modell, Backend oder Hardware.
- `docs\DATA-SOURCES.md` um Diagnose-Quellen, Regelformeln, Schwellwerte und Grenzen ergänzt; nicht
  stützbare Diagnosen sind dort als **N** mit Nachweis geführt.
- `docs\ANALYSIS.md` um „v0.9.0 Ausgangslage", die Abhängigkeits-Tabelle (HW04/HW05/HW06/RT01/RT02) und
  die Regeldokumentation ergänzt.
- `ROADMAP.md`: erledigte DG-Aufgaben als abgeschlossen gekennzeichnet, offene Punkte als carried over gepflegt.
- `CHANGELOG.md` erhält einen v0.9.0-Eintrag; Versionsstand in `src\LLM-Pilot\LLM-Pilot.csproj` (`<Version>`),
  `src\LLM-Pilot.Core\LLM-Pilot.Core.csproj` (`<Version>`) und `installer\LLM-Pilot.iss` (`#define MyAppVersion`)
  auf 0.9.0 gebracht, `README.md`-Versionszeile aktualisiert.
- Keine Commit-, Push- oder Release-Aktionen ohne ausdrückliche Freigabe.

## 6. Nicht in Scope

- KI-/ML-basierte Diagnose, Anomalie-Erkennung, Prognose, automatische Behebung.
- Neue Backends (LM Studio, llama.cpp als eigene Quelle) – bleibt carried over aus v0.8.0.
- Authentifizierung/Secret-Store über das bestehende Config-Maß hinaus; Cloud-/Remote-Hosting.
- Änderungen an Ollama, Treibern, Hardware oder Netzwerk-Infrastruktur; keine Modell-Downloads ohne Freigabe.
- Lüftersteuerung, Code-Signierung, Self-Contained-Publish (außer als offener Punkt dokumentiert).

## 7. Erwartete Antwortform

1. Kurzplan (Schritte 1–12) mit Status.
2. Pro Schritt: betroffene Dateien, Entscheidung, Verifikation.
3. Abschlussbericht: geänderte Dateien, Testergebnis, Diagnosen mit Kennzeichnung
   (bestätigt / vermutet / **N**), offene Punkte und carried-over-Einträge in `ROADMAP.md`.
