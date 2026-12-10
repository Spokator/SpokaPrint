# Construit les installeurs Windows de SpokaPrint :
#   dist\SpokaPrint-Setup-<version>.exe            (PC x64 : Intel / AMD)
#   dist\SpokaPrint-Installer-<version>-arm64.exe  (PC ARM64 : Snapdragon, Surface)
# Le nom ARM64 ne contient pas « Setup » : la mise à jour automatique distingue ainsi les deux installeurs.
#   -SkipPublish      : reprend dist\app-<arch> tel quel (programmes signés par SignPath, .github\workflows\release.yml)
#   -RequireSignature : refuse de construire si les programmes repris ne sont pas signés (avec -SkipPublish), ou si aucune
#                       signature locale n'est configurée (sans -SkipPublish)
param(
    [ValidateSet("x64", "arm64", "all")] [string]$Arch = "all",
    [switch]$SkipTests,
    [switch]$SkipPublish,
    [switch]$RequireSignature
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

[xml]$props = Get-Content "$root\Directory.Build.props"
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
Write-Host "SpokaPrint $version" -ForegroundColor Cyan

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    Write-Host "Installation d'Inno Setup…"
    winget install --id JRSoftware.InnoSetup -e --silent --accept-package-agreements --accept-source-agreements
    $iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
}

# Signature facultative (outils du moteur, variables SPOKAPILOTE_SIGN_*) : rien ne change sans configuration.
. "$root\external\SpokaPilote\scripts\signing.ps1"
$script:SpokaSignUrl = "https://github.com/Spokator/SpokaPrint"
$signing = Get-SigningConfig -Required:($RequireSignature -and -not $SkipPublish)
if ($signing) { Write-Host "Signature : $($signing.Description)" -ForegroundColor Cyan }
else { Write-Host "Signature : non configurée (installeurs non signés)" -ForegroundColor DarkGray }

$archs = if ($Arch -eq "all") { @("x64", "arm64") } else { @($Arch) }
$first = $true
foreach ($a in $archs) {
    # 1. Application autonome (interface + CLI) ; les tests ne tournent qu'une fois.
    if ($SkipPublish) {
        $app = Join-Path $root "dist\app-$a"
        if (-not (Test-Path (Join-Path $app "spokaprint.exe"))) { throw "-SkipPublish : $app absent (lancez d'abord publish.ps1)." }
        if ($RequireSignature) {
            $unsigned = @(Get-ChildItem $app -File -Include *.exe, *.dll -Recurse | Where-Object { $_.Name -like "SpokaPrint*" -or $_.Name -like "spokaprint*" } |
                Where-Object { (Get-AuthenticodeSignature $_.FullName).Status -ne "Valid" })
            if ($unsigned.Count -gt 0) { throw "Programmes non signés dans $app : $($unsigned.Name -join ', ')" }
        }
    }
    else {
        & "$PSScriptRoot\publish.ps1" -Arch $a -SkipTests:($SkipTests -or -not $first)
        if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "La publication $a a échoué." }
    }
    $first = $false

    # 2. Inno Setup (installeur et désinstalleur signés si une signature est configurée).
    $isccArgs = @("/DAppVersion=$version", "/DAppArch=$a", "/Qp")
    if ($signing) { $isccArgs += @("/DSign=1", "/Sspokasign=$((Get-InnoSignCommand $signing).Replace('SpokaPilote', 'SpokaPrint'))") }
    # Le stderr d'ISCC ne doit pas devenir une exception (on lit le code de sortie) ; un mot de passe éventuel est masqué.
    $ErrorActionPreference = "Continue"
    & $iscc @isccArgs "$root\installer\SpokaPrint.iss" 2>&1 | ForEach-Object { if ($signing) { Hide-SigningSecret $signing "$_" } else { "$_" } }
    $isccExit = $LASTEXITCODE
    $ErrorActionPreference = "Stop"
    if ($isccExit -ne 0) { throw "La compilation de l'installeur $a a échoué." }
    $setup = if ($a -eq "arm64") { "$root\dist\SpokaPrint-Installer-$version-arm64.exe" } else { "$root\dist\SpokaPrint-Setup-$version.exe" }
    if (-not (Test-Path $setup)) { throw "Installeur introuvable : $setup" }
    if ($signing) { Test-CodeSignature $signing $setup }
    $state = if ($signing) { "signé" } else { "non signé" }
    Write-Host "OK -> $setup ($state)" -ForegroundColor Green
}
