using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Printers;

namespace SpokaPrint.Engine.Discovery;

/// <summary>Imprimante trouvée sur le réseau : identification (SNMP, IPP, page web) et état lu en SNMP.</summary>
public sealed class NetworkPrinter
{
    public required string Address { get; init; }
    public string? HostName { get; init; }
    public string? Manufacturer { get; init; }
    public string? Model { get; init; }
    public string? SerialNumber { get; init; }
    public string? MacAddress { get; init; }
    public string? Location { get; init; }
    public string? Description { get; init; }
    public string? DeviceId1284 { get; init; }
    public List<int> OpenPorts { get; init; } = new();
    public string? IppUrl { get; init; }
    public List<string> IdentifiedBy { get; init; } = new();
    /// <summary>Nom de la file d'impression de ce poste qui pointe déjà vers cette imprimante.</summary>
    public string? InstalledAs { get; init; }
    public long? PageCount { get; init; }
    public string? State { get; init; }
    public List<string> Alerts { get; init; } = new();
    public List<SupplyLevel> Supplies { get; init; } = new();

    [JsonIgnore] public string DisplayName => !string.IsNullOrWhiteSpace(Model)
        ? (Manufacturer is not null && !Model.StartsWith(Manufacturer, StringComparison.OrdinalIgnoreCase) ? $"{Manufacturer} {Model}" : Model)
        : Description ?? $"Imprimante {Address}";
    [JsonIgnore] public string Protocols => string.Join(", ", OpenPorts.Select(p => p switch { 9100 => "RAW 9100", 631 => "IPP", 515 => "LPR", _ => p.ToString() }));
    [JsonIgnore] public string SuppliesSummary => string.Join(" · ", Supplies.Where(s => !s.IsReceptacle || s.Percent is <= 20).Select(s => s.Label));
    [JsonIgnore] public int? LowestSupplyPercent => Supplies.Where(s => !s.IsReceptacle && s.Percent is not null).Select(s => s.Percent).Min();
    [JsonIgnore] public bool IsInstalled => InstalledAs is not null;
    [JsonIgnore] public bool SupportsIpp => OpenPorts.Contains(631) || IppUrl is not null;

    public static NetworkPrinter From(DiscoveredPrinter p, PrinterStatusSnapshot? status) => new()
    {
        Address = p.Address,
        HostName = p.HostName,
        Manufacturer = p.Manufacturer,
        Model = p.Model,
        SerialNumber = p.SerialNumber,
        Location = p.Location,
        Description = p.Description,
        DeviceId1284 = p.DeviceId1284,
        OpenPorts = p.OpenPorts.ToList(),
        IppUrl = p.IppUri?.ToString(),
        IdentifiedBy = p.IdentifiedBy.ToList(),
        InstalledAs = p.InstalledAs,
        MacAddress = status?.MacAddress,
        PageCount = status?.PageCount,
        State = status?.State,
        Alerts = status?.Alerts.ToList() ?? new(),
        Supplies = status?.Supplies.ToList() ?? new(),
    };

    /// <summary>Retour au modèle du moteur (choix du pilote, installation).</summary>
    public DiscoveredPrinter ToDiscovered()
    {
        var d = new DiscoveredPrinter
        {
            Address = Address, HostName = HostName, Manufacturer = Manufacturer, Model = Model, SerialNumber = SerialNumber,
            Location = Location, Description = Description, DeviceId1284 = DeviceId1284, InstalledAs = InstalledAs,
            IppUri = IppUrl is not null && Uri.TryCreate(IppUrl, UriKind.Absolute, out var u) ? u : null,
        };
        d.OpenPorts.AddRange(OpenPorts);
        d.IdentifiedBy.AddRange(IdentifiedBy);
        return d;
    }
}

/// <summary>Résultat d'une découverte (enregistré pour l'accueil et pour construire un profil).</summary>
public sealed class DiscoveryResult
{
    public DateTime StartedAt { get; init; } = DateTime.Now;
    public TimeSpan Duration { get; init; }
    public string ComputerName { get; init; } = Environment.MachineName;
    public List<string> Ranges { get; init; } = new();
    public int AddressesScanned { get; init; }
    public List<NetworkPrinter> Printers { get; init; } = new();

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static DiscoveryResult Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<DiscoveryResult>(json, JsonOptions) ?? throw new FormatException("Fichier de découverte vide.");
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Fichier de découverte illisible : {ex.Message}", ex);
        }
    }

    /// <summary>Dernière découverte réalisée sur ce poste (%ProgramData%\SpokaPrint\Reports\last-discovery.json).</summary>
    public static string LastFile => Path.Combine(AppPaths.Reports, "last-discovery.json");

    public static DiscoveryResult? LoadLast()
    {
        try { return File.Exists(LastFile) ? Parse(File.ReadAllText(LastFile)) : null; }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void SaveAsLast()
    {
        try { File.WriteAllText(LastFile, ToJson()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Debug($"Découverte non mémorisée : {ex.Message}"); }
    }
}

/// <summary>
/// Découverte en lecture seule : ports d'impression (9100, 631, 515), identification SNMP/IPP, puis état SNMP des
/// imprimantes identifiées (compteur, consommables, MAC). Aucune donnée n'est envoyée aux imprimantes hors requêtes de lecture.
/// </summary>
public static class NetworkScanner
{
    public static async Task<DiscoveryResult> ScanAsync(ScanPlan plan, PrintSettings settings, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var watch = Stopwatch.StartNew();
        var started = DateTime.Now;
        var options = settings.ToDiscoveryOptions();
        Log.Info($"Découverte : {plan.Count} adresse(s) ({string.Join(", ", plan.Ranges)}), {options.MaxParallelism} en parallèle.");
        var found = plan.Count == 0
            ? new List<DiscoveredPrinter>()
            : await PrinterDiscovery.DiscoverAsync(plan.Addresses, options, progress, ct).ConfigureAwait(false);

        var statuses = new Dictionary<string, PrinterStatusSnapshot?>();
        if (settings.ReadStatusDuringDiscovery)
        {
            var snmp = found.Where(p => p.IdentifiedBy.Contains("SNMP")).ToList();
            if (snmp.Count > 0) progress?.Report($"Lecture des compteurs et consommables ({snmp.Count} imprimante(s))...");
            await Parallel.ForEachAsync(snmp, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (p, token) =>
            {
                PrinterStatusSnapshot? status = null;
                try { status = await PrinterStatusReader.ReadAsync(IPAddress.Parse(p.Address), options.SnmpCommunity, token).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.Debug($"État SNMP de {p.Address} illisible : {ex.Message}"); }
                lock (statuses) statuses[p.Address] = status;
            }).ConfigureAwait(false);
        }

        var result = new DiscoveryResult
        {
            StartedAt = started,
            Duration = watch.Elapsed,
            Ranges = plan.Ranges.ToList(),
            AddressesScanned = plan.Count,
            Printers = found.Select(p => NetworkPrinter.From(p, statuses.GetValueOrDefault(p.Address))).ToList(),
        };
        Log.Info($"Découverte terminée en {watch.Elapsed.TotalSeconds:0} s : {result.Printers.Count} imprimante(s).");
        return result;
    }
}
