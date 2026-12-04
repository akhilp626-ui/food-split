# Generates the app icons in docs/icons (green tile, white plate, rupee sign).
Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot "..\docs\icons"
New-Item -ItemType Directory -Force $out | Out-Null

function New-Icon([int]$size, [string]$name, [bool]$maskable) {
  $bmp = New-Object System.Drawing.Bitmap $size, $size
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
  $green = [System.Drawing.Color]::FromArgb(46, 125, 50)
  if ($maskable) {
    $g.Clear($green)                       # full bleed: the phone cuts its own shape
    $pad = $size * 0.2
  } else {
    $g.Clear([System.Drawing.Color]::Transparent)
    $r = $size * 0.22; $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, 2 * $r, 2 * $r, 180, 90); $path.AddArc($size - 2 * $r, 0, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($size - 2 * $r, $size - 2 * $r, 2 * $r, 2 * $r, 0, 90); $path.AddArc(0, $size - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $path.CloseFigure(); $g.FillPath((New-Object System.Drawing.SolidBrush $green), $path)
    $pad = $size * 0.1
  }
  $inner = $size - 2 * $pad
  # white plate
  $g.FillEllipse([System.Drawing.Brushes]::White, $pad + $inner * 0.08, $pad + $inner * 0.08, $inner * 0.84, $inner * 0.84)
  # rupee sign
  $font = New-Object System.Drawing.Font("Segoe UI", [float]($inner * 0.46), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
  $sf = New-Object System.Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
  $rect = New-Object System.Drawing.RectangleF ([float]$pad), ([float]($pad + $inner * 0.02)), ([float]$inner), ([float]$inner)
  $g.DrawString([string][char]0x20B9, $font, (New-Object System.Drawing.SolidBrush $green), $rect, $sf)
  $g.Dispose()
  $bmp.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}
New-Icon 180 "icon-180.png" $true      # iPhone home screen (no transparency)
New-Icon 192 "icon-192.png" $false
New-Icon 512 "icon-512.png" $false
New-Icon 512 "icon-maskable-512.png" $true
Get-ChildItem $out | Select-Object Name, Length
