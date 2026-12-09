<#
.SYNOPSIS
  Generates high-resolution Microsoft Store Partner Center listing logos
  (1:1 Box art, 9:16 Poster art, and Windows 10/11 App tile icons 300/150/71)
  into the StoreLogos folder.
#>
param([string]$OutDir = (Join-Path (Split-Path $PSScriptRoot -Parent) 'StoreLogos'))

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $d = [float]($r * 2)
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc($x, $y, $d, $d, [float]180, [float]90)
    $path.AddArc([float]($x + $w - $d), $y, $d, $d, [float]270, [float]90)
    $path.AddArc([float]($x + $w - $d), [float]($y + $h - $d), $d, $d, [float]0, [float]90)
    $path.AddArc($x, [float]($y + $h - $d), $d, $d, [float]90, [float]90)
    $path.CloseFigure()
    return $path
}

function Draw-AppIcon([System.Drawing.Graphics]$g, [float]$ox, [float]$oy, [float]$s, [bool]$withShadow = $false) {
    if ($withShadow) {
        $shadowPad = [float]($s * 0.04)
        for ($i = 4; $i -ge 1; $i--) {
            $spread = [float]($shadowPad * $i * 0.7)
            $sp = New-RoundedRectPath ($ox - $spread) ($oy + $spread * 0.65) ($s + $spread * 2) ($s + $spread * 2) ($s * 0.25)
            $sb = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(24, 0, 0, 0))
            $g.FillPath($sb, $sp)
            $sb.Dispose(); $sp.Dispose()
        }
    }

    # Rounded gradient tile matching Capture Everything brand
    $path = New-RoundedRectPath $ox $oy $s $s ($s * 0.24)
    $fill = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        [System.Drawing.RectangleF]::new($ox, $oy, $s, $s),
        [System.Drawing.Color]::FromArgb(124, 108, 246),
        [System.Drawing.Color]::FromArgb(6, 182, 212),
        [System.Drawing.Drawing2D.LinearGradientMode]::ForwardDiagonal)
    $g.FillPath($fill, $path)

    # Subtle top-left specular rim highlight
    $rimPen = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(55, 255, 255, 255), [float][Math]::Max(1.0, $s * 0.012))
    $g.DrawPath($rimPen, $path)
    $rimPen.Dispose(); $fill.Dispose(); $path.Dispose()

    # Corner brackets
    $m = $s * 0.22; $len = $s * 0.20
    $l = $ox + $m; $t = $oy + $m; $r = $ox + $s - $m; $b = $oy + $s - $m
    $pen = [System.Drawing.Pen]::new([System.Drawing.Color]::White, [float][Math]::Max(1.8, $s * 0.088))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    function P($px, $py) { [System.Drawing.PointF]::new([float]$px, [float]$py) }
    $g.DrawLines($pen, [System.Drawing.PointF[]]@((P $l ($t + $len)), (P $l $t), (P ($l + $len) $t)))
    $g.DrawLines($pen, [System.Drawing.PointF[]]@((P ($r - $len) $t), (P $r $t), (P $r ($t + $len))))
    $g.DrawLines($pen, [System.Drawing.PointF[]]@((P $r ($b - $len)), (P $r $b), (P ($r - $len) $b)))
    $g.DrawLines($pen, [System.Drawing.PointF[]]@((P ($l + $len) $b), (P $l $b), (P $l ($b - $len))))
    $pen.Dispose()

    # Center dot
    $dot = $s * 0.16
    $g.FillEllipse([System.Drawing.Brushes]::White,
        [float]($ox + ($s - $dot) / 2), [float]($oy + ($s - $dot) / 2), [float]$dot, [float]$dot)
}

function Draw-DarkBackdrop([System.Drawing.Graphics]$g, [int]$W, [int]$H, [float]$glowCenterYRatio) {
    # Deep obsidian vertical gradient
    $bg = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        [System.Drawing.Rectangle]::new(0, 0, $W, $H),
        [System.Drawing.Color]::FromArgb(18, 21, 31),
        [System.Drawing.Color]::FromArgb(12, 14, 21),
        [System.Drawing.Drawing2D.LinearGradientMode]::Vertical)
    $g.FillRectangle($bg, 0, 0, $W, $H)
    $bg.Dispose()

    # Soft ambient indigo/cyan radial glow behind the app icon
    $glowSize = [float]([Math]::Min($W, $H) * 0.92)
    $gx = [float](($W - $glowSize) / 2)
    $gy = [float]($H * $glowCenterYRatio - $glowSize / 2)
    $glowPath = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $glowPath.AddEllipse($gx, $gy, $glowSize, $glowSize)
    $pgb = [System.Drawing.Drawing2D.PathGradientBrush]::new($glowPath)
    $pgb.CenterColor = [System.Drawing.Color]::FromArgb(72, 110, 99, 246)
    $pgb.SurroundColors = [System.Drawing.Color[]]@([System.Drawing.Color]::FromArgb(0, 15, 17, 23))
    $g.FillEllipse($pgb, $gx, $gy, $glowSize, $glowSize)
    $pgb.Dispose(); $glowPath.Dispose()

    # Subtle framing border inset
    $inset = [float]([Math]::Max(2, [Math]::Round([Math]::Min($W, $H) * 0.025)))
    $framePath = New-RoundedRectPath $inset $inset ($W - $inset * 2) ($H - $inset * 2) ([float]([Math]::Min($W, $H) * 0.04))
    $framePen = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(26, 255, 255, 255), 2)
    $g.DrawPath($framePen, $framePath)
    $framePen.Dispose(); $framePath.Dispose()
}

function Save-BrandedCard([int]$W, [int]$H, [string]$FileName, [double]$iconScale, [float]$iconCenterY, [float]$titleSize, [float]$subSize) {
    $bmp = [System.Drawing.Bitmap]::new($W, $H, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

    Draw-DarkBackdrop $g $W $H $iconCenterY

    $s = [float]([Math]::Round([Math]::Min($W, $H) * $iconScale))
    $ix = [float]([Math]::Round(($W - $s) / 2))
    $iy = [float]([Math]::Round($H * $iconCenterY - $s / 2))
    Draw-AppIcon $g $ix $iy $s $true

    $sf = [System.Drawing.StringFormat]::new()
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Near

    $titleFont = [System.Drawing.Font]::new('Segoe UI', $titleSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $subFont   = [System.Drawing.Font]::new('Segoe UI', $subSize, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
    $titleBrush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(245, 247, 252))
    $subBrush   = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(148, 156, 180))

    $titleY = [float]($iy + $s + $H * 0.065)
    $g.DrawString('Capture Everything', $titleFont, $titleBrush, [System.Drawing.RectangleF]::new(0, $titleY, $W, $titleSize * 1.5), $sf)

    $subY = [float]($titleY + $titleSize * 1.45)
    $g.DrawString('Screen  •  Video  •  Audio', $subFont, $subBrush, [System.Drawing.RectangleF]::new(0, $subY, $W, $subSize * 1.6), $sf)

    $titleFont.Dispose(); $subFont.Dispose(); $titleBrush.Dispose(); $subBrush.Dispose(); $sf.Dispose()
    $g.Dispose()
    $bmp.Save((Join-Path $OutDir $FileName), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

function Save-TileIcon([int]$Size, [string]$FileName) {
    $bmp = [System.Drawing.Bitmap]::new($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [float]([Math]::Round($Size * 0.88))
    $o = [float]([Math]::Round(($Size - $s) / 2))
    Draw-AppIcon $g $o $o $s $false

    $g.Dispose()
    $bmp.Save((Join-Path $OutDir $FileName), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

# 1. 1:1 Box art (1080 x 1080)
Save-BrandedCard 1080 1080 '1_BoxArt_1080x1080.png' 0.42 0.40 76 34

# 2. 9:16 Poster art (720 x 1080)
Save-BrandedCard 720 1080 '2_PosterArt_720x1080.png' 0.50 0.40 58 27

# 3. Store display images (Windows 10/11 App tile icons)
Save-TileIcon 300 '3_AppTile_300x300.png'
Save-TileIcon 150 '4_AppTile_150x150.png'
Save-TileIcon 71  '5_AppTile_71x71.png'

Write-Host "Store listing logos written to: $OutDir"
