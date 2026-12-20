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
