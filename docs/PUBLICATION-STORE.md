# Publier SpokaPrint sur le Microsoft Store

L'édition Microsoft Store est un paquet MSIX (x64 et ARM64) signé gratuitement par Microsoft : pas d'avertissement
SmartScreen, mises à jour automatiques par le Store, installation possible par `winget` ou Intune (source Microsoft
Store). Elle complète l'installeur classique, qui reste l'outil du déploiement sur le parc.

## 1. Identité réservée (Partner Center)

| Champ du manifeste | Valeur |
|---|---|
| `Package/Identity/Name` | `Spokator.SpokaPrint` |
| `Package/Identity/Publisher` | `CN=1FBF4454-E4DA-41D2-BBA3-8C9433B84CE4` |
| `Package/Properties/PublisherDisplayName` | `Spokator` |
| Nom de famille du paquet (PFN) | `Spokator.SpokaPrint_yys3fqva6g0jc` |
| ID Store | `9MZ175L5G06F` — lien `ms-windows-store://pdp/?productid=9MZ175L5G06F` |

Ce sont les valeurs par défaut de `scripts\build-store.ps1` (paramètres `-IdentityName`, `-Publisher`,
`-PublisherDisplayName` pour une autre réservation).

## 2. Construire le lot à soumettre

```powershell
git submodule update --init           # moteur external\SpokaPilote
.\scripts\build-store.ps1             # = -Arch all : tests, publication x64 et ARM64, paquets, lot
```

| Fichier (`dist-store\`) | Usage |
|---|---|
| `SpokaPrint-<version>.msixbundle` | **le fichier à soumettre** : x64 et ARM64 réunis, Windows installe l'architecture du poste |
| `SpokaPrint-<version>-x64.msix`, `-arm64.msix` | paquets séparés (contenus dans le lot) |

- Paquets **non signés** : c'est voulu, le Store les signe.
- Version : `Directory.Build.props` suivie de `.0` (ex. `1.2.1.0`) ; elle doit augmenter à chaque soumission.
- Le script vérifie que `SpokaPrint.App.exe` (interface) et `spokaprint.exe` (ligne de commande, alias
  `spokaprint`) cités par le manifeste sont présents, construit `resources.pri` (visuels à toutes les échelles, textes
  fr-FR et en-US de `packaging\Strings`) et laisse `makeappx` valider le manifeste.
- Outils : `makeappx`, `makepri`, `signtool` du paquet NuGet officiel `Microsoft.Windows.SDK.BuildTools`, téléchargé
  une fois dans `packaging\deps` (non suivi par git) ; aucun SDK Windows à installer.
- Visuels : `packaging\Assets` (Square44x44 avec ses variantes `targetsize-*` et `altform-unplated`/`lightunplated`,
  Square150x150, Wide310x150, StoreLogo, SplashScreen, échelles 100 à 400 %), régénérés par
  `tools\make-assets.ps1 -MsixOnly` ; logo de la fiche : `packaging\Store\StoreListing300.png`.

## 3. Essayer le paquet avant de le soumettre (poste de TEST uniquement)

```powershell
.\scripts\build-store.ps1 -TestSign -SkipTests
```

Le script crée un certificat auto-signé dont le sujet est l'éditeur réservé (`CN=1FBF4454-…`) dans **votre magasin
personnel** (`Cert:\CurrentUser\My`), signe les paquets et le lot, et exporte `dist-store\SpokaPrint-test.cer`.

Sur le poste de test (jamais sur un poste de production), en administrateur :

```powershell
Import-Certificate .\SpokaPrint-test.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
Add-AppxPackage .\SpokaPrint-1.2.1.msixbundle
spokaprint --version                    # alias d'exécution : 1.2.1
spokaprint config show                  # « édition Microsoft Store (paquet Spokator.SpokaPrint_…) »
spokaprint self-update                  # renvoie vers le Store, ne télécharge rien
spokaprint schedule enable --profile \\srv\p.json   # refusé (code 1), renvoi vers l'installeur classique
spokaprint inventory                    # lecture seule
& "$((Get-AppxPackage Spokator.SpokaPrint).InstallLocation)\SpokaPrint.App.exe" --screenshot C:\Temp\captures --demo
Remove-AppxPackage (Get-AppxPackage Spokator.SpokaPrint).PackageFullName
Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Subject -like 'CN=1FBF4454*' | Remove-Item
```

Après les essais, supprimez le certificat de test du poste de construction :
`Get-ChildItem Cert:\CurrentUser -Recurse | Where-Object Subject -eq 'CN=1FBF4454-E4DA-41D2-BBA3-8C9433B84CE4' | Remove-Item`.

## 4. Ce qui change dans l'édition Store

SpokaPrint se reconnaît comme édition Store quand il a l'identité du paquet (`GetCurrentPackageFullName`) ou qu'il
s'exécute depuis un dossier `WindowsApps` (`src\SpokaPrint.Engine\StoreEdition.cs`).

| Sujet | Édition Store |
|---|---|
| Mises à jour | Par le Store uniquement. *Paramètres → À propos* affiche « Ouvrir dans le Microsoft Store » ; `spokaprint self-update` l'explique ; aucune requête vers GitHub, aucun installeur téléchargé. |
| Déploiement automatique | La tâche planifiée SYSTEM `\SpokaPrint\Deploiement` est refusée (interface et `schedule enable`) : elle devrait viser `C:\Program Files\WindowsApps\<nom complet du paquet>\spokaprint.exe`, dossier versionné qui change à chaque mise à jour, et le paquet n'est enregistré que pour les utilisateurs qui l'ont installé. Pour le parc : installeur classique. `schedule status`, `run-now` et `disable` restent disponibles (tâche créée par l'édition classique). |
| Dossier commun | `%ProgramData%\SpokaPrint` : un paquet de bureau ne virtualise pas `%ProgramData%` (aucun dossier `VFS` correspondant dans le paquet) ; mêmes données que l'édition classique, protégées de la même façon en administrateur. Non supprimé à la désinstallation (comme l'édition classique). |
| Écritures sans élévation | Un paquet redirige tout nouveau dossier créé dans `%LocalAppData%` vers un emplacement privé invisible de l'Explorateur : SpokaPrint écrit donc explicitement dans `%LocalAppData%\Packages\Spokator.SpokaPrint_yys3fqva6g0jc\LocalCache\Local\SpokaPrint` (journaux, cache, rapports, préférences d'interface), supprimé avec le paquet. |
| Registre | SpokaPrint n'écrit pas dans HKCU ; HKLM n'est que lu (écritures hors paquet non virtualisées). |
| Imprimantes et pilotes | Inchangé : spouleur d'impression, module PrintManagement, `pnputil` et WMI/CIM agissent par les services de Windows, hors de tout conteneur ; le pilote téléchargé est placé dans `%ProgramData%\SpokaPrint` (processus élevé), lisible par ces services. |
| Élévation | `allowElevation` : « Relancer en administrateur » (ShellExecute `runas`) fonctionne comme dans l'édition classique. |
| Ligne de commande | Alias d'exécution `spokaprint` (`%LocalAppData%\Microsoft\WindowsApps`). Si l'édition classique est aussi installée, son `spokaprint` du PATH machine passe en premier. |

Références Microsoft : [Comprendre l'exécution des applications de bureau empaquetées](https://learn.microsoft.com/windows/msix/desktop/desktop-to-uwp-behind-the-scenes)
(fichiers, registre, désinstallation) et [Déclarations de fonctionnalités](https://learn.microsoft.com/windows/apps/package-and-deploy/app-capability-declarations)
(capacités restreintes).

## 5. Soumission dans Partner Center

1. **Packages** : téléversez `dist-store\SpokaPrint-<version>.msixbundle`. Familles d'appareils : Windows 10/11 Desktop.
2. **Propriétés** : catégorie *Utilitaires et outils* (ou *Productivité*) ; cochez « cette application a été testée pour
   répondre aux exigences d'accessibilité » seulement après vérification au clavier et au lecteur d'écran.
3. **Capacités restreintes** : justifiez `runFullTrust` et `allowElevation` (texte ci-dessous, section 6).
4. **Notes pour la certification** : texte de la section 7.
5. **Fiche Store** (français et anglais) :
   - Description courte : *Ajout et déploiement d'imprimantes réseau d'entreprise, avec des pilotes de sources
     officielles.* / *Add and deploy enterprise network printers, with drivers from official sources.*
   - Captures : `.\scripts\screenshots.ps1` (ou `build-store.ps1 -Screenshots`) écrit `dist-store\captures\store-fr-*.png`
     et `store-en-*.png` (1600 × 900, mode démonstration : poste PC-DEMO-01, adresses de documentation 192.0.2.x,
     aucune donnée réelle). `-RawFolder` met en forme des captures prises par l'édition Store elle-même sur un poste de test.
   - Logo : `packaging\Store\StoreListing300.png`.
   - Politique de confidentialité (URL requise) : lien vers la section 8 de ce document sur GitHub.
6. **Tarification et disponibilité** : gratuit ; visibilité publique (ou privée pour une première validation).

## 6. Justification des capacités restreintes (à coller dans Partner Center)

**runFullTrust — français**

> SpokaPrint est une application de bureau (WPF, .NET) qui ajoute et déploie des imprimantes réseau en entreprise.
> Elle doit s'exécuter en confiance totale pour utiliser les API du spouleur d'impression de Windows et le module
> PowerShell PrintManagement (Add-PrinterDriver, Add-PrinterPort, Add-Printer), installer des pilotes d'imprimante
> signés avec l'outil Microsoft pnputil, lire l'inventaire des imprimantes du poste par WMI/CIM et rechercher les
> imprimantes du réseau local par des requêtes SNMP et IPP en lecture seule. Le paquet contient aussi une ligne de
> commande (alias d'exécution « spokaprint ») utilisée dans les scripts des services informatiques.

**runFullTrust — English**

> SpokaPrint is a desktop application (WPF, .NET) that adds and deploys network printers in businesses. It needs full
> trust to use the Windows print spooler APIs and the PrintManagement PowerShell module (Add-PrinterDriver,
> Add-PrinterPort, Add-Printer), to install signed printer drivers with the Microsoft pnputil tool, to read the PC's
> printer inventory through WMI/CIM, and to find printers on the local network with read-only SNMP and IPP queries.
> The package also contains a command-line tool (execution alias "spokaprint") used in IT scripts.

**allowElevation — français**

> Ajouter un pilote au magasin de pilotes de Windows, créer un port et une file d'impression ou retirer un pilote
> inutilisé sont des opérations système que Windows réserve aux administrateurs. SpokaPrint démarre sans élévation :
> la recherche sur le réseau, l'inventaire, la préparation et la simulation d'un profil fonctionnent en utilisateur
> standard. L'élévation n'est demandée, par l'invite UAC standard, que lorsque l'utilisateur choisit explicitement une
> action qui modifie le poste (par exemple « Ajouter cette imprimante », qui propose « Relancer en administrateur ») ;
> jamais au démarrage ni en silence. Seuls des pilotes signés sont installés (Microsoft Update Catalog, dépôt de
> pilotes de l'entreprise, pilote IPP intégré à Windows), après vérification de leur signature numérique et de leur
> correspondance avec le modèle.

**allowElevation — English**

> Adding a driver to the Windows driver store, creating a printer port and print queue, or removing an unused driver
> are system operations that Windows reserves for administrators. SpokaPrint starts without elevation: network
> discovery, inventory, profile editing and simulation all work as a standard user. Elevation is requested, through
> the standard UAC prompt, only when the user explicitly chooses an action that changes the PC (for example "Add this
> printer", which offers "Restart as administrator"); never at startup and never silently. Only signed drivers are
> installed (Microsoft Update Catalog, the organization's own driver repository, Windows' built-in IPP driver), after
> their digital signature and model match have been verified.

## 7. Notes pour la certification (à coller dans Partner Center)

**Français**

> SpokaPrint aide les services informatiques et les utilisateurs à ajouter des imprimantes réseau avec un pilote vérifié.
> Aucun compte ni aucune connexion n'est nécessaire.
>
> Pour tester : lancez SpokaPrint depuis le menu Démarrer. L'accueil affiche les imprimantes installées sur le poste.
> « Ajouter une imprimante » recherche les imprimantes du réseau local (SNMP et IPP en lecture seule) ; sans
> imprimante sur le réseau, l'application l'explique et propose de saisir une adresse. L'ajout effectif d'une
> imprimante demande une imprimante joignable et les droits administrateur (invite UAC à la demande, capacité
> allowElevation). La ligne de commande est disponible dans un terminal : « spokaprint --help », « spokaprint
> inventory » (lecture seule).
>
> Édition Store : les mises à jour sont assurées uniquement par le Microsoft Store (le programme de mise à jour
> intégré de l'édition classique est désactivé) ; la création d'une tâche planifiée SYSTEM, propre à l'édition
> classique, est désactivée avec une explication.
>
> Réseau : Microsoft Update Catalog (pilotes WHQL) et, si l'organisation les configure, son catalogue d'imprimantes
> ou sa console SpokaPilote en HTTPS ; requêtes vers les imprimantes du réseau local uniquement à la demande de
> l'utilisateur. Aucune donnée personnelle collectée, aucune télémétrie.

**English**

> SpokaPrint helps IT staff and users add network printers with a verified driver. No account or sign-in is required.
>
> How to test: start SpokaPrint from the Start menu. The home page shows the printers installed on the PC. "Add a
> printer" searches the local network for printers (read-only SNMP and IPP); when no printer is found, the app explains
> why and lets you type an address. Actually adding a printer requires a reachable printer and administrator rights
> (on-demand UAC prompt, allowElevation capability). The command-line tool is available in any terminal:
> "spokaprint --help", "spokaprint inventory" (read-only).
>
> Store edition: updates come only from the Microsoft Store (the classic edition's built-in updater is disabled);
> creating a SYSTEM scheduled task, a classic-edition feature, is disabled with an explanation.
>
> Network: Microsoft Update Catalog (WHQL drivers) and, when the organization configures them, its own printer catalog
> or SpokaPilote console over HTTPS; queries to local network printers only when the user asks. No personal data is
> collected, no telemetry.

## 8. Confidentialité

SpokaPrint ne collecte aucune donnée personnelle et n'envoie aucune télémétrie. Il contacte uniquement : le Microsoft
Update Catalog (téléchargement de pilotes d'imprimante), les imprimantes du réseau local quand l'utilisateur lance une
recherche (requêtes SNMP et IPP en lecture seule), et, si l'organisation les configure, son propre catalogue
d'imprimantes, sa console SpokaPilote ou ses partages réseau. Les journaux, inventaires et rapports restent sur le
poste (`%ProgramData%\SpokaPrint`) ou sur les partages choisis par l'organisation.

*SpokaPrint collects no personal data and sends no telemetry. It only contacts the Microsoft Update Catalog (printer
driver downloads), local network printers when the user starts a search (read-only SNMP and IPP queries) and, when the
organization configures them, its own printer catalog, SpokaPilote console or network shares. Logs, inventories and
reports stay on the PC (`%ProgramData%\SpokaPrint`) or on the shares chosen by the organization.*

## 9. Distribution hors Store (MSIX signé par votre certificat)

```powershell
.\scripts\build-store.ps1 -Sign -Publisher "CN=<sujet exact de votre certificat>"
```

Signature configurée comme pour les installeurs (`SPOKAPILOTE_SIGN_*`, voir `external\SpokaPilote\docs\SIGNATURE.md`) ;
l'éditeur du paquet doit être exactement le sujet du certificat, et ce paquet n'a alors plus l'identité réservée du Store.

## Historique de certification

- **30/11/2026** : première soumission. Paquet refusé à l'envoi (« headless app » : la ligne de commande était une seconde
  application invisible) ; corrigé en alias d'exécution de l'application principale.
- **01/12/2026** : certification échouée, politique 10.6.3 : capacité `allowElevation` **refusée** (justification jugée
  insuffisante). Resoumis le jour même avec la justification détaillée ci-dessous.
- Si le refus est confirmé : retirer `allowElevation` et faire réaliser les opérations administrateur par un outil
  système lancé avec l'invite UAC (pnputil, PowerShell), ou présenter l'édition Store comme analyse seule.

Champ « Why do you need allowElevation » (500 caractères max) :

> Windows reserves printer driver installation to administrators (pnputil, Add-PrinterDriver; Point and Print restricted to admins since KB5005010): no less-privileged API exists. The app runs asInvoker; discovery, driver download and signature/model checks run unelevated. UAC is requested only when the user clicks an action that changes the PC. See certification notes for full details and our assurance statement. Support: https://github.com/Spokator/SpokaPrint/issues

Ajout aux notes de certification (page « Additional Testing Information ») :

```text
ALLOWELEVATION - RECONSIDERATION REQUEST (expanded justification)
1. Why it is required. SpokaPrint's core function is to add a network printer with a verified driver. Windows itself reserves each step to administrators: adding a driver package to the driver store (pnputil /add-driver), registering a printer driver (Add-PrinterDriver), creating a TCP/IP port and a print queue (Add-PrinterPort, Add-Printer). Since KB5005010 (August 2021, PrintNightmare mitigations), even Point and Print driver installation requires administrator rights by default (RestrictDriverInstallationToAdministrators). Without elevation the app can only show what it would do.
2. Alternatives explored. (a) Running without elevation: impossible for the steps above, Windows returns "access denied". (b) Point and Print from a print server: requires a server infrastructure and is admin-only by default since 2021. (c) A background NT service or scheduled task running as SYSTEM: rejected, it would be a permanent elevated component (and a policy 10.2.4 concern); the Store edition has none. (d) On-demand elevation of the app through the standard UAC prompt is the least privileged option that works, and the user sees and approves every elevation.
3. Least privilege. The app manifest uses asInvoker: the app always starts as a standard user. Network discovery (read-only SNMP/IPP), inventory, driver search, driver download and verification, profile editing and simulation all run unelevated. Elevation is requested only when the user explicitly chooses an action that changes the PC ("Install", "Remove") and clicks "Restart as administrator"; never at startup, never in the background, never silently.
4. Safeguards. Drivers come only from the Microsoft Update Catalog (WHQL, over HTTPS), the organization's own driver repository, or Windows' built-in IPP class driver. Each package's digital signature and its match with the printer model are verified before installation. The app's data folder (%ProgramData%\SpokaPrint) is restricted to administrators when running elevated, so a standard user cannot plant files that the elevated process would use. Printer names and addresses are validated before use. A simulation mode shows every change before it is made. Nothing is installed without an explicit user action.
5. What is written while elevated: the Windows driver store (through pnputil), the print spooler configuration (drivers, ports and print queues through the PrintManagement module) and %ProgramData%\SpokaPrint (logs, cache, reports). Nothing else.
6. Assurance. We, Spokator, confirm that the allowElevation capability is and will be used only for the purposes stated above (adding, configuring and removing printers and their drivers at the user's explicit request) and that the elevated process writes only to the locations listed in point 5. No telemetry, no ads, no third-party software installed. Support and developer contact: https://github.com/Spokator/SpokaPrint/issues - website: https://github.com/Spokator/SpokaPrint
```
- **07/12/2026** : deuxième refus, politique 10.6.3 : `allowElevation` de nouveau refusée malgré la justification détaillée.
  Microsoft Learn (« Prepare to package a desktop application ») l'écrit sans ambiguïté : *« apps that require elevation
  for any part of their functionality won't be accepted into the Store »*. Installer un pilote ou une imprimante exige
  toujours les droits administrateur : l'édition Store complète n'est donc pas publiable. Lancer `pnputil` ou PowerShell
  avec l'invite UAC depuis le paquet resterait une fonctionnalité qui exige l'élévation (même règle). Soumissions
  laissées en brouillon dans Partner Center ; décision à prendre : édition Store « analyse seule », ou abandon du Store
  au profit de l'installeur classique signé + winget.
