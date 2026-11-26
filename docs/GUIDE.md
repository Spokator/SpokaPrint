# Guide d'utilisation

SpokaPrint s'utilise de deux façons, qui font exactement la même chose :

- l'**application** (menu Démarrer → SpokaPrint) pour préparer, tester et dépanner sur un poste ;
- la **ligne de commande** `spokaprint` pour automatiser sur tout le parc (voir [Automatisation](AUTOMATISATION.md)).

Sans droits administrateur, tout ce qui ne modifie pas le poste fonctionne : découverte, inventaire, préparation et
simulation de profils. Installer, retirer, déployer, nettoyer ou planifier demande les droits administrateur
(bouton **Relancer en administrateur**).

Raccourcis : `Ctrl+1` à `Ctrl+5` pour les pages, `F5` pour actualiser (ou lancer la découverte), `Ctrl+S` pour
enregistrer le profil, `F1` pour ce guide.

---

## 1. Accueil

État du poste en un coup d'œil : nombre de files d'impression (dont réseau), imprimante par défaut de l'utilisateur,
dernière découverte, déploiement automatique (tâche planifiée) et sa prochaine exécution.

La carte **Ce poste** montre ce que voient les conditions des profils : nom, adresses IPv4, **site Active Directory**
et **unité d'organisation** (lus dans le registre, sans requête réseau ; « non renseigné » sur un poste hors domaine).

## 2. Découverte

1. Laissez le champ vide pour balayer les réseaux du poste (interfaces actives avec passerelle ; réseaux virtuels
   écartés), ou indiquez les plages d'un site : `10.2.0.0/24, 10.2.1.10-80, imp-lyon.corp.local`.
   Un sous-réseau est limité à /16 (65 534 adresses) : une plage plus large est **refusée**, jamais tronquée.
2. **Lancer la découverte** : chaque adresse est sondée sur les ports d'impression (9100, 631, 515), puis les
   imprimantes sont identifiées en SNMP v2c et en IPP.
3. Avec **Lire compteurs et consommables**, SpokaPrint lit aussi le compteur de pages, l'état, les alertes (bourrage,
   capot ouvert…) et le niveau des consommables (Printer-MIB).

La découverte est en **lecture seule** : aucune requête ne modifie les imprimantes. Le balayage est discret : 64
adresses à la fois et 800 ms par port par défaut (réglables dans **Paramètres**, avec la communauté SNMP de
l'organisation).

Dans la liste : filtre texte (modèle, adresse, n° de série, emplacement…), marque, **Non installées** (absentes de ce
poste), **Alertes** (consommable à 15 % ou moins, ou alerte signalée). La fiche du bas détaille l'imprimante
sélectionnée et ses consommables en jauges.

- **Installer…** : ouvre « Ajouter une imprimante » avec l'imprimante sélectionnée.
- **Ajouter au profil** : ajoute les imprimantes sélectionnées (ou toutes celles affichées) au groupe sélectionné du
  profil ouvert.
- **Exporter…** : CSV (tableur ; séparateur `;` par défaut) ou JSON (réutilisable par
  `spokaprint profile from-discovery`).

## 3. Imprimantes de ce poste

### Files d'impression

Toutes les files du poste : type (TCP/IP, IPP, WSD, connexion partagée, locale/virtuelle), destination, pilote, état,
travaux en attente, partage, emplacement ; l'imprimante par défaut est marquée ★.

- **Page de test…** : page de test Windows sur la file sélectionnée.
- **Retirer…** : imprimantes réseau et connexions partagées uniquement (jamais PDF, XPS, OneNote, Fax, USB) ; le port
  TCP/IP est retiré s'il ne sert plus, le pilote reste installé.
- **Exporter CSV… / JSON…** : inventaire du poste (le JSON contient aussi pilotes et ports).

### Ajouter une imprimante

1. Saisissez l'**adresse IP ou le nom DNS** (un nom DNS est conservé dans le port : l'imprimante peut changer
   d'adresse IP), puis **Identifier**.
2. Choisissez la **connexion** : automatique (meilleur pilote vérifié), TCP/IP (pilote exact ou universel du
   constructeur) ou IPP (pilote IPP de Windows, aucun téléchargement).
3. Vérifiez le **pilote** proposé. Ordre de préférence : déjà présent → dépôt interne → Microsoft Update Catalog (modèle
   exact, puis pilote universel du constructeur) → pilote IPP de Windows. **Vérifier le pilote** télécharge et
   contrôle le paquet (signature, modèle, architecture) sans rien installer.
4. Nom, emplacement, imprimante par défaut, partage, page de test, puis **Installer**.

### Pilotes et ports

Pilotes d'impression (origine Windows ou tiers, fabricant, files qui les utilisent) et ports TCP/IP. **Nettoyer les
éléments inutilisés…** retire, après confirmation, les ports TCP/IP et les pilotes **tiers** qu'aucune file n'utilise :

- les pilotes de Windows ne sont jamais proposés ;
- chaque élément est revérifié juste avant son retrait ;
- une **sauvegarde** est faite d'abord dans `%ProgramData%\SpokaPrint\Backups\nettoyage-<date>` : `ports.json`,
  `drivers.json`, copie des paquets de pilotes et `restaurer.ps1` (à lancer en administrateur pour tout recréer) ;
- le paquet du pilote reste dans le magasin de pilotes de Windows.

## 4. Profils

Un profil est un fichier JSON qui décrit les imprimantes de tout le parc. Format, conditions et scénarios :
[Profils de déploiement](PROFILS.md).

### Éditeur

- **Nouveau**, **Ouvrir…**, **Enregistrer** (`Ctrl+S`), **Enregistrer sous…**.
- **Depuis ce poste** : reprend les imprimantes réseau d'un poste de référence (TCP/IP, IPP, connexions partagées ;
  les imprimantes locales, virtuelles et WSD sont ignorées).
- **Depuis la découverte** : ajoute les imprimantes découvertes au groupe sélectionné.
- À gauche, les **groupes** (« Imprimantes communes » + un groupe par site, service…) et leurs conditions ; au centre
  les imprimantes du groupe ; à droite l'imprimante sélectionnée et ses conditions propres.
- Le profil est contrôlé en continu (bas de page) : un profil invalide ne peut pas être enregistré.

### Simulation et application

- **Simuler sur ce poste** : rien n'est modifié ; chaque imprimante applicable est comparée au poste (à créer, à
  mettre à jour, à jour, à retirer) et le pilote qui serait utilisé est indiqué.
- **Appliquer à ce poste…** (administrateur) : déploiement idempotent ; une imprimante conforme n'est pas touchée.
- **Tester pour un autre poste** : nom, adresses IP, site AD et nom distinctif d'un poste quelconque → liste des
  imprimantes qu'il recevrait. Idéal pour valider un profil multi-sites depuis son bureau.

### Automatisation

Crée la tâche planifiée `\SpokaPrint\Deploiement` (compte SYSTEM) sur ce poste, et affiche la **commande équivalente**
à déployer sur tout le parc par GPO, Intune ou un outil RMM. Détails : [Automatisation](AUTOMATISATION.md).

## 5. Paramètres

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
  préférences de stratégie de groupe (Imprimantes).
- Les imprimantes **WSD** ne sont pas exportables dans un profil (adresse non fixe) : recréez-les en TCP/IP.
- Les critères **site AD** et **unité d'organisation** viennent des informations mémorisées par Windows (Netlogon,
  dernier traitement des stratégies de groupe) : sur un poste qui vient de changer de site, elles se mettent à jour au
  prochain rafraîchissement de Windows.
- La lecture des **consommables** dépend de ce que l'imprimante publie en SNMP (certaines ne donnent qu'un état « OK »
  sans pourcentage, ou désactivent SNMP).
- Validé sur Windows 11 25H2 : découverte d'un réseau local, inventaire, simulations, interface (français, anglais,
  clair, sombre). L'installation réelle d'imprimantes et le nettoyage n'ont pas été exécutés pendant le développement
  (sécurité du poste de développement) : ils reposent sur le moteur de SpokaPilote, validé en réel.
