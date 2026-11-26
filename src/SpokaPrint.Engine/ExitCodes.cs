namespace SpokaPrint.Engine;

/// <summary>Codes de sortie documentés de spokaprint.exe (scripts, GPO, Intune, RMM).</summary>
public static class ExitCodes
{
    /// <summary>Succès : tout est conforme.</summary>
    public const int Ok = 0;
    /// <summary>Erreur : rien n'a pu être fait (profil invalide, droits insuffisants, tout a échoué...).</summary>
    public const int Error = 1;
    /// <summary>Échec partiel : au moins une opération a échoué, les autres ont réussi.</summary>
    public const int Partial = 2;
    /// <summary>Usage incorrect (commande ou option inconnue).</summary>
    public const int Usage = 64;
    /// <summary>Succès, mais Windows demande un redémarrage (SpokaPrint ne redémarre jamais le poste).</summary>
    public const int RebootRequired = 3010;

    public static string Describe(int code) => code switch
    {
        Ok => "succès",
        Error => "erreur",
        Partial => "échec partiel",
        Usage => "usage incorrect",
        RebootRequired => "succès, redémarrage requis",
        _ => $"code {code}",
    };
}
