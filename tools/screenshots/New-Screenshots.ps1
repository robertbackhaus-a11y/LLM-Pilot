# Takes the screenshots of the README with example data: an invented GPU, invented models and an invented history.
# Runs only on a disposable CI machine, because it replaces the LLM-PILOT settings of the current user.
# Needs a finished publish folder (build.cmd), node and gcc.
param([string]$Output = (Join-Path $PSScriptRoot '..\..\docs\images'))
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'This script overwrites the LLM-PILOT settings and is meant for CI only' }

$work = Join-Path ([IO.Path]::GetTempPath()) 'llm-pilot-screenshots'
New-Item -ItemType Directory -Force $work, $Output | Out-Null
Copy-Item (Join-Path $PSScriptRoot '..\..\publish') "$work\app" -Recurse -Force
gcc -shared -O1 -o "$work\app\nvml.dll" (Join-Path $PSScriptRoot 'nvml.c')
if ($LASTEXITCODE) { throw 'nvml.c does not compile' }
$node = (Get-Command node).Source
foreach ($name in 'ollama', 'basalt', 'llama-server', 'python') { Copy-Item $node "$work\$name.exe" -Force }
$data = Join-Path $PSScriptRoot 'example-data.js'
& $node $data seed (Join-Path $env:APPDATA 'LLM-Pilot') $work
if ($LASTEXITCODE) { throw 'No example history' }
# The seeded figures are fresh, so this invented key is never sent while the screenshots are taken.
Add-Type -AssemblyName System.Security
$key = [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes('example'), $null, 'CurrentUser'))
$configFile = Join-Path $env:APPDATA 'LLM-Pilot\config.json'
$config = Get-Content $configFile -Raw | ConvertFrom-Json
foreach ($name in 'AnthropicAdminKeyProtected', 'OpenAiAdminKeyProtected') { $config | Add-Member $name $key }
[IO.File]::WriteAllText($configFile, ($config | ConvertTo-Json -Depth 5))

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Native {
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr window, int x, int y, int width, int height, bool repaint);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct Mode {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra; public uint Fields;
        public int X, Y; public uint Orientation, FixedOutput; public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels; public uint BitsPerPel, Width, Height, Flags, Frequency, A, B, C, D, E, F, G, H;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsW(ref Mode mode, uint flags);
    public static int Resolution(uint width, uint height) {
        var mode = new Mode { Size = (ushort)Marshal.SizeOf(typeof(Mode)), Fields = 0x180000, Width = width, Height = height };
        return ChangeDisplaySettingsW(ref mode, 0);
    }
}
'@
"Display change: $([Native]::Resolution(1920, 1080))"

$automation = [Windows.Automation.AutomationElement]
function Find($id) {
    $found = $window.FindFirst('Descendants', (New-Object Windows.Automation.PropertyCondition $automation::AutomationIdProperty, $id))
    if (-not $found) { throw "$id not found" }
    $found
}
function Press($id, $wait = 3) {
    (Find $id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds $wait
}
function Save($name, $percent = 0) {
    $scroll = (Find 'RootScroll').GetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern)
    if ($scroll.Current.VerticallyScrollable) { $scroll.SetScrollPercent(-1, $percent); Start-Sleep -Seconds 1 }
    # The visible frame is smaller than the window rectangle, which includes the invisible resize border.
    $size = $window.Current.BoundingRectangle
    $bitmap = New-Object Drawing.Bitmap ([int]$size.Width), ([int]$size.Height)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $dc = $graphics.GetHdc()
    [void][Native]::PrintWindow($handle, $dc, 2)
    $graphics.ReleaseHdc($dc)
    # Nothing follows the footer line, so a short view ends there.
    $end = [Math]::Min($bitmap.Height - 8, [int]((Find 'FooterText').Current.BoundingRectangle.Bottom - $size.Top) + 16)
    $visible = $bitmap.Clone((New-Object Drawing.Rectangle 8, 0, ($bitmap.Width - 16), $end), $bitmap.PixelFormat)
    $visible.Save((Join-Path $Output "$name.png"))
    $graphics.Dispose(); $bitmap.Dispose(); $visible.Dispose()
    "$name.png: $($size.Width) x $($size.Height)"
}

$env:CLAUDE_CONFIG_DIR = "$work\claude"
$env:CODEX_HOME = "$work\codex"
$started = @()
try {
    $started += Start-Process "$work\ollama.exe" -ArgumentList "`"$data`"", 'server' -PassThru
    $started += Start-Process "$work\basalt.exe" -ArgumentList "`"$data`"", 'basalt' -PassThru
    $started += Start-Process "$work\python.exe" -ArgumentList "`"$data`"", 'client' -PassThru
    Start-Sleep -Seconds 3
    $app = Start-Process "$work\app\LLM-Pilot.exe" -PassThru
    $started += $app
    $window = $null
    $byProcess = New-Object Windows.Automation.PropertyCondition $automation::ProcessIdProperty, $app.Id
    for ($i = 0; $i -lt 60 -and -not $window; $i++) {
        Start-Sleep -Milliseconds 500
        $window = $automation::RootElement.FindFirst('Children', $byProcess)
    }
    if (-not $window) { throw 'No main window after 30 seconds' }
    $handle = [IntPtr]$window.Current.NativeWindowHandle
    [void][Native]::MoveWindow($handle, 0, 0, 1180, 1000, $true)

    [void][Native]::SetCursorPos(1800, 1000) # no button may look hovered

    Press 'AnalyticsButton'
    foreach ($i in 1..3) { Press 'ProbeStreamButton' 5 }
    Start-Sleep -Seconds 80 # fills the live charts and the diagnostic window
    Save 'analytics'
    Press 'DiagnosticsButton'; Save 'diagnostics'
    Press 'EnergyButton'; Save 'energy'
    Press 'UsageLocalButton'; Press 'UsageWeekButton'; Save 'usage-local'
    Press 'UsageAnthropicButton'
    # Opens the first group the way a keyboard user does.
    $isRow = New-Object Windows.Automation.PropertyCondition $automation::ControlTypeProperty, ([Windows.Automation.ControlType]::DataItem)
    $row = (Find 'UsageGrid').FindFirst('Descendants', $isRow)
    $row.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    # Only the cells of a row take the keyboard focus.
    $row.FindAll('Children', [Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.IsKeyboardFocusable } | Select-Object -First 1 | ForEach-Object { $_.SetFocus() }
    Add-Type -AssemblyName System.Windows.Forms
    [Windows.Forms.SendKeys]::SendWait(' ')
    Start-Sleep -Seconds 2
    Save 'usage-anthropic'
    Press 'UsageAllButton'; Save 'usage-months'; Press 'UsageWeekButton'
    Press 'UsageOpenAiButton'; Save 'usage-openai'
    Press 'UsageEnergyButton'
    Press 'BackendsButton'
    (Find 'PullModelBox').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('phi4:14b')
    Press 'PullButton'; Save 'backends'; Press 'PullCancelButton'
    Press 'OverviewButton'
    while ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds() % 40 -ne 10) { Start-Sleep -Milliseconds 200 } # while the example GPU computes
    Save 'overview'
    Press 'HistoryWeekButton'; Save 'history' 100

    # Both servers share one GPU, so the Ollama models are gone before Basalt loads its own.
    [void](Invoke-RestMethod 'http://127.0.0.1:11434/example/unload')
    [void](Invoke-RestMethod 'http://127.0.0.1:8080/v1/load' -Method Post -ContentType 'application/json' -Body '{"model":"qwen4"}')
    $isButton = New-Object Windows.Automation.PropertyCondition $automation::ControlTypeProperty, ([Windows.Automation.ControlType]::Button)
    $tile = $window.FindAll('Descendants', $isButton) | Where-Object { $_.Current.Name -like 'Basalt, *' } | Select-Object -First 1
    if (-not $tile) { throw 'No tile for Basalt' }
    $tile.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 12 # until the Ollama tile has the new number of models as well
    Press 'BackendsButton'; Save 'basalt'
}
finally {
    foreach ($process in $started) { if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force } }
    Get-Process llama-server -ErrorAction SilentlyContinue | Where-Object Path -like "$work\*" | Stop-Process -Force
}
