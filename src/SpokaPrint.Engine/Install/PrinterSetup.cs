using System.Net;
using System.Net.Sockets;
using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Printers;
using SpokaPrint.Engine.Discovery;

namespace SpokaPrint.Engine.Install;

/// <summary>Type de file d'impression à créer.</summary>
public enum ConnectionMode
{
    /// <summary>Meilleur pilote vérifié trouvé ; port TCP/IP (RAW 9100, ou LPR), ou IPP si c'est le seul pilote disponible.</summary>
    Auto,
    /// <summary>Port TCP/IP standard avec le pilote exact ou universel du constructeur.</summary>
    TcpIp,
    /// <summary>File IPP avec le pilote de classe IPP de Windows (aucun téléchargement).</summary>
    Ipp,
}

public sealed class InstallRequest
{
    /// <summary>Adresse IP ou nom DNS de l'imprimante (un nom DNS est conservé dans le port : il survit aux changements d'IP).</summary>
    public required string Target { get; init; }
    public string? Name { get; init; }
    public string? Location { get; init; }
    /// <summary>Pilote imposé (nom Windows exact) ; null = choix automatique.</summary>
    public string? DriverName { get; init; }
    public ConnectionMode Mode { get; init; } = ConnectionMode.Auto;
    public bool SetDefault { get; init; }
    public bool Shared { get; init; }
    public bool PrintTestPage { get; init; }
}

/// <summary>Ce qui sera fait : imprimante identifiée, pilotes possibles, pilote retenu, nom de la file.</summary>
public sealed class InstallPlan
{
    public required InstallRequest Request { get; init; }
    public DiscoveredPrinter? Printer { get; init; }
    public List<PrinterDriverOption> Options { get; init; } = new();
    public PrinterDriverOption? Driver { get; set; }
    public string Name { get; set; } = "";
    public string? Error { get; init; }
    public List<string> Notes { get; } = new();

    public bool IsValid => Error is null && Printer is not null && Driver is not null && PrinterProfileRules.IsValidPrinterName(Name);

    public string ConnectionLabel => Driver?.Kind == PrinterDriverOptionKind.IppClass
        ? $"IPP ({Driver.Url ?? $"http://{Printer?.Address}:631/ipp/print"})"
        : Printer is null ? "" : Printer.OpenPorts.Contains(9100) || !Printer.OpenPorts.Contains(515)
            ? $"TCP/IP RAW 9100 ({Printer.Address})"
            : $"TCP/IP LPR ({Printer.Address}, file lp)";
}

/// <summary>
/// Installation d'une imprimante sur ce poste depuis son adresse : identification (SNMP, IPP), choix du pilote vérifié
/// par le moteur (pilote présent, dépôt interne, Microsoft Update Catalog WHQL, universel du constructeur, pilote IPP de
/// Windows), création du port et de la file, réglages, page de test.
/// </summary>
public static class PrinterSetup
{
    /// <summary>Prépare l'installation sans rien modifier (utilisable sans droits administrateur).</summary>
    public static async Task<InstallPlan> PlanAsync(InstallRequest request, Settings settings, PrintSettings printSettings,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var target = request.Target.Trim();
        if (!PrinterProfileRules.IsValidHost(target))
            return new InstallPlan { Request = request, Error = $"Adresse « {target} » invalide (adresse IP ou nom DNS attendu)." };
        if (request.Name is { Length: > 0 } n && !PrinterProfileRules.IsValidPrinterName(n))
            return new InstallPlan { Request = request, Error = $"Nom « {n} » invalide (220 caractères maximum, ni « \\ » ni « , »)." };

        IPAddress? ip;
        if (IPAddress.TryParse(target, out var parsed)) ip = parsed;
        else
        {
            progress?.Report($"Résolution de {target}...");
            try { ip = (await Dns.GetHostAddressesAsync(target, ct).ConfigureAwait(false)).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork); }
            catch (SocketException) { ip = null; }
            if (ip is null) return new InstallPlan { Request = request, Error = $"Nom « {target} » introuvable dans le DNS." };
        }

        progress?.Report($"Identification de l'imprimante {target}...");
        var found = (await PrinterDiscovery.DiscoverAsync(new[] { ip }, printSettings.ToDiscoveryOptions() with { MaxParallelism = 1 }, ct: ct).ConfigureAwait(false)).FirstOrDefault();
        if (found is null)
            return new InstallPlan { Request = request, Error = $"Aucune imprimante ne répond sur {target} (ports 9100, 631 et 515 fermés ou filtrés)." };

        var printer = found;
        if (!IPAddress.TryParse(target, out _))
        {
            // Nom DNS saisi : il est conservé dans le port et dans l'URL IPP (l'imprimante peut changer d'adresse IP).
            printer = new DiscoveredPrinter
            {
                Address = target, HostName = found.HostName, Manufacturer = found.Manufacturer, Model = found.Model,
                SerialNumber = found.SerialNumber, Location = found.Location, Description = found.Description,
                DeviceId1284 = found.DeviceId1284, InstalledAs = found.InstalledAs,
                IppUri = found.IppUri is null ? null : new UriBuilder(found.IppUri) { Host = target }.Uri,
            };
            printer.OpenPorts.AddRange(found.OpenPorts);
            printer.IdentifiedBy.AddRange(found.IdentifiedBy);
        }

        return await PlanForAsync(printer, request, settings, progress, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Prépare l'installation d'une imprimante déjà identifiée (par la recherche sur le réseau) : choix du pilote
    /// vérifié sans nouvelle interrogation de l'imprimante. Aucune modification du poste.
    /// </summary>
    public static async Task<InstallPlan> PlanForAsync(DiscoveredPrinter printer, InstallRequest request, Settings settings,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (request.Name is { Length: > 0 } n && !PrinterProfileRules.IsValidPrinterName(n))
            return new InstallPlan { Request = request, Error = $"Nom « {n} » invalide (220 caractères maximum, ni « \\ » ni « , »)." };
        progress?.Report($"Recherche du pilote pour {printer.DisplayName}...");
        await PrinterVendorCatalog.LoadOrganizationCatalogAsync(settings, ct).ConfigureAwait(false);
        var options = await PrinterDriverResolver.ResolveAsync(printer, settings, ct).ConfigureAwait(false);
        var plan = new InstallPlan
        {
            Request = request,
            Printer = printer,
            Options = options,
            Name = string.IsNullOrWhiteSpace(request.Name) ? PrinterInstaller.DefaultName(printer) : request.Name.Trim(),
        };
        plan.Driver = Choose(options, request, printer, plan.Notes);
        if (printer.InstalledAs is not null) plan.Notes.Add($"Déjà installée sur ce poste sous « {printer.InstalledAs} ».");
        if (PrinterInventory.Read().Find(plan.Name) is { } existing)
            plan.Notes.Add($"Une file « {existing.Name} » existe déjà : elle sera reconfigurée (pilote et port).");
        return plan;
    }

    /// <summary>Choix du pilote selon le mode demandé (logique pure, testée).</summary>
    public static PrinterDriverOption? Choose(IReadOnlyList<PrinterDriverOption> options, InstallRequest request, DiscoveredPrinter printer, List<string>? notes = null)
    {
        var usable = options.Where(o => o.Kind != PrinterDriverOptionKind.VendorPage).ToList();
        if (request.Mode == ConnectionMode.Ipp)
        {
            var ipp = usable.FirstOrDefault(o => o.Kind == PrinterDriverOptionKind.IppClass);
            if (ipp is null) notes?.Add("L'imprimante ne répond pas en IPP (port 631) : file IPP impossible.");
            return ipp;
        }
        if (!string.IsNullOrWhiteSpace(request.DriverName))
        {
            var wanted = request.DriverName.Trim();
            var match = usable.FirstOrDefault(o => string.Equals(o.DriverName, wanted, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
            notes?.Add($"Pilote « {wanted} » non trouvé parmi les pilotes vérifiés : il sera pris dans le magasin de pilotes de Windows s'il y figure.");
            return new PrinterDriverOption { Kind = PrinterDriverOptionKind.Installed, DriverName = wanted, Label = wanted, Score = 1 };
        }
        var choice = request.Mode == ConnectionMode.TcpIp
            ? usable.FirstOrDefault(o => o.Kind != PrinterDriverOptionKind.IppClass)
            : usable.FirstOrDefault();
        if (choice is null)
        {
            var vendor = options.FirstOrDefault(o => o.Kind == PrinterDriverOptionKind.VendorPage);
            notes?.Add(vendor is not null
                ? $"Aucun pilote officiel téléchargeable automatiquement : {vendor.Url} (puis ajoutez-le au dépôt de pilotes)."
                : $"Aucun pilote trouvé pour « {printer.Model ?? printer.Address} ».");
        }
        return choice;
    }

    /// <summary>Télécharge et contrôle le paquet de pilote (signature, modèle) sans rien installer.</summary>
    public static async Task<(bool Ok, string Message)> VerifyAsync(InstallPlan plan, Settings settings, IProgress<string>? progress, CancellationToken ct)
    {
        if (plan.Driver is not { Kind: PrinterDriverOptionKind.MicrosoftCatalog or PrinterDriverOptionKind.LocalRepository } option || plan.Printer is null)
            return (true, plan.Driver is null ? "Aucun pilote à vérifier." : $"« {plan.Driver.Label} » : aucun téléchargement nécessaire.");
        var (inf, name, error) = await new PrinterInstaller(settings).PrepareInfAsync(option, plan.Printer, progress, ct).ConfigureAwait(false);
        return inf is not null
            ? (true, $"Pilote « {name} » vérifié (paquet signé, modèle correspondant) : {Path.GetFileName(inf)}.")
            : (false, error ?? "Paquet de pilote inutilisable.");
    }

    /// <summary>Installe selon le plan (droits administrateur requis), puis imprime la page de test si demandé.</summary>
    public static async Task<PrinterInstallResult> InstallAsync(InstallPlan plan, Settings settings, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (!plan.IsValid) return new PrinterInstallResult(false, plan.Error ?? "Installation impossible : imprimante, pilote ou nom manquant.");
        if (!Elevation.IsAdministrator()) return new PrinterInstallResult(false, "L'ajout d'une imprimante nécessite les droits administrateur.");
        var request = plan.Request;
        var result = await new PrinterInstaller(settings).InstallAsync(new PrinterInstallRequest
        {
            Printer = plan.Printer!,
            Driver = plan.Driver!,
            PrinterName = plan.Name,
            Location = request.Location ?? plan.Printer!.Location,
            SetAsDefault = request.SetDefault,
            Shared = request.Shared,
        }, progress, ct).ConfigureAwait(false);
        if (!result.Success || !request.PrintTestPage) return result;

        progress?.Report("Impression de la page de test...");
        var (ok, message) = await PrintTestPageAsync(result.PrinterName ?? plan.Name, ct).ConfigureAwait(false);
        return result with { Message = result.Message + " " + message, Success = result.Success && ok };
    }

    /// <summary>
    /// Nom proposé pour une nouvelle imprimante : modèle et emplacement (« KYOCERA TASKalfa 3253ci (Paris RDC) »),
    /// sinon le nom par défaut du moteur (modèle et adresse). Logique pure, testée.
    /// </summary>
    public static string SuggestName(DiscoveredPrinter printer)
    {
        if (printer.InstalledAs is { Length: > 0 } installed) return installed;
        var location = string.Join(" ", (printer.Location ?? "").Replace(',', ' ').Replace('\\', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var name = location.Length > 0 ? $"{printer.DisplayName} ({location})" : PrinterInstaller.DefaultName(printer);
        if (name.Length > 120) name = name[..120].TrimEnd();
        return PrinterProfileRules.IsValidPrinterName(name) ? name : PrinterInstaller.DefaultName(printer);
    }

    /// <summary>
    /// Définit l'imprimante par défaut de l'utilisateur qui exécute SpokaPrint (Win32_Printer.SetDefaultPrinter).
    /// Réglage propre à l'utilisateur : aucun droit administrateur nécessaire.
    /// </summary>
    public static async Task<(bool Ok, string Message)> SetDefaultAsync(string printerName, CancellationToken ct)
    {
        var q = ProcessRunner.PsQuote(printerName);
        var script = $"$p = Get-CimInstance -ClassName Win32_Printer | Where-Object Name -eq {q}; " +
                     "if (-not $p) { 'ABSENT'; exit 0 }; $r = Invoke-CimMethod -InputObject $p -MethodName SetDefaultPrinter; [int]$r.ReturnValue";
        var r = await ProcessRunner.RunPowerShellAsync(script, TimeSpan.FromMinutes(1), ct).ConfigureAwait(false);
        var output = r.StdOut.Trim();
        if (output.Contains("ABSENT")) return (false, $"Imprimante « {printerName} » introuvable.");
        return r.ExitCode == 0 && output.EndsWith('0')
            ? (true, $"« {printerName} » est maintenant l'imprimante par défaut.")
            : (false, $"Windows a refusé de changer l'imprimante par défaut ({(output.Length > 0 ? output : r.StdErr.Trim())}).");
    }

    /// <summary>Envoie la page de test Windows (Win32_Printer.PrintTestPage).</summary>
    public static async Task<(bool Ok, string Message)> PrintTestPageAsync(string printerName, CancellationToken ct)
    {
        var q = ProcessRunner.PsQuote(printerName);
        var script = $"$p = Get-CimInstance -ClassName Win32_Printer | Where-Object Name -eq {q}; " +
                     "if (-not $p) { 'ABSENT'; exit 0 }; $r = Invoke-CimMethod -InputObject $p -MethodName PrintTestPage; [int]$r.ReturnValue";
        var r = await ProcessRunner.RunPowerShellAsync(script, TimeSpan.FromMinutes(1), ct).ConfigureAwait(false);
        var output = r.StdOut.Trim();
        if (output.Contains("ABSENT")) return (false, $"Page de test impossible : « {printerName} » introuvable.");
        return r.ExitCode == 0 && output.EndsWith('0')
            ? (true, "Page de test envoyée.")
            : (false, $"Page de test refusée par le spouleur ({(output.Length > 0 ? output : r.StdErr.Trim())}).");
    }
}
