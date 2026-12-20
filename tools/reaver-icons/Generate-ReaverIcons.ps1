# Regenerates the Reaver icon sheets in src/AscendantRealms from ReaverIconPainter.cs (Windows PowerShell 5.1):
#   ReaverKeystoneIcons.png  5 x 8, one per keystone spell in ReaverArt order
#   ReaverNodeIcons.png      4 x 4, one per major-node stat (see ReaverIconArt.NodeIconIndex)
$ErrorActionPreference = 'Stop'
$target = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\src\AscendantRealms'))
Add-Type -Path (Join-Path $PSScriptRoot 'ReaverIconPainter.cs') -ReferencedAssemblies System.Drawing
[ReaverIconPainter]::Paint((Join-Path $target 'ReaverKeystoneIcons.png'))
[ReaverIconPainter]::PaintNodes((Join-Path $target 'ReaverNodeIcons.png'))
"Wrote ReaverKeystoneIcons.png and ReaverNodeIcons.png in $target"
