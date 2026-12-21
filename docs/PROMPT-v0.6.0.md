# Aufgabenplanungsprompt – LLM-PILOT v0.6.0 „Energy & Cost Monitoring"

> Verwendung: Diesen Prompt als einzige Anweisung an einen Coding-Agenten übergeben.
> Grundlage: `ROADMAP.md` (Abschnitt v0.6.0, IDs EC01–EC07), `docs/DATA-SOURCES.md`,
> veröffentlichter Stand v0.4.0.

---

## 1. Rolle und Auftrag

Du arbeitest an **LLM-PILOT**, einer nativen Windows-WPF-Anwendung (.NET 10, WinExe, kein Konsolenfenster)
für Monitoring, Performance-Analyse und Ressourcenmanagement lokaler KI-Infrastruktur.
Arbeitsverzeichnis: `C:\tools\src\LLM-Pilot`.

Auftrag: **Plane und setze die Zielversion v0.6.0 „Energy & Cost Monitoring" um** und plane sie in der
Reihenfolge, die in Abschnitt 4 vorgegeben ist. Liefere am Ende eine vollständige, gebaute, getestete
Version sowie aktualisierte Dokumente.

Ziel der Version: **zuverlässiger Energie- und Kostenaufbau mit dauerhafter Historie** – verlässlich,
rekonstruierbar und ohne die bestehenden Messgrenzen zu verwässern.

## 2. Verbindliche Rahmenbedingungen

- Native WPF-Architektur beibehalten; kein neues UI-Framework, keine externe Plot-Bibliothek,
  keine Datenbank, kein Webserver, kein zusätzlicher Hintergrunddienst, kein verpflichtender Treiber.
- Persistenz ausschließlich als lokale Datei unter `%APPDATA%\LLM-Pilot` (JSON), konsistent zur
  bestehenden `ConfigStore`-Struktur.
- Datenqualitätsregeln aus `docs/DATA-SOURCES.md` sind für **jede** Aufgabe bindend:
  fehlende Messwerte werden als `n/a` dargestellt (nie als `0`), gemessene/berechnete/abgeleitete Werte
  sind im UI und in der Doku zu unterscheiden, GPU-Leistung wird nie als Systemleistung bezeichnet,
  nicht beobachtete Zeiträume werden nicht als Historie angezeigt.
- Bereits in v0.4.0 implementierte Funktionen werden **nicht** erneut entwickelt, sondern wiederverwendet
  (`EnergyMonitor`, `InferenceTracker`, `MetricsHistory`, `HistoryBuffer`, `KpiTile`, `LineChart`).
- Kein leerer Navigationsbereich für noch nicht implementierte Funktionen.
- Keine automatische Änderung an Modellen, Backend-Einstellungen oder Hardwareparametern.
- Bestehende Tests müssen grün bleiben (`dotnet test`), neue Verhalten erhalten Tests.

## 3. Zu bearbeitende Aufgaben (aus ROADMAP.md, IDs sind verbindlich)

| ID | Aufgabe | Marker | Abhängig von |
|---|---|---|---|
| EC01 | Navigationsbereich „Energy & Costs"; Energieblock verlässt die Übersicht, kompakte KPIs (heute Wh / heute Kosten) bleiben dort | [IMPL] | v0.5.0 |
| EC02 | Genauigkeit der Energieermittlung prüfen und entscheiden | [EVAL] | EC01 |
| EC03 | Dauerhafte Energiehistorie über Neustarts | [IMPL] | EC02 |
| EC04 | Kostenberechnung, Preisänderungsrobustheit | [IMPL] | EC03 |
| EC05 | Effizienzkennzahlen (Wh/Request, Wh/1k Token, Token/kWh, Kosten/1k bzw. 1M Token) | [IMPL] | EC03 |
| EC06 | Energieanalyse und CSV-Export | [IMPL] | EC03 |
| EC07 | Bewertung echter Gesamtsystemleistung (RAPL o. ä.) | [EVAL] | – |

## 4. Geordnete Arbeitsreihenfolge

Bearbeite die Schritte strikt in dieser Reihenfolge. Melde nach jedem Schritt, was geändert wurde und
welcher Check gelaufen ist.

1. **Ausgangslage erfassen** – lies `src\LLM-Pilot.Core\Metrics\EnergyMonitor.cs`, `InferenceTracker.cs`,
   `MetricsHistory.cs`, `HistoryBuffer.cs`, `AppConfig`/`ConfigStore.cs`, `MainWindow.xaml` und
   `docs\DATA-SOURCES.md`. Notiere in `docs\ANALYSIS.md` (oder neuem Abschnitt), welche Energiefelder
   heute existieren und wo sie angezeigt werden.
2. **EC01 – Navigationsbereich** – Navigationselement „Energy & Costs" ergänzen, Energieblock dorthin
   verschieben, in der Übersicht nur die zwei kompakten KPIs lassen. Keine doppelt angezeigten Werte.
3. **EC02 – Genauigkeitsuntersuchung [EVAL]** – Befund „0,005 Wh nach wenigen Minuten bei ~83 W Mittel"
   gegen den Codepfad prüfen: Session-Reset, Lückenüberspringen (>60 s), Einheitenumrechnung,
   Integrationsformel. Ergebnis schriftlich in `docs\PERFORMANCE.md` oder `docs\ANALYSIS.md`:
   links-summenische Integration vs. `nvmlDeviceGetTotalEnergyConsumption()`, Entscheidung mit Begründung,
   Fallback-Verhalten, Umgang mit Zähler-Resets und ungültigen Werten. Ist der Befund nicht reproduzierbar,
   das Ergebnis dokumentieren statt zu behaupten.
4. **EC03 – Dauerhafte Historie** – persistente Datei (z. B. `energy-history.json`) unter `%APPDATA%`;
   Session/Tag/Woche/Monat/Jahr überleben einen Neustart; nicht beobachtete Zeiträume fehlen, sie werden
   nie mit Null gefüllt; Dateigröße/Alterung begrenzen (Retention-Konfiguration).
5. **EC04 – Kostenberechnung** – Preis wird mit dem erfassten Energieeintrag gespeichert; historische Kosten
   bleiben nach einer Preisänderung korrekt; Wh und Kosten aggregieren konsistent; Währung konsistent dargestellt.
6. **EC05 – Effizienzkennzahlen** – Wh pro messbarer Anfrage, Wh pro 1.000 generierte Token, Token/kWh,
   Kosten pro 1.000 / 1 Mio. Token. GPU-bezogene Werte sind als **GPU only** zu kennzeichnen; gleichzeitige
   fremde GPU-Last als Hinweis (Caveat) ausweisen. Werte ohne belastbare Basis bleiben `n/a`.
7. **EC06 – Analyse und CSV-Export** – Tages-/Wochen-/Monats-Diagramme für Verbrauch und Kosten,
   CSV-Export der persistenten Historie (UTF-8, Trennzeichen konfigurierbar oder dokumentiert).
   Idle-vs-Last-Vergleich nur, wenn die Trennung wirklich möglich ist, sonst weglassen.
8. **EC07 – Gesamtsystemleistung [EVAL]** – Bewertung, ob eine echte Gesamtmessung ohne verpflichtenden
   Zusatztreiber/Monitoring-Framework möglich ist. Ergebnis als Evaluationsnotiz; bis dahin bleibt die
   Kennzeichnung „GPU only" im UI.
9. **Abschluss und Verifikation** – siehe Abschnitt 5.

## 5. Abnahme- und Verifikationskriterien

- `dotnet build LLM-Pilot.sln -c Release` läuft ohne Fehler durch.
- `dotnet test` ist vollständig grün; neue Persistenz- und Aggregationslogik ist durch Tests abgedeckt
  (mindestens: Neustart überlebt, fehlende Werte = `n/a`, Preiswechsel ändert Historie nicht rückwirkend,
  Lücken werden nicht interpoliert).
- Manuell geprüft und dokumentiert: Energiebereich als eigener Navigationsbereich, doppelte Energieangaben
  entfernt, Wh/Kosten stimmen plausibel zur Leistung×Zeit, CSV-Export ist lesbar und vollständig.
- `docs\DATA-SOURCES.md` um alle neuen Quellen, Formeln und Grenzen ergänzt; `docs\ANALYSIS.md` bzw.
  `docs\PERFORMANCE.md` um die EC02-/EC07-Ergebnisse ergänzt.
- `ROADMAP.md`: erledigte EC-Aufgaben als abgeschlossen gekennzeichnet, offene Punkte carried over gepflegt.
- `CHANGELOG.md` erhält einen v0.6.0-Eintrag; Versionsstand in `src\LLM-Pilot\LLM-Pilot.csproj`,
  `src\LLM-Pilot.Core\LLM-Pilot.csproj` und `installer\LLM-Pilot.iss` auf 0.6.0 gebracht,
  `README.md`-Versionszeile aktualisiert.
- Keine Commit-, Push- oder Release-Aktionen ohne ausdrückliche Freigabe.

## 6. Nicht in Scope

- Neue Inferenz-Analytik (IA01–IA07, v0.7.0), Multi-Backend (v0.8.0), Diagnosen (v0.9.0).
- Third-Party-Inferenzmetriken pro Client – bleiben **N**.
- Änderungen an Ollama, Treibern, Hardware oder Netzwerk-Infrastruktur.
- Lüftersteuerung, Signierung, Self-Contained-Publish (außer als offener Punkt dokumentiert).

## 7. Erwartete Antwortform

1. Kurzplan (Schritte 1–9) mit Status.
2. Pro Schritt: betroffene Dateien, Entscheidung, Verifikation.
3. Abschlussbericht: geänderte Dateien, Testergebnis, offene Punkte, dokumentierte Evaluierungen (EC02, EC07).
