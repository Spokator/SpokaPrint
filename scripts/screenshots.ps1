# Captures de la fiche Microsoft Store, générées par SpokaPrint lui-même en mode démonstration (données fictives :
# poste PC-DEMO-01, imprimantes et adresses de documentation 192.0.2.x) :
#   .\scripts\screenshots.ps1                      -> dist-store\captures\store-fr-*.png et store-en-*.png (1600 × 900)
#   .\scripts\screenshots.ps1 -Lang fr             -> français seulement
#   .\scripts\screenshots.ps1 -RawFolder <dossier> -> met en forme des captures déjà prises (<dossier>\fr, <dossier>\en),
#                                                    par exemple par l'édition Store installée sur un poste de test
# L'application (dist\app-<arch>, publiée au besoin) s'ouvre avec --screenshot --demo, enregistre chaque page puis se
# ferme. Données isolées (SPOKAPRINT_HOME temporaire) : rien n'est écrit dans %ProgramData%\SpokaPrint. Les pages des
# paramètres (dossier des données, informations sur le poste réel) ne sont pas retenues pour la fiche.
param(
    [ValidateSet("x64", "arm64")] [string]$Arch = $(if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64') { "arm64" } else { "x64" }),
    [string]$Output,
    [ValidateSet("fr", "en")] [string[]]$Lang = @("fr", "en"),
    [string]$RawFolder
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not $Output) { $Output = Join-Path $root "dist-store\captures" }
Add-Type -AssemblyName System.Drawing

# Captures retenues pour la fiche (au plus 10 par langue) : nom écrit par l'application -> nom lisible.
$pages = [ordered]@{
    "1-accueil"            = "1-accueil"
    "2b-ajouter-trouvees"  = "2-ajouter-trouvees"
    "2d-ajouter-verifier"  = "3-ajouter-verifier"
    "2g-ajouter-termine"   = "4-ajouter-termine"
    "3-reseau"             = "5-reseau"
    "4b-deployer-liste"    = "6-deployer"
    "4c-deployer-verifier" = "7-deployer-verifier"
}

New-Item -ItemType Directory -Force $Output | Out-Null
Get-ChildItem $Output -Filter "store-*.png" -ErrorAction SilentlyContinue | Remove-Item

foreach ($l in $Lang) {
    if ($RawFolder) {
        $raw = Join-Path $RawFolder $l
        if (-not (Test-Path $raw)) { throw "Captures absentes : $raw" }
    }
    else {
        $exe = Join-Path $root "dist\app-$Arch\SpokaPrint.App.exe"
        if (-not (Test-Path $exe)) {
            & "$PSScriptRoot\publish.ps1" -Arch $Arch -SkipTests
            if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "La publication a échoué." }
        }
        $raw = Join-Path $env:TEMP "spokaprint-store-captures-$l"
        Remove-Item $raw -Recurse -Force -ErrorAction SilentlyContinue
        $env:SPOKAPRINT_HOME = Join-Path $env:TEMP "spokaprint-store-captures-home"
        try {
            Write-Host "Capture des pages ($l, démonstration)…"
            $ui = Start-Process $exe -ArgumentList "--screenshot `"$raw`" --demo --lang $l --theme light" -PassThru
            if (-not $ui.WaitForExit(300000)) { $ui.Kill(); throw "L'application ne s'est pas fermée." }
            if ($ui.ExitCode -ne 0) { throw "L'application a rencontré une erreur (code $($ui.ExitCode))." }
        }
        finally {
            Remove-Item Env:\SPOKAPRINT_HOME
        }
    }

    # Fiche du Store : 1600 × 900 (au moins 1366 × 768 exigé), capture centrée sur un fond aux couleurs du logo.
    foreach ($key in $pages.Keys) {
        $src = Join-Path $raw "$key.png"
        if (-not (Test-Path $src)) { throw "Capture manquante : $src" }
        $shot = [System.Drawing.Image]::FromFile($src)
        $canvasW = 1600; $canvasH = 900
        $canvas = New-Object System.Drawing.Bitmap($canvasW, $canvasH)
        $g = [System.Drawing.Graphics]::FromImage($canvas)
        $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'
        $rect = New-Object System.Drawing.Rectangle(0, 0, $canvasW, $canvasH)
        $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect,
            [System.Drawing.Color]::FromArgb(255, 11, 99, 206), [System.Drawing.Color]::FromArgb(255, 20, 184, 166), 35)
        $g.FillRectangle($brush, $rect)
        $ratio = [Math]::Min(($canvasW - 120) / $shot.Width, ($canvasH - 90) / $shot.Height)
        $w = [int]($shot.Width * $ratio); $h = [int]($shot.Height * $ratio)
        $x = [int](($canvasW - $w) / 2); $y = [int](($canvasH - $h) / 2)
        $g.FillRectangle((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(60, 0, 0, 0))), $x + 6, $y + 10, $w, $h)
        # Fond opaque sous la capture (fenêtre Fluent : zones transparentes possibles).
        $g.FillRectangle((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 243, 243, 243))), $x, $y, $w, $h)
        $g.DrawImage($shot, $x, $y, $w, $h)
        $g.Dispose(); $shot.Dispose()
        $canvas.Save((Join-Path $Output "store-$l-$($pages[$key]).png"), [System.Drawing.Imaging.ImageFormat]::Png)
        $canvas.Dispose()
    }
    if (-not $RawFolder) { Remove-Item $raw -Recurse -Force }
}
Write-Host "OK -> $Output ($($pages.Count) captures par langue : store-<langue>-*.png, 1600 × 900)" -ForegroundColor Green
