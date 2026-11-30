# Automatisation (scripts, GPO, Intune, RMM)

La ligne de commande `spokaprint` est installée dans `Program Files\SpokaPrint` et ajoutée au PATH. Chaque commande a
son aide : `spokaprint <commande> --help` ; aide complète : `spokaprint help` ; version : `spokaprint --version`.

## Codes de sortie

| Code | Signification |
|---|---|
| `0` | succès : tout est conforme |
| `1` | erreur : profil invalide ou introuvable, droits insuffisants, tout a échoué |
| `2` | échec partiel : au moins une imprimante en échec, les autres traitées |
| `3010` | succès, mais Windows demande un redémarrage (SpokaPrint ne redémarre jamais le poste) |
| `64` | usage incorrect : commande, option ou valeur inconnue (une faute de frappe ne passe pas inaperçue) |

Sans console interactive, une commande qui modifie le poste exige `--yes` (sinon elle ne fait rien et le dit).

## Commandes

```text
spokaprint discover [--range <plages>] [--ranges-file <fichier>] [--csv <f>] [--json <f>]
                    [--community <nom>] [--parallel 64] [--timeout 800] [--no-status] [--drivers]
spokaprint install <ip|nom-dns> [--name ...] [--location ...] [--driver "nom exact"] [--ipp | --tcp]
                   [--default] [--share] [--test-page] [--verify] [--dry-run] [--yes]
spokaprint find-driver "<modèle exact>" [--verify]
spokaprint remove <nom> [--dry-run] [--yes]
spokaprint deploy [<profil> | \\srv\partage\profil.json | https://... | console]
                  [--dry-run] [--yes] [--remove-unlisted] [--report <f.json>] [--report-dir <dossier>]
spokaprint profile export <profil.json> [--yes]
spokaprint profile from-discovery <découverte.json> <profil.json> [--group "Site"] [--dns] [--yes]
spokaprint profile validate | show <profil|url>
spokaprint profile test <profil|url> [--computer NOM] [--ip 10.2.4.20,...] [--site SITE] [--ou "OU=...,DC=..."]
spokaprint report <dossier> [--csv parc.csv]
spokaprint inventory [--csv <f>] [--json <f>] [--drivers] [--ports]
spokaprint cleanup [--ports] [--drivers] [--dry-run] [--yes] [--no-backup]
spokaprint schedule enable --profile <source> [--at-startup] [--at-logon] [--daily 07:30] [--random-delay 30]
                           [--startup-delay 2] [--logon-delay 1] [--max-duration 30] [--remove-unlisted] [--report-dir <dossier>]
spokaprint schedule status | run-now | disable
spokaprint config [show | set <clé> <valeur> | add-repo <chemin> | remove-repo <chemin>]
spokaprint self-update [--check] [--yes]
```

Options communes : `--verbose` (détail), `--quiet` (erreurs seulement), `--log <fichier>` (journal complet de
l'exécution), `--repo <chemin>` (dépôt de pilotes supplémentaire pour cette exécution).

Clés de `config set` : `SnmpCommunity`, `ScanParallelism` (1-256), `ConnectTimeoutMs` (100-10 000), `CsvDelimiter`
(`;` `,` `tab`), `ReadStatusDuringDiscovery`, `UseMicrosoftCatalog`, `PrinterCatalogUrl` (HTTPS), `ServerUrl`,
`ServerToken` (`aucun` pour effacer).

## Source du profil

| Source | Exemple | Remarques |
|---|---|---|
| Fichier local | `C:\Deploiement\imprimantes.json` | chemin complet pour la tâche planifiée |
| Partage | `\\srv\deploiement\imprimantes.json` | en SYSTEM, accès avec le **compte ordinateur** : donnez la lecture aux « Ordinateurs du domaine » |
| HTTPS | `https://intranet.corp.fr/imprimantes.json` | HTTPS obligatoire (sauf `localhost`), redirections vers HTTP refusées, 2 Mo au plus |
| Console | `console` | profil publié par la console SpokaPilote (`ServerUrl`, `ServerToken`) ; 204 = aucun profil pour ce poste |

## Tâche planifiée

> Édition classique uniquement (installeur, `Program Files\SpokaPrint`). L'édition Microsoft Store refuse
> `schedule enable` : la tâche, exécutée en SYSTEM, devrait viser l'exécutable du paquet, dont le dossier
> (`WindowsApps\…`) change à chaque mise à jour du Store.

```powershell
spokaprint schedule enable --profile \\srv\deploiement\imprimantes.json --at-startup --at-logon `
    --daily 12:30 --random-delay 45 --report-dir \\srv\rapports
spokaprint schedule status      # déclencheurs, prochaine et dernière exécution, résultat
spokaprint schedule run-now     # exécution immédiate (pour tester)
spokaprint schedule disable     # suppression (et du dossier \SpokaPrint s'il est vide)
```

- Tâche `\SpokaPrint\Deploiement`, compte **SYSTEM** (privilèges maximum), une seule instance à la fois, rattrapage si
  le poste était éteint, durée maximale 30 min (réglable), y compris sur batterie.
- Déclencheurs : démarrage (délai 2 min), ouverture de session de n'importe quel utilisateur (délai 1 min), chaque jour
  à heure fixe avec un **délai aléatoire** qui étale la charge sur le parc. Sans déclencheur indiqué : au démarrage.
- La tâche lance `spokaprint deploy <profil> --yes --scheduled` : un journal complet par exécution dans
  `%ProgramData%\SpokaPrint\Logs\deploiement-AAAAMMJJ-HHMMSS.log` (les 30 derniers sont conservés), et le rapport
  `<POSTE>.json` dans le dossier indiqué.
- **Sécurité** : la tâche lance uniquement la version installée dans Program Files (non modifiable par un utilisateur
  standard) ; un exécutable dans un dossier temporaire, de compilation ou sur le bureau est refusé. La désinstallation
  de SpokaPrint supprime la tâche.
- En SYSTEM, l'imprimante par défaut et les connexions `\\serveur\file` (propres à chaque utilisateur) sont ignorées.

## GPO / Intune

**GPO** (script de démarrage de l'ordinateur, ou tâche immédiate) :

```bat
\\srv\logiciels\SpokaPrint-Setup-1.0.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
"%ProgramFiles%\SpokaPrint\spokaprint.exe" schedule enable --profile \\srv\deploiement\imprimantes.json --at-startup --report-dir \\srv\rapports
```

**Intune** (application Win32) : installation `SpokaPrint-Setup-1.0.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART`,
désinstallation `"%ProgramFiles%\SpokaPrint\unins000.exe" /VERYSILENT`, détection : fichier
`%ProgramFiles%\SpokaPrint\spokaprint.exe`. Puis un script de plateforme (contexte système) :

```powershell
& "$env:ProgramFiles\SpokaPrint\spokaprint.exe" schedule enable --profile https://intranet.corp.fr/imprimantes.json --at-startup --at-logon
exit $LASTEXITCODE
```

**Connexions partagées et imprimante par défaut** (propres à chaque utilisateur) : le déploiement SpokaPrint exige
les droits administrateur et s'exécute en SYSTEM, qui n'a pas de session utilisateur. Pour elles, utilisez les
préférences de stratégie de groupe (Configuration utilisateur → Préférences → Paramètres du Panneau de configuration →
Imprimantes) ou les imprimantes déployées par la console de gestion de l'impression.

## Suivi du parc

```powershell
spokaprint report \\srv\rapports --csv parc.csv
```

Une ligne par poste (dernier rapport) : date, profil, code de sortie, nombre d'imprimantes créées / mises à jour / à
jour / retirées / en échec, redémarrage requis, détail des échecs. Les postes en échec sont listés en premier.
