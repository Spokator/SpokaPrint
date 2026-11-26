using System.Net;
using SpokaPilote.Core.Printers;
using SpokaPrint.Engine;
using SpokaPrint.Engine.Discovery;
using SpokaPrint.Engine.Profiles;

namespace SpokaPrint.Cli;

/// <summary>deploy, profile export|from-discovery|validate|show|test, report.</summary>
internal static partial class Program
{
    private static async Task<int> DeployAsync(Args a, CancellationToken ct)
    {
        var settings = LoadSettings(a);
        var dryRun = a.Flag("dry-run");
        var source = a.Positional(0) ?? a.Value("profile");
        if (string.IsNullOrWhiteSpace(source) && string.IsNullOrWhiteSpace(settings.ServerUrl))
        {
            WriteLine("Indiquez un profil (fichier, partage, URL HTTPS), ou configurez la console centrale (spokaprint config set ServerUrl ...).", ConsoleColor.Red);
            return ExitCodes.Usage;
        }
        Banner();
        var context = PrinterProfileContext.Current();
        var removeUnlisted = a.Flag("remove-unlisted");
        WriteLine($"Poste     : {DescribeContext(context)}", ConsoleColor.White);

        // Simulation, ou application directe (--yes : scripts, tâche planifiée) : un seul passage.
        if (dryRun || a.Flag("yes"))
        {
            if (!dryRun && !SpokaPilote.Core.Infrastructure.Elevation.IsAdministrator())
            {
                WriteLine("Le déploiement nécessite une console administrateur (ou --dry-run pour simuler).", ConsoleColor.Red);
                return ExitCodes.Error;
            }
            var outcome = await DeploymentRunner.RunAsync(new DeploymentOptions { Source = source, DryRun = dryRun, RemoveUnlisted = removeUnlisted, Context = context }, settings, Steps(), ct);
            return ShowOutcome(a, outcome);
        }

        // Interactif : simulation, liste des changements, confirmation, puis application du même profil.
        var preview = await DeploymentRunner.RunAsync(new DeploymentOptions { Source = source, DryRun = true, RemoveUnlisted = removeUnlisted, Context = context }, settings, Steps(), ct);
        if (preview.Report is null) return ShowOutcome(a, preview);
        var pending = preview.Report.Items.Where(i => i.Status is not (PrinterDeployStatus.UpToDate or PrinterDeployStatus.Skipped)).ToList();
        if (pending.Count == 0) return ShowOutcome(a, preview.AsVerification());
        ShowOutcome(a, preview, writeFiles: false);
        if (!SpokaPilote.Core.Infrastructure.Elevation.IsAdministrator())
        {
            WriteLine("Appliquer ces changements nécessite une console administrateur.", ConsoleColor.Red);
            return ExitCodes.Error;
        }
        if (!ConfirmOrYes(a, $"Appliquer ces {pending.Count} changement(s) ?")) return ExitCodes.Ok;
        var applied = await DeploymentRunner.RunAsync(new DeploymentOptions { Profile = preview.Profile, DryRun = false, RemoveUnlisted = removeUnlisted, Context = context }, settings, Steps(), ct);
        return ShowOutcome(a, applied.WithOrigin(preview.Origin));
    }

    /// <summary>Affiche le résultat d'un déploiement, écrit les rapports demandés et renvoie le code de sortie.</summary>
    private static int ShowOutcome(Args a, DeploymentOutcome outcome, bool writeFiles = true)
    {
        if (outcome.Profile is not null) WriteLine($"Profil    : {outcome.Profile.Name ?? "(sans nom)"} — {outcome.Origin}", ConsoleColor.White);
        foreach (var w in outcome.Validation?.Warnings ?? new()) WriteLine($"  ⚠ {w}", ConsoleColor.Yellow);
        if (outcome.Report is { } report)
        {
            WriteLine($"{report.Applicable} imprimante(s) applicable(s) à ce poste, {report.NotApplicable} non applicable(s)" +
                      (outcome.Profile!.RemoveUnlisted ? " · retrait des imprimantes réseau non listées ACTIVÉ" : ""),
                outcome.Profile.RemoveUnlisted ? ConsoleColor.Yellow : ConsoleColor.Gray);
            PrintItems(report, outcome.DryRun);
        }
        return writeFiles ? Finish(a, outcome) : outcome.ExitCode;
    }

    private static void PrintItems(PrinterDeployReport report, bool dryRun)
    {
        foreach (var w in report.Warnings.Where(w => w.Contains("plusieurs fois", StringComparison.Ordinal))) WriteLine($"  ⚠ {w}", ConsoleColor.Yellow);
        WriteLine($"\nRésultat{(dryRun ? " (SIMULATION, aucun changement)" : "")} :", ConsoleColor.White);
        foreach (var item in report.Items)
        {
            var (symbol, color) = item.Status switch
            {
                PrinterDeployStatus.Created or PrinterDeployStatus.Updated => ("✓", dryRun ? ConsoleColor.Cyan : ConsoleColor.Green),
                PrinterDeployStatus.UpToDate => ("=", ConsoleColor.Gray),
                PrinterDeployStatus.Removed => ("−", ConsoleColor.Yellow),
                PrinterDeployStatus.Skipped => ("·", ConsoleColor.DarkGray),
                _ => ("✗", ConsoleColor.Red),
            };
            WriteLine($"  {symbol} {item.Name} — {item.StatusLabel}{(item.Message.Length > 0 ? " : " + item.Message : "")}", color);
            if (item.Status != PrinterDeployStatus.UpToDate)
                foreach (var c in item.Changes) WriteLine($"      {c}", ConsoleColor.DarkGray);
        }
    }

    /// <summary>Résumé, rapport JSON éventuel et code de sortie.</summary>
    private static int Finish(Args a, DeploymentOutcome outcome)
    {
        var color = outcome.ExitCode switch { ExitCodes.Ok => ConsoleColor.Green, ExitCodes.RebootRequired => ConsoleColor.Yellow, ExitCodes.Partial => ConsoleColor.Yellow, _ => ConsoleColor.Red };
        if (outcome.Validation is { IsValid: false } v)
        {
            WriteLine("Profil invalide, aucun changement effectué :", ConsoleColor.Red);
            foreach (var e in v.Errors) WriteLine($"  ✗ {e}", ConsoleColor.Red);
        }
        else WriteLine($"\n{outcome.Summary}", color);
        if (outcome.RebootRequired) WriteLine("Windows demande un redémarrage (code 3010) : SpokaPrint ne redémarre jamais le poste.", ConsoleColor.Yellow);
        try
        {
            if (a.Value("report") is { } report) WriteLine($"Rapport : {DeploymentRunner.WriteReport(outcome, report)}", ConsoleColor.Gray);
            if (a.Value("report-dir") is { } dir) WriteLine($"Rapport : {DeploymentRunner.WriteReportToFolder(outcome, dir)}", ConsoleColor.Gray);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WriteLine($"Rapport non écrit : {ex.Message}", ConsoleColor.Yellow);
        }
        return outcome.ExitCode;
    }

    private static string DescribeContext(PrinterProfileContext c)
    {
        var ips = string.Join(", ", c.Addresses.Where(x => x.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork));
        return $"{c.ComputerName} ({(ips.Length == 0 ? "aucune adresse IPv4" : ips)})" +
               (c.AdSite is null ? "" : $" · site AD {c.AdSite}") +
               (c.ComputerDistinguishedName is null ? "" : $" · {c.ComputerDistinguishedName}");
    }

    // ------------------------------------------------------------------ profile

    private static async Task<int> ProfileAsync(Args a, CancellationToken ct)
    {
        var sub = a.Positional(0)?.ToLowerInvariant();
        return sub switch
        {
            "export" => ProfileExport(a),
            "from-discovery" => ProfileFromDiscovery(a),
            "validate" or "check" => await ProfileValidateAsync(a, ct),
            "show" => await ProfileShowAsync(a, ct),
            "test" => await ProfileTestAsync(a, ct),
            _ => Usage("profile"),
        };
    }

    private static int ProfileExport(Args a)
    {
        var target = a.Positional(1);
        if (target is null) return Usage("profile");
        var path = Path.GetFullPath(target);
        if (File.Exists(path) && !ConfirmOrYes(a, $"{path} existe déjà. Le remplacer ?")) return ExitCodes.Ok;
        var (profile, skipped) = ProfileBuilder.FromThisPc();
        WriteLine($"Imprimantes exportées ({profile.Printers.Count}) :", ConsoleColor.White);
        foreach (var p in profile.Printers)
            WriteLine($"  ✓ {p.EffectiveName,-35} {(p.IsConnection ? "connexion partagée" : PrinterDeployPlanner.DescribeTarget(p))}" +
                      $"{(p.DriverName is null ? "" : $" · pilote « {p.DriverName} »")}{(p.SetDefault ? " · par défaut" : "")}", ConsoleColor.Green);
        foreach (var (name, reason) in skipped) WriteLine($"  · {name} — ignorée : {reason}", ConsoleColor.DarkGray);
        ProfileBuilder.Save(profile, path);
        WriteLine($"\nProfil enregistré : {path}", ConsoleColor.Cyan);
        if (profile.Printers.Count == 0) WriteLine("Aucune imprimante réseau sur ce poste : le profil est vide.", ConsoleColor.Yellow);
        else WriteLine("Ajoutez des conditions (sous-réseaux, noms de postes, site AD, OU) dans SpokaPrint, puis : spokaprint deploy <profil> --dry-run", ConsoleColor.Gray);
        return ExitCodes.Ok;
    }

    private static int ProfileFromDiscovery(Args a)
    {
        var input = a.Positional(1);
        var output = a.Positional(2);
        if (input is null || output is null) return Usage("profile");
        var discovery = DiscoveryResult.Parse(File.ReadAllText(Path.GetFullPath(input)));
        var path = Path.GetFullPath(output);
        PrinterProfile profile;
        if (File.Exists(path))
        {
            if (!ConfirmOrYes(a, $"{path} existe : y ajouter ces imprimantes ?")) return ExitCodes.Ok;
            profile = ProfileBuilder.Load(path);
        }
        else profile = new PrinterProfile { Name = $"Imprimantes découvertes depuis {discovery.ComputerName}" };
        var (added, skipped) = ProfileBuilder.AddDiscovered(profile, discovery.Printers, a.Value("group"), preferHostName: a.Flag("dns"));
        foreach (var s in skipped) WriteLine($"  · {s}", ConsoleColor.DarkGray);
        ProfileBuilder.Save(profile, path);
        WriteLine($"{added} imprimante(s) ajoutée(s){(a.Value("group") is { } g ? $" au groupe « {g} »" : "")} : {path}", ConsoleColor.Green);
        return ExitCodes.Ok;
    }

    private static async Task<(PrinterProfile? Profile, string Origin)> LoadProfileArgAsync(Args a, CancellationToken ct)
    {
        var source = a.Positional(1);
        if (source is null) throw new ArgumentException("Indiquez le profil (fichier, partage ou URL HTTPS).");
        return await PrinterProfileSource.LoadAsync(DeploymentRunner.NormalizeSource(source), LoadSettings(a), ct);
    }

    private static async Task<int> ProfileValidateAsync(Args a, CancellationToken ct)
    {
        var (profile, origin) = await LoadProfileArgAsync(a, ct);
        if (profile is null) { WriteLine($"Aucun profil publié ({origin}).", ConsoleColor.Yellow); return ExitCodes.Ok; }
        var v = profile.Validate();
        WriteLine($"Profil « {profile.Name ?? "(sans nom)"} » (version {profile.Version}) — {origin}", ConsoleColor.White);
        WriteLine($"  {profile.AllEntries().Count()} imprimante(s), {profile.Groups.Count} groupe(s){(profile.RemoveUnlisted ? ", retrait des non listées activé" : "")}", ConsoleColor.Gray);
        foreach (var e in v.Errors) WriteLine($"  ✗ {e}", ConsoleColor.Red);
        foreach (var w in v.Warnings) WriteLine($"  ⚠ {w}", ConsoleColor.Yellow);
        WriteLine(v.IsValid ? "✓ Profil valide." : "✗ Profil invalide : il ne serait jamais appliqué.", v.IsValid ? ConsoleColor.Green : ConsoleColor.Red);
        return v.IsValid ? ExitCodes.Ok : ExitCodes.Error;
    }

    private static async Task<int> ProfileShowAsync(Args a, CancellationToken ct)
    {
        var (profile, origin) = await LoadProfileArgAsync(a, ct);
        if (profile is null) { WriteLine($"Aucun profil publié ({origin}).", ConsoleColor.Yellow); return ExitCodes.Ok; }
        WriteLine($"Profil « {profile.Name ?? "(sans nom)"} » (version {profile.Version}) — {origin}", ConsoleColor.White);
        void Show(string title, PrinterProfileCondition? when, IEnumerable<PrinterProfileEntry> entries)
        {
            WriteLine($"\n{title} — {ProfileBuilder.Describe(when)}", ConsoleColor.Cyan);
            foreach (var e in entries)
                WriteLine($"  • {e.EffectiveName,-32} {(e.IsConnection ? "connexion partagée" : PrinterDeployPlanner.DescribeTarget(e))}" +
                          (e.Model is null ? "" : $" · {e.Model}") + (e.DriverName is null ? "" : $" · pilote « {e.DriverName} »") +
                          (e.SetDefault ? " · par défaut" : "") + (e.When is null ? "" : $" · si {ProfileBuilder.Describe(e.When)}"), ConsoleColor.Gray);
        }
        Show("Imprimantes communes", null, profile.Printers);
        foreach (var g in profile.Groups) Show($"Groupe « {g.Name} »", g.When, g.Printers ?? new());
        return ExitCodes.Ok;
    }

    private static async Task<int> ProfileTestAsync(Args a, CancellationToken ct)
    {
        var (profile, origin) = await LoadProfileArgAsync(a, ct);
        if (profile is null) { WriteLine($"Aucun profil publié ({origin}).", ConsoleColor.Yellow); return ExitCodes.Ok; }
        var current = PrinterProfileContext.Current();
        var simulated = a.Value("computer") is not null || a.Value("ip") is not null || a.Value("site") is not null || a.Value("ou") is not null;
        var context = !simulated ? current : new PrinterProfileContext
        {
            ComputerName = a.Value("computer") ?? current.ComputerName,
            Addresses = a.Value("ip") is { } ips
                ? ips.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(s => IPAddress.TryParse(s, out var ip) ? ip : throw new ArgumentException($"--ip : adresse « {s} » invalide.")).ToList()
                : current.Addresses,
            AdSite = a.Value("site") ?? current.AdSite,
            ComputerDistinguishedName = a.Value("ou") ?? current.ComputerDistinguishedName,
        };
        var v = profile.Validate();
        foreach (var e in v.Errors) WriteLine($"  ✗ {e}", ConsoleColor.Red);
        WriteLine($"Profil « {profile.Name ?? "(sans nom)"} » — {origin}", ConsoleColor.White);
        WriteLine($"Poste {(simulated ? "simulé" : "")} : {DescribeContext(context)}", ConsoleColor.White);
        var applicable = profile.ApplicableEntries(context);
        WriteLine($"\n{applicable.Count} imprimante(s) sur {profile.AllEntries().Count()} s'appliqueraient :", ConsoleColor.White);
        foreach (var e in applicable)
            WriteLine($"  ✓ {e.EffectiveName,-32} {(e.IsConnection ? "connexion partagée" : PrinterDeployPlanner.DescribeTarget(e))}{(e.SetDefault ? " · par défaut" : "")}", ConsoleColor.Green);
        foreach (var (e, g) in profile.AllEntries().Where(x => !applicable.Contains(x.Entry)))
        {
            var reasons = new List<string>();
            if (g?.When is not null) reasons.Add($"groupe « {g.Name} » : {ProfileBuilder.Describe(g.When)}");
            if (e.When is not null) reasons.Add($"imprimante : {ProfileBuilder.Describe(e.When)}");
            WriteLine($"  · {e.EffectiveName,-32} non applicable ({string.Join(" ; ", reasons)})", ConsoleColor.DarkGray);
        }
        if (profile.RemoveUnlisted) WriteLine("⚠ removeUnlisted : les autres imprimantes réseau de ce poste seraient retirées.", ConsoleColor.Yellow);
        return v.IsValid ? ExitCodes.Ok : ExitCodes.Error;
    }

    // ------------------------------------------------------------------ report

    private static int Report(Args a)
    {
        var folder = a.Positional(0);
        if (folder is null) return Usage("report");
        var (lines, unreadable) = FleetReport.Read(Path.GetFullPath(folder));
        WriteLine($"{lines.Count} poste(s) — {lines.Count(l => l.ExitCode is ExitCodes.Ok or ExitCodes.RebootRequired)} conforme(s), " +
                  $"{lines.Count(l => l.ExitCode == ExitCodes.Partial)} en échec partiel, {lines.Count(l => l.ExitCode == ExitCodes.Error)} en erreur", ConsoleColor.White);
        foreach (var l in lines.Where(l => l.ExitCode is ExitCodes.Error or ExitCodes.Partial))
            WriteLine($"  ✗ {l.Computer,-20} {l.Date:dd/MM HH:mm}  {l.Summary}{(l.Failures.Length > 0 ? " — " + l.Failures : "")}", ConsoleColor.Red);
        foreach (var u in unreadable) WriteLine($"  · {u} : rapport illisible", ConsoleColor.DarkGray);
        if (a.Value("csv") is { } csv)
        {
            FleetReport.WriteCsv(csv, lines, PrintSettings.Load().Delimiter);
            WriteLine($"Export CSV : {Path.GetFullPath(csv)}", ConsoleColor.Gray);
        }
        return ExitCodes.Ok;
    }
}
