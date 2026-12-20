# Regenerates src/AscendantRealms/ReaverKeystoneIcons.png from ReaverIconPainter.cs (Windows PowerShell 5.1).
param([string]$Output = (Join-Path $PSScriptRoot '..\..\src\AscendantRealms\ReaverKeystoneIcons.png'))
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $PSScriptRoot 'ReaverIconPainter.cs') -ReferencedAssemblies System.Drawing
$full = [IO.Path]::GetFullPath($Output)
[ReaverIconPainter]::Paint($full)
"Wrote $full"
