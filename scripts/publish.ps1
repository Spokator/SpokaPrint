# Publie SpokaPrint (interface + ligne de commande) en autonome dans .\dist\app-<arch> (aucune installation de .NET requise).
# Contrôles : fichiers attendus, « spokaprint --version », et ouverture de l'interface en mode capture (chaque page et
# chaque onglet, en français et en anglais, code 3 en cas d'erreur d'interface).
param(
    [string]$Configuration = "Release",
    [ValidateSet("x64", "arm64")] [string]$Arch = "x64",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# Le moteur partagé vient du sous-module external\SpokaPilote.
if (-not (Test-Path "$root\external\SpokaPilote\src\SpokaPilote.Core\SpokaPilote.Core.csproj")) {
    throw "Moteur absent : lancez « git submodule update --init » (sous-module external\SpokaPilote)."
}

if (-not $SkipTests) {
    $env:SPOKAPRINT_HOME = Join-Path $env:TEMP "spokaprint-tests"
    dotnet test "$root\tests\SpokaPrint.Tests" -c $Configuration --nologo
    if ($LASTEXITCODE -ne 0) { throw "Les tests ont échoué." }
    Remove-Item Env:\SPOKAPRINT_HOME
}

$out = Join-Path $root "dist\app-$Arch"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

# Les deux exécutables partagent le même runtime .NET dans un seul dossier (installeur plus léger).
foreach ($project in "src\SpokaPrint.App\SpokaPrint.App.csproj", "src\SpokaPrint.Cli\SpokaPrint.Cli.csproj") {
    dotnet publish "$root\$project" -c $Configuration -r "win-$Arch" --self-contained true `
        -p:DebugType=none -o $out --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "La publication de $project a échoué." }
}
# Contrôles : deux projets publiés dans le même dossier ne doivent jamais s'écraser (Windows ignore la casse).
foreach ($required in "SpokaPrint.App.exe", "SpokaPrint.App.dll", "spokaprint.exe", "spokaprint.dll", "SpokaPrint.Engine.dll", "SpokaPilote.Core.dll") {
    if (-not (Test-Path (Join-Path $out $required))) { throw "Fichier attendu absent après publication : $required" }
}

# Signature FACULTATIVE, avec les outils du moteur (variables SPOKAPILOTE_SIGN_*, voir
# external\SpokaPilote\docs\SIGNATURE.md) : seuls les fichiers de SpokaPrint et du moteur sont signés.
. "$root\external\SpokaPilote\scripts\signing.ps1"
$script:SpokaSignUrl = "https://github.com/Spokator/SpokaPrint"
$signing = Get-SigningConfig
if ($signing) {
    Write-Host "Signature : $($signing.Description)" -ForegroundColor Cyan
    $own = @(Get-ChildItem $out -Recurse -File -Include *.exe, *.dll | Where-Object { $_.Name -like "SpokaPrint*" -or $_.Name -like "spokaprint*" -or $_.Name -eq "SpokaPilote.Core.dll" } | ForEach-Object FullName)
    Invoke-CodeSign $signing $own "SpokaPrint"
    foreach ($f in $own) { Test-CodeSignature $signing $f }
}

# Les contrôles d'exécution ne sont possibles que pour l'architecture de ce poste (un PC x64 n'exécute pas l'ARM64).
$hostArch = if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64') { "arm64" } else { "x64" }
if ($Arch -ne $hostArch) {
    Write-Host "OK -> $out ($Arch : contrôles d'exécution impossibles sur ce poste $hostArch)" -ForegroundColor Yellow
    return
}
$cliVersion = & (Join-Path $out "spokaprint.exe") --version
if ($LASTEXITCODE -ne 0) { throw "spokaprint.exe ne démarre pas." }
$gui = [System.Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $out "SpokaPrint.App.exe"))
if ($gui.InternalName -notlike "SpokaPrint.App*") { throw "SpokaPrint.App.exe n'est pas l'interface graphique ($($gui.InternalName))." }

# Contrôle de l'interface : elle doit s'ouvrir, afficher chaque page et chaque section, puis se fermer sans erreur,
# en français et en anglais (sans --demo : 11 vues, aucune recherche sur le réseau). Données isolées (SPOKAPRINT_HOME) : rien n'est écrit dans %ProgramData%\SpokaPrint.
$expected = 11
$env:SPOKAPRINT_HOME = Join-Path $env:TEMP "spokaprint-smoke-home"
try {
    foreach ($lang in "fr", "en") {
        $shots = Join-Path $env:TEMP "spokaprint-smoke-$lang"
        Remove-Item $shots -Recurse -Force -ErrorAction SilentlyContinue
        $ui = Start-Process (Join-Path $out "SpokaPrint.App.exe") -ArgumentList "--screenshot `"$shots`" --lang $lang" -PassThru
        if (-not $ui.WaitForExit(120000)) { $ui.Kill(); throw "L'interface ($lang) ne s'est pas fermée (fenêtre d'erreur ?)." }
        if ($ui.ExitCode -ne 0) { throw "L'interface ($lang) a rencontré une erreur (code $($ui.ExitCode)) : voir $env:SPOKAPRINT_HOME\Logs." }
        $count = (Get-ChildItem $shots -Filter *.png).Count
        if ($count -lt $expected) { throw "L'interface ($lang) n'a affiché que $count vue(s) sur $expected." }
        if ($lang -eq "en") {
            $missing = @(Get-Content (Join-Path $shots "missing-translations.txt") -Encoding UTF8 | Where-Object { $_ -and $_ -notmatch '^(SpokaPrint|CN=.*)$' })
            if ($missing.Count -gt 0) { Write-Host "Textes sans traduction anglaise ($($missing.Count)) :`n  $($missing -join "`n  ")" -ForegroundColor Yellow }
        }
    }
}
finally {
    Remove-Item Env:\SPOKAPRINT_HOME
}
Write-Host "OK -> $out (CLI $cliVersion, interface : $expected vues en français et en anglais)" -ForegroundColor Green
