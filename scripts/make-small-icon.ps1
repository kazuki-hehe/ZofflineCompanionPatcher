param(
    [Parameter(Mandatory=$true)][string]$Source,
    [Parameter(Mandatory=$true)][string]$OutPath,
    [int]$CropX = 290,
    [int]$CropY = 160,
    [int]$CropW = 1100,
    [int]$CropH = 1000,
    [double]$Fill = 0.92,
    [int]$SideLen = 1024
)
Add-Type -AssemblyName System.Drawing

$src = [System.Drawing.Bitmap]::FromFile($Source)
$bg = $src.GetPixel(8, 8)

$crop = New-Object System.Drawing.Bitmap($CropW, $CropH, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$cg = [System.Drawing.Graphics]::FromImage($crop)
$dstRect = New-Object System.Drawing.Rectangle(0, 0, $CropW, $CropH)
$srcRect = New-Object System.Drawing.Rectangle($CropX, $CropY, $CropW, $CropH)
$cg.DrawImage($src, $dstRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
$cg.Dispose()

$outBmp = New-Object System.Drawing.Bitmap($SideLen, $SideLen, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$gfx = [System.Drawing.Graphics]::FromImage($outBmp)
$gfx.Clear($bg)
$gfx.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$gfx.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

$scale = [Math]::Min($SideLen / $CropW, $SideLen / $CropH) * $Fill
$dw = [int]($CropW * $scale)
$dh = [int]($CropH * $scale)
$dx = [int](($SideLen - $dw) / 2)
$dy = [int](($SideLen - $dh) / 2)
$drawRect = New-Object System.Drawing.Rectangle($dx, $dy, $dw, $dh)
$gfx.DrawImage($crop, $drawRect)
$gfx.Dispose()

$outBmp.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
$outBmp.Dispose()
$crop.Dispose()
$src.Dispose()
Write-Output "bg=$($bg.R),$($bg.G),$($bg.B) -> $OutPath"
