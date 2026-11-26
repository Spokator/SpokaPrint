using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Online;

namespace SpokaPrint.Engine;

/// <summary>
/// Identité de SpokaPrint auprès du moteur partagé : données dans %ProgramData%\SpokaPrint, journal spokaprint-*.log,
/// mises à jour depuis les Releases de github.com/Spokator/SpokaPrint, tâches dans le dossier \SpokaPrint.
/// <see cref="Initialize"/> doit être appelé en tout premier par chaque exécutable (et par les tests).
/// </summary>
public static class SpokaPrintProduct
{
    public const string Name = "SpokaPrint";
    public const string CliExecutable = "spokaprint.exe";
    public const string GuiExecutable = "SpokaPrint.App.exe";
    public const string HomeVariable = "SPOKAPRINT_HOME";
    public const string Repository = "Spokator/SpokaPrint";
    public const string TaskFolder = @"\SpokaPrint";
    public const string ProjectUrl = "https://github.com/Spokator/SpokaPrint";
    public const string DocumentationUrl = ProjectUrl + "/blob/main/docs/GUIDE.md";

    public static AppIdentity Identity { get; } = new()
    {
        ProductName = Name,
        DataFolderName = Name,
        HomeVariable = HomeVariable,
        // Pas de mode portable : SpokaPrint s'installe sur les postes (tâche planifiée, PATH).
        PortableMarkerFileName = null,
        LogFilePrefix = "spokaprint",
        UpdateRepository = Repository,
        TaskFolder = TaskFolder,
    };

    private static readonly object Gate = new();
    private static bool _initialized;

    /// <summary>Déclare l'identité de SpokaPrint au moteur (idempotent).</summary>
    public static void Initialize()
    {
        lock (Gate)
        {
            if (_initialized) return;
            AppIdentity.Use(Identity);
            _initialized = true;
        }
    }

    /// <summary>Version de SpokaPrint (celle de l'exécutable lancé).</summary>
    public static Version Version => UpdateChecker.CurrentVersion;

    public static string VersionLabel => $"{Name} {Version.ToString(3)}";
}
