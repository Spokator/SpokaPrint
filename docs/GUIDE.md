# Guide d'utilisation

SpokaPrint s'utilise de deux façons, qui font exactement la même chose :

- l'**application** (menu Démarrer → SpokaPrint) pour installer une imprimante, préparer, tester et dépanner sur un poste ;
- la **ligne de commande** `spokaprint` pour automatiser sur tout le parc (voir [Automatisation](AUTOMATISATION.md)).

L'application est organisée par **tâches** :

| Page | Pour quoi faire |
|---|---|
| **Accueil** | Ajouter une imprimante ; voir et gérer *Mes imprimantes* (page de test, par défaut, retirer, toner) |
| **Ajouter une imprimante** | Assistant en 3 étapes : choisir, vérifier, installer |
| *Parc informatique* → **Imprimantes du réseau** | Inventaire du réseau : modèles, emplacements, toner, compteurs, export |
| *Parc informatique* → **Déployer sur plusieurs postes** | Préparer une liste d'imprimantes (un *profil*), la vérifier, l'appliquer, l'automatiser |
| **Paramètres** | Affichage, informations sur ce poste, nettoyage des pilotes et ports, réglages avancés |

Sans droits administrateur, tout ce qui ne modifie pas le poste fonctionne : recherche, inventaire, page de test,
imprimante par défaut, préparation et simulation de profils. Installer, retirer, déployer, nettoyer ou planifier demande
les droits administrateur : SpokaPrint propose de se relancer en administrateur (Windows demande l'autorisation) ;
l'assistant « Ajouter une imprimante » reprend alors là où vous en étiez.

Raccourcis : `Ctrl+1` à `Ctrl+5` pour les pages, `F5` pour actualiser (ou relancer la recherche), `Ctrl+S` pour
enregistrer le profil, `F1` pour ce guide.

---

## 1. Accueil

![Accueil](images/accueil.png)

- **Ajouter une imprimante** : la grande action en haut ouvre l'assistant (voir 2).
- **Mes imprimantes** : une carte par imprimante installée, avec son état en mots simples (« Prête », « Hors ligne »,
  « 2 documents en attente »), l'étoile **Par défaut**, et les niveaux de toner quand ils sont connus (relevés lors de la
  dernière recherche sur le réseau ; un toner à 15 % ou moins est signalé). Boutons :
  - **Page de test** : page de test Windows ;
  - **Par défaut** : en fait l'imprimante par défaut de l'utilisateur (sans droits administrateur) ;
  - **Retirer…** (après confirmation) : imprimantes réseau et imprimantes partagées par un serveur uniquement ; la
    connexion réseau (port TCP/IP) est retirée si plus aucune imprimante ne l'utilise, le pilote reste installé.
- Les imprimantes virtuelles de Windows (PDF, XPS, OneNote, Fax) sont repliées sous les cartes.
- **Pour le parc informatique** : accès aux imprimantes du réseau, au déploiement sur plusieurs postes, aux
  informations sur ce poste et au nettoyage.

## 2. Ajouter une imprimante

![Assistant « Ajouter une imprimante »](images/assistant.png)

1. **Choisir l'imprimante** : la recherche sur le réseau du poste démarre toute seule à l'ouverture. Chaque imprimante
   trouvée est une carte (modèle, emplacement, adresse ; « Déjà installée » si elle l'est) : cliquez sur la bonne.
   **Je connais son adresse** : saisissez l'adresse IP ou le nom réseau de l'imprimante (un nom DNS est conservé :
   l'imprimante peut changer d'adresse IP), puis **Rechercher cette imprimante**. Si rien ne répond, SpokaPrint dit
   quoi vérifier.
2. **Vérifier** : le nom est proposé (modèle et emplacement, modifiable) ; cochez **En faire l'imprimante par défaut**
   si besoin ; **Imprimer une page de test à la fin** est coché d'office. Le pilote est choisi automatiquement : le
   meilleur pilote vérifié, dans l'ordre déjà présent → dépôt de l'entreprise → Microsoft Update Catalog (modèle exact,
   puis pilote universel du constructeur) → pilote IPP de Windows. **Détails techniques** (replié) : autre pilote,
   mode de connexion (automatique, port TCP/IP, IPP), emplacement, partage, **Vérifier le pilote sans installer**
   (téléchargement et contrôle du paquet : signature, modèle, architecture).
3. **Installer** : progression en mots simples, puis le résultat : « L'imprimante … est prête » (et la page de test
   envoyée), ou ce qui a échoué et quoi faire (**Réessayer**, **Retour** pour choisir un autre pilote).

Sans droits administrateur, le bouton devient **Installer (autorisation administrateur)** : SpokaPrint se relance en
administrateur et rouvre l'étape « Vérifier » avec vos choix ; il reste à cliquer sur **Installer**.

## 3. Imprimantes du réseau

Inventaire pour le service informatique, en **lecture seule** : aucune requête ne modifie les imprimantes.

1. Laissez le champ vide pour le réseau du poste (interfaces actives avec passerelle ; réseaux virtuels écartés), ou
   indiquez les plages d'un site : `10.2.0.0/24, 10.2.0.10-80, imp-lyon.corp.local`. Un sous-réseau est limité à /16
   (65 534 adresses) : une plage plus large est **refusée**, jamais tronquée.
2. **Rechercher** : chaque adresse est sondée sur les ports d'impression (9100, 631, 515), puis les imprimantes sont
   identifiées en SNMP v2c et en IPP. Avec **Lire aussi les niveaux de toner et les compteurs de pages**, SpokaPrint lit
   le compteur, l'état, les alertes (bourrage, capot ouvert…) et les consommables (Printer-MIB).

La recherche est discrète : 64 adresses à la fois et 800 ms par port par défaut (réglables dans **Paramètres →
Recherche sur le réseau**, avec la communauté SNMP de l'organisation).

Dans la liste : filtre texte (modèle, emplacement, adresse, n° de série, adresse MAC…), marque, **Pas encore installées
ici**, **Toner bas ou alerte** (consommable à 15 % ou moins, ou alerte signalée). La colonne **Toner** montre chaque
couleur ; la fiche du bas détaille l'imprimante sélectionnée (n° de série, MAC, compteur, consommables en jauges).

- **Installer sur ce poste…** (ou double-clic) : ouvre l'assistant directement à l'étape « Vérifier ».
- **Ajouter au profil** : ajoute les imprimantes sélectionnées (ou toutes celles affichées) au groupe sélectionné du
  profil ouvert dans « Déployer sur plusieurs postes ».
- **Exporter…** : CSV (tableur ; séparateur `;` par défaut) ou JSON (réutilisable par `spokaprint profile from-discovery`).

## 4. Déployer sur plusieurs postes

Un **profil** est une liste d'imprimantes à installer sur plusieurs postes : chaque poste n'installe que celles qui le
concernent. Format, conditions et scénarios : [Profils de déploiement](PROFILS.md). La page tient en trois sections
(liens **Aller à** en haut).

### 1. Préparer la liste

- Profil vide : **Comment voulez-vous commencer ?** — à partir des imprimantes de ce poste (poste de référence : TCP/IP,
  IPP, imprimantes partagées ; les imprimantes locales, virtuelles et WSD sont ignorées), à partir des imprimantes du
  réseau (dernière recherche, ou recherche lancée), ouvrir un profil existant, ou commencer une liste vide.
- Ensuite : **Nouveau**, **Ouvrir…**, **Enregistrer** (`Ctrl+S`), **Enregistrer sous…**, **Ajouter les imprimantes du
  réseau**, **Repartir de ce poste**.
- À gauche les **groupes** (« Imprimantes communes » pour tous les postes, puis un groupe par site, service…) ; au
  centre les imprimantes du groupe et les **postes concernés** par le groupe (réseaux, noms de postes, exclusions, sites
  Active Directory, unités d'organisation) ; à droite l'imprimante sélectionnée (pilote, connexion, partage et
  conditions propres repliés).
- Le profil est contrôlé en continu : un profil invalide ne peut pas être enregistré.

### 2. Vérifier et appliquer sur ce poste

- **Simuler sur ce poste** : rien n'est modifié ; chaque imprimante applicable est comparée au poste (à créer, à mettre
  à jour, à jour, à retirer) et le pilote qui serait utilisé est indiqué.
- **Appliquer à ce poste…** (administrateur) : déploiement idempotent ; une imprimante conforme n'est pas touchée.
- Le profil peut être celui préparé en section 1, ou un autre (fichier, partage, adresse HTTPS ou « console »).
- **Tester pour un autre poste** : nom, adresses IP, site AD et nom distinctif d'un poste quelconque → liste des
  imprimantes qu'il recevrait. Idéal pour valider un profil multi-sites depuis son bureau.

### 3. Automatiser sur le parc

Crée la tâche planifiée `\SpokaPrint\Deploiement` (compte SYSTEM) sur ce poste, et affiche la **commande équivalente**
à déployer sur tout le parc par GPO, Intune ou un outil RMM. Détails : [Automatisation](AUTOMATISATION.md).

## 5. Paramètres

- **Affichage** : langue et thème (propres à chaque utilisateur).
- **Informations sur ce poste** : ce que voient les conditions des profils — nom, adresses IPv4, **site Active
  Directory** et **unité d'organisation** (lus dans le registre, sans requête réseau ; « non renseigné » sur un poste
  hors domaine), imprimante par défaut, dossier des données. **Exporter la liste des imprimantes (CSV)** /
  **l'inventaire complet (JSON)** (imprimantes, pilotes et ports) ; **Liste détaillée** (type, destination, pilote,
  état, documents, partage).
- **Nettoyage : pilotes et ports inutilisés** : **Nettoyer…** retire, après confirmation, les ports TCP/IP et les pilotes
  **tiers** qu'aucune imprimante n'utilise :
  - les pilotes de Windows ne sont jamais proposés ;
  - chaque élément est revérifié juste avant son retrait ;
  - une **sauvegarde** est faite d'abord (case cochée d'office) dans `%ProgramData%\SpokaPrint\Backups\nettoyage-<date>` :
    `ports.json`, `drivers.json`, copie des paquets de pilotes et `restaurer.ps1` (à lancer en administrateur pour tout
    recréer) ;
  - le paquet du pilote reste dans le magasin de pilotes de Windows.
- **Recherche sur le réseau (avancé)**, **Sources de pilotes**, **Console centrale**, **À propos** (mise à jour,
  dossier des données, journaux, guide) :

| Réglage | Fichier | Rôle |
|---|---|---|
| Langue, thème | `%LocalAppData%\SpokaPrint\ui.json` | propres à chaque utilisateur |
| Communauté SNMP, adresses en parallèle, délai par port, séparateur CSV | `%ProgramData%\SpokaPrint\spokaprint.json` | découverte |
| Microsoft Update Catalog, dépôts de pilotes internes, catalogue de l'organisation | `%ProgramData%\SpokaPrint\settings.json` | sources de pilotes |
| Console centrale (adresse, jeton) | `%ProgramData%\SpokaPrint\settings.json` | profil publié par la console SpokaPilote |

Les fichiers de `%ProgramData%\SpokaPrint` sont déployables par GPO ou Intune. Journaux :
`%ProgramData%\SpokaPrint\Logs` (`spokaprint-AAAAMMJJ.log`, et un journal par exécution planifiée).

## Limites connues

- L'**imprimante par défaut** et les **connexions partagées** `\\serveur\file` sont propres à chaque utilisateur : en
  tâche SYSTEM, elles sont ignorées (signalées dans le rapport). Appliquées depuis l'application ou une console
  administrateur, elles le sont pour l'utilisateur qui exécute le déploiement. Pour tout un parc, utilisez les
  préférences de stratégie de groupe (Imprimantes). Si l'autorisation administrateur est donnée avec **un autre
  compte** (compte d'administration du technicien), « en faire l'imprimante par défaut » s'applique à ce compte :
  utilisez ensuite le bouton **Par défaut** de l'accueil, depuis la session de l'utilisateur.
- Les imprimantes **WSD** ne sont pas exportables dans un profil (adresse non fixe) : recréez-les en TCP/IP.
- Les critères **site AD** et **unité d'organisation** viennent des informations mémorisées par Windows (Netlogon,
  dernier traitement des stratégies de groupe) : sur un poste qui vient de changer de site, elles se mettent à jour au
  prochain rafraîchissement de Windows.
- La lecture des **consommables** dépend de ce que l'imprimante publie en SNMP (certaines ne donnent qu'un état « OK »
  sans pourcentage, ou désactivent SNMP).
- Validé sur Windows 11 25H2 : découverte d'un réseau local, inventaire, simulations, interface (français, anglais,
  clair, sombre ; assistant « Ajouter une imprimante » en mode démonstration). L'installation réelle d'imprimantes, le
  retrait, le choix de l'imprimante par défaut et le nettoyage n'ont pas été exécutés pendant le développement (sécurité
  du poste de développement) : ils reposent sur le moteur de SpokaPilote, validé en réel.
