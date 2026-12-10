# Publie une version de SpokaPrint sur GitHub : construit les installeurs x64 et ARM64, puis crée la Release vX.Y.Z
# (github.com/Spokator/SpokaPrint) avec les notes du CHANGELOG. La mise à jour automatique lit ces Releases.
#   .\scripts\release.ps1            -> release de la version indiquée dans Directory.Build.props
#   .\scripts\release.ps1 -Draft     -> brouillon (non visible par la mise à jour automatique)
#   .\scripts\release.ps1 -SkipBuild -> publie les installeurs déjà présents dans dist\ (construits et signés par
#                                        .github\workflows\release.yml) sans reconstruire
#   .\scripts\release.ps1 -RequireSignature -> refuse de publier des installeurs sans signature valide
param(
    [switch]$Draft,
    [switch]$SkipTests,
    [switch]$SkipBuild,
    [switch]$RequireSignature
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

[xml]$props = Get-Content "$root\Directory.Build.props"
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$tag = "v$version"
$repo = "Spokator/SpokaPrint"

if (git status --porcelain) { throw "Des modifications ne sont pas commitées : commitez avant de publier." }
# Le sous-module doit pointer sur un commit publié de SpokaPilote (sinon personne ne pourrait reconstruire la version).
$ErrorActionPreference = "Continue"
$sub = git submodule status external/SpokaPilote 2>&1
$ErrorActionPreference = "Stop"
if ("$sub" -match '^[+-]') { throw "Sous-module external\SpokaPilote non initialisé ou modifié : $sub" }
$commit = ("$sub".Trim() -split ' ')[0].TrimStart('+', '-', 'U')
$ErrorActionPreference = "Continue"
gh api "repos/Spokator/SpokaPilote/commits/$commit" *> $null
$commitPublished = $LASTEXITCODE -eq 0
gh release view $tag --repo $repo *> $null
$exists = $LASTEXITCODE -eq 0
$ErrorActionPreference = "Stop"
if (-not $commitPublished) { throw "Le commit $commit du moteur n'est pas publié sur github.com/Spokator/SpokaPilote : poussez-le d'abord." }
if ($exists) { throw "La Release $tag existe déjà : augmentez la version dans Directory.Build.props." }

if (-not $SkipBuild) { & "$PSScriptRoot\build-installer.ps1" -SkipTests:$SkipTests -RequireSignature:$RequireSignature }
$setup = Join-Path $root "dist\SpokaPrint-Setup-$version.exe"
$setupArm = Join-Path $root "dist\SpokaPrint-Installer-$version-arm64.exe"
foreach ($f in $setup, $setupArm) { if (-not (Test-Path $f)) { throw "Installeur introuvable : $f" } }
if ($RequireSignature) {
    foreach ($f in $setup, $setupArm) {
        $sig = Get-AuthenticodeSignature $f
        if ($sig.Status -ne "Valid" -or -not $sig.TimeStamperCertificate) { throw "Installeur sans signature valide et horodatée : $f ($($sig.Status)) : publication annulée." }
    }
}

# Notes : la section du CHANGELOG correspondant à la version.
$changelog = Get-Content "$root\CHANGELOG.md" -Raw -Encoding UTF8
$section = [regex]::Match($changelog, "(?ms)^## $([regex]::Escape($version))\b.*?\r?\n(.*?)(?=^## |\z)").Groups[1].Value.Trim()
if (-not $section) { throw "Aucune section « ## $version » dans CHANGELOG.md." }
$notes = Join-Path $env:TEMP "spokaprint-notes-$version.md"
"## Nouveautés de la $version`n`n$section`n`n**Installation :** ``SpokaPrint-Setup-$version.exe`` (PC Intel/AMD) ou ``SpokaPrint-Installer-$version-arm64.exe`` (PC ARM64). Pour un parc : ``SpokaPrint-Setup-$version.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART``, puis ``spokaprint schedule enable --profile \\srv\partage\imprimantes.json``." |
    Set-Content $notes -Encoding UTF8

# Code signing policy : mention exigée sur chaque page de téléchargement (SignPath Foundation).
"`n**Code signing policy :** https://spokator.github.io/SpokaPilote/signature.html (free code signing provided by SignPath.io, certificate by SignPath Foundation)." |
    Add-Content $notes -Encoding UTF8

# git et gh écrivent leur progression sur stderr : on lit les codes de sortie plutôt que le flux d'erreur.
$ErrorActionPreference = "Continue"
git push origin HEAD 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { $ErrorActionPreference = "Stop"; throw "git push a échoué." }
$ghArgs = @("release", "create", $tag, $setup, $setupArm, "--repo", $repo, "--title", "SpokaPrint $version", "--notes-file", $notes)
if ($Draft) { $ghArgs += "--draft" }
gh @ghArgs 2>&1 | ForEach-Object { "$_" }
$ghExit = $LASTEXITCODE
$ErrorActionPreference = "Stop"
if ($ghExit -ne 0) { throw "La création de la Release a échoué." }
Write-Host "OK -> https://github.com/$repo/releases/tag/$tag" -ForegroundColor Green
if ((Get-AuthenticodeSignature $setup).Status -eq "NotSigned") {
    Write-Host "Installeurs non signés (SmartScreen peut avertir) : voir external\SpokaPilote\docs\SIGNATURE.md." -ForegroundColor Yellow
}

# Manifestes winget de cette version (URL + SHA-256 des installeurs publiés), commités dans packaging\winget\<version>.
# Soumission : voir external\SpokaPilote\docs\DISTRIBUTION.md (identifiant Spoka.SpokaPrint).
if (-not $Draft) {
    try {
        & "$PSScriptRoot\winget-manifest.ps1" -Version $version
        $ErrorActionPreference = "Continue" # progression de git sur stderr : on lit les codes de sortie
        git add "packaging/winget/$version"
        git commit -q -m "winget : manifestes $version"
        if ($LASTEXITCODE -eq 0) { git push origin HEAD }
        $ErrorActionPreference = "Stop"
    }
    catch {
        Write-Host "Manifestes winget non générés : $($_.Exception.Message) (relancez .\scripts\winget-manifest.ps1)" -ForegroundColor Yellow
    }
}
