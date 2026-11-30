using System.Runtime.InteropServices;

namespace SpokaPrint.Engine;

/// <summary>
/// Édition Microsoft Store : SpokaPrint s'exécute depuis un paquet MSIX (identité de paquet). Dans ce cas :
/// <list type="bullet">
/// <item>les mises à jour viennent du Microsoft Store (aucun installeur n'est jamais téléchargé par SpokaPrint) ;</item>
/// <item>la tâche planifiée SYSTEM de déploiement est indisponible : elle devrait pointer vers l'exécutable du paquet,
/// dans C:\Program Files\WindowsApps\&lt;nom complet du paquet&gt;, dossier qui change à chaque mise à jour du Store
/// (la tâche casserait), et le paquet n'est enregistré que pour les utilisateurs qui l'ont installé, pas pour SYSTEM.
/// Pour le parc : installeur classique (Program Files), qui garde un chemin fixe.</item>
/// </list>
/// Les données restent dans %ProgramData%\SpokaPrint : un paquet ne virtualise que %LocalAppData%/%AppData% et HKCU,
/// pas %ProgramData% ni HKLM, ni ce que font le spouleur, pnputil ou WMI (services du système).
/// </summary>
public static class StoreEdition
{
    /// <summary>Identifiant de SpokaPrint dans le Microsoft Store (Partner Center).</summary>
    public const string ProductId = "9MZ175L5G06F";

    /// <summary>Page de SpokaPrint dans l'application Microsoft Store.</summary>
    public const string StoreLink = "ms-windows-store://pdp/?productid=" + ProductId;

    /// <summary>Même page, dans un navigateur.</summary>
    public const string StoreWebUrl = "https://apps.microsoft.com/detail/" + ProductId;

    /// <summary>Installeur classique (Program Files, tâche planifiée, déploiement silencieux sur le parc).</summary>
    public const string ClassicInstallerUrl = SpokaPrintProduct.ProjectUrl + "/releases/latest";

    private const int ErrorInsufficientBuffer = 122;
    private const int AppModelErrorNoPackage = 15700;

    // Identité de paquet, sinon dossier d'installation : un processus relancé hors du contexte du paquet (élévation par
    // un chemin direct, par exemple) reste l'édition Store tant qu'il s'exécute depuis WindowsApps.
    private static readonly Lazy<string?> Identity = new(DetectPackageFullName);
    private static readonly Lazy<string?> Package = new(() => Identity.Value ?? PackageFullNameFromPath(AppContext.BaseDirectory));
    private static bool? _override;

    /// <summary>Le processus a-t-il l'identité du paquet (et pas seulement son dossier) ? Pour le diagnostic.</summary>
    public static bool HasPackageIdentity => _override ?? Identity.Value is not null;

    /// <summary>Nom complet du paquet MSIX (Spokator.SpokaPrint_1.2.1.0_x64__…), ou null hors paquet.</summary>
    public static string? PackageFullName => _override switch
    {
        true => "Spokator.SpokaPrint_0.0.0.0_neutral__test",
        false => null,
        null => Package.Value,
    };

    /// <summary>SpokaPrint s'exécute-t-il depuis son paquet du Microsoft Store ?</summary>
    public static bool IsStoreEdition => PackageFullName is not null;

    /// <summary>« édition Microsoft Store » ou « édition classique » : diagnostics, journal, écran « À propos ».</summary>
    public static string EditionLabel => IsStoreEdition ? "édition Microsoft Store" : "édition classique";

    /// <summary>Message des mises à jour (interface et « spokaprint self-update »).</summary>
    public const string UpdateMessage =
        "Édition Microsoft Store : SpokaPrint est mis à jour automatiquement par le Microsoft Store (Microsoft Store → " +
        "Bibliothèque → Obtenir les mises à jour). SpokaPrint ne télécharge et n'installe lui-même aucune mise à jour.";

    /// <summary>Pourquoi la tâche planifiée de déploiement est indisponible (interface, à côté d'un bouton de téléchargement).</summary>
    public const string ScheduleUnavailable =
        "Édition Microsoft Store : le déploiement automatique (tâche planifiée exécutée par le compte SYSTEM) n'est pas " +
        "disponible. La tâche devrait lancer l'exécutable du paquet, dans un dossier WindowsApps qui change à chaque mise " +
        "à jour du Store : elle cesserait de fonctionner. Pour automatiser le déploiement sur le parc, installez l'édition " +
        "classique de SpokaPrint (installeur silencieux, Program Files).";

    /// <summary>Refus de la tâche planifiée de déploiement (« spokaprint schedule enable », moteur), avec le lien.</summary>
    public const string ScheduleRefusal = ScheduleUnavailable + " Téléchargement : " + ClassicInstallerUrl;

    /// <summary>Le chemin désigne-t-il un exécutable d'un paquet MSIX (dossier WindowsApps) ?</summary>
    public static bool IsPackagedPath(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(s => s.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Nom complet du paquet d'après le dossier d'installation (…\WindowsApps\&lt;Nom_Version_Arch_Ressource_Éditeur&gt;\…),
    /// ou null.
    /// </summary>
    internal static string? PackageFullNameFromPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var segments = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var i = Array.FindIndex(segments, s => s.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= segments.Length) return null;
        var candidate = segments[i + 1];
        return candidate.Split('_').Length == 5 ? candidate : null;
    }

    /// <summary>Nom de famille du paquet (Spokator.SpokaPrint_yys3fqva6g0jc) : nom + identifiant de l'éditeur.</summary>
    public static string? PackageFamilyName =>
        PackageFullName?.Split('_') is { Length: 5 } parts ? $"{parts[0]}_{parts[4]}" : null;

    /// <summary>
    /// Dossier local du paquet pour les écritures « utilisateur » (journaux, cache, rapports d'un processus non élevé) :
    /// %LocalAppData%\Packages\&lt;famille&gt;\LocalCache\Local\SpokaPrint. Un paquet redirige déjà là tout nouveau
    /// dossier créé dans %LocalAppData% ; l'utiliser explicitement rend ces fichiers visibles tels quels par
    /// l'Explorateur et les autres programmes (« Journaux », « Ouvrir le dossier »), et Windows les supprime avec le paquet.
    /// </summary>
    public static string? PackageLocalDataFolder(string localAppData) =>
        PackageFamilyName is { } family ? Path.Combine(localAppData, "Packages", family, "LocalCache", "Local", SpokaPrintProduct.Name) : null;

    /// <summary>Tests uniquement : simule l'édition Store (true), l'édition classique (false), ou rétablit la détection (null).</summary>
    internal static void OverrideForTests(bool? storeEdition) => _override = storeEdition;

    /// <summary>
    /// GetCurrentPackageFullName : APPMODEL_ERROR_NO_PACKAGE (15700) hors paquet ; ERROR_INSUFFICIENT_BUFFER (122)
    /// avec la longueur nécessaire dans un paquet.
    /// </summary>
    private static string? DetectPackageFullName()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(8)) return null;
        try
        {
            var length = 0;
            var rc = GetCurrentPackageFullName(ref length, null);
            if (rc == AppModelErrorNoPackage || rc != ErrorInsufficientBuffer || length <= 0) return null;
            var buffer = new char[length];
            rc = GetCurrentPackageFullName(ref length, buffer);
            if (rc != 0) return null;
            var name = new string(buffer, 0, Math.Max(0, length - 1)).TrimEnd('\0');
            return name.Length > 0 ? name : null;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, [Out] char[]? packageFullName);
}
