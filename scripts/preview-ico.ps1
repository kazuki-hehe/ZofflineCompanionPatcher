param(
    [Parameter(Mandatory=$true)][string]$IcoPath,
    [Parameter(Mandatory=$true)][string]$OutPath
)
Add-Type -AssemblyName System.Drawing

$sizes = @(16,24,32,48,64,96,128,256)
$pad = 18
$w = ($sizes | Measure-Object -Sum).Sum + $pad * ($sizes.Count + 1)
$h = 256 + 18 + 46

$canvas = New-Object System.Drawing.Bitmap($w, $h)
$g = [System.Drawing.Graphics]::FromImage($canvas)
$g.SmoothingMode = 'AntiAlias'
$g.Clear([System.Drawing.Color]::FromArgb(18, 20, 26))

$x = $pad
$font = New-Object System.Drawing.Font("Microsoft YaHei UI", 9)
$brush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(140, 148, 160))
foreach ($s in $sizes) {
    $icon = New-Object System.Drawing.Icon($IcoPath, $s, $s)
    $bmp = $icon.ToBitmap()
    # 居中垂直摆放
    $y = 18 + (246 - $s) / 2
    $g.DrawImageUnscaled($bmp, $x, $y)
    if ($s -ge 32) {
        $g.DrawRectangle((New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(60, 255, 255, 255))), $x - 1, $y - 1, $s + 1, $s + 1)
    }
    $g.DrawString("$s", $font, $brush, ($x - 2), 268)
    $bmp.Dispose()
    $icon.Dispose()
    $x += $s + $pad
}
$g.Dispose()
$canvas.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
$canvas.Dispose()
Write-Output "$OutPath  ${w}x${h}"
