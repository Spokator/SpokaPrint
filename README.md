# SpokaPrint

[![CI](https://github.com/Spokator/SpokaPrint/actions/workflows/ci.yml/badge.svg)](https://github.com/Spokator/SpokaPrint/actions/workflows/ci.yml)
[![Version](https://img.shields.io/github/v/release/Spokator/SpokaPrint?label=version)](https://github.com/Spokator/SpokaPrint/releases/latest)
[![Licence MIT](https://img.shields.io/github/license/Spokator/SpokaPrint?label=licence)](LICENSE)
[![Windows 10/11 x64 | ARM64](https://img.shields.io/badge/Windows-10%20%7C%2011%20%C2%B7%20x64%20%7C%20ARM64-0B63CE)](https://github.com/Spokator/SpokaPrint/releases/latest)

**Les imprimantes de tout le parc, installées avec le bon pilote, site par site — sans script maison ni serveur d'impression obligatoire.**

SpokaPrint découvre les imprimantes et copieurs du réseau, les identifie au modèle exact, les installe avec un pilote
**vérifié** (Microsoft WHQL, pilote universel du constructeur ou pilote IPP de Windows) et applique sur chaque poste un
**profil de déploiement** : chaque PC ne reçoit que les imprimantes de son site, de son service ou de son unité
d'organisation. Conçu pour les techniciens qui gèrent des milliers de postes répartis sur de nombreux sites.

| | |
|---|---|
| Poste | Application Windows 11 (thème Fluent clair/sombre, français et anglais) + ligne de commande `spokaprint` |
| Parc | Profils sur un partage, en HTTPS ou publiés par la console SpokaPilote ; tâche planifiée SYSTEM ; rapports par poste |
| Plateformes | Windows 10 1809+ et Windows 11, **x64 et ARM64** |
| Technologie | .NET 10 LTS, WPF ; moteur de confiance partagé avec [SpokaPilote](https://github.com/Spokator/SpokaPilote) |
| Distribution | [Installeur](https://github.com/Spokator/SpokaPrint/releases/latest) x64 / ARM64 (installation silencieuse, mise à jour automatique) ou [Microsoft Store](https://apps.microsoft.com/detail/9MZ175L5G06F) |

![Accueil : ajouter une imprimante, mes imprimantes](docs/images/accueil.png)

---

## Ce que ça couvre

| Fonction | Détail |
|---|---|
| **Découverte** | Sous-réseaux du poste ou plages de chaque site ; SNMP v2c + IPP en **lecture seule** : modèle exact, n° de série, adresse MAC, emplacement, compteur de pages, consommables, alertes ; filtres ; export CSV / JSON |
| **Installation** | Assistant en 3 étapes (recherche automatique, carte de l'imprimante, nom proposé) ou depuis une IP ou un nom DNS : pilote vérifié choisi automatiquement (présent, dépôt interne, Microsoft Update Catalog modèle exact puis universel, IPP Windows), port TCP/IP ou IPP, nom, emplacement, imprimante par défaut, page de test |
| **Profils de déploiement** | Groupes et conditions par sous-réseau, nom de poste, exclusions, **site Active Directory**, **unité d'organisation** ; imprimante par défaut ; déploiement **idempotent** ; simulation ; retrait facultatif des imprimantes non listées |
| **Inventaire** | Files d'impression, ports, pilotes et état du poste ; nettoyage des ports et pilotes orphelins **après sauvegarde** ; export |
| **Automatisation** | `spokaprint` pour scripts, GPO, Intune, RMM ; codes de sortie documentés ; tâche planifiée SYSTEM au démarrage, à l'ouverture de session ou chaque jour |
| **Suivi du parc** | Chaque poste dépose son rapport `<POSTE>.json` sur un partage ; `spokaprint report` consolide (postes en échec d'abord, CSV) |

## Pourquoi c'est « de confiance »

SpokaPrint reprend le moteur de SpokaPilote (sous-module `external/SpokaPilote`) et sa chaîne de contrôle :

1. **Sources officielles uniquement** — pilote déjà présent, dépôt interne de l'entreprise, Microsoft Update Catalog,
   pilote IPP intégré à Windows. Téléchargements en HTTPS depuis les domaines approuvés.
2. **Paquet vérifié** — empreinte du catalogue Microsoft, signature numérique (`WinVerifyTrust`) du catalogue du
   pilote, correspondance de l'INF avec le modèle **et** l'architecture du poste.
3. **Profil vérifié en entier** avant tout changement : un profil invalide n'est jamais appliqué partiellement ; une
   condition inconnue d'une ancienne version fait refuser le profil plutôt que de l'appliquer partout.
4. **Découverte en lecture seule** — requêtes SNMP GET/GETNEXT et IPP Get-Printer-Attributes ; rien n'est écrit sur
   les imprimantes ; balayage discret et réglable.
5. **Prudence par défaut** — simulation possible partout, retrait des imprimantes non listées désactivé par défaut,
   imprimantes locales et virtuelles jamais retirées, pilotes de Windows jamais nettoyés, sauvegarde avant nettoyage.
6. **Mise à jour vérifiée** — uniquement les Releases de github.com/Spokator/SpokaPrint (taille et SHA-256).

## Installation

**Deux éditions**, mêmes fonctions sur le poste :

| | Installeur classique | Microsoft Store |
|---|---|---|
| Pour | les techniciens et **le parc** (GPO, Intune, RMM) | un poste, sans avertissement SmartScreen |
| Installation | `Program Files\SpokaPrint`, silencieuse possible | Microsoft Store (`ms-windows-store://pdp/?productid=9MZ175L5G06F`), `winget install --id 9MZ175L5G06F --source msstore` |
| Mises à jour | SpokaPrint (Releases GitHub vérifiées, console ou partage interne) | le Microsoft Store, automatiquement |
| Commande `spokaprint` | ajoutée au PATH | alias d'exécution `spokaprint` |
| Déploiement automatique (tâche SYSTEM) | oui | non : utilisez l'installeur classique sur le parc |

### Installeur classique

Téléchargez la dernière version : [`SpokaPrint-Setup-<version>.exe`](https://github.com/Spokator/SpokaPrint/releases/latest)
(PC Intel/AMD) ou `SpokaPrint-Installer-<version>-arm64.exe` (PC ARM64). Installation dans `Program Files\SpokaPrint`,
commande `spokaprint` ajoutée au PATH.

Sur un parc (GPO, Intune, RMM), en administrateur ou en SYSTEM :

```powershell
SpokaPrint-Setup-1.0.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
spokaprint schedule enable --profile \\srv\deploiement\imprimantes.json --at-startup --at-logon --report-dir \\srv\rapports
```

### Microsoft Store

[SpokaPrint sur le Microsoft Store](https://apps.microsoft.com/detail/9MZ175L5G06F) (ou `winget install --id 9MZ175L5G06F --source msstore`) :
paquet signé par Microsoft, x64 et ARM64, mis à jour par le Store. L'interface et la commande `spokaprint` (alias
d'exécution) sont identiques ; l'ajout d'imprimantes demande toujours les droits administrateur (« Relancer en
administrateur »). Les données restent dans `%ProgramData%\SpokaPrint`, partagées avec l'édition classique.
Le déploiement automatique par tâche planifiée SYSTEM n'est pas proposé par cette édition : pour le parc, installez
l'édition classique. Publication : [docs/PUBLICATION-STORE.md](docs/PUBLICATION-STORE.md).

## Démarrage rapide

```powershell
spokaprint discover --range 10.2.0.0/24 --csv lyon.csv --json lyon.json   # découverte d'un site (lecture seule)
spokaprint profile from-discovery lyon.json \\srv\deploiement\imprimantes.json --group Lyon --dns
spokaprint profile test \\srv\deploiement\imprimantes.json --computer PC-LYON-12 --ip 10.2.4.20
spokaprint deploy \\srv\deploiement\imprimantes.json --dry-run           # simulation sur ce poste
spokaprint deploy \\srv\deploiement\imprimantes.json --yes                # application (administrateur)
spokaprint report \\srv\rapports --csv parc.csv                           # état du parc
```

Codes de sortie : `0` succès · `1` erreur · `2` échec partiel · `3010` succès, redémarrage requis · `64` usage
incorrect. Aide d'une commande : `spokaprint <commande> --help`.

![Imprimantes du réseau : inventaire, toner, compteurs](docs/images/decouverte.png)

![Déployer sur plusieurs postes](docs/images/profils.png)

## Documentation

- [Guide d'utilisation](docs/GUIDE.md) : découverte, installation, profils, inventaire, interface.
- [Profils de déploiement](docs/PROFILS.md) : format, conditions (sous-réseau, nom, site AD, OU), scénarios multi-sites.
- [Automatisation](docs/AUTOMATISATION.md) : ligne de commande complète, tâche planifiée, GPO / Intune, rapports.
- [Développement](docs/DEVELOPPEMENT.md) : sous-module du moteur, construction, tests, installeurs, publication.

## Compatibilité avec SpokaPilote

Les profils d'imprimantes de SpokaPilote (commande `spokapilote printers export-profile`, console centrale
`/api/printer-profile`) s'ouvrent et se déploient tels quels dans SpokaPrint. Un profil enregistré par SpokaPrint
reste en version 1 (lisible par toutes les versions de SpokaPilote) tant qu'il n'utilise pas les critères Active
Directory, qui exigent la version 2.

## Code signing policy

Signature de code gratuite : *Free code signing provided by [SignPath.io](https://signpath.io), certificate by
[SignPath Foundation](https://signpath.org)* (demande en cours ; tant qu'elle n'est pas acceptée, les installeurs ne sont
pas signés). Les versions signées sont construites par GitHub Actions depuis ce dépôt (et le moteur commun de SpokaPilote) et chaque signature est approuvée à
la main. Auteurs, relecteurs et approbateurs : [Spokator](https://github.com/Spokator). Confidentialité : aucune donnée
envoyée à l'éditeur ([politique de confidentialité](https://spokator.github.io/SpokaPilote/confidentialite.html)).
Politique complète : [https://spokator.github.io/SpokaPilote/signature.html](https://spokator.github.io/SpokaPilote/signature.html).

## Licence

[MIT](LICENSE) — © 2026 Spokator.
