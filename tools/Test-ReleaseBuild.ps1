# Installs the freshly built setup silently, starts the installed application and opens every view.
# Meant for a disposable CI machine: it installs LLM-PILOT and ends the process it started.
# XAML resource errors only show up at runtime, so neither the build nor the unit tests catch them.
# With -Screenshots every view is also saved as a PNG file.
param([Parameter(Mandatory)][string]$Version, [string]$Screenshots)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$setup = Join-Path $PSScriptRoot "..\artifacts\LLM-PILOT-$Version-setup.exe"
$install = Start-Process $setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru -Wait
if ($install.ExitCode -ne 0) { throw "Setup exit code $($install.ExitCode)" }

$dir = Join-Path $env:LOCALAPPDATA 'Programs\LLM-PILOT'
foreach ($file in 'LLM-Pilot.exe', 'LLM-Pilot.Core.dll', 'System.Management.dll') {
    if (-not (Test-Path (Join-Path $dir $file))) { throw "$file is missing in the installation" }
}
# DPAPI is not copied to the output because the required .NET 10 Desktop Runtime already contains it.
$dpapi = Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.WindowsDesktop.App\10.*\System.Security.Cryptography.ProtectedData.dll'
if (-not (Test-Path $dpapi)) { throw 'ProtectedData is neither in the installation nor in the .NET 10 Desktop Runtime' }
$actual = (Get-Item (Join-Path $dir 'LLM-Pilot.exe')).VersionInfo.FileVersion
if ($actual -ne "$Version.0") { throw "Installed version is $actual, expected $Version.0" }

if ($Screenshots) {
    New-Item -ItemType Directory -Force $Screenshots | Out-Null
    Add-Type -AssemblyName System.Drawing
    Add-Type -Namespace Native -Name Window -MemberDefinition '[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);'
}
function Save-Screenshot($element, $name) {
    if (-not $Screenshots) { return }
    $size = $element.Current.BoundingRectangle
    $bitmap = New-Object Drawing.Bitmap ([int]$size.Width), ([int]$size.Height)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $dc = $graphics.GetHdc()
    [void][Native.Window]::PrintWindow([IntPtr]$element.Current.NativeWindowHandle, $dc, 2)
    $graphics.ReleaseHdc($dc)
    $bitmap.Save((Join-Path $Screenshots "$name.png"))
    $graphics.Dispose(); $bitmap.Dispose()
}

# Two backends, so that the tiles and the change between them are covered. Neither server runs here.
$config = Join-Path $env:APPDATA 'LLM-Pilot\config.json'
if (-not (Test-Path $config)) {
    New-Item -ItemType Directory -Force (Split-Path $config) | Out-Null
    '{"Backends":[{"Kind":"ollama","Endpoint":"http://127.0.0.1:11434","Active":true},{"Kind":"basalt","Endpoint":"http://127.0.0.1:8080"}]}' | Set-Content $config
}

$app = Start-Process (Join-Path $dir 'LLM-Pilot.exe') -PassThru
try {
    $byProcess = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty), $app.Id
    $root = [Windows.Automation.AutomationElement]::RootElement
    $window = $null
    for ($i = 0; $i -lt 60 -and -not $window; $i++) {
        Start-Sleep -Milliseconds 500
        if ($app.HasExited) { throw "Application ended at startup, exit code $($app.ExitCode)" }
        $window = $root.FindFirst('Children', $byProcess)
    }
    if (-not $window) { throw 'No main window after 30 seconds' }
    "Window: $($window.Current.Name)"

    foreach ($name in 'Basalt', 'Ollama') {
        $isButton = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty), ([Windows.Automation.ControlType]::Button)
        $tile = $window.FindAll('Descendants', $isButton) | Where-Object { $_.Current.Name -like "$name, *" } | Select-Object -First 1
        if (-not $tile) { throw "No tile for $name" }
        $tile.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Seconds 3
        $app.Refresh()
        if ($app.HasExited) { throw "Application ended after the change to $name, exit code $($app.ExitCode)" }
        if ((Get-Content $config -Raw | ConvertFrom-Json).BackendKind -ne $name) { throw "$name did not become the active backend" }
        Save-Screenshot $window "Tile$name"
        "${name}: ok"
    }

    foreach ($id in 'BackendsButton', 'EnergyButton', 'UsageLocalButton', 'UsageAnthropicButton', 'UsageMonthButton', 'UsageLastMonthButton', 'UsageAllButton', 'UsageByModelButton', 'UsageOpenAiButton', 'DiagnosticsButton', 'AnalyticsButton', 'OverviewButton', 'HistoryDayButton', 'SettingsButton') {
        $byId = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty), $id
        $button = $window.FindFirst('Descendants', $byId)
        if (-not $button) { throw "$id not found" }
        $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Seconds 2
        $app.Refresh()
        if ($app.HasExited) { throw "Application ended after $id, exit code $($app.ExitCode)" }
        if (-not $app.Responding -and $id -ne 'SettingsButton') { throw "Application does not respond after $id" }
        if ($id -ne 'SettingsButton') { Save-Screenshot $window $id }
        "${id}: ok"
    }
    $byWindow = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty), ([Windows.Automation.ControlType]::Window)
    $settings = New-Object Windows.Automation.AndCondition $byProcess, $byWindow
    $names = @($root.FindAll('Descendants', $settings) | ForEach-Object { $_.Current.Name })
    "Open windows: $($names -join ' | ')"
    if ($names.Count -lt 2) { throw 'The settings window did not open' }
}
finally {
    if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
}
