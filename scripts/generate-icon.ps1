param(
    [string]$SvgPath = (Join-Path (Split-Path -Parent $PSScriptRoot) "assets\icon.svg"),
    [string]$OutputDirectory = (Join-Path (Split-Path -Parent $PSScriptRoot) "assets")
)

# Builds icon.ico and icon-paused.ico (the same shapes in grey) from icon.svg.

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Drawing

function ConvertTo-IconColor {
    param([string]$Hex, [bool]$Grey)
    $color = [System.Drawing.ColorTranslator]::FromHtml($Hex)
    if (-not $Grey) { return $color }
    # Standard brightness weights: the eye sees green as brightest and blue as darkest.
    $brightness = 0.299 * $color.R + 0.587 * $color.G + 0.114 * $color.B
    # Lift the darkest greys so the paused icon stays visible on a dark taskbar.
    $level = [int](60 + (0.7 * $brightness))
    return [System.Drawing.Color]::FromArgb(255, $level, $level, $level)
}

function Read-IconShapes {
    param([string]$Path)
    [xml]$doc = Get-Content -LiteralPath $Path -Raw -Encoding UTF8
    $gradients = @{}
    foreach ($gradient in $doc.svg.defs.linearGradient) {
        $gradients["url(#$($gradient.id))"] = @($gradient.stop | ForEach-Object { $_.'stop-color' })
    }
    foreach ($rect in $doc.svg.rect) {
        [pscustomobject]@{
            X = [float]$rect.x; Y = [float]$rect.y; W = [float]$rect.width; H = [float]$rect.height; R = [float]$rect.rx
            Colors = $gradients[$rect.fill]
        }
    }
}

function New-RoundedRectPath {
    param([float]$X, [float]$Y, [float]$W, [float]$H, [float]$R)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $R * 2.0
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $W - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $W - $d, $Y + $H - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $H - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function ConvertTo-IconPngBytes {
    param([object[]]$Shapes, [int]$Size, [bool]$Grey)
    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $ms = New-Object System.IO.MemoryStream
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)
        $scale = $Size / 64.0
        foreach ($shape in $Shapes) {
            # Whole-pixel edges keep the gaps between shapes sharp at every size.
            $left = [Math]::Round($shape.X * $scale); $right = [Math]::Round(($shape.X + $shape.W) * $scale)
            $top = [Math]::Round($shape.Y * $scale); $bottom = [Math]::Round(($shape.Y + $shape.H) * $scale)
            $path = New-RoundedRectPath -X $left -Y $top -W ($right - $left) -H ($bottom - $top) -R ($shape.R * $scale)
            # Start one pixel early so the gradient does not wrap around at the first row.
            $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
                (New-Object System.Drawing.PointF(0, ($top - 1))), (New-Object System.Drawing.PointF(0, ($bottom + 1))),
                (ConvertTo-IconColor $shape.Colors[0] $Grey), (ConvertTo-IconColor $shape.Colors[1] $Grey))
            $g.FillPath($brush, $path)
            $brush.Dispose()
            $path.Dispose()
        }
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        return ,$ms.ToArray()
    } finally {
        $ms.Dispose()
        $g.Dispose()
        $bmp.Dispose()
    }
}

function Write-IconFile {
    param([object[]]$Shapes, [string]$Path, [bool]$Grey)
    $sizes = @(16, 20, 24, 32, 40, 48, 64, 256)
    $images = New-Object System.Collections.Generic.List[object]
    foreach ($s in $sizes) {
        [byte[]]$bytes = ConvertTo-IconPngBytes -Shapes $Shapes -Size $s -Grey $Grey
        $images.Add([pscustomobject]@{ Size = $s; Bytes = $bytes })
    }

    $fs = [System.IO.File]::Create($Path)
    $bw = New-Object System.IO.BinaryWriter($fs)
    try {
        # ICONDIR header: reserved=0, type=1 (ICO), count=N
        $bw.Write([uint16]0)
        $bw.Write([uint16]1)
        $bw.Write([uint16]$images.Count)

        $offset = 6 + (16 * $images.Count)
        foreach ($img in $images) {
            [byte[]]$imgBytes = $img.Bytes
            $dim = if ($img.Size -ge 256) { [byte]0 } else { [byte]$img.Size }
            $bw.Write($dim)                 # Width
            $bw.Write($dim)                 # Height
            $bw.Write([byte]0)              # Color count
            $bw.Write([byte]0)              # Reserved
            $bw.Write([uint16]1)            # Planes
            $bw.Write([uint16]32)           # Bits per pixel
            $bw.Write([uint32]$imgBytes.Length)
            $bw.Write([uint32]$offset)
            $offset += $imgBytes.Length
        }

        foreach ($img in $images) {
            [byte[]]$imgBytes = $img.Bytes
            $bw.Write($imgBytes)
        }
    } finally {
        $bw.Dispose()
        $fs.Dispose()
    }
    Write-Output "Generated icon: $Path ($((Get-Item $Path).Length) bytes, sizes: $($sizes -join ','))"
}

$shapes = @(Read-IconShapes -Path $SvgPath)
Write-IconFile -Shapes $shapes -Path (Join-Path $OutputDirectory "icon.ico") -Grey $false
Write-IconFile -Shapes $shapes -Path (Join-Path $OutputDirectory "icon-paused.ico") -Grey $true
