# Journal des versions

## 1.2.1 — 30/11/2026

**Édition Microsoft Store** : SpokaPrint est aussi distribué en paquet MSIX sur le Microsoft Store (identifiant
9MZ175L5G06F), x64 et ARM64, signé par Microsoft et mis à jour par le Store.

- **Mises à jour** : dans l'édition Store, SpokaPrint ne télécharge ni n'installe aucune mise à jour ; *Paramètres →
  À propos* et `spokaprint self-update` renvoient vers le Store.
- **Déploiement automatique** : la tâche planifiée SYSTEM n'est pas proposée par l'édition Store (le dossier du paquet
  change à chaque mise à jour) ; l'interface et `spokaprint schedule enable` l'expliquent et renvoient vers
  l'installeur classique pour le parc. Une tâche ne vise jamais un exécutable de paquet (dossier WindowsApps).
- **Données** : `%ProgramData%\SpokaPrint` reste le dossier commun (non virtualisé, partagé avec l'édition classique) ;
  sans élévation, journaux, cache et préférences vont dans le dossier local du paquet, visible dans l'Explorateur et
  supprimé à la désinstallation.
- Ligne de commande `spokaprint` par alias d'exécution ; ajout d'imprimantes avec élévation à la demande, comme
  l'édition classique. `spokaprint config show` indique l'édition.
- Construction : `scripts\build-store.ps1` (lot `.msixbundle`, visuels à toutes les échelles, textes fr-FR/en-US),
  captures de la fiche Store (`scripts\screenshots.ps1`) ; procédure dans [docs/PUBLICATION-STORE.md](docs/PUBLICATION-STORE.md).

## 1.2.0 — 30/11/2026

Moteur **SpokaPilote 4.2.0**.

- **Mises à jour sur un grand parc** : la vérification suit la source configurée (GitHub, console centrale ou partage
  interne avec `SHA256SUMS`), respecte la limite de GitHub (un poste à jour ne l'interroge plus à chaque démarrage)
  et n'accepte qu'une empreinte vérifiable ; `spokaprint self-update --check` indique clairement pourquoi une mise à jour
  ne peut pas être installée.
- Moteur partagé : catalogues Dell par modèle, vérifications de confiance renforcées.

## 1.1.0 — 28/11/2026

Refonte de l'interface **par tâches** : ajouter une imprimante devient évident, les outils du parc restent à un clic.

- **Accueil « Que voulez-vous faire ? »** : grande action *Ajouter une imprimante* ; *Mes imprimantes* en cartes (état en
  mots simples, imprimante par défaut, niveaux de toner connus, page de test, *Par défaut*, *Retirer…* confirmé) ;
  imprimantes virtuelles repliées ; accès aux outils du parc.
- **Assistant « Ajouter une imprimante »** en 3 étapes : recherche sur le réseau dès l'ouverture, cartes des imprimantes
  trouvées (« Déjà installée »), *Je connais son adresse* ; nom proposé (modèle et emplacement), *par défaut*, page de
  test ; pilote vérifié choisi automatiquement (détails techniques repliés) ; résultat clair et quoi faire en cas
  d'échec. Sans droits, SpokaPrint se relance en administrateur et reprend l'assistant.
- **Navigation** : Accueil · Ajouter une imprimante · *Parc informatique* (Imprimantes du réseau, Déployer sur plusieurs
  postes) · Paramètres ; plus d'onglets cachés. Le déploiement tient en une page (préparer avec départ guidé, vérifier
  et appliquer, automatiser) ; informations sur le poste, liste détaillée, export et nettoyage des pilotes et ports sont
  dans les Paramètres.
- Vocabulaire simple partout (« imprimante installée », « connexion réseau », profil expliqué), chaque page dit à quoi
  elle sert, listes vides et erreurs disent quoi faire ; traduction anglaise complète.
- Mode démonstration : imprimantes du poste fictives, aucune action ne modifie le poste. Mode capture : étapes de
  l'assistant capturées avec `--demo`.

## 1.0.1 — 28/11/2026

Version de sécurité : SpokaPrint passe sur le moteur **SpokaPilote 4.0.2**, issu d'une revue de sécurité indépendante (fichiers des comptes administrateurs reconnus, configuration jamais écartée en silence).

- Dossier de données `%ProgramData%\SpokaPrint` protégé quand SpokaPrint tourne en administrateur : modifiable par les
  seuls administrateurs, téléchargements et extractions dans un dossier de travail privé, éléments déposés par un autre
  compte refusés.
- Éditeurs de pilotes approuvés : correspondance exacte du nom du certificat, forme juridique comprise.
- Lignes de commande des constructeurs vérifiées et lancées sans interpréteur de commandes ; entrée du Microsoft Update
  Catalog confirmée directement chez Microsoft et version du pilote extrait contrôlée.
- Mise à jour automatique : empreinte publiée obligatoire, adresse GitHub exacte, fichier revérifié avant son lancement.

## 1.0.0 — 27/11/2026

Première version de **SpokaPrint**, issue du module d'imprimantes de SpokaPilote et dédiée au déploiement
d'imprimantes d'entreprise sur de grands parcs (milliers de postes, nombreux sites).

**Découverte du réseau (lecture seule)**
- Balayage des sous-réseaux du poste, ou d'une liste de plages (CIDR jusqu'à /16, plages, adresses, noms DNS, fichier
  de plages par site) ; plages trop larges refusées plutôt que tronquées.
- Identification SNMP v2c et IPP : modèle exact, numéro de série, adresse MAC, emplacement, nom DNS, protocoles.
- Compteur de pages, état, alertes et niveaux des consommables (Printer-MIB) ; filtres (texte, marque, non
  installées, alertes) ; export CSV (protégé contre les formules) et JSON.
- Balayage discret et réglable : adresses en parallèle (64 par défaut), délai par port, communauté SNMP.

**Installation sur un poste**
- Depuis une adresse IP ou un nom DNS (conservé dans le port) : pilote vérifié par le moteur de SpokaPilote — déjà
  présent, dépôt interne, Microsoft Update Catalog (WHQL, modèle exact puis universel du constructeur), pilote IPP de
  Windows ; paquet contrôlé (signature, modèle) avant installation, vérification possible sans rien installer.
- Port TCP/IP (RAW/LPR) ou file IPP, nom, emplacement, imprimante par défaut, partage, page de test.

**Profils de déploiement**
- Format des profils d'imprimantes de SpokaPilote (mêmes fichiers, même console centrale) ; éditeur avec groupes,
  conditions par sous-réseau, nom de poste, exclusions, **site Active Directory** et **unité d'organisation**
  (profil en version 2, refusé par les versions qui ne connaissent pas ces critères).
- Construction depuis un poste de référence ou depuis la découverte ; contrôle complet avant tout changement.
- Déploiement idempotent (créée / à jour / mise à jour / retirée / échec), simulation, retrait facultatif des
  imprimantes réseau non listées, test d'un profil pour un autre poste (nom, adresses, site, OU).
- Rapport JSON par poste dans un dossier partagé et consolidation du parc (`spokaprint report`, CSV).

**Inventaire et nettoyage**
- Files d'impression (type, destination, pilote, état, travaux), pilotes et ports TCP/IP du poste ; export CSV/JSON.
- Nettoyage des ports et pilotes tiers inutilisés, après confirmation et sauvegarde (script `restaurer.ps1`) ; les
  pilotes de Windows ne sont jamais retirés.

**Automatisation**
- Ligne de commande `spokaprint` pour scripts, GPO, Intune et RMM : `discover`, `install`, `find-driver`, `deploy`,
  `remove`, `inventory`, `cleanup`, `profile export|from-discovery|validate|show|test`, `report`, `schedule`,
  `config`, `self-update` ; aide par commande ; codes de sortie 0 / 1 / 2 / 3010 (et 64 pour un usage incorrect).
- Tâche planifiée `\SpokaPrint\Deploiement` en compte SYSTEM : au démarrage, à l'ouverture de session et/ou chaque
  jour (délai aléatoire), profil sur un partage, en HTTPS ou publié par la console ; journal de chaque exécution.

**Interface**
- Windows 11 (thème Fluent clair ou sombre), navigation latérale (Accueil, Découverte, Imprimantes de ce poste,
  Profils, Paramètres), raccourcis clavier, noms accessibles pour les lecteurs d'écran, français et anglais.
- Mise à jour automatique depuis les Releases GitHub de SpokaPrint (taille et SHA-256 vérifiés).

**Moteur**
- SpokaPilote.Core en sous-module (`external/SpokaPilote`) : identité de produit propre (données dans
  `%ProgramData%\SpokaPrint`, journaux `spokaprint-*.log`, tâches dans `\SpokaPrint`), sans effet sur SpokaPilote.
