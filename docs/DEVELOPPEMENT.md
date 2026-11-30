# Développement

## Organisation

```text
SpokaPrint.sln
├── external/SpokaPilote/          sous-module git : moteur partagé (SpokaPilote.Core)
├── src/SpokaPrint.Engine/         logique de SpokaPrint (découverte, installation, profils, inventaire, tâche planifiée)
├── src/SpokaPrint.Cli/            spokaprint.exe
├── src/SpokaPrint.App/            SpokaPrint.App.exe (WPF, thème Fluent, français + Localization/en.json)
├── tests/SpokaPrint.Tests/        tests xUnit (données isolées dans SPOKAPRINT_HOME)
├── installer/SpokaPrint.iss       installeur Inno Setup (x64, ARM64)
├── scripts/                       publish.ps1, build-installer.ps1, release.ps1
└── tools/make-assets.ps1          icône et images de l'assistant d'installation
```

Le moteur de confiance (sources officielles, signatures, `pnputil`, catalogue Microsoft, SNMP/IPP, profils
d'imprimantes, déploiement idempotent, tâches SYSTEM, mise à jour vérifiée) vit dans **SpokaPilote.Core** et n'est pas
dupliqué. SpokaPrint déclare son identité au démarrage (`SpokaPrintProduct.Initialize()` → `AppIdentity.Use`) :
données dans `%ProgramData%\SpokaPrint`, journaux `spokaprint-*.log`, tâches dans `\SpokaPrint`, mises à jour depuis
`Spokator/SpokaPrint`. SpokaPilote garde son identité par défaut et n'est pas affecté.

## Sous-module du moteur

```powershell
git clone --recurse-submodules https://github.com/Spokator/SpokaPrint.git
# ou, après un clone simple :
git submodule update --init
```

Le sous-module pointe sur un commit précis de SpokaPilote. Une évolution du moteur se fait **dans SpokaPilote**
(commit compatible, tests de SpokaPilote au vert), puis :

```powershell
git -C external/SpokaPilote fetch
git -C external/SpokaPilote checkout <commit>
git add external/SpokaPilote
git commit -m "Moteur : SpokaPilote <commit>"
```

`scripts\release.ps1` refuse de publier si le commit du sous-module n'est pas publié sur github.com/Spokator/SpokaPilote.

## Construire, tester, lancer

```powershell
dotnet build SpokaPrint.sln -c Release          # 0 avertissement attendu
$env:SPOKAPRINT_HOME = "$env:TEMP\spokaprint-dev"   # jamais %ProgramData%\SpokaPrint pendant le développement
dotnet test SpokaPrint.sln -c Release
dotnet run --project src\SpokaPrint.App -c Release
dotnet run --project src\SpokaPrint.Cli -c Release -- discover --no-status
```

Mode capture de l'interface (contrôle visuel, utilisé par `publish.ps1`) :

```powershell
SpokaPrint.App.exe --screenshot <dossier> [--lang fr|en] [--theme light|dark] [--demo]
```

Une image PNG par page et par section (11 : accueil, assistant, imprimantes du réseau, déploiement en 4 vues,
paramètres en 3 vues), puis fermeture ; code de sortie `3` si l'interface rencontre une erreur. Sans `--demo`, aucune
recherche sur le réseau n'est lancée. Avec `--demo` (données fictives, adresses de documentation 192.0.2.0/24 ; aucune
recherche, aucune modification du poste, même en administrateur), les étapes de l'assistant « Ajouter une imprimante »
sont aussi capturées (16 vues : recherche, imprimantes trouvées, adresse inconnue, vérifier, détails techniques,
installation simulée, résultat). En anglais, `missing-translations.txt` liste les textes sans traduction.

Organisation de l'interface : `MainWindow.xaml` (navigation par tâches, barre d'état) et une vue par page dans
`src/SpokaPrint.App/Views` ; un fichier `MainViewModel.*.cs` par page. Les textes d'un modèle de données (`DataTemplate`)
se traduisent avec `{l:Tr 'texte'}` (ils ne sont pas dans l'arbre parcouru par `Loc.Translate`).

## Installeurs et publication

```powershell
.\scripts\publish.ps1 -Arch x64            # dist\app-x64 + contrôles (CLI, interface fr/en)
.\scripts\build-installer.ps1              # dist\SpokaPrint-Setup-<v>.exe et SpokaPrint-Installer-<v>-arm64.exe
.\scripts\release.ps1 [-Draft]             # Release GitHub vX.Y.Z (notes du CHANGELOG)
.\scripts\build-store.ps1                  # dist-store\SpokaPrint-<v>.msixbundle (Microsoft Store, non signé)
.\scripts\build-store.ps1 -TestSign        # même lot signé par un certificat de test (essai sur un poste de test)
.\scripts\screenshots.ps1                  # dist-store\captures\store-*.png (fiche Store, mode démonstration)
```

Édition Microsoft Store : voir [PUBLICATION-STORE.md](PUBLICATION-STORE.md) (manifeste `packaging\AppxManifest.xml`,
visuels `packaging\Assets` générés par `tools\make-assets.ps1 -MsixOnly`, comportement propre à l'édition dans
`src\SpokaPrint.Engine\StoreEdition.cs`).

Signature facultative avec les outils du moteur (`external\SpokaPilote\scripts\signing.ps1`, variables
`SPOKAPILOTE_SIGN_*`, voir `external\SpokaPilote\docs\SIGNATURE.md`).

L'installeur : `Program Files\SpokaPrint`, commande `spokaprint` dans le PATH (facultatif), AppId propre à SpokaPrint,
`/RELAUNCH=1` pour la mise à jour depuis l'application, suppression de la tâche planifiée à la désinstallation.

## Règles de développement

- Ne jamais installer, modifier ou retirer de vraies imprimantes, ports ou pilotes sur un poste de développement hors
  simulation ; la découverte se limite au réseau local, réglages par défaut (discrets).
- Tests : aucune action sur le système (contextes simulés, profils non applicables, données temporaires).
- Interface : textes en français dans le XAML et le code ; traduction anglaise dans `Localization/en.json`.
