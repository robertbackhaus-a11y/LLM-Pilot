<#
Creates the multi-resolution Windows icon used by both the application shell and
the tray. Keep the mark deliberately simple: it must remain recognizable at
the 16 px tray size.
#>
[CmdletBinding()]
param(
    [string]$OutputPath = (Join-Path $PSScriptRoot '..\src\LLM-Pilot\Assets\LLM-Pilot.ico')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-RoundedRectanglePath {
    param([float]$Size, [float]$Radius)

    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $diameter = $Radius * 2
    $path.AddArc(0, 0, $diameter, $diameter, 180, 90)
    $path.AddArc($Size - $diameter, 0, $diameter, $diameter, 270, 90)
    $path.AddArc($Size - $diameter, $Size - $diameter, $diameter, $diameter, 0, 90)
    $path.AddArc(0, $Size - $diameter, $diameter, $diameter, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-IconPng {
    param([int]$Size)

    $bitmap = [System.Drawing.Bitmap]::new($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.Clear([System.Drawing.Color]::Transparent)

        $scale = $Size / 256.0
        $path = New-RoundedRectanglePath -Size $Size -Radius (52 * $scale)
        $background = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#143F37'))
        $graphics.FillPath($background, $path)
        $background.Dispose()
        $path.Dispose()

        # The rising route is the existing LLM-Pilot idea, redrawn as a compact
        # navigation mark. The rounded ends keep it clear at tray-icon scale.
        $route = [System.Drawing.Drawing2D.GraphicsPath]::new()
        $route.AddBezier(48 * $scale, 177 * $scale, 76 * $scale, 166 * $scale, 89 * $scale, 119 * $scale, 118 * $scale, 109 * $scale)
        $route.AddLine(118 * $scale, 109 * $scale, 151 * $scale, 151 * $scale)
        $route.AddLine(151 * $scale, 151 * $scale, 194 * $scale, 87 * $scale)
        $pen = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml('#F7F3E9'), 20 * $scale)
        $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $graphics.DrawPath($pen, $route)
        $pen.Dispose()
        $route.Dispose()

        $arrow = [System.Drawing.Drawing2D.GraphicsPath]::new()
        # The base midpoint (194,87) and the tip (218,51) lie on the exact
        # extension of the final segment (151,151 -> 194,87). The two base
        # corners are equal perpendicular offsets from that axis.
        $arrow.AddPolygon([System.Drawing.PointF[]]@(
            [System.Drawing.PointF]::new(177.4 * $scale, 75.8 * $scale),
            [System.Drawing.PointF]::new(218.0 * $scale, 51.3 * $scale),
            [System.Drawing.PointF]::new(210.6 * $scale, 98.2 * $scale)
        ))
        $arrowBrush = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#F7F3E9'))
        $graphics.FillPath($arrowBrush, $arrow)
        $arrowBrush.Dispose()
        $arrow.Dispose()
    }
    finally {
        $graphics.Dispose()
    }

    $stream = [System.IO.MemoryStream]::new()
    try {
        $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        return $stream.ToArray()
    }
    finally {
        $stream.Dispose()
        $bitmap.Dispose()
    }
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
# The unary comma prevents PowerShell from unrolling each byte array into the
# pipeline; one ICO directory entry must receive one complete PNG payload.
$pngs = foreach ($size in $sizes) { ,(New-IconPng -Size $size) }
$resolvedOutput = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
$outputDirectory = Split-Path -Parent $resolvedOutput
if (-not (Test-Path -LiteralPath $outputDirectory)) {
    New-Item -ItemType Directory -Path $outputDirectory | Out-Null
}

$stream = [System.IO.File]::Open($resolvedOutput, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
$writer = [System.IO.BinaryWriter]::new($stream)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)

    $offset = 6 + (16 * $sizes.Count)
    for ($index = 0; $index -lt $sizes.Count; $index++) {
        $size = $sizes[$index]
        $writer.Write([byte]$(if ($size -eq 256) { 0 } else { $size }))
        $writer.Write([byte]$(if ($size -eq 256) { 0 } else { $size }))
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$pngs[$index].Length)
        $writer.Write([uint32]$offset)
        $offset += $pngs[$index].Length
    }

    foreach ($png in $pngs) { $writer.Write([byte[]]$png) }
}
finally {
    $writer.Dispose()
    $stream.Dispose()
}
