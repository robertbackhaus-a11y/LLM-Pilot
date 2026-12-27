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
foreach ($name in 'ollama', 'llama-server', 'python') { Copy-Item $node "$work\$name.exe" -Force }
$data = Join-Path $PSScriptRoot 'example-data.js'
& $node $data seed (Join-Path $env:APPDATA 'LLM-Pilot')
if ($LASTEXITCODE) { throw 'No example history' }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Native {
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w);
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


function Shot($name) {
    $r = $window.Current.BoundingRectangle
    $b = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height)
    $g = [Drawing.Graphics]::FromImage($b)
    $g.CopyFromScreen([int]$r.Left, [int]$r.Top, 0, 0, $b.Size)
    $b.Save((Join-Path $Output "tmp-$name.jpg"), [Drawing.Imaging.ImageFormat]::Jpeg)
    $g.Dispose(); $b.Dispose()
}
function Down($percent) {
    $scroll = (Find 'RootScroll').GetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern)
    if ($scroll.Current.VerticallyScrollable) { $scroll.SetScrollPercent(-1, $percent); Start-Sleep -Seconds 1 }
}
$cfg = Join-Path $env:APPDATA 'LLM-Pilot\config.json'
$log = Join-Path $Output 'tmp-log.txt'
function Set-Config($values) {
    $c = Get-Content $cfg -Raw | ConvertFrom-Json
    foreach ($k in $values.Keys) { $c | Add-Member -NotePropertyName $k -NotePropertyValue $values[$k] -Force }
    [IO.File]::WriteAllText($cfg, ($c | ConvertTo-Json -Depth 8))
}
function Launch {
    $script:app = Start-Process "$work\app\LLM-Pilot.exe" -PassThru
    $script:window = $null
    $byProcess = New-Object Windows.Automation.PropertyCondition $automation::ProcessIdProperty, $app.Id
    for ($i = 0; $i -lt 60 -and -not $window; $i++) { Start-Sleep -Milliseconds 500; $script:window = $automation::RootElement.FindFirst('Children', $byProcess) }
    if (-not $window) { throw 'no window' }
    $script:handle = [IntPtr]$window.Current.NativeWindowHandle
    [void][Native]::SetForegroundWindow($handle)
    [void][Native]::SetCursorPos(1900, 1000)
    Start-Sleep -Seconds 2
}
function Close-App($label) {
    $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    $ended = $app.WaitForExit(15000)
    $c = Get-Content $cfg -Raw | ConvertFrom-Json
    "${label}: exited=$ended code=$($app.ExitCode) rect=$($c.WindowLeft),$($c.WindowTop),$($c.WindowWidth),$($c.WindowHeight) max=$($c.WindowMaximized)" | Add-Content $log
    if (-not $ended) { Stop-Process -Id $app.Id -Force }
}
$started = @()
try {
    $started += Start-Process "$work\ollama.exe" -ArgumentList "`"$data`"", 'server' -PassThru
    $started += Start-Process "$work\python.exe" -ArgumentList "`"$data`"", 'client' -PassThru
    Start-Sleep -Seconds 3
    Set-Config @{ Language = 'de'; Theme = 'Dark'; Currency = 'CHF' }
    Launch
    Press 'AnalyticsButton'
    Press 'ProbeButton' 4
    foreach ($i in 1..2) { Press 'ProbeStreamButton' 5 }
    (Find 'BenchmarkModelsBox').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('qwen3-coder:30b, gemma3:12b')
    Press 'BenchmarkButton' 60
    Shot 'de-analytics'; Down 100; Shot 'de-analytics2'
    Press 'DiagnosticsButton'; Shot 'de-diagnostics'
    Press 'EnergyButton'; Shot 'de-energy'; Down 100; Shot 'de-energy2'
    Press 'BackendsButton'; Shot 'de-backends'
    Press 'OverviewButton'; Shot 'de-overview'; Down 100; Shot 'de-overview2'
    [void][Native]::MoveWindow($handle, 130, 40, 900, 760, $true)
    Press 'BackendsButton'; Shot 'de-small'
    "before: $($window.Current.BoundingRectangle)" | Add-Content $log
    Close-App 'first'
    Set-Config @{ Theme = 'Light' }
    Launch
    "restored: $($window.Current.BoundingRectangle)" | Add-Content $log
    Press 'BackendsButton'; Shot 'light-backends'
    Press 'EnergyButton'; Shot 'light-energy'
    $main = $window
    $b = Find 'SettingsButton'; $null = $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 3
    $byProcess = New-Object Windows.Automation.PropertyCondition $automation::ProcessIdProperty, $app.Id
    $script:window = $main.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition $automation::ControlTypeProperty, ([Windows.Automation.ControlType]::Window)))
    Press 'TestButton' 4
    Shot 'light-settings'
    Press 'AddBackendButton' 1
    Press 'TestButton' 2
    Shot 'light-settings2'
    $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    Start-Sleep -Seconds 1
    $script:window = $main
    $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized')
    Start-Sleep -Seconds 1
    Close-App 'maximized'
    Set-Config @{ Language = 'en'; WindowLeft = 5000.0 }
    Launch
    "max start: $($window.Current.BoundingRectangle)" | Add-Content $log
    Press 'AnalyticsButton'; Shot 'en-max'
    Close-App 'third'
}
catch { "$_ $($_.InvocationInfo.PositionMessage)" | Add-Content $log }
finally {
    foreach ($process in $started) { if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force } }
    Get-Process LLM-Pilot, llama-server -ErrorAction SilentlyContinue | Stop-Process -Force
}
