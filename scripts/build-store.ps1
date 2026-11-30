# Construit le paquet MSIX de SpokaPrint pour le Microsoft Store dans dist-store\ :
#   .\scripts\build-store.ps1                  -> SpokaPrint-<version>.msixbundle (x64 + ARM64), NON signé : le Store le signe
#   .\scripts\build-store.ps1 -Arch x64        -> lot ne contenant que x64 (SpokaPrint-<version>-x64.msix gardé à côté)
#   .\scripts\build-store.ps1 -TestSign        -> signé avec un certificat auto-signé local (essai en chargement latéral)
#   .\scripts\build-store.ps1 -Sign            -> signé avec VOTRE certificat (variables SPOKAPILOTE_SIGN_*, voir
#                                                 external\SpokaPilote\docs\SIGNATURE.md), pour une distribution hors Store
#   .\scripts\build-store.ps1 -Screenshots     -> génère aussi les captures de la fiche Store (dist-store\captures)
# Identité réservée dans Partner Center (valeurs par défaut) : Spokator.SpokaPrint, CN=1FBF4454-E4DA-41D2-BBA3-8C9433B84CE4,
# Spokator. Aucun SDK Windows requis : makeappx, makepri et signtool viennent du paquet NuGet officiel
# Microsoft.Windows.SDK.BuildTools, téléchargé une fois dans packaging\deps (non suivi par git).
param(
    [ValidateSet("x64", "arm64", "all")] [string]$Arch = "all",
    [string]$IdentityName = "Spokator.SpokaPrint",
    [string]$Publisher = "CN=1FBF4454-E4DA-41D2-BBA3-8C9433B84CE4",
    [string]$PublisherDisplayName = "Spokator",
    [switch]$TestSign,
    [switch]$Sign,
    [switch]$Screenshots,
    [switch]$SkipTests
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not (Test-Path "$root\external\SpokaPilote\scripts\signing.ps1")) {
    throw "Moteur absent : lancez « git submodule update --init » (sous-module external\SpokaPilote)."
}
# Outils communs du moteur (SDK Build Tools, signature) ; dépendances téléchargées dans CE dépôt (packaging\deps).
. "$root\external\SpokaPilote\scripts\signing.ps1"
$script:SpokaRoot = $root
$script:SpokaSignUrl = "https://github.com/Spokator/SpokaPrint"

if ($TestSign -and $Sign) { throw "Choisissez -TestSign (certificat de test) OU -Sign (votre certificat)." }

[xml]$props = Get-Content "$root\Directory.Build.props"
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$msixVersion = "$version.0" # le 4ᵉ nombre doit rester 0 pour le Store
Write-Host "SpokaPrint $msixVersion — $IdentityName ($Publisher)" -ForegroundColor Cyan

# Signature du paquet : l'éditeur déclaré dans le manifeste doit être exactement le sujet du certificat.
$packageSigning = $null
$cert = $null
if ($Sign) {
    $packageSigning = Get-SigningConfig
    if (-not $packageSigning) { throw "-Sign : aucune signature configurée (voir external\SpokaPilote\docs\SIGNATURE.md)." }
    if ($packageSigning.Subject) {
        if ($PSBoundParameters.ContainsKey("Publisher") -and $Publisher -ne $packageSigning.Subject) {
            throw "-Publisher « $Publisher » différent du sujet du certificat « $($packageSigning.Subject) » : Windows refuserait le paquet."
        }
        $Publisher = $packageSigning.Subject
    }
    elseif (-not $PSBoundParameters.ContainsKey("Publisher")) {
        throw "Avec Azure Artifact Signing, indiquez -Publisher avec le sujet exact du certificat (portail Azure > profil de certificat)."
    }
    Write-Host "Signature : $($packageSigning.Description) ; éditeur du paquet : $Publisher" -ForegroundColor Cyan
}
elseif ($TestSign) {
    # Certificat de test dans le magasin PERSONNEL de l'utilisateur (jamais dans les magasins de l'ordinateur).
    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $Publisher -and $_.HasPrivateKey } | Select-Object -First 1
    if (-not $cert) {
        $cert = New-SelfSignedCertificate -Type Custom -Subject $Publisher -KeyUsage DigitalSignature -FriendlyName "SpokaPrint (test MSIX)" `
            -CertStoreLocation "Cert:\CurrentUser\My" -NotAfter (Get-Date).AddMonths(3) `
            -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
        Write-Host "Certificat de test créé : $($cert.Thumbprint) (Cert:\CurrentUser\My, à supprimer après vos essais)" -ForegroundColor Yellow
    }
    $packageSigning = [pscustomobject]@{
        Mode = "Test"; Description = "certificat de test « $Publisher »"; SignTool = (Get-SdkBuildTools).SignTool
        Timestamp = $null; SignArgs = @("/fd", "SHA256", "/sha1", $cert.Thumbprint); Subject = $Publisher; Secret = $null
    }
}

$tools = Get-SdkBuildTools
$makePri = Join-Path (Split-Path $tools.MakeAppx) "makepri.exe"
if (-not (Test-Path $makePri)) { throw "makepri.exe introuvable à côté de makeappx.exe ($makePri)." }
$distStore = Join-Path $root "dist-store"
New-Item -ItemType Directory -Force $distStore | Out-Null
Get-ChildItem "$distStore\*" -File -Include *.msix, *.msixbundle, *.cer -ErrorAction SilentlyContinue | Remove-Item
$archs = if ($Arch -eq "all") { @("x64", "arm64") } else { @($Arch) }

# Manifeste : jetons remplacés (identité, éditeur, version, architecture).
function New-Manifest([string]$Architecture) {
    $m = Get-Content (Join-Path $root "packaging\AppxManifest.xml") -Raw -Encoding UTF8
    $m = $m.Replace("__IDENTITY_NAME__", $IdentityName).Replace("__PUBLISHER__", [System.Security.SecurityElement]::Escape($Publisher)).
        Replace("__PUBLISHER_DISPLAY_NAME__", [System.Security.SecurityElement]::Escape($PublisherDisplayName)).
        Replace("__VERSION__", $msixVersion).Replace("__ARCH__", $Architecture)
    if ($m -match "__[A-Z_]+__") { throw "Jeton non remplacé dans le manifeste : $($Matches[0])" }
    return $m
}

# Index des ressources (resources.pri) : visuels à toutes les échelles (scale-NNN, targetsize-NN) et textes fr-FR/en-US.
# Construit sur un dossier ne contenant QUE le manifeste, Assets et Strings (pas les centaines de DLL de l'application,
# dont les dossiers de langue « fr »/« en » seraient pris pour des ressources).
function New-ResourceIndex([string]$Layout, [string]$Manifest) {
    $pri = Join-Path $distStore "pri"
    if (Test-Path $pri) { Remove-Item $pri -Recurse -Force }
    New-Item -ItemType Directory -Force $pri | Out-Null
    Copy-Item (Join-Path $Layout "Assets") (Join-Path $pri "Assets") -Recurse
    Copy-Item (Join-Path $root "packaging\Strings") (Join-Path $pri "Strings") -Recurse
    [System.IO.File]::WriteAllText((Join-Path $pri "AppxManifest.xml"), $Manifest, (New-Object System.Text.UTF8Encoding($false)))
    $config = Join-Path $distStore "priconfig.xml"
    & $makePri createconfig /cf $config /dq lang-fr-FR_scale-100 /pv 10.0.0 /o | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "makepri createconfig a échoué." }
    # Un seul fichier resources.pri (pas de paquets de ressources séparés par langue ou par échelle).
    [xml]$cfg = Get-Content $config
    $packaging = $cfg.resources.SelectSingleNode("packaging")
    if ($packaging) { [void]$cfg.resources.RemoveChild($packaging) }
    $cfg.Save($config)
    $out = & $makePri new /pr $pri /cf $config /mn (Join-Path $pri "AppxManifest.xml") /of (Join-Path $Layout "resources.pri") /o 2>&1
    if ($LASTEXITCODE -ne 0) { $out | Write-Host; throw "makepri new a échoué." }
    Remove-Item $pri -Recurse -Force
    Remove-Item $config -Force
}

$packages = @()
$first = $true
foreach ($a in $archs) {
    # 1. Application autonome (interface + CLI) ; ses exe/dll sont signés si une signature est configurée (-Sign).
    & "$PSScriptRoot\publish.ps1" -Arch $a -SkipTests:($SkipTests -or -not $first)
    if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "La publication $a a échoué." }
    $first = $false

    $layout = Join-Path $distStore "layout-$a"
    if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
    New-Item -ItemType Directory -Force $layout | Out-Null
    Copy-Item "$root\dist\app-$a\*" $layout -Recurse
    foreach ($exe in "SpokaPrint.App.exe", "spokaprint.exe") {
        if (-not (Test-Path (Join-Path $layout $exe))) { throw "$exe absent du paquet $a (déclaré dans AppxManifest.xml)." }
    }

    # 2. Manifeste, visuels et index des ressources.
    Copy-Item (Join-Path $root "packaging\Assets") (Join-Path $layout "Assets") -Recurse -Force
    $manifest = New-Manifest $a
    [System.IO.File]::WriteAllText((Join-Path $layout "AppxManifest.xml"), $manifest, (New-Object System.Text.UTF8Encoding($false)))
    New-ResourceIndex $layout $manifest

    # 3. Paquet de l'architecture (makeappx valide le manifeste et les fichiers qu'il cite).
    $msix = Join-Path $distStore "SpokaPrint-$version-$a.msix"
    $out = & $tools.MakeAppx pack /d $layout /p $msix /o 2>&1
    if ($LASTEXITCODE -ne 0) { $out | Write-Host; throw "makeappx pack a échoué ($a)." }
    Remove-Item $layout -Recurse -Force
    # Paquets signés AVANT d'être réunis : le lot et chacun de ses paquets portent la même signature.
    if ($packageSigning) { Invoke-CodeSign $packageSigning @($msix) "SpokaPrint"; Test-CodeSignature $packageSigning $msix }
    $packages += $msix
}

# 4. Lot (.msixbundle) : le fichier à soumettre au Store ; Windows installe l'architecture du poste.
$bundleDir = Join-Path $distStore "bundle"
if (Test-Path $bundleDir) { Remove-Item $bundleDir -Recurse -Force }
New-Item -ItemType Directory -Force $bundleDir | Out-Null
$packages | ForEach-Object { Copy-Item $_ $bundleDir }
$bundle = Join-Path $distStore "SpokaPrint-$version.msixbundle"
$out = & $tools.MakeAppx bundle /d $bundleDir /p $bundle /bv $msixVersion /o 2>&1
if ($LASTEXITCODE -ne 0) { $out | Write-Host; throw "makeappx bundle a échoué." }
Remove-Item $bundleDir -Recurse -Force
$packages += $bundle

# 5. Signature facultative du lot (jamais pour une soumission au Store : il signe lui-même).
if ($packageSigning) {
    Invoke-CodeSign $packageSigning @($bundle) "SpokaPrint"
    Test-CodeSignature $packageSigning $bundle
    if ($TestSign) {
        $cer = Join-Path $distStore "SpokaPrint-test.cer"
        Export-Certificate -Cert $cert -FilePath $cer | Out-Null
        Write-Host "Test : importez $cer dans « Ordinateur local > Personnes autorisées » du poste de TEST, puis Add-AppxPackage." -ForegroundColor Yellow
    }
}

if ($Screenshots) { & "$PSScriptRoot\screenshots.ps1" -Output (Join-Path $distStore "captures") }

$state = if ($packageSigning) { "signé : $($packageSigning.Description)" } else { "non signé, pour le Store" }
foreach ($p in $packages) { Write-Host "OK -> $p ($state)" -ForegroundColor Green }
