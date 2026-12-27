#requires -Version 5.1
# Check visible edges in independent raster outputs. No MSBuild or app code is imported.
[CmdletBinding()]
param([string]$Output = '_shots/offline')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Add-Type -AssemblyName System.Drawing
function Read-ReverieFrame([string]$path) {
    $image = [System.Drawing.Bitmap]::new($path)
    try {
        if ($image.Width -ne 2304 -or $image.Height -ne 528) { throw 'Expected a 2304 x 528 capture' }
        # The top strip has a lit border along all five cards. Locate each actual edge.
        foreach ($anchor in @(24,675,692,1076,1093,1477,1494,1878,1895,2279)) {
            $max = -1
            $pos = -1
            foreach ($x in ($anchor-5)..($anchor+5)) {
                $c = $image.GetPixel($x,80)
                $v = [int]$c.G + [int]$c.R
                if ($v -gt $max) { $max=$v; $pos=$x }
            }
            if ($max -lt 65) {throw "Missing edge near $anchor in $path"}
            $pos
        }
        foreach ($x in @(100,800,1200,1600,2000)) {
            $top = 0
            $peak = -1
            foreach ($y in 19..29) {
                $v = $image.GetPixel($x,$y).G
                if ($v -gt $peak) { $peak=$v; $top=$y }
            }
            if ($peak -lt 34) {throw "Missing top near $x in $path"}
            $top
        }
        # Independently measure the two ends of the pink timer across the dial centre.
        foreach ($x in 1495..1878) {
            if ($image.GetPixel($x,239).R -gt 200) { $x; break }
        }
        foreach ($x in 1878..1495) {
            if ($image.GetPixel($x,239).R -gt 200) { $x; break }
        }
    } finally { $image.Dispose() }
}
$ref = @(Read-ReverieFrame (Join-Path (Split-Path -Parent $root) 'docs\screenshots\widgets.zh.png'))
$win = @(Read-ReverieFrame (Join-Path (Join-Path $root $Output) 'suite/desk/desk-night.png'))
$delta = @(for ($i=0; $i -lt $ref.Count; $i++) { [Math]::Abs($ref[$i]-$win[$i]) })
$maxDelta = ($delta | Measure-Object -Maximum).Maximum
Write-Output "Mac: $ref"
Write-Output "Win: $win"
if ($ref.Count -ne 17 -or $win.Count -ne 17 -or $maxDelta -gt 2) {throw 'Review widget edges or timer alignment'}
Write-Output "PASS 17 reference coordinates, maximum displacement $maxDelta px"
