# Politique de sécurité

SpokaPrint installe des pilotes d'impression et crée des files d'impression, parfois en compte SYSTEM sur des milliers
de postes. Nous prenons tout signalement de sécurité très au sérieux.

## Versions prises en charge

| Version | Correctifs de sécurité |
|---|---|
| 1.0.x (dernière version) | oui |

Le moteur partagé avec SpokaPilote (`external/SpokaPilote`, SpokaPilote.Core) suit la même règle : une faille du moteur
est corrigée dans SpokaPilote, puis SpokaPrint est republié avec le sous-module à jour.

## Signaler une vulnérabilité

**N'ouvrez pas de ticket public.** Utilisez le signalement privé de GitHub :
<https://github.com/Spokator/SpokaPrint/security/advisories/new> (onglet **Security → Report a vulnerability**).

Indiquez si possible :

- la version de SpokaPrint (`spokaprint --version`) ;
- le composant concerné (application, ligne de commande, tâche planifiée, installeur) ;
- les étapes pour reproduire, et l'impact constaté ou supposé ;
- toute preuve de concept utile (sans données réelles de votre organisation).

## Ce qui nous intéresse en priorité

- Installation d'un pilote venant d'une source non approuvée, non signé, ou ne correspondant pas au modèle.
- Élévation de privilèges via la tâche planifiée `\SpokaPrint\Deploiement` (compte SYSTEM), l'installeur ou un profil
  d'imprimantes piégé (fichier, partage, URL).
- Profil appliqué partiellement alors qu'il est invalide, ou condition ignorée (imprimante installée hors de son site).
- Découverte : toute écriture vers une imprimante (la découverte doit rester en lecture seule).
- Mise à jour automatique : installation d'un fichier autre que l'installeur officiel publié sur
  github.com/Spokator/SpokaPrint.

## Notre engagement

- Accusé de réception sous **5 jours ouvrés**.
- Première évaluation (gravité, versions touchées) sous **15 jours**.
- Correctif publié dès que possible, avec un avis de sécurité GitHub qui vous crédite (si vous le souhaitez).

Merci de nous laisser le temps de publier un correctif avant toute divulgation publique.
