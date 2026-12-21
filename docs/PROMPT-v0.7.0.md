# Aufgabenplanungsprompt – LLM-PILOT v0.7.0 „Inference Analytics"

> Verwendung: Diesen Prompt als einzige Anweisung an einen Coding-Agenten übergeben.
> Grundlage: `ROADMAP.md` (Abschnitt v0.7.0, IDs IA01–IA07), `docs/DATA-SOURCES.md`,
> abgeschlossener Stand v0.6.0 (Energie-/Kostenhistorie, EC02-/EC07-Evaluierungen in `docs/PERFORMANCE.md` §10–§11).

---

## 1. Rolle und Auftrag

Du arbeitest an **LLM-PILOT**, einer nativen Windows-WPF-Anwendung (.NET 10, WinExe, kein Konsolenfenster)
für Monitoring, Performance-Analyse und Ressourcenmanagement lokaler KI-Infrastruktur.
Arbeitsverzeichnis: `C:\tools\src\LLM-Pilot`.

Auftrag: **Plane und setze die Zielversion v0.7.0 „Inference Analytics" um** und arbeite sie in der
Reihenfolge ab, die in Abschnitt 4 vorgegeben ist. Liefere am Ende eine vollständige, gebaute, getestete
Version sowie aktualisierte Dokumente.

Ziel der Version: **messbare Modell-Performance und reproduzierbarer Modellvergleich** – jede Kennzahl mit
angegebener Messbasis, Stichprobengröße und Grenze; verglichen wird nur unter dokumentiert gleichen Bedingungen.

## 2. Verbindliche Rahmenbedingungen

- Native WPF-Architektur beibehalten; kein neues UI-Framework, keine externe Plot-/Reporting-Bibliothek,
  keine Datenbank, kein Webserver, kein zusätzlicher Hintergrunddienst, kein verpflichtender Treiber.
- Persistenz ausschließlich als lokale Datei unter `%APPDATA%\LLM-Pilot` (JSON), konsistent zur bestehenden
  Struktur von `ConfigStore`, `EnergyHistoryStore` und `MetricsHistory`/`HistoryBuffer`.
- Datenqualitätsregeln aus `docs/DATA-SOURCES.md` sind für **jede** Aufgabe bindend:
  fehlende Messwerte werden als `n/a` dargestellt (nie als `0`); gemessene, berechnete und abgeleitete Werte sind
  im UI und in der Doku zu unterscheiden; Werte von Ollama werden nicht als eigene Messung bezeichnet;
  Third-Party-Verkehr wird nicht simuliert oder geschätzt (bleibt **N**); GPU-Leistung nie als Systemleistung.
- Bereits implementierte Funktionen werden **nicht** erneut entwickelt, sondern wiederverwendet:
  `InferenceTracker`, `OllamaClient`, `OllamaGenerateResult`, `EnergyMonitor`, `EnergyEfficiency`,
  `EnergyCostAggregator`, `EnergyHistoryStore`, `EnergyCsvExporter`, `KpiTile`, `LineChart`.
- Kein leerer Navigationsbereich für noch nicht implementierte Funktionen.
- Keine automatische Änderung an Modellen, Backend-Einstellungen oder Hardwareparametern. Ein Benchmark
  ([IA07]) darf nur nach ausdrücklicher Auslösung laufen und niemals im Hintergrund oder beim Start.
- Bestehende Tests müssen grün bleiben (`dotnet test`), neue Verhalten erhalten Tests.

## 3. Zu bearbeitende Aufgaben (aus ROADMAP.md, IDs sind verbindlich)

| ID | Aufgabe | Marker | Abhängig von |
|---|---|---|---|
| IA01 | Navigationsbereich „Analytics"; bestehender Selbsttest (Inference) zieht dorthin | [IMPL] | v0.6.0 |
| IA02 | Prompt-Cache-Effizienz (`prompt_eval_cached_count`) | [EVAL] | IA01 |
| IA03 | Kontextauslastung (`/api/ps` `context_length`, `context[]`) | [IMPL] | IA01 |
| IA04 | Inferenz-Ergebnisse (`done_reason`): normal / Längenlimit / Abbruch / Fehler | [IMPL] | IA01 |
| IA05 | Performance-Statistiken: p50/p95 Latenz und tokens/s, cold vs. warm, Stichprobengröße sichtbar | [IMPL] | IA04 |
| IA06 | Time to First Token (Streaming der eigenen Testanfragen) | [IMPL] | IA01 |
| IA07 | Modell-Benchmarking: Vergleich mehrerer Modelle unter gleichen Bedingungen, Export | [IMPL] | IA05, IA06, EC03 |

## 4. Geordnete Arbeitsreihenfolge

Bearbeite die Schritte strikt in dieser Reihenfolge. Melde nach jedem Schritt, was geändert wurde und
welcher Check gelaufen ist.

1. **Ausgangslage erfassen** – lies `src\LLM-Pilot.Core\Metrics\InferenceTracker.cs`,
   `Ollama\OllamaClient.cs`, `Ollama\OllamaGenerateResult.cs`, `Ollama\OllamaModels.cs`,
   `Metrics\MetricsHistory.cs`, `HistoryBuffer.cs`, `EnergyHistoryStore.cs`,
   `src\LLM-Pilot\MainWindow.xaml(.cs)`, `Strings.cs` und `docs\DATA-SOURCES.md`.
   Notiere in `docs\ANALYSIS.md` einen Abschnitt „v0.7.0 Ausgangslage": welche Inferenzfelder heute
   erfasst und wo angezeigt werden, und welche Felder der Ollama-Vertrag liefert, aber noch nicht gemappt ist
   (u. a. `prompt_eval_cached_count`, `done_reason`, `context_length`).
2. **IA01 – Navigationsbereich „Analytics"** – eigenes Navigationselement; der bestehende Selbsttest/
   die Inference-Ansicht zieht dorthin, in der Übersicht bleiben nur kompakte KPIs (keine doppelten Werte).
   Third-Party-Anfragen bleiben **N**. Reihenfolge der Navigation beibehalten: Übersicht → Energie & Kosten →
   Analytics (aktuell: Übersicht → Energie & Kosten → Ollama, drei Buttons, immer sichtbar).
   Die neue Reihenfolge und die Tooltips in `Strings.cs`/XAML konsistent halten.
3. **IA04 – Inferenz-Ergebnisse** – `done_reason` in `OllamaGenerateResult` mappen und in vier Zustände
   überführen: `stop` = normales Ende, `length` = Längenlimit, `abort` = Abbruch, Fehler = Fehler.
   Unbekannte/fehlende Werte sind `n/a`, nicht „normal“. Truncationsrate und Fehlerquote **pro Modell**;
   Quoten immer mit Stichprobengröße (n) und Bezugszeitraum.
4. **IA06 – Time to First Token** – eigene Testanfragen als Streaming (`stream: true`) ausführen; TTFT ab dem
   ersten gelieferten Chunk, getrennt von Ladedauer und Gesamtdauer. Dokumentieren, was TTFT enthält
   (Wartezeit + Netzwerk + Prompt-Eval) und was nicht. Nicht-streamende Aufrufe liefern **kein** TTFT → `n/a`.
5. **IA05 – Performance-Statistiken** – eigene Anfrage-Stichproben persistent (Datei unter `%APPDATA%`);
   p50/p95 für Request-Dauer und Generierungs-tokens/s; kalte vs. warme Phase nach `load_duration`/
   Residenz trennen; Stichprobengröße und Alterung/Retention der Stichprobe sichtbar und begrenzt.
   Keine Mittelwerte ohne Streuungsangabe, keine Vermischung von cold und warm.
6. **IA03 – Kontextauslastung** – nur mit belastbarer Basis berechnen (tatsächlich gemeldeter Kontext aus
   `/api/ps` bzw. `context[]` der eigenen Anfrage). Das konfigurierte Kontextfenster wird **nie** als tatsächlich
   genutzter Kontext dargestellt; fehlt die Basis → `n/a` mit Hinweis.
7. **IA02 – Prompt-Cache-Effizienz [EVAL]** – Semantik von `prompt_eval_cached_count` gegen den live laufenden
   Ollama-Server verifizieren (beobachtete Werte bei wiederholtem identischem Prompt vs. neuem Prompt).
   Cache-Hit-Rate wird nur angezeigt, wenn das Feld nachweislich vorhanden und verstanden ist; sonst dokumentiert
   als **N** inkl. Nachweis (Anfrage/Antwort-Auszug, Version des Servers).
8. **IA07 – Modell-Benchmarking** – reproduzierbarer Prompt-Satz (fixe Prompts, feste Parameter:
   temperature/seed/num_ctx, gleiche Anfrageanzahl, Reihenfolge rotieren, Warmup-Anfrage verwerfen).
   Vergleich mehrerer Modelle: tokens/s, TTFT, p50/p95, tokens/s pro GiB freiem VRAM, Energie und Kosten aus der
   bestehenden Energiehistorie **nur** unter dokumentiert vergleichbaren Bedingungen (gleicher Zeitraum,
   keine fremde GPU-Last als Caveat). Ergebnisse persistent und als CSV exportieren
   (UTF-8, Trennzeichen wie bei `EnergyCsvExporter`). Modelle, die nicht unter gleichen Bedingungen liefen,
   werden nicht direkt verglichen, sondern als „nicht vergleichbar" gekennzeichnet.
9. **Abschluss und Verifikation** – siehe Abschnitt 5.

## 5. Abnahme- und Verifikationskriterien

- `dotnet build LLM-Pilot.sln -c Release` läuft ohne Fehler durch.
- `dotnet test` ist vollständig grün; neue Logik ist durch Tests abgedeckt (mindestens:
  `done_reason`-Zuordnung inkl. fehlender Wert = `n/a`, p50/p95 bei kleiner Stichprobe,
  cold/warm-Trennung, Benchmark-Vergleich kennzeichnet nicht vergleichbare Bedingungen,
  Prompt-Satz ist reproduzierbar/determiniert dokumentiert).
- Manuell geprüft und dokumentiert: „Analytics" als eigener Navigationsbereich ohne doppelte Werte,
  TTFT sichtbar getrennt von Lade- und Gesamtdauer, Stichprobengröße im UI sichtbar,
  CSV-Export lesbar und vollständig, ein Benchmark-Lauf ist reproduzierbar (gleiche Bedingungen, gleiche Ergebnisse im Toleranzbereich).
- `docs\DATA-SOURCES.md` um alle neuen Quellen, Formeln und Grenzen ergänzt (inkl. TTFT-Grenzen,
  Kontextauslastung, Cache-Effizienz).
- `docs\ANALYSIS.md` um die IA02-Evaluierung (und ggf. IA03-Basisentscheidung) ergänzt.
- `ROADMAP.md`: erledigte IA-Aufgaben als abgeschlossen gekennzeichnet, offene Punkte als carried over gepflegt.
- `CHANGELOG.md` erhält einen v0.7.0-Eintrag; Versionsstand in `src\LLM-Pilot\LLM-Pilot.csproj` (`<Version>`),
  `src\LLM-Pilot.Core\LLM-Pilot.csproj` (`<Version>`) und `installer\LLM-Pilot.iss` (`#define MyAppVersion`)
  auf 0.7.0 gebracht, `README.md`-Versionszeile aktualisiert.
- Keine Commit-, Push- oder Release-Aktionen ohne ausdrückliche Freigabe.

## 6. Nicht in Scope

- Multi-Backend-Unterstützung (MB01–MB04, v0.8.0), Diagnosen (v0.9.0), Anomalie-Erkennung.
- Third-Party-Inferenzmetriken pro Client – bleiben **N**; kein Traffic-Mitmitschneiden.
- Änderungen an Ollama, Treibern, Hardware oder Netzwerk-Infrastruktur; keine Modell-Downloads ohne Freigabe.
- Lüftersteuerung, Code-Signierung, Self-Contained-Publish (außer als offener Punkt dokumentiert).

## 7. Erwartete Antwortform

1. Kurzplan (Schritte 1–9) mit Status.
2. Pro Schritt: betroffene Dateien, Entscheidung, Verifikation.
3. Abschlussbericht: geänderte Dateien, Testergebnis, offene Punkte, dokumentierte Evaluierungen (IA02, ggf. IA03).
