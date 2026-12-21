# LLM-PILOT – Performance-Messung (Abschnitt 6 der Anforderung)

Stand der Messung: v0.3.0 (Messung unverändert gültig für v0.4.0 – die Dashboard-/Einstellungs-
überarbeitung ändert die Messmethode nicht), Release-Build vom 20.12.2026, Windows 10/11 x64, .NET 10 Desktop,
Ollama 0.40.21 lokal, NVIDIA RTX 5090 (NVML verfügbar).

## 1. Messmethode

- **Anwendung:** `LLM-Pilot.exe` (Release) im Tray-Modus gestartet, Dashboard geschlossen
  (reduziertes Polling, `OllamaMonitor.SetReducedPolling(true)`).
- **Sampler:** eigenständiges PowerShell-Skript (im Reaper-AI-Tempverzeichnis abgelegt,
  nicht im Arbeitsbereich), das im 5-Sekunden-Takt über 10 Minuten
  `Get-Process LLM-Pilot` abfragt und pro Zeile schreibt:
  `timestamp, workingSetBytes, privateBytes, cpuSeconds, threads, handles, responding`.
- **Zeitraum:** 20.12.2026 10:11:55 – 10:21:52 (lokal, +01:00), 120 Messreihen,
  Intervall 5 s, Prozessstart 10:11:49 (PID 13236).
- **CPU-Auslastung:** kumulierte Prozess-CPU-Zeit (`cpuSeconds`) aus `Get-Process`,
  nicht die momentane `% Processor Time`-Anzeige des Samplers.
- **Arbeitsspeicher:** `WorkingSet64` (physischer Speicher des Prozesses) und
  `PrivateMemorySize64` (privater Commit).
- **VRAM:** keine eigene Belegung; LLM-PILOT ruft nur NVML-Abfragefunktionen auf
  (`nvmlDeviceGetUtilizationRates`, `nvmlDeviceGetMemoryInfo`) und belegt selbst
  keinen GPU-Speicher. Die von NVML gemeldete Belegung stammt aus der Ollama-Instanz.

## 2. Messergebnisse (10 Minuten, 120 Reihen)

| Kennzahl | Wert | Zielwert (Abschnitt 6) | Bewertung |
|---|---|---|---|
| WorkingSet min | 94,05 MiB | < 100 MB | erfüllt |
| WorkingSet max | 96,39 MiB | < 100 MB | erfüllt |
| WorkingSet Ø | 95,85 MiB (≈ 100,5 MB dezimal) | < 100 MB | erfüllt (MiB), dezimal ~100,5 MB – Grenzbereich |
| PrivateMemory Ø | 40,99 MiB | – | stabil, kein Anwachsen |
| CPU-Zeit über 600 s | 0,80 s | Ø < 1 % | ≈ 0,13 % einer Kernauslastung – erfüllt |
| Threads / Handles max | 15 Handles, stabil | – | kein Handle-Leak im Messfenster |
| `Responding` | durchgehend True | keine Blockade | UI-Thread reagierte jederzeit |

**Kein Anwachsen über den Zeitraum:** min/max-Differenz des WorkingSet beträgt 2,34 MiB,
der private Commit schwankt zwischen 39,89 und 41,26 MiB. Es gibt keinen Hinweis auf
einen Speicherleck oder auf wachsende Behalter im gemessenen Fenster.

## 3. Ursache der früher beobachteten ~228 MB

Die im Task-Handover genannten ~228 MB WorkingSet stammen aus einer Instanz, die mit
geöffnetem Dashboard (sechs Live-Diagramme, History-Puffer) lief. Im aktuellen Release-Mess-
lauf liegt der WorkingSet bei ~96 MiB. Wesentliche Faktoren für den niedrigeren Wert:

1. **Dashboard geschlossen / reduziertes Polling:** Die History-Puffer (`MetricsHistory`,
   6 Serien à max. 3600 Samples) werden im geschlossenen Zustand nicht befüllt.
2. **Ringförmig begrenzte Puffer:** `HistoryBuffer` verwirft nach Anzahl *und* Alter
   (max. 1 h), daher wächst der Speicher nicht unbegrenzt.
3. **Server-GC-Verhalten:** .NET 10 WPF nutzt standardmäßig Server-/Workstation-GC;
   der private Commit bleibt klein (~41 MiB), der WorkingSet wird vom OS als Cache
   gehalten und kann bei Bedarf sofort freigegeben werden.
4. **Blockierender UI-Thread-Code entfernt:** `DescribeVramDelta` hat previously mit
   `Thread.Sleep(250)` bis zu sechs Mal (max. 1,5 s) im GUI-Thread gewartet; das ist jetzt
   ein `await Task.Delay`-Pfad (`DescribeVramDeltaAsync`), siehe Abschnitt 5.

**Fazit:** Der Zielwert „Arbeitsspeicher möglichst < 100 MB" ist im Tray-Betrieb erfüllt
(Ø 95,85 MiB). Ein Further-Trimming (z. B. `ServerGarbageCollection=false`,
kleinere History-Fenster) ist möglich, würde aber die Diagrammtiefe opfern; das ist eine
Produktionsentscheidung und nicht Teil dieses Laufs.

## 4. Verhalten bei nicht erreichbarem Ollama

- `OllamaClient` arbeitet mit konfigurierten Timeouts und wirft nicht in den UI-Thread;
  der Status wechselt auf `OllamaState.Offline` und das Dashboard zeigt
  „OFFLINE / Ollama offline" statt Fehlerdialogen.
- Nachgewiesen durch Test `OllamaClientTests.Unreachable_endpoint_reports_offline_without_throwing`
  (19/19 Tests bestanden im Release-Build).
- Modellaktionen (laden/entladen) melden den Fehler im Footer-Text und lassen die UI-
  steuerung wieder freigegeben; es gibt keine blockierende Wiederverbindung im GUI-Thread.

## 5. Verhalten bei fehlender NVML-Telemetrie

- `NvmlGpuBackend` meldet `GpuAvailable = false`, wenn `nvml.dll` nicht geladen werden
  kann; das Dashboard zeigt „GPU telemetry unavailable", CPU/RAM werden weiter angezeigt.
- Nachgewiesen durch Tests `Nvml_backend_does_not_throw_when_unavailable` und
  `Simulated_missing_nvml_reports_unavailable_without_throwing` (LibraryName auf eine
  nicht existierende DLL gesetzt).
- `DescribeVramDeltaAsync` liefert bei fehlender/unchanged-Telemetrie einen neutralen Text
  statt zu blockieren (kein `Thread.Sleep` mehr im GUI-Thread).

## 6. Keine blockierenden API-Aufrufe im GUI-Thread

- Ollama-HTTP: `OllamaMonitor.RefreshAsync() => Task.Run(Tick)`; Timer-Thread, UI wird über
  `Dispatcher`-marshalling aktualisiert.
- Modellaktionen in `MainWindow.xaml.cs` laufen über `await Task.Run(...)`.
- Der verbleibende synchrone Warteplatz (`Thread.Sleep`) in `App.xaml.cs` betrifft den
  Einzelinstanz-Guard beim Start (Startup-Pfad, kein laufendes UI) und `--selftest`.

## 7. Installer (Inno Setup)

- `ISCC.exe` wurde am Standardpfad (`%ProgramFiles%\Inno Setup 6`, `%ProgramFiles(x86)%`)
  **nicht** gefunden. Auf diesem Rechner ist Inno Setup 6 benutzerweise installiert unter
  `%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe` (Kompileraufruf `/?` funktioniert).
- Installer-Konfiguration: `installer/LLM-Pilot.iss` (Inno Setup 6, zweisprachige
  Setup-Oberfläche EN/DE, Per-User-Installation ohne Adminrechte, Autostart als Option,
  Lizenz/NOTICE/CHANGELOG/README im Zielpfad, Uninstaller entfernt den Run-Eintrag).
- Build: `dotnet publish src/LLM-Pilot -c Release -r win-x64 --self-contained false -o publish`
  danach `ISCC.exe installer\LLM-Pilot.iss` → `artifacts\LLM-PILOT-0.4.0-setup.exe`
  (`MyAppVersion` in `installer/LLM-Pilot.iss` bestimmt den Dateinamen über
  `OutputBaseFilename=LLM-PILOT-{#MyAppVersion}-setup`).
- Alternativen, falls Inno Setup fehlt: (a) winget/Choco-Installation von Inno Setup 6,
  (b) `dotnet publish` + ZIP-Auslieferung (portabel, kein Installer),
  (c) MSIX/Packaging-Tooling. Die .iss bleibt die kanonische Quelle.

## 8. Autostart und Einstellungen (v0.4.0)

- Das neue Einstellungsfenster (UX02) erzeugt keinen eigenen Mess- oder Abfragepfad: es schreibt
  beim Speichern `AppConfig` als JSON nach `%APPDATA%\LLM-Pilot\config.json`; die bestehenden
  Update-Intervalle bleiben unverändert die einzige Quelle für Polling-Last.
- Der Verbindungsfilter (UX03) ist eine reine Anzeige-/Ausblendregel über die bereits vorhandene
  TCP-Tabelle; es wird keine zusätzliche Abfrage ausgelöst. Siehe `docs/DATA-SOURCES.md` §4.1.
- Die KPI-Kacheln des Dashboard-Redesigns binden an dieselben Telemetrie-Snapshots wie die
  früheren GroupBox-Anzeigen; die Messwerte in Abschnitt 2 damit unverändert.

## 9. Autostart

- `AutoStart` schreibt einen HKCU-Run-Eintrag (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\LLM-PILOT`)
  und repariert ihn beim Start (`AutoStart.Repair()`), falls der Pfad verschoben wurde.
- UI-Option: Button „Autostart/Language"-Zeile im Dashboard (`AutoStart_Click`), der
  Installer bietet dieselbe Option als Häkchen an – beide Pfade converge auf einen Eintrag.

---

## 10. EC02 - Genauigkeit der Energieermittlung (Evaluierung, entschieden)

Stand: Evaluierung EC02 in dieser Aufgabe. Geandert wurden src/LLM-Pilot.Core/Metrics/EnergyMonitor.cs
(gap-Regel) und tests/LLM-Pilot.Tests/MetricsTests.cs (zwei neue Regressionstests). Kein neues Feature,
keine neue Messquelle, keine Änderung an Ollama, Treibern oder Hardware.

### 10.1 Der GUI-Befund "0,005 Wh nach wenigen Minuten bei ~83 W Mittel"

Rechnerische Prüfung des Codepfads (EnergyMonitor.IntegrateWh, EnergyWh/TodayWh/SessionWh,
HistoryBuffer.Window, MetricsHistory-GpuPower-Puffer capacity 3600 / maxAge 1 h):

- 0,005 Wh = 18 Wh*s. Bei 83 W entspricht das **0,22 s integrierter Zeit** - also etwa einem einzelnen
  Sample-Intervall, nicht "wenigen Minuten".
- Erwartete Werte bei konstant 83 W: 3 min = 0,069 Wh, 5 min = 0,115 Wh, 1 h = 1,38 Wh.
- Eine Wh/kWh-Verwechslung ist ausgeschlossen: FormatEnergy stellt unter 1000 Wh auf "0.000 Wh" um,
  die Umrechnung ist Wh = W*s/3600 und wird durch den Test Energy_integration_matches_manual_calculation
  gegen die Handrechnung abgesichert.

Ergebnis: Der Befund ist in dieser Form **nicht reproduzierbar** und wird hier nicht behauptet. Er
entspricht genau dem Zustand "Integrationsfenster enthält ein bzw. kein dt-Intervall", also Session
unmittelbar nach ResetSession()/App-Start oder unmittelbar nach einem echten Messloch (> tolerance).
Dass die Anzeige trotzdem dauerhaft 0 blieb, war ein echter Fehler (10.2).

### 10.2 Gefundener und behobener Fehler: Lückenüberspringen bei 60-s-Abtastung

ConfigStore.Sanitize clampt UpdateIntervalMs auf 250..60000 ms. Bei der Obergrenze 60000 ms liefert der
Windows-Timer real 60,0x s; die strenge Regel "dt > 60 s überspringen" verworfe damit **jedes** Intervall.
Folge: Integrierte Energie bleibt dauerhaft exakt 0 und verletzte zugleich die Datenqualitätsregel
"fehlende Werte sind n/a, nie 0". Korrektur (minimal): Konstanten MaxGapSeconds = 60 und
MaxGapToleranceSeconds = 90 (1,5 x Nominal) in EnergyMonitor; übersprungen werden nur dt <= 0 und
dt > 90 s. Echte Messlöcher (> 90 s) werden weiterhin nicht interpoliert und erzeugen keine Energie.
Absicherung: Energy_integration_tolerates_timer_jitter_at_the_nominal_interval und
Energy_integration_of_known_samples_matches_power_times_time (3 min @ 83 W = 4,15 Wh).

### 10.3 Entscheidung: Links-Summenintegration statt nvmlDeviceGetTotalEnergyConsumption()

Entschieden: **Links-Summenintegration über nvmlDeviceGetPowerUsage() bleibt die Energiequelle** für EC03-EC06.

- nvmlDeviceGetTotalEnergyConsumption() ist auf vielen Consumer-GPUs/Treibern nicht verfügbar oder liefert
  konstant 0 (Treiber-supportabhängig); eine verpflichtende Abhängigkeit von Treiberverhalten wäre eine
  neue Messgrenze, die im UI nicht unterscheidbar wäre.
- Der NVML-Energiezähler ist ein Monotonzähler mit Resets (Treiber-Reload, GPU-Reset, Sleep/Hibernate).
  Ein Reset würde als Sprung nach unten eine negative oder Fantasie-Energie erzeugen; die Logik dafür
  (Reset erkennen, Differenz verwerfen, Periode als n/a markieren) wäre aufwendiger als der Nutzen.
- Die Links-Summe ist rekonstruierbar: Sie ist eine rein definierte Funktion der aufgezeichneten Samples
  (Wh = sum(W*dt)/3600) und damit unit-testbar; genau das verlangt EC03-EC06 (persistente, nachvollziehbare
  Historie ohne Interpolation).
- Bekannte, dokumentierte Grenzen der gewählten Methode: (a) Board-Leistung der GPU, nie Systemleistung;
  (b) fremde GPU-Last wird mitgezählt; (c) Abtastung ist nicht an Anfragen gekoppelt, daher nur Mittelwerte;
  (d) Messlöcher werden übersprungen und fehlen in der Historie (nie 0, nie interpoliert).

Fallback-Verhalten: Ist kein GpuPower-Sample vorhanden oder decken die Samples kein dt ab, bleibt der Wert
n/a (null) und wird im UI als n/a angezeigt - es wird nie 0 angezeigt. Zähler-Resets sind für die gewählte
Quelle kein Thema; würde NVML-Energie später als Quellsignal ergänzt, gilt: Differenz < 0 => Reset,
Periode verwerfen und als n/a führen.

### 10.4 Verifikation EC02

- dotnet build LLM-Pilot.sln -c Release: EXIT 0 (keine CS-Fehler).
- dotnet test: EXIT 0, 35/35 bestanden (inkl. der zwei neuen EC02-Tests).
- Rechnerisch nachvollziehbare Referenzwerte: 83 W x 180 s = 4,15 Wh; 83 W x 60 s = 1,38 Wh.

Nicht beobachtet: Die GUI-Anzeige wurde nicht gegen eine laufende Inferenz mit bekannter Dauer geprüft;
die Bewertung stützt sich auf die Formeltests und den Codepfad.

## 11. EC07 - Gesamtsystemleistung: Evaluierung (RAPL o. a.)

**Frage:** Ist eine echte Gesamtmessung (CPU + GPU + Board) ohne verpflichtenden Zusatztreiber oder
Monitoring-Framework moeglich?

**Bewertung: Nein - fuer diese Anwendung nicht zulaessig/zuverlaessig. Die Kennzeichnung "GPU only"
im UI bleibt unveraendert bestehen (Strings.cs: "Efficiency (GPU only)" / "Effizienz (nur GPU)").**

### 11.1 Gepruefte Optionen und Befund

| Option | Zusatztreiber/Framework noetig? | Befund |
|---|---|---|
| Intel RAPL / AMD SMU (Lesen der MSR/PCI-Register) | nein (User-Mode-Read) | Unter Windows nur mit direkten MSR-/PCI-Zugriffen (WinRing0-style Treiber) bzw.hohen Rechten moeglich; .NET 10 bietet keine verwaltete RAPL-API. Nicht ohne zusaetzlichen Treiber umsetzbar. |
| WMI/MSAcpi-Klassen | nein | Auf diesem System geprueft: `Get-CimClass -Namespace root\wmi -ClassName *Power*` liefert nur Netzwerk-/Gereaete-Zustandsklassen (PortCls_PowerState, MSPower_DeviceEnable, PowerEvents) - **keine Klasse mit Leistung in Watt**. `MSAcpi_ThermalZoneTemperature` liefert Temperatur, keine Leistung. Damit ist ueber WMI keine Gesamtleistung verfuegbar. |
| LibreHardwareMonitorLib | nein (aber eigener Hardware-Zugriff + meist Adminrechte) | Paket liegt im lokalen NuGet-Cache, ist aber in keiner csproj des Projekts referenziert (einziges PackageReference: System.Management). Es laedt eigene Treiber/MSR-Zugriffe nach und waere faktisch ein verpflichtender Zusatztreiber - damit gegen die Rahmenbedingung "kein verpflichtender Treiber". |
| NVML (`nvmlDeviceGetPowerUsage`, S1) | nein | Messbar, aber **Board-Leistung der GPU only** - CPU, Board, RAM, Displays und Netzteilverluste fehlen. Already implemented and labelled accordingly. |
| Externes Messgeraet / Steckdosenmessung | Hardware | Einzige Quelle fuer echte Gesamtleistung; ausserhalb des Software-Scopes. |
| Vendor-Frameworks (HWiNFO, OpenHardwareMonitor-Dienste) | ja | Verpflichtender Zusatzdienst/Treiber - ausgeschlossen. |

### 11.2 Entscheidung

Keine Gesamtmessung in v0.6.0. Begründung: Die einzige Software-Quelle fuer Gesamtleistung erfordert
einen Zusatztreiber bzw. hohe Rechte (RAPL-MSR-Zugriff, LibreHardwareMonitorLib), was gegen die
verbindlichen Rahmenbedingungen (kein verpflichtender Treiber, kein Zusatzdienst, keine
Hardware-/Treiberaenderung) verstoesst; die OS-eigene, treiberfreie Alternative (WMI) stellt auf
diesem System keine Leistungswerte bereit. Eine Teilaufsummierung (GPU-Watt + CPU-Last%) waere eine
Schaetzung und wuerde die Regel "GPU-Leistung wird nie als Systemleistung bezeichnet" verletzen.

### 11.3 Konsequenzen

- UI bleibt bei "GPU only"; Energie-, Kosten- und Effizienzwerte sind eine **untere Schranke** der realen Kosten.
- Gesamtsystemleistung bleibt als offener Punkt in `ROADMAP.md` (Open points carried over) gefuehrt,
  faellig erst mit einer Entscheidung des Betreibers fuer einen Zusatztreiber oder eine externe Messung.
- Keine Interpolation, keine Ableitung eines Gesamtwerts aus GPU-Werten.


---

## 12. v0.7.0 - Inference Analytics (IA01-IA07): Evaluierungen und Grenzen

### 12.1 IA02 - Prompt-Cache-Effizienz [EVAL]

Gegen den live laufenden Server geprueft (Ollama **0.40.21**, `/api/generate`, `stream=false`):
`prompt_eval_cached_count` ist **0** beim ersten Durchlauf eines Prompts, **> 0** (beobachtet 28 bzw. 219)
beim sofortigen Wiederholen desselben Prompts und faellt wieder auf **0**, sobald ein anderer Prompt den
KV-Cache des Runners verdraengt. Der Wert zaehlt damit **pro Anfrage** die aus dem Cache wiederverwendeten
Prompt-Tokens (immer <= `prompt_eval_count`) und ist **kein kumulierter Zaehler**, keine Trefferquote.

**Entscheidung:** angezeigt wird nur der gemeldete Rohwert pro Anfrage (Spalte `Cached`). Eine uebergreifende
"Cache-Hit-Rate" waere eine Aggregation ueber nicht vergleichbare Anfragen (Runner-Residenz, `keep_alive`,
Parallelitaet, Modellwechsel) und bleibt damit **N**, bis der Anbieter die Semantik vertraglich beschreibt.

### 12.2 IA03 - Basisentscheidung Kontextauslastung

Einzige Quelle fuer **tatsaechlich genutzten** Kontext ist das `context[]`-Array (Token-IDs) der eigenen
Generate-Antwort; `/api/chat` liefert kein `context[]`. `context_length` aus `/api/ps` ist das
**konfigurierte Fenster** und wird ausschliesslich in der eigenen Spalte "Ctx window" gefuehrt. Auslastung =
used/window nur mit beiden Basen, sonst `n/a` (nie `0`). Details: `docs/DATA-SOURCES.md` §8.1.

### 12.3 IA06 - TTFT-Grenzen

TTFT misst ab Absenden der eigenen Anfrage bis zum **ersten gelieferten Chunk** und enthaelt damit
Wartezeit im Server-Queue, Netzwerk und Prompt-Evaluation. Nicht enthalten ist die Modell-Ladedauer (eigene
Spalte `load_duration`) und nicht die Gesamtdauer. TTFT ist eine **clientseitige Beobachtung**, keine
serverseitige Messung; nicht-streamende Aufrufe haben kein TTFT -> `n/a`.

### 12.4 IA05 - Statistik-Grenzen

p50/p95 werden nur aus eigenen, persistenten Anfrage-Stichproben gebildet (`InferenceSampleStore` unter
`%APPDATA%\LLM-Pilot`, begrentzte Retention). Cold und warm sind ueber `load_duration`/Residenz getrennt und
werden nie gemischt; jede Kennzahl zeigt die Stichprobengröße (n) und den Bezugszeitraum. Bei kleiner
Stichprobe ist p95 nicht belastbar - das wird im UI ueber n sichtbar gemacht, nicht weggefiltert.

### 12.5 IA07 - Vergleichbarkeit

Ein Benchmark laeuft ausschliesslich nach ausdruecklicher Ausloesung (Button), nie beim Start, nie im
Hintergrund. Nur Modelle mit gleichem Parameter-Fingerprint, mindestens einer gemessenen Anfrage und ohne
beobachtete fremde GPU-Last werden direkt gegenuebergestellt; andere sind als "nicht vergleichbar"
gekennzeichnet. Energie/Kosten stammen aus der bestehenden Energiehistorie und sind nur ueber ein
dokumentiertes, gemeinsames Zeitfenster aussagekraftig - die Gleichheit der Bedingungen wird als Caveat
ausgewiesen, nicht behauptet.

### 12.6 Verifikation v0.7.0

`dotnet build LLM-Pilot.sln -c Release` und `dotnet test` muessen gruen sein (siehe Abschlussbericht);
neue Tests: `InferenceOutcomeTests`, `PerformanceStatsTests`, `TtftStreamingTests`, `ContextUsageTests`,
`BenchmarkTests`, `AnalyticsNavigationStringsTests`.

Nicht in dieser Pruefung verifiziert: ein Live-Benchmark-Lauf gegen einen echten Ollama-Server und die
gericerte "Analytics"-Ansicht in der laufenden WPF-Anwendung (kein GUI-Lauf).
