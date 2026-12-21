# Aufgabenplanungsprompt – LLM-PILOT v0.8.0 „Multi-Backend Support"

> **Status: ABGESCHLOSSEN.** Alle Aufgaben MB01–MB04 sind umgesetzt bzw. als Evaluierung abgeschlossen,
> die Abnahmekriterien aus Abschnitt 5 sind erfüllt: `dotnet build`/`dotnet test` grün, CHANGELOG-, README-,
> csproj- und Inno-Setup-Versionsstand auf 0.8.0, Commit `8e45c55`, Tag `v0.8.0` und GitHub-Release liegen vor.
> Offene Punkte sind ausschließlich in `ROADMAP.md` unter „Carried over from v0.8.0" gepflegt (MB02-Feldzuordnung,
> MB04 als eigener Backend-Kandidat, MB03-Aggregation, manuelle Abnahme durch den Betreiber).

> Verwendung: Diesen Prompt als einzige Anweisung an einen Coding-Agenten übergeben.
> Grundlage: `ROADMAP.md` (Abschnitt v0.8.0, IDs MB01–MB04), `docs/DATA-SOURCES.md`,
> abgeschlossener Stand v0.7.0 (Inference Analytics: `InferenceTracker`, `PerformanceStats`, `ContextUsage`, `BenchmarkRunner`).

---

## 1. Rolle und Auftrag

Du arbeitest an **LLM-PILOT**, einer nativen Windows-WPF-Anwendung (.NET 10, WinExe, kein Konsolenfenster)
für Monitoring, Performance-Analyse und Ressourcenmanagement lokaler KI-Infrastruktur.
Arbeitsverzeichnis: `C:\tools\src\LLM-Pilot`.

Auftrag: **Plane und setze die Zielversion v0.8.0 „Multi-Backend Support" um** und arbeite sie in der
Reihenfolge ab, die in Abschnitt 4 vorgegeben ist. Liefere am Ende eine vollständige, gebaute, getestete
Version sowie aktualisierte Dokumente.

Ziel der Version: **Backend-Unabhängigkeit ohne Verhaltensteuerung** – LLM-PILOT wird nicht länger an einen
bestimmten Inferenz-Server gebunden. Ollama bleibt der vollständig unterstützte Referenz-Backend; jedes weitere
Backend wird ausschließlich nachweislich unterstützt angezeigt (was der Server tatsächlich liefert), der Rest als **N**.

## 2. Verbindliche Rahmenbedingungen

- Native WPF-Architektur beibehalten; kein neues UI-Framework, keine externe Plot-/Reporting-Bibliothek,
  keine Datenbank, kein Webserver/Reverse-Proxy, kein zusätzlicher Hintergrunddienst, kein verpflichtender Treiber.
- Persistenz ausschließlich als lokale Datei(en) unter `%APPDATA%\LLM-Pilot` (JSON), konsistent zu `ConfigStore`,
  `EnergyHistoryStore`, `InferenceSampleStore` und `MetricsHistory`/`HistoryBuffer`.
- Abwärtskompatibilität ist bindend: `AppConfig.OllamaEndpoint` (Standard `http://127.0.0.1:11434`) muss weiter
  funktionieren; eine bestehende Config-Datei darf nicht ungültig werden (Migration statt Datenverlust, unbekannte
  Felder erhalten/ignorien ohne Exception).
- Datenqualitätsregeln aus `docs/DATA-SOURCES.md` sind für **jede** Aufgabe bindend:
  fehlende Messwerte als `n/a` (nie als `0`); gemessene, berechnete und abgeleitete Werte unterscheiden;
  Werte eines Backends nicht als eigene Messung bezeichnen; Third-Party-Verkehr bleibt **N** (kein Traffic-Mitschnitt);
  GPU-Leistung nie als Systemleistung.
- Backend-spezifische Semantik wird **nicht** geglättet: unterschiedliche Feldnamen/Bedeutungen zweier Backends
  werden nicht zu einem „durchschnittlichen" Wert verschmolzen; Inkompatibles bleibt getrennt sichtbar bzw. **N**.
- Hardware-Telemetry (NVML/`NvmlGpuBackend`, `CpuRamTelemetry`) wird **einmal** global erhoben und nicht pro
  Backend dupliziert; ein Backend hat keinen Einfluss auf die GPU-Messung.
- Bereits implementierte Funktionen werden wiederverwendet, nicht neu entwickelt:
  `OllamaClient`, `OllamaMonitor`, `OllamaGenerateResult`, `OllamaModels`, `ConnectionMonitor`,
  `InferenceTracker`, `PerformanceStats`, `ContextUsage`, `BenchmarkRunner`, `EnergyMonitor`,
  `EnergyHistoryStore`, `EnergyCsvExporter`, `KpiTile`, `LineChart`.
- Kein leerer Navigationsbereich für noch nicht implementierte Funktionen.
- Keine automatische Änderung an Modellen, Backend-Einstellungen oder Hardwareparametern; kein Backend-Wechsel,
  Modell-Download oder Server-Start ohne ausdrückliche Freigabe.
- Bestehende Tests müssen grün bleiben (`dotnet test`); neue Verhalten erhalten Tests.

## 3. Zu bearbeitende Aufgaben (aus ROADMAP.md, IDs sind verbindlich)

| ID | Aufgabe | Marker | Abhängig von |
|---|---|---|---|
| MB01 | Backend-Abstraktion (schmales Interface über dem bestehenden `OllamaClient`) | [IMPL] | v0.7.0 |
| MB02 | LM Studio als Backend – nur real vorhandene Endpunkte anzeigen | [EVAL] | MB01 |
| MB03 | Multi-Backend-UI: „Ollama" wird „Backends", mehrere Endpunkte, Status pro Backend | [IMPL] | MB02 |
| MB04 | llama.cpp server und weitere Backends – Evaluationsnotiz | [EVAL] | MB01 |

## 4. Geordnete Arbeitsreihenfolge

Bearbeite die Schritte strikt in dieser Reihenfolge. Melde nach jedem Schritt, was geändert wurde und
welcher Check gelaufen ist.

1. **Ausgangslage erfassen** – lies `src\LLM-Pilot.Core\Ollama\OllamaClient.cs`, `OllamaMonitor.cs`,
   `OllamaGenerateResult.cs`, `OllamaModels.cs`, `src\LLM-Pilot.Core\Config\ConfigStore.cs`,
   `Models\AppConfig.cs`, `src\LLM-Pilot\MainWindow.xaml(.cs)`, `SettingsWindow.xaml(.cs)`, `Strings.cs`,
   `DashboardModels.cs`, `Overview\OverviewSlots.cs`, `docs\DATA-SOURCES.md` und die Tests in
   `tests\LLM-Pilot.Tests`. Notiere in `docs\ANALYSIS.md` einen Abschnitt „v0.8.0 Ausgangslage":
   welche Ollama-Verträge/Oberflächen heute direkt im Code und in der UI verankert sind (Stellvertreterstellen:
   Endpoint-Feld, Labels, Tray-Tooltip, Benchmark, Energiezuordnung) und wo eine Abstraktion nötig ist.
2. **MB01 – Backend-Abstraktion** – schmale, tatsächlich benötigte Abstraktion (z. B. `IBackendClient`:
   Erreichbarkeit, installierte Modelle, geladene Modelle, Generieren/Streaming, Entladen). Nur das Surface, das
   die UI heute braucht – kein „geplant für später"-Interface. Ollama wird dahinter als Implementierung gekapselt;
   kein Verhaltensteil des bestehenden Ollama-Pfads ändert sich (Regression über die bestehende Testsuite).
   Fehlerbilder (nicht erreichbar, Timeout, HTTP-Fehler, unerwartetes JSON) werden backendneutral, aber nicht
   verallgemeinernd gemeldet: Ein Fehler eines Backends ist kein Fehler eines anderen.
3. **MB02 – LM Studio [EVAL]** – gegen die lokal installierte Version dokumentieren, welche Endpunkte für Status,
   Modellliste und Metriken tatsächlich existieren (Anfrage/Antwort-Auszug, Version des Servers, Datum).
   Nur belegte Werte werden angezeigt, alles andere als **N** inkl. Nachweis. Nicht raten, nicht aus Doku
   ableiten ohne Live-Prüfung; ist kein LM Studio installiert, wird die Evaluierung als **nicht verifiziert**
   gekennzeichnet und das Backend ist funktional deaktiviert (kein Navigationspunkt, kein leerer Bereich).
4. **MB03 – Multi-Backend-UI** – aus „Ollama" wird „Backends": konfigurierbare Liste von Endpunkten
   (Hinzufügen/Ändern/Löschen, aktives Backend je Ansicht oder Aggregation – Entscheidung in `docs\ANALYSIS.md`
   begründen), Status pro Backend, Fehlerzustände getrennt darstellbar. Bezeichnung der Backend-Quelle bei jedem
   Wert (Badge/Spalte/Tooltip), damit Herkunft eindeutig ist. Hardware-Telemetry bleibt einmalig global.
   `Strings.cs`, XAML-Tooltips und Tray-Verhalten konsistent halten; UI-Sprachen (de/en) vollständig.
5. **Konfiguration und Migration** – `AppConfig` um Backend-Liste erweitern, `OllamaEndpoint` als Migrationspfad
   behandeln (beibehalten oder beim ersten Start überführt, dokumentiert). Migration ist idempotent und verliert
   keine vorhandenen Einstellungen (Energiepreise, Retention, Overview-Slots, Theme, Sprache).
6. **Auswirkungen auf Analytics prüfen** – `InferenceTracker`, `PerformanceStats`, `ContextUsage` und
   `BenchmarkRunner` müssen Herkunft und Vergleichbarkeit korrekt einordnen: Inferenz-/Benchmark-Werte sind einem
   Backend zuzuordnen; Werte aus verschiedenen Backends werden **nicht** zu einer Stichprobe vereinigt und im
   Benchmark nur unter dokumentiert gleichen Bedingungen verglichen (nicht vergleichbar → gekennzeichnet).
   Felder, die ein Backend nicht liefert (z. B. `prompt_eval_cached_count`, `context_length`) sind dort **N**.
7. **MB04 – llama.cpp server und weitere Backends [EVAL]** – reine Evaluationsnotiz in `docs\ANALYSIS.md`:
   verifizierte API-Fähigkeit, Nutzen gegenüber MB01–MB03, Aufwand; Entscheidung „geplant / nicht geplant"
   mit Begründung. Ohne Umsetzung in dieser Version, außer der Nachweis trägt und der Aufwand ist klein.
8. **Abschluss und Verifikation** – siehe Abschnitt 5.

## 5. Abnahme- und Verifikationskriterien

- `dotnet build LLM-Pilot.sln -c Release` läuft ohne Fehler durch.
- `dotnet test` ist vollständig grün; bestehende Tests unverändert bestanden (Regression MB01). Neue Tests
  mindestens für: Backend-Abstraktion mit Fake-Backend (nicht erreichbar, Fehler, unerwartetes Payload),
  Migration einer v0.7.0-Config ohne Datenverlust, Herkunft/Kennzeichnung des Backends je Wert,
  Vermeidung gemischter Stichproben über Backends hinweg, unbekannte Backend-Arten → **N**.
- Manuell geprüft und dokumentiert: ein zweites Backend (falls verfügbar) zeigt korrekten Status und eigene
  Modellliste; ein nicht erreichbares Backend ändert nichts an den Werten eines anderen; Hardware-Telemetry wird
  nicht doppelt gezählt; die UI benennt die Quelle jedes Backend-Werts.
- `docs\DATA-SOURCES.md` um Backend-Quellen, Feldzuordnung (Ollama ↔ LM Studio ↔ llama.cpp), Formeln und Grenzen
  ergänzt; nicht unterstützte Felder sind dort als **N** mit Nachweis geführt.
- `docs\ANALYSIS.md` um „v0.8.0 Ausgangslage", MB02-Evaluierung, MB03-Aggregationsentscheidung und MB04-Notiz ergänzt.
- `ROADMAP.md`: erledigte MB-Aufgaben als abgeschlossen gekennzeichnet, offene Punkte als carried over gepflegt.
- `CHANGELOG.md` erhält einen v0.8.0-Eintrag; Versionsstand in `src\LLM-Pilot\LLM-Pilot.csproj` (`<Version>`),
  `src\LLM-Pilot.Core\LLM-Pilot.Core.csproj` (`<Version>`) und `installer\LLM-Pilot.iss` (`#define MyAppVersion`)
  auf 0.8.0 gebracht, `README.md`-Versionszeile aktualisiert.
- Keine Commit-, Push- oder Release-Aktionen ohne ausdrückliche Freigabe.

## 6. Nicht in Scope

- Runtime-Diagnosen (DG01–DG04, v0.9.0), Anomalie-Erkennung, KI-basierte Diagnose.
- Authentifizierung/Secret-Store für Backend-Zugangsdaten über das bestehende Config-Maß hinaus (höchstens als
  offener Punkt dokumentiert); kein Cloud-/Remote-Backend-Hosting.
- Änderungen an Ollama, LM Studio, Treibern, Hardware oder Netzwerk-Infrastruktur; keine Modell-Downloads ohne Freigabe.
- Lüftersteuerung, Code-Signierung, Self-Contained-Publish (außer als offener Punkt dokumentiert).

## 7. Erwartete Antwortform

1. Kurzplan (Schritte 1–8) mit Status.
2. Pro Schritt: betroffene Dateien, Entscheidung, Verifikation.
3. Abschlussbericht: geänderte Dateien, Testergebnis, offene Punkte, dokumentierte Evaluierungen (MB02, MB04).
