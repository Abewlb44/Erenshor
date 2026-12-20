<#
Places painted icons (see PROMPTS.md) into the two sheets the mod loads:
  src/AscendantRealms/ReaverKeystoneIcons.png  5 x 8 spell icons, 192 px each, in ReaverArt order
  src/AscendantRealms/ReaverNodeIcons.png      4 x 5 round node icons, 192 px each
Files are matched by their number (01-*.png ... 40-*.png and node-00*.png ... node-19*.png).
Each picture is cropped to its centre square and resized. A missing file keeps the current icon.
#>
param(
    [Parameter(Mandatory = $true)][string]$Source,
    [int]$Tile = 192
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$spellSheet = Join-Path $root 'src\AscendantRealms\ReaverKeystoneIcons.png'
$nodeSheet = Join-Path $root 'src\AscendantRealms\ReaverNodeIcons.png'
if (-not (Test-Path $Source)) { throw "No folder at $Source" }
$files = Get-ChildItem -Path $Source -File | Where-Object { $_.Extension -match '^\.(png|jpe?g)$' }

function Find-Picture([string]$pattern) { $files | Where-Object { $_.Name -match $pattern } | Select-Object -First 1 }

function Add-Picture($graphics, [string]$path, [int]$x, [int]$y, [bool]$round) {
    $image = [Drawing.Image]::FromFile($path)
    try {
        $side = [Math]::Min($image.Width, $image.Height)
        $crop = New-Object Drawing.Rectangle ([int](($image.Width - $side) / 2)), ([int](($image.Height - $side) / 2)), $side, $side
        $target = New-Object Drawing.Rectangle $x, $y, $Tile, $Tile
        $graphics.SetClip($target)
        $graphics.Clear([Drawing.Color]::Transparent)
        if ($round) {
            $circle = New-Object Drawing.Drawing2D.GraphicsPath
            $circle.AddEllipse($x + 1, $y + 1, $Tile - 2, $Tile - 2)
            $graphics.SetClip($circle)
        }
        $graphics.DrawImage($image, $target, $crop, [Drawing.GraphicsUnit]::Pixel)
        $graphics.ResetClip()
    }
    finally { $image.Dispose() }
}

function Build-Sheet([string]$path, [int]$columns, [int]$rows, [scriptblock]$patternFor, [bool]$round) {
    $sheet = New-Object Drawing.Bitmap ($columns * $Tile), ($rows * $Tile), ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [Drawing.Graphics]::FromImage($sheet)
    $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $graphics.CompositingQuality = [Drawing.Drawing2D.CompositingQuality]::HighQuality
    $placed = 0
    try {
        if (Test-Path $path) {
            # Start from the current sheet so missing pictures keep their icon.
            $old = [Drawing.Image]::FromFile($path)
            try { $graphics.DrawImage($old, 0, 0, $sheet.Width, $sheet.Height) } finally { $old.Dispose() }
        }
        for ($index = 0; $index -lt $columns * $rows; $index++) {
            $picture = Find-Picture (& $patternFor $index)
            if (-not $picture) { continue }
            Add-Picture $graphics $picture.FullName (($index % $columns) * $Tile) ([Math]::Floor($index / $columns) * $Tile) $round
            $placed++
        }
        $temporary = "$path.new.png"
        $sheet.Save($temporary, [Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $graphics.Dispose(); $sheet.Dispose() }
    Move-Item -Force $temporary $path
    "{0}: {1} of {2} icons replaced" -f (Split-Path $path -Leaf), $placed, ($columns * $rows)
}

Build-Sheet $spellSheet 5 8 { param($i) '^{0:00}-' -f ($i + 1) } $false
Build-Sheet $nodeSheet 4 5 { param($i) '^node-{0:00}' -f $i } $true
