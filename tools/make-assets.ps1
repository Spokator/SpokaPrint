<#
.SYNOPSIS
  Génère l'icône de SpokaPrint (.ico multi-tailles), les images de l'assistant d'installation et les visuels du paquet
  MSIX / Microsoft Store (packaging\Assets, toutes les échelles).
  Même style que SpokaPilote (carré arrondi, dégradé bleu → sarcelle, pictogramme blanc) : une imprimante.
  Usage : powershell -ExecutionPolicy Bypass -File tools\make-assets.ps1 [-MsixOnly]
#>
param([switch]$MsixOnly)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$appAssets = Join-Path $root 'src\SpokaPrint.App\Assets'
$installerDir = Join-Path $root 'installer'
New-Item -ItemType Directory -Force $appAssets, $installerDir | Out-Null

$blue = [System.Drawing.Color]::FromArgb(255, 11, 99, 206)
$teal = [System.Drawing.Color]::FromArgb(255, 20, 184, 166)

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

# Dessine le logo dans un carré de côté $size, décalé de ($ox, $oy).
function Draw-Logo([System.Drawing.Graphics]$g, [float]$ox, [float]$oy, [float]$size, [bool]$background) {
    $g.SmoothingMode = 'AntiAlias'
    $s = $size
    if ($background) {
        $rect = New-Object System.Drawing.RectangleF($ox, $oy, $s, $s)
        $bg = New-RoundedRect $ox $oy $s $s ($s * 0.22)
        $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $blue, $teal, 45)
        $g.FillPath($brush, $bg)
    }
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $accent = New-Object System.Drawing.SolidBrush($blue)
    # Feuille en entrée (haut)
    $g.FillPath($white, (New-RoundedRect ($ox + $s * 0.32) ($oy + $s * 0.17) ($s * 0.36) ($s * 0.20) ($s * 0.03)))
    # Corps de l'imprimante
    $g.FillPath($white, (New-RoundedRect ($ox + $s * 0.17) ($oy + $s * 0.34) ($s * 0.66) ($s * 0.32) ($s * 0.07)))
    # Fente de sortie et voyant
    $g.FillRectangle($accent, ($ox + $s * 0.28), ($oy + $s * 0.555), ($s * 0.44), [Math]::Max(1, $s * 0.045))
    $g.FillEllipse((New-Object System.Drawing.SolidBrush($teal)), ($ox + $s * 0.68), ($oy + $s * 0.41), ($s * 0.07), ($s * 0.07))
    # Feuille imprimée (bas), avec deux lignes de texte
    $g.FillPath($white, (New-RoundedRect ($ox + $s * 0.30) ($oy + $s * 0.60) ($s * 0.40) ($s * 0.23) ($s * 0.03)))
    if ($s -ge 32) {
        $line = [Math]::Max(1, $s * 0.03)
        $g.FillRectangle($accent, ($ox + $s * 0.36), ($oy + $s * 0.68), ($s * 0.28), $line)
        $g.FillRectangle($accent, ($ox + $s * 0.36), ($oy + $s * 0.74), ($s * 0.19), $line)
    }
}

# --- Visuels MSIX / Microsoft Store (packaging\Assets) ---
# Noms qualifiés (scale-NNN, targetsize-NN) : le manifeste cite « Assets\Square44x44Logo.png » et Windows choisit la
# variante via resources.pri (construit par scripts\build-store.ps1). $ratio : taille du logo dans l'image.
function Save-Png([int]$w, [int]$h, [string]$path, [double]$ratio = 1.0) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    $size = [Math]::Round([Math]::Min($w, $h) * $ratio)
    Draw-Logo $g ([Math]::Round(($w - $size) / 2)) ([Math]::Round(($h - $size) / 2)) $size $true
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}
$pkgAssets = Join-Path $root 'packaging\Assets'
New-Item -ItemType Directory -Force $pkgAssets | Out-Null
Get-ChildItem $pkgAssets -Filter *.png -ErrorAction SilentlyContinue | Remove-Item
# Échelles 100 à 400 % (facteur = échelle / 100).
foreach ($s in 100, 125, 150, 200, 400) {
    $k = $s / 100.0
    Save-Png ([Math]::Ceiling(44 * $k)) ([Math]::Ceiling(44 * $k)) (Join-Path $pkgAssets "Square44x44Logo.scale-$s.png")
    Save-Png ([Math]::Ceiling(150 * $k)) ([Math]::Ceiling(150 * $k)) (Join-Path $pkgAssets "Square150x150Logo.scale-$s.png") 0.66
    Save-Png ([Math]::Ceiling(310 * $k)) ([Math]::Ceiling(150 * $k)) (Join-Path $pkgAssets "Wide310x150Logo.scale-$s.png") 0.66
    Save-Png ([Math]::Ceiling(50 * $k)) ([Math]::Ceiling(50 * $k)) (Join-Path $pkgAssets "StoreLogo.scale-$s.png")
    Save-Png ([Math]::Ceiling(620 * $k)) ([Math]::Ceiling(300 * $k)) (Join-Path $pkgAssets "SplashScreen.scale-$s.png") 0.6
}
# Barre des tâches, menu Démarrer, Explorateur : tailles exactes, sur plaque (accent) et sans plaque (unplated).
foreach ($t in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) {
    Save-Png $t $t (Join-Path $pkgAssets "Square44x44Logo.targetsize-$t.png")
    Save-Png $t $t (Join-Path $pkgAssets "Square44x44Logo.targetsize-${t}_altform-unplated.png")
    Save-Png $t $t (Join-Path $pkgAssets "Square44x44Logo.targetsize-${t}_altform-lightunplated.png")
}
# Logo de la fiche du Store (300 × 300, téléversé dans Partner Center : pas dans le paquet).
$storeDir = Join-Path $root 'packaging\Store'
New-Item -ItemType Directory -Force $storeDir | Out-Null
Save-Png 300 300 (Join-Path $storeDir 'StoreListing300.png')
Write-Host "Visuels MSIX : $pkgAssets ; fiche du Store : $storeDir"
if ($MsixOnly) { return }

# --- Icône multi-résolution (entrées PNG) ---
$sizes = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($sz in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($sz, $sz)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    Draw-Logo $g 0 0 $sz $true
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}
$icoPath = Join-Path $appAssets 'SpokaPrint.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $data = $images[$i]
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length); $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($data in $images) { $bw.Write($data) }
$bw.Close()

# Logo PNG (README, documentation)
$png = New-Object System.Drawing.Bitmap(256, 256)
$g = [System.Drawing.Graphics]::FromImage($png)
$g.Clear([System.Drawing.Color]::Transparent)
Draw-Logo $g 0 0 256 $true
$g.Dispose()
New-Item -ItemType Directory -Force (Join-Path $root 'docs\images') | Out-Null
$png.Save((Join-Path $root 'docs\images\logo.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$png.Dispose()

# --- Images de l'assistant d'installation (Inno Setup : 24 bits, 100 % et 200 %) ---
function Save-WizardBmp([int]$w, [int]$h, [string]$path, [bool]$tall) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $rect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
    if ($tall) {
        $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $blue, $teal, 70)
        $g.FillRectangle($brush, $rect)
        $size = $w * 0.62
        Draw-Logo $g (($w - $size) / 2) ($h * 0.22) $size $false
        $font = New-Object System.Drawing.Font('Segoe UI Semibold', [float]($w * 0.115), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
        $fmt = New-Object System.Drawing.StringFormat; $fmt.Alignment = 'Center'
        $g.DrawString('SpokaPrint', $font, [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF(0, ($h * 0.22 + $size + $h * 0.03), $w, ($w * 0.2))), $fmt)
    } else {
        $g.Clear([System.Drawing.Color]::White)
        Draw-Logo $g ($w * 0.05) ($h * 0.05) ($w * 0.9) $true
    }
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Bmp)
    $bmp.Dispose()
}
Save-WizardBmp 164 314 (Join-Path $installerDir 'wizard-100.bmp') $true
Save-WizardBmp 328 628 (Join-Path $installerDir 'wizard-200.bmp') $true
Save-WizardBmp 55 55   (Join-Path $installerDir 'wizard-small-100.bmp') $false
Save-WizardBmp 110 110 (Join-Path $installerDir 'wizard-small-200.bmp') $false

Write-Host "Icône : $icoPath"
Write-Host "Assistant : $installerDir"
