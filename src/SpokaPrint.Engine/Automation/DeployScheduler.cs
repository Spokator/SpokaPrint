using System.Globalization;
using System.Xml.Linq;
using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Install;
using SpokaPilote.Core.Printers;

namespace SpokaPrint.Engine.Automation;

public sealed class DeployScheduleOptions
{
    /// <summary>Profil : chemin absolu, partage UNC, URL HTTPS, ou « console ».</summary>
    public required string ProfileSource { get; init; }
    public bool AtStartup { get; init; } = true;
    public bool AtLogon { get; init; }
    /// <summary>Heure d'une exécution quotidienne, ou null.</summary>
    public TimeSpan? DailyAt { get; init; }
    public TimeSpan StartupDelay { get; init; } = TimeSpan.FromMinutes(2);
    public TimeSpan LogonDelay { get; init; } = TimeSpan.FromMinutes(1);
    /// <summary>Délai aléatoire de l'exécution quotidienne : étale la charge (partage, catalogue Microsoft) sur le parc.</summary>
    public TimeSpan RandomDelay { get; init; } = TimeSpan.FromMinutes(30);
    public bool RemoveUnlisted { get; init; }
    /// <summary>Dossier (souvent UNC) où déposer &lt;POSTE&gt;.json après chaque exécution.</summary>
    public string? ReportFolder { get; init; }
    public TimeSpan ExecutionLimit { get; init; } = TimeSpan.FromMinutes(30);
}

/// <summary>
/// Tâche planifiée « \SpokaPrint\Deploiement » : applique un profil en compte SYSTEM au démarrage, à l'ouverture de
/// session et/ou chaque jour. Elle lance « spokaprint deploy &lt;profil&gt; --yes --scheduled » ; chaque exécution écrit
/// son journal dans %ProgramData%\SpokaPrint\Logs (30 derniers conservés).
/// </summary>
public static class DeployScheduler
{
    public const string TaskName = SpokaPrintProduct.TaskFolder + @"\Deploiement";
    public const string DefinitionFileName = "deploy-task.xml";

    /// <summary>Contrôle des options ; null si elles sont valables, sinon le motif.</summary>
    public static string? Validate(DeployScheduleOptions o)
    {
        if (!o.AtStartup && !o.AtLogon && o.DailyAt is null) return "Choisissez au moins un déclencheur (démarrage, ouverture de session ou chaque jour).";
        var source = o.ProfileSource?.Trim() ?? "";
        if (source.Length == 0) return "Indiquez le profil à appliquer (fichier, partage, URL HTTPS ou « console »).";
        if (!PrinterProfileSource.IsServerKeyword(source))
        {
            if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                if (!PrinterProfileSource.IsAllowedUrl(uri)) return "Profil en ligne : HTTPS obligatoire.";
            }
            else if (!Path.IsPathFullyQualified(source))
                return "La tâche s'exécute en SYSTEM, dans un autre dossier : indiquez un chemin complet (C:\\... ou \\\\serveur\\partage\\...).";
        }
        if (o.ReportFolder is { Length: > 0 } rf && !Path.IsPathFullyQualified(rf)) return "Dossier des rapports : chemin complet attendu.";
        if (o.DailyAt is { } t && (t < TimeSpan.Zero || t >= TimeSpan.FromDays(1))) return "Heure invalide.";
        return null;
    }

    public static IReadOnlyList<string> BuildArguments(DeployScheduleOptions o)
    {
        var args = new List<string> { "deploy", o.ProfileSource.Trim(), "--yes", "--scheduled" };
        if (o.RemoveUnlisted) args.Add("--remove-unlisted");
        if (!string.IsNullOrWhiteSpace(o.ReportFolder)) { args.Add("--report-dir"); args.Add(o.ReportFolder.Trim()); }
        return args;
    }

    public static IReadOnlyList<XElement> BuildTriggers(DeployScheduleOptions o, DateTime? now = null)
    {
        var ns = MaintenanceScheduler.TaskNamespace;
        var list = new List<XElement>();
        if (o.AtStartup)
            list.Add(new XElement(ns + "BootTrigger", new XElement(ns + "Enabled", "true"), new XElement(ns + "Delay", Duration(o.StartupDelay))));
        if (o.AtLogon)
            // Toute ouverture de session (aucun utilisateur précisé) ; la tâche reste exécutée en SYSTEM.
            list.Add(new XElement(ns + "LogonTrigger", new XElement(ns + "Enabled", "true"), new XElement(ns + "Delay", Duration(o.LogonDelay))));
        if (o.DailyAt is { } at)
            list.Add(new XElement(ns + "CalendarTrigger",
                new XElement(ns + "StartBoundary", ((now ?? DateTime.Now).Date + at).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)),
                new XElement(ns + "Enabled", "true"),
                o.RandomDelay > TimeSpan.Zero ? new XElement(ns + "RandomDelay", Duration(o.RandomDelay)) : null,
                new XElement(ns + "ScheduleByDay", new XElement(ns + "DaysInterval", "1"))));
        return list;
    }

    public static string TriggerLabel(DeployScheduleOptions o)
    {
        var parts = new List<string>();
        if (o.AtStartup) parts.Add($"au démarrage (après {o.StartupDelay.TotalMinutes:0} min)");
        if (o.AtLogon) parts.Add($"à l'ouverture de session (après {o.LogonDelay.TotalMinutes:0} min)");
        if (o.DailyAt is { } t) parts.Add($"chaque jour à {t:hh\\:mm}" + (o.RandomDelay > TimeSpan.Zero ? $" (+ jusqu'à {o.RandomDelay.TotalMinutes:0} min)" : ""));
        return string.Join(", ", parts);
    }

    public static string BuildTaskXml(DeployScheduleOptions o, string executable, DateTime? now = null) =>
        MaintenanceScheduler.BuildSystemTaskXml(TaskName,
            $"Déploiement des imprimantes SpokaPrint ({o.ProfileSource.Trim()}). Journal : %ProgramData%\\SpokaPrint\\Logs.",
            BuildTriggers(o, now), runOnBattery: true, o.ExecutionLimit, executable, BuildArguments(o));

    /// <summary>
    /// La tâche lance la ligne de commande installée dans Program Files (non modifiable par un utilisateur). Jamais celle
    /// d'un paquet du Microsoft Store (C:\Program Files\WindowsApps\…) : ce dossier versionné change à chaque mise à jour.
    /// </summary>
    public static string? ValidateExecutable(string executable)
    {
        if (StoreEdition.IsStoreEdition || StoreEdition.IsPackagedPath(executable)) return StoreEdition.ScheduleRefusal;
        return MaintenanceScheduler.ValidateExecutable(executable, SpokaPrintProduct.CliExecutable, SpokaPrintProduct.Name);
    }

    /// <summary>Le déploiement automatique peut-il être activé par cette édition de SpokaPrint ?</summary>
    public static bool IsAvailable => !StoreEdition.IsStoreEdition;

    public static async Task<(bool Ok, string Message)> EnableAsync(DeployScheduleOptions options, string executable, CancellationToken ct = default)
    {
        // Édition Microsoft Store : refus avant tout autre contrôle (le motif utile est l'édition, pas les options).
        if (!IsAvailable) return (false, StoreEdition.ScheduleRefusal);
        if (Validate(options) is { } problem) return (false, problem);
        if (ValidateExecutable(executable) is { } error) return (false, error);
        if (!Elevation.IsAdministrator()) return (false, "La création de la tâche planifiée nécessite les droits administrateur.");
        var (ok, message, file) = await MaintenanceScheduler.RegisterTaskAsync(TaskName, BuildTaskXml(options, Path.GetFullPath(executable)), DefinitionFileName, ct).ConfigureAwait(false);
        if (!ok) return (false, message);
        Log.Info($"Tâche planifiée {TaskName} créée : {TriggerLabel(options)} ({MaintenanceScheduler.JoinArguments(BuildArguments(options))}).");
        return (true, $"Tâche « {TaskName} » créée : {TriggerLabel(options)}. Définition : {file}");
    }

    public static Task<(bool Ok, string Message)> DisableAsync(CancellationToken ct = default) => MaintenanceScheduler.DeleteTaskAsync(TaskName, ct);

    public static async Task<(bool Ok, string Message)> RunNowAsync(CancellationToken ct = default)
    {
        if (!Elevation.IsAdministrator()) return (false, "Le lancement de la tâche nécessite les droits administrateur.");
        return await MaintenanceScheduler.RunNowAsync(TaskName, ct).ConfigureAwait(false);
    }

    public static Task<MaintenanceStatus> StatusAsync(CancellationToken ct = default) => MaintenanceScheduler.StatusAsync(TaskName, ct);

    /// <summary>Journal horodaté d'une exécution planifiée (30 derniers conservés).</summary>
    public static string NewRunLogPath()
    {
        var logs = AppPaths.Logs;
        try
        {
            foreach (var old in new DirectoryInfo(logs).GetFiles("deploiement-*.log").OrderByDescending(f => f.Name).Skip(29)) old.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // nettoyage facultatif
        }
        return Path.Combine(logs, $"deploiement-{DateTime.Now:yyyyMMdd-HHmmss}.log");
    }

    private static string Duration(TimeSpan t) => System.Xml.XmlConvert.ToString(t);
}
