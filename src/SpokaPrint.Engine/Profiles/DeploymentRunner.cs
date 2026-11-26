using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Printers;
using SecurityException = SpokaPilote.Core.Install.SecurityException;

namespace SpokaPrint.Engine.Profiles;

public sealed class DeploymentOptions
{
    /// <summary>Fichier local, partage UNC, URL HTTPS, ou « console » (console centrale ServerUrl).</summary>
    public string? Source { get; init; }
    /// <summary>Profil déjà chargé (interface) : remplace <see cref="Source"/>.</summary>
    public PrinterProfile? Profile { get; init; }
    public bool DryRun { get; init; }
    /// <summary>Force le retrait des imprimantes réseau non listées (sinon : réglage « removeUnlisted » du profil).</summary>
    public bool RemoveUnlisted { get; init; }
    /// <summary>Contexte simulé (test d'un profil pour un autre poste) ; null = ce poste.</summary>
    public PrinterProfileContext? Context { get; init; }
}

/// <summary>Résultat d'un déploiement : rapport du moteur, code de sortie et résumé.</summary>
public sealed class DeploymentOutcome
{
    public PrinterProfile? Profile { get; init; }
    public string Origin { get; init; } = "";
    public required PrinterProfileContext Context { get; init; }
    public PrinterProfileValidation? Validation { get; init; }
    public PrinterDeployReport? Report { get; init; }
    /// <summary>La console centrale ne publie aucun profil pour ce poste (HTTP 204) : rien à faire.</summary>
    public bool NoProfile { get; init; }
    public bool RebootRequired { get; init; }
    public bool DryRun { get; init; }
    public string? Error { get; init; }
    public DateTime StartedAt { get; init; } = DateTime.Now;
    public TimeSpan Duration { get; init; }

    private DeploymentOutcome Copy(bool dryRun, string origin) => new()
    {
        Profile = Profile, Origin = origin, Context = Context, Validation = Validation, Report = Report, NoProfile = NoProfile,
        RebootRequired = RebootRequired, DryRun = dryRun, Error = Error, StartedAt = StartedAt, Duration = Duration,
    };

    /// <summary>Simulation qui ne prévoit aucun changement : le poste est vérifié conforme (rapport réel, pas une simulation).</summary>
    public DeploymentOutcome AsVerification() => Copy(dryRun: false, Origin);

    /// <summary>Même résultat, origine du profil précisée (profil chargé une fois, appliqué ensuite).</summary>
    public DeploymentOutcome WithOrigin(string origin) => Copy(DryRun, origin);

    public int ExitCode =>
        Error is not null || Validation is { IsValid: false } ? ExitCodes.Error
        : Report is null ? ExitCodes.Ok
        : Report.AllFailed ? ExitCodes.Error
        : Report.HasFailures ? ExitCodes.Partial
        : RebootRequired ? ExitCodes.RebootRequired
        : ExitCodes.Ok;

    /// <summary>« 2 créée · 5 à jour · 1 échec » (ou l'erreur).</summary>
    public string Summary =>
        Error is not null ? Error
        : NoProfile ? $"Aucun profil publié pour ce poste ({Origin}) : rien à faire."
        : Validation is { IsValid: false } ? "Profil invalide : " + string.Join(" ; ", Validation.Errors)
        : Report is null ? ""
        : Report.Items.Count == 0 ? $"Aucune imprimante applicable à ce poste ({Report.NotApplicable} non applicable(s))."
        : string.Join(" · ", Report.Items.GroupBy(i => i.StatusLabel).Select(g => $"{g.Count()} {g.Key}")) +
          (Report.NotApplicable > 0 ? $" · {Report.NotApplicable} non applicable(s)" : "");
}

/// <summary>
/// Déploiement d'un profil sur ce poste : chargement (fichier, partage, HTTPS, console), validation complète avant tout
/// changement, déploiement idempotent par le moteur, détection d'un redémarrage requis, rapport JSON facultatif.
/// </summary>
public static class DeploymentRunner
{
    public static async Task<DeploymentOutcome> RunAsync(DeploymentOptions options, Settings settings, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var started = DateTime.Now;
        var context = options.Context ?? PrinterProfileContext.Current();
        PrinterProfile? profile = options.Profile;
        var origin = "profil ouvert dans SpokaPrint";
        try
        {
            if (profile is null)
            {
                progress?.Report("Chargement du profil...");
                (profile, origin) = await PrinterProfileSource.LoadAsync(NormalizeSource(options.Source), settings, ct).ConfigureAwait(false);
                if (profile is null)
                    return new DeploymentOutcome { Context = context, Origin = origin, NoProfile = true, DryRun = options.DryRun, StartedAt = started };
            }
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException or InvalidOperationException
                                       or SecurityException or HttpRequestException or TaskCanceledException or UriFormatException or SocketException)
        {
            if (ex is TaskCanceledException && ct.IsCancellationRequested) throw;
            return new DeploymentOutcome { Context = context, Origin = options.Source ?? "", Error = $"Profil inutilisable : {ex.Message}", DryRun = options.DryRun, StartedAt = started };
        }

        if (options.RemoveUnlisted) profile.RemoveUnlisted = true;
        var validation = profile.Validate();
        if (!validation.IsValid)
            return new DeploymentOutcome { Profile = profile, Origin = origin, Context = context, Validation = validation, DryRun = options.DryRun, StartedAt = started };
        if (!options.DryRun && !Elevation.IsAdministrator())
            return new DeploymentOutcome
            {
                Profile = profile, Origin = origin, Context = context, Validation = validation, DryRun = false, StartedAt = started,
                Error = "Le déploiement nécessite les droits administrateur (console administrateur, tâche SYSTEM), ou une simulation.",
            };

        var pendingBefore = !options.DryRun && RebootState.IsPending();
        await PrinterVendorCatalog.LoadOrganizationCatalogAsync(settings, ct).ConfigureAwait(false);
        var report = await new PrinterProfileDeployer(settings).DeployAsync(profile, context, options.DryRun, progress, ct).ConfigureAwait(false);
        var reboot = !options.DryRun && !pendingBefore && RebootState.IsPending();
        var outcome = new DeploymentOutcome
        {
            Profile = profile, Origin = origin, Context = context, Validation = validation, Report = report,
            RebootRequired = reboot, DryRun = options.DryRun, StartedAt = started, Duration = DateTime.Now - started,
        };
        Log.Info($"Déploiement{(options.DryRun ? " (simulation)" : "")} de « {profile.Name ?? origin} » : {outcome.Summary} (code {outcome.ExitCode}).");
        return outcome;
    }

    /// <summary>« console » / « serveur » / vide → console centrale ; sinon la source telle quelle.</summary>
    public static string? NormalizeSource(string? source) => PrinterProfileSource.IsServerKeyword(source) ? null : source!.Trim();

    // ------------------------------------------------------------------ rapport JSON (collecte sur un partage)

    private static readonly JsonSerializerOptions ReportJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Rapport lisible par un outil (et par « spokaprint report ») : un fichier par poste.</summary>
    public static DeploymentReportFile ToReportFile(DeploymentOutcome o) => new()
    {
        Computer = o.Context.ComputerName,
        Addresses = o.Context.Addresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToList(),
        AdSite = o.Context.AdSite,
        OrganizationalUnit = o.Context.ComputerDistinguishedName,
        Date = o.StartedAt,
        DurationSeconds = Math.Round(o.Duration.TotalSeconds, 1),
        Product = SpokaPrintProduct.VersionLabel,
        Profile = o.Profile?.Name,
        Origin = o.Origin,
        DryRun = o.DryRun,
        ExitCode = o.ExitCode,
        Summary = o.Summary,
        RebootRequired = o.RebootRequired,
        Warnings = o.Report?.Warnings.ToList() ?? o.Validation?.Warnings.ToList() ?? new(),
        Errors = o.Validation?.Errors.ToList() ?? new(),
        Items = o.Report?.Items.Select(i => new DeploymentReportItem
        {
            Name = i.Name, Status = i.Status.ToString(), Label = i.StatusLabel, Message = i.Message.Length == 0 ? null : i.Message,
            Changes = i.Changes.Count == 0 ? null : i.Changes.ToList(),
        }).ToList() ?? new(),
    };

    public static string WriteReport(DeploymentOutcome outcome, string path)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = full + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(ToReportFile(outcome), ReportJson));
        File.Move(tmp, full, overwrite: true);
        return full;
    }

    /// <summary>Rapport déposé dans un dossier (souvent UNC) : &lt;dossier&gt;\&lt;POSTE&gt;.json.</summary>
    public static string WriteReportToFolder(DeploymentOutcome outcome, string folder) =>
        WriteReport(outcome, Path.Combine(folder, AppPaths.SafeName(outcome.Context.ComputerName, 60) + ".json"));

    public static DeploymentReportFile? ReadReport(string path)
    {
        try { return JsonSerializer.Deserialize<DeploymentReportFile>(File.ReadAllText(path), ReportJson); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }
}

public sealed class DeploymentReportFile
{
    public string Computer { get; set; } = "";
    public List<string> Addresses { get; set; } = new();
    public string? AdSite { get; set; }
    public string? OrganizationalUnit { get; set; }
    public DateTime Date { get; set; }
    public double DurationSeconds { get; set; }
    public string? Product { get; set; }
    public string? Profile { get; set; }
    public string? Origin { get; set; }
    public bool DryRun { get; set; }
    public int ExitCode { get; set; }
    public string Summary { get; set; } = "";
    public bool RebootRequired { get; set; }
    public List<string> Warnings { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public List<DeploymentReportItem> Items { get; set; } = new();
}

public sealed class DeploymentReportItem
{
    public string Name { get; set; } = "";
    /// <summary>Created, UpToDate, Updated, Removed, Skipped, Failed.</summary>
    public string Status { get; set; } = "";
    public string Label { get; set; } = "";
    public string? Message { get; set; }
    public List<string>? Changes { get; set; }
}
