# Profils de déploiement

Un profil est un fichier JSON qui décrit les imprimantes de **tout le parc**. Chaque poste n'installe que les
imprimantes dont les conditions sont remplies pour lui. Le format est celui des profils d'imprimantes de SpokaPilote :
un profil existant s'ouvre et se déploie tel quel, et la console SpokaPilote peut le publier (`/api/printer-profile`).

## Format

```jsonc
{
  "version": 1,                         // 2 si le profil utilise adSites ou organizationalUnits
  "name": "Imprimantes du groupe",
  "removeUnlisted": false,              // retire les imprimantes réseau non listées (prudence)
  "printers": [ /* imprimantes de tous les postes (sauf condition « when ») */ ],
  "groups": [
    { "name": "Lyon", "when": { "subnets": [ "10.2.0.0/16" ] }, "printers": [ /* ... */ ] }
  ]
}
```

### Champs d'une imprimante

| Champ | Rôle |
|---|---|
| `name` | nom de la file d'impression Windows (obligatoire, 220 caractères au plus, ni `\` ni `,`) |
| `address` | adresse IP ou **nom DNS** (recommandé : survit aux changements d'adresse IP) |
| `connection` | à la place de `address` : file partagée d'un serveur d'impression `\\serveur\file` |
| `model` | modèle exact (ex. `KYOCERA TASKalfa 3253ci`) : aide au choix du pilote si l'imprimante ne répond pas |
| `driverName` | pilote imposé, nom Windows exact ; absent : choix automatique vérifié |
| `location`, `comment` | emplacement et commentaire affichés dans Windows |
| `setDefault` | imprimante par défaut de l'utilisateur qui exécute le déploiement |
| `shared` | `true` partage la file, `false` arrête le partage, absent : laissé tel quel |
| `ippOnly` | file IPP avec le pilote IPP de Windows (aucun téléchargement) |
| `ippUrl` | URL IPP explicite (défaut `http://adresse:631/ipp/print`) |
| `protocol` | `raw` (défaut, port 9100), `lpr` ou `ipp` ; absent : automatique |
| `portNumber`, `lprQueue` | port RAW (défaut 9100), file LPR (défaut `lp`) |
| `when` | conditions propres à cette imprimante |

### Conditions (`when`)

Sur un groupe ou une imprimante ; celles du groupe et de l'imprimante s'additionnent. **Tous** les critères renseignés
doivent être remplis ; dans un critère, **une** valeur suffit.

| Critère | Rempli si |
|---|---|
| `subnets` | une adresse du poste appartient à l'un des sous-réseaux (`10.1.0.0/16`) |
| `computerNames` | le nom du poste correspond à l'un des motifs (`COMPTA-*`, `PC-??`, sans tenir compte de la casse) |
| `excludeComputerNames` | exclusions prioritaires (`*-TEST*`) |
| `adSites` | le **site Active Directory** du poste correspond à l'un des motifs (`PARIS`, `LYON-*`) |
| `organizationalUnits` | le compte ordinateur est dans l'une des **unités d'organisation** : `OU=Compta,OU=Paris,DC=corp,DC=local`, ou simplement `OU=Paris` (composants entiers, sans tenir compte de la casse) |

Les critères Active Directory sont lus dans le registre du poste, **sans requête réseau** : site mémorisé par Netlogon,
nom distinctif mémorisé par le dernier traitement des stratégies de groupe. Si l'information est inconnue (poste hors
domaine, jamais synchronisé), le critère n'est **pas** rempli : l'imprimante n'est pas installée.

Un profil qui utilise `adSites` ou `organizationalUnits` porte `"version": 2` (SpokaPrint l'ajoute à
l'enregistrement). Une version de SpokaPilote qui ne connaît pas ces critères **refuse** ce profil au lieu de les
ignorer, ce qui installerait les imprimantes partout. Sans ces critères, le profil reste en version 1.

## Déploiement

| Résultat | Signification |
|---|---|
| `créée` | l'imprimante n'existait pas : port et file d'impression créés |
| `à jour` | une imprimante du même nom pointe déjà vers la même adresse (et le bon pilote s'il est imposé) : rien n'est touché |
| `mise à jour` | adresse, pilote, emplacement, commentaire, partage ou imprimante par défaut corrigés |
| `retirée` | imprimante réseau non listée, retirée parce que `removeUnlisted` (ou `--remove-unlisted`) est activé |
| `ignorée` | non applicable dans ce contexte (ex. connexion partagée en compte SYSTEM) |
| `échec` | avec le motif (pilote introuvable, refus du spouleur...) |

En simulation : « à créer », « à mettre à jour », « à retirer ». Le profil est vérifié **en entier** avant tout
changement : adresses, sous-réseaux, motifs, unités d'organisation, noms en double sans condition… Un profil invalide
n'est jamais appliqué partiellement.

Une imprimante déjà conforme ne déclenche **aucune** requête réseau : un déploiement à chaque démarrage sur des
milliers de postes ne sollicite ni les imprimantes ni le catalogue Microsoft.

**Choix du pilote** : `driverName` s'il est présent sur le poste ; sinon le pilote actuel est conservé (changement
d'adresse) ; sinon l'imprimante est identifiée (SNMP, IPP) et le moteur choisit un pilote vérifié (dépôt interne,
Microsoft Update Catalog, pilote IPP de Windows), ou cherche `driverName` dans le magasin de pilotes de Windows.

`removeUnlisted` retire les imprimantes **réseau** (TCP/IP ou IPP) absentes des imprimantes applicables au poste ; les
imprimantes locales ou virtuelles (PDF, XPS, OneNote, Fax, USB) et les connexions partagées ne sont jamais retirées.
Désactivé par défaut : testez d'abord en simulation.

## Scénario : 40 sites, 3 000 postes

Chaque site a son sous-réseau `10.<site>.0.0/16` et son site Active Directory ; la comptabilité a ses copieurs ; la
direction a une imprimante partout.

1. **Inventaire par site**, depuis un poste de chaque site ou depuis le siège (plages des sites) :

   ```powershell
   spokaprint discover --ranges-file sites\lyon.txt --json decouverte-lyon.json --csv decouverte-lyon.csv
   ```

2. **Construction du profil** : dans l'application (Profils → Ouvrir, Depuis la découverte), ou en ligne de commande :

   ```powershell
   spokaprint profile from-discovery decouverte-lyon.json \\srv\deploiement\imprimantes.json --group Lyon --dns
   ```

   Puis, dans l'éditeur, la condition du groupe « Lyon » : sous-réseau `10.2.0.0/16` ou site AD `LYON*` ; pour les
   copieurs de la comptabilité, une condition d'imprimante `COMPTA-*` ou `OU=Comptabilite`.

3. **Validation** sans toucher aux postes :

   ```powershell
   spokaprint profile validate \\srv\deploiement\imprimantes.json
   spokaprint profile test \\srv\deploiement\imprimantes.json --computer COMPTA-LYON-03 --ip 10.2.8.14 --site LYON
   ```

4. **Pilote** sur quelques postes : `spokaprint deploy \\srv\deploiement\imprimantes.json --dry-run`, puis `--yes`.
5. **Déploiement** : tâche planifiée sur tout le parc (voir [Automatisation](AUTOMATISATION.md)), rapports dans
   `\\srv\rapports`, suivi avec `spokaprint report \\srv\rapports --csv parc.csv`.

Un portable qui passe de Lyon à Paris reçoit les imprimantes de Paris au déploiement suivant ; activez
`removeUnlisted` pour qu'il perde celles de Lyon.
