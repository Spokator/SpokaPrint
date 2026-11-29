using SpokaPrint.Engine;

namespace SpokaPrint.Cli;

internal static partial class Program
{
    /// <summary>Aide complète. Code 0 si demandée, 64 si la commande est inconnue.</summary>
    private static int Help(string? unknownCommand = null)
    {
        if (unknownCommand is not null) WriteLine($"Commande inconnue : {unknownCommand}", ConsoleColor.Red);
        Console.WriteLine(HelpText);
        return unknownCommand is null ? ExitCodes.Ok : ExitCodes.Usage;
    }

    private static readonly Dictionary<string, string> HelpAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["decouvrir"] = "discover", ["découvrir"] = "discover", ["scan"] = "discover", ["installer"] = "install", ["pilote"] = "find-driver",
        ["deployer"] = "deploy", ["déployer"] = "deploy", ["retirer"] = "remove", ["inventaire"] = "inventory", ["nettoyer"] = "cleanup",
        ["profil"] = "profile", ["rapport"] = "report", ["planification"] = "schedule", ["mise-a-jour"] = "self-update",
    };

    /// <summary>Aide d'une commande : rubriques de l'aide qui la décrivent (« spokaprint deploy --help »).</summary>
    private static int HelpFor(string command)
    {
        var name = HelpAliases.GetValueOrDefault(command, command).ToLowerInvariant();
        var blocks = HelpText.Replace("\r\n", "\n").Split("\n\n");
        var matches = blocks.Where(b => b.Split('\n').Any(l =>
            l.TrimStart().StartsWith($"spokaprint {name} ", StringComparison.OrdinalIgnoreCase) ||
            l.Trim().Equals($"spokaprint {name}", StringComparison.OrdinalIgnoreCase))).ToList();
        if (matches.Count == 0) return Help(command);
        Console.WriteLine(string.Join("\n\n", matches));
        Console.WriteLine();
        Console.WriteLine(ExitCodesLine + "   (aide complète : spokaprint help)");
        return ExitCodes.Ok;
    }

    /// <summary>Sous-commande ou option invalide : aide de la commande, code 64.</summary>
    private static int Usage(string? command)
    {
        if (command is not null) HelpFor(command); else Help();
        return ExitCodes.Usage;
    }

    private const string ExitCodesLine = "Codes de sortie : 0 succès · 1 erreur · 2 échec partiel · 3010 succès, redémarrage requis · 64 usage incorrect";

    private static string HelpText => $$"""
            SpokaPrint {{SpokaPrintProduct.Version.ToString(3)}} — déploiement d'imprimantes d'entreprise (pilotes vérifiés, sources officielles uniquement)

            DÉCOUVERTE (lecture seule : SNMP v2c et IPP, aucun réglage modifié sur les imprimantes)
              spokaprint discover [--range <plages>] [--ranges-file <fichier>] [--csv <fichier>] [--json <fichier>]
                                  [--community <nom>] [--parallel 64] [--timeout 800] [--no-status] [--drivers]
                --range              10.1.0.0/24, 10.2.0.10-10.2.0.80, 10.3.0.15, imp-lyon.corp.local (séparés par des
                                     virgules) ; sans --range : réseaux locaux du poste ; /16 au plus par sous-réseau
                --ranges-file        une plage par ligne (« # » pour commenter) : un fichier par site, par exemple
                --no-status          n'interroge pas compteurs et consommables (plus rapide)
                --drivers            affiche aussi le pilote qui serait choisi pour chaque imprimante

            INSTALLATION SUR CE POSTE (console administrateur)
              spokaprint install <ip|nom-dns> [--name "Accueil RDC"] [--location "..."] [--driver "nom exact"]
                                 [--ipp | --tcp] [--default] [--share] [--test-page] [--verify] [--dry-run] [--yes]
                --ipp / --tcp        file IPP (pilote IPP de Windows) ou port TCP/IP (pilote exact ou universel)
                --verify             télécharge et contrôle le pilote (signature, modèle) avant de l'installer
                --dry-run            affiche ce qui serait fait, sans rien installer
              spokaprint find-driver "KYOCERA TASKalfa 3253ci" [--verify]   pilotes vérifiés pour un modèle
              spokaprint remove <nom> [--dry-run] [--yes]  retire la file d'impression et son port s'il ne sert plus

            PROFILS DE DÉPLOIEMENT (format des profils d'imprimantes SpokaPilote)
              spokaprint deploy [<profil.json> | \\srv\partage\profil.json | https://... | console]
                                [--dry-run] [--yes] [--remove-unlisted] [--report <f.json>] [--report-dir <dossier>]
                                   idempotent : créée / à jour / mise à jour / retirée / échec ; profil vérifié en
                                   entier avant tout changement ; « console » : profil publié par la console centrale
                --remove-unlisted    retire aussi les imprimantes réseau absentes du profil (testez d'abord --dry-run)
                --report-dir         dépose <POSTE>.json dans ce dossier (suivi de parc : spokaprint report)
              spokaprint profile export <profil.json> [--yes]     profil à partir des imprimantes de ce poste
              spokaprint profile from-discovery <découverte.json> <profil.json> [--group "Lyon"] [--dns] [--yes]
              spokaprint profile validate <profil|url>            vérifie un profil (erreurs, avertissements)
              spokaprint profile show <profil|url>                groupes, imprimantes et conditions
              spokaprint profile test <profil|url> [--computer PC-LYON-12] [--ip 10.2.4.20] [--site LYON] [--ou "OU=Lyon,DC=corp,DC=local"]
                                   imprimantes qui s'appliqueraient à ce poste, ou à un autre poste décrit
              spokaprint report <dossier> [--csv parc.csv]        consolide les rapports <POSTE>.json d'un dossier

            INVENTAIRE ET NETTOYAGE DE CE POSTE
              spokaprint inventory [--csv <fichier>] [--json <fichier>] [--drivers] [--ports]
              spokaprint cleanup [--ports] [--drivers] [--dry-run] [--yes] [--no-backup]
                                   retire les ports TCP/IP et pilotes tiers qu'aucune file n'utilise (sans option :
                                   les deux), après sauvegarde dans %ProgramData%\SpokaPrint\Backups (restaurer.ps1)

            AUTOMATISATION (tâche \SpokaPrint\Deploiement, compte SYSTEM)
              spokaprint schedule enable --profile <\\srv\partage\profil.json|https://...|console>
                                         [--at-startup] [--at-logon] [--daily 07:30] [--random-delay 30]
                                         [--startup-delay 2] [--logon-delay 1] [--max-duration 30]
                                         [--remove-unlisted] [--report-dir <dossier>]
                                   sans déclencheur indiqué : au démarrage du poste
                                   (édition classique uniquement : indisponible dans l'édition Microsoft Store)
              spokaprint schedule status | run-now | disable

            CONFIGURATION ET MISE À JOUR
              spokaprint config [show | set <clé> <valeur> | add-repo <chemin> | remove-repo <chemin>]
                                   clés : SnmpCommunity, ScanParallelism, ConnectTimeoutMs, CsvDelimiter,
                                   ReadStatusDuringDiscovery, UseMicrosoftCatalog, PrinterCatalogUrl, ServerUrl, ServerToken
              spokaprint self-update [--check] [--yes]   Release GitHub de SpokaPrint, vérifiée (taille, SHA-256)
                                   (édition Microsoft Store : mises à jour par le Store, rien n'est téléchargé)
              spokaprint version | --version

            Options communes : --verbose (détail), --quiet (erreurs seulement), --log <fichier> (journal complet)
            {{ExitCodesLine}}
            Données et journaux : %ProgramData%\SpokaPrint (variable SPOKAPRINT_HOME pour un autre dossier)
            """;
}
