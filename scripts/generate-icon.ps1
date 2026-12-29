param(
    [string]$OutputPath = (Join-Path (Split-Path -Parent $PSScriptRoot) "assets\icon.ico")
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath {
    param([float]$X, [float]$Y, [float]$W, [float]$H, [float]$R)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [Math]::Min($R * 2.0, [Math]::Min($W, $H))
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $W - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $W - $d, $Y + $H - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $H - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Render-IconPngBytes {
    param([int]$Size)
    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        $pad = [float]($Size * 0.03)
        $bgSize = [float]($Size - ($pad * 2))
        $radius = [float]($Size * 0.22)
        $bgPath = New-RoundedRectPath -X $pad -Y $pad -W $bgSize -H $bgSize -R $radius
        $bgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0x7C, 0x3A, 0xED))
        try {
            $g.FillPath($bgBrush, $bgPath)
        } finally {
            $bgBrush.Dispose()
            $bgPath.Dispose()
        }

        # Draw crisp overlapping tab bars inside the rounded square (matches SystemTrayHost badge).
        $white = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
        $softWhite = [System.Drawing.Color]::FromArgb(190, 255, 255, 255)
        $fgBrush = New-Object System.Drawing.SolidBrush($white)
        $softBrush = New-Object System.Drawing.SolidBrush($softWhite)
        $penW = [Math]::Max(1.0, [float]($Size * 0.075))
        $pen = New-Object System.Drawing.Pen($white, $penW)
        $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        try {
            # Active top tab pill
            $tabX = [float]($Size * 0.19)
            $tabY = [float]($Size * 0.25)
            $tabW = [float]($Size * 0.34)
            $tabH = [float]($Size * 0.16)
            $activeTab = New-RoundedRectPath -X $tabX -Y $tabY -W $tabW -H $tabH -R ([float]($Size * 0.04))
            $g.FillPath($fgBrush, $activeTab)
            $activeTab.Dispose()

            # Inactive top tab pill
            $tab2X = [float]($Size * 0.56)
            $tab2W = [float]($Size * 0.25)
            $tab2H = [float]($Size * 0.14)
            $tab2Y = [float]($Size * 0.27)
            $inactiveTab = New-RoundedRectPath -X $tab2X -Y $tab2Y -W $tab2W -H $tab2H -R ([float]($Size * 0.04))
            $g.FillPath($softBrush, $inactiveTab)
            $inactiveTab.Dispose()

            # Main window frame directly beneath the tabs
            $winX = [float]($Size * 0.19)
            $winY = [float]($Size * 0.44)
            $winW = [float]($Size * 0.62)
            $winH = [float]($Size * 0.33)
            $winPath = New-RoundedRectPath -X $winX -Y $winY -W $winW -H $winH -R ([float]($Size * 0.05))
            $g.DrawPath($pen, $winPath)
            $winPath.Dispose()
        } finally {
            $pen.Dispose()
            $softBrush.Dispose()
            $fgBrush.Dispose()
        }

        $ms = New-Object System.IO.MemoryStream
        try {
            $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
            [byte[]]$pngBytes = $ms.ToArray()
            return ,$pngBytes
        } finally {
            $ms.Dispose()
        }
    } finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

$sizes = @(16, 24, 32, 48, 64, 256)
$images = New-Object System.Collections.Generic.List[object]
foreach ($s in $sizes) {
    [byte[]]$bytes = Render-IconPngBytes -Size $s
    $images.Add([pscustomobject]@{ Size = $s; Bytes = $bytes })
}

$outDir = Split-Path -Parent $OutputPath
if (-not [string]::IsNullOrEmpty($outDir) -and -not (Test-Path $outDir)) {
    New-Item -ItemType Directory -Path $outDir | Out-Null
}

$fs = [System.IO.File]::Create($OutputPath)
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

Write-Output "Generated icon: $OutputPath ($((Get-Item $OutputPath).Length) bytes, sizes: $($sizes -join ','))"
