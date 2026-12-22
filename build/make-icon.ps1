<#
.SYNOPSIS
  Desenha o icone 256x256 do pacote (arte original, sem nenhum material do jogo).
.EXAMPLE
  powershell -File build\make-icon.ps1 -OutFile games\nine-sols\package\icon.png
#>
param(
    [Parameter(Mandatory = $true)][string]$OutFile,
    [string]$Accent = '#E8413A'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$size = 256
$bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

function New-RoundedRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

# Fundo
$bgRect = New-Object System.Drawing.RectangleF(0, 0, $size, $size)
$bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush($bgRect, [System.Drawing.ColorTranslator]::FromHtml('#1B2233'), [System.Drawing.ColorTranslator]::FromHtml('#0B0E15'), 90.0)
$bgPath = New-RoundedRect 0 0 $size $size 36
$g.FillPath($bg, $bgPath)

# Corpo do controle (forma generica)
$bodyColor = [System.Drawing.ColorTranslator]::FromHtml('#E9EDF3')
$body = New-Object System.Drawing.SolidBrush($bodyColor)
$mid = New-RoundedRect 56 84 144 70 30
$g.FillPath($body, $mid)
$g.FillEllipse($body, 30, 92, 84, 112)
$g.FillEllipse($body, 142, 92, 84, 112)

# Barra de luz
$accentColor = [System.Drawing.ColorTranslator]::FromHtml($Accent)
$glow = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(70, $accentColor), 16)
$glow.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$glow.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawLine($glow, 96, 80, 160, 80)
$bar = New-Object System.Drawing.Pen($accentColor, 7)
$bar.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$bar.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawLine($bar, 96, 80, 160, 80)

# Touchpad e botoes (detalhes neutros)
$dark = New-Object System.Drawing.SolidBrush([System.Drawing.ColorTranslator]::FromHtml('#1B2233'))
$pad = New-RoundedRect 100 94 56 30 8
$g.FillPath($dark, $pad)
$g.FillEllipse($dark, 60, 126, 26, 26)
$g.FillEllipse($dark, 170, 126, 26, 26)

# Batimento sobre o controle
$pulse = New-Object System.Drawing.Pen($accentColor, 6)
$pulse.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
$pulse.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$pulse.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$pts = @(
    (New-Object System.Drawing.PointF(22, 214)),
    (New-Object System.Drawing.PointF(84, 214)),
    (New-Object System.Drawing.PointF(100, 190)),
    (New-Object System.Drawing.PointF(118, 236)),
    (New-Object System.Drawing.PointF(134, 178)),
    (New-Object System.Drawing.PointF(150, 214)),
    (New-Object System.Drawing.PointF(234, 214))
)
$g.DrawLines($pulse, [System.Drawing.PointF[]]$pts)

# Ondas de vibracao
$wave = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(150, $bodyColor), 5)
$wave.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$wave.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawArc($wave, 14, 34, 44, 44, 150, 100)
$g.DrawArc($wave, 26, 44, 26, 26, 150, 100)
$g.DrawArc($wave, 198, 34, 44, 44, -70, 100)
$g.DrawArc($wave, 204, 44, 26, 26, -70, 100)

$g.Dispose()
$dir = Split-Path -Parent $OutFile
if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Force $dir | Out-Null }
$bmp.Save($OutFile, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Host "icon written: $OutFile"
