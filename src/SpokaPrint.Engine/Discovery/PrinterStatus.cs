using System.Globalization;
using System.Net;
using SpokaPilote.Core.Printers;

namespace SpokaPrint.Engine.Discovery;

public enum SupplyKind { Toner, Ink, Drum, WasteToner, WasteInk, Fuser, Developer, Staples, Other }

/// <summary>Consommable (Printer-MIB, prtMarkerSuppliesTable).</summary>
public sealed record SupplyLevel
{
    public required string Description { get; init; }
    public SupplyKind Kind { get; init; } = SupplyKind.Other;
    /// <summary>Réceptacle (récupérateur de toner usagé...) : le niveau indique la place restante.</summary>
    public bool IsReceptacle { get; init; }
    /// <summary>Pourcentage restant (0-100), null si l'imprimante ne le communique pas.</summary>
    public int? Percent { get; init; }
    /// <summary>Niveau non chiffré : « reste du consommable » (valeur -3 de la MIB).</summary>
    public bool SomeRemaining { get; init; }

    /// <summary>« Toner noir 40 % », « Récupérateur 80 % libre », « Tambour : OK ».</summary>
    public string Label => Percent is { } p
        ? $"{Description} {p} %{(IsReceptacle ? " libre" : "")}"
        : SomeRemaining ? $"{Description} : OK" : $"{Description} : ?";

    /// <summary>Niveau bas (≤ 10 %) d'un consommable (pas d'un réceptacle).</summary>
    public bool IsLow => !IsReceptacle && Percent is <= 10;
}

/// <summary>État d'une imprimante lu en SNMP (lecture seule).</summary>
public sealed record PrinterStatusSnapshot
{
    public long? PageCount { get; init; }
    public string? MacAddress { get; init; }
    /// <summary>« prête », « en impression », « préchauffage »... ; null si inconnu.</summary>
    public string? State { get; init; }
    public IReadOnlyList<string> Alerts { get; init; } = Array.Empty<string>();
    public IReadOnlyList<SupplyLevel> Supplies { get; init; } = Array.Empty<SupplyLevel>();

    public string SuppliesSummary => Supplies.Count == 0 ? "" : string.Join(" · ", Supplies.Where(s => !s.IsReceptacle || s.Percent is <= 20).Select(s => s.Label));
    public int? LowestPercent => Supplies.Where(s => !s.IsReceptacle && s.Percent is not null).Select(s => s.Percent).Min();
}

/// <summary>
/// Lecture de l'état (compteur de pages, consommables, adresse MAC, alertes) par SNMP v2c, en lecture seule.
/// La logique d'interprétation (<see cref="Interpret"/>) est pure et testée.
/// </summary>
public static class PrinterStatusReader
{
    private static readonly string[] SupplyColumns =
    {
        SnmpClient.PrtMarkerSuppliesDescription, SnmpClient.PrtMarkerSuppliesMaxCapacity, SnmpClient.PrtMarkerSuppliesLevel,
        SnmpClient.PrtMarkerSuppliesType, SnmpClient.PrtMarkerSuppliesClass,
    };

    public static async Task<PrinterStatusSnapshot?> ReadAsync(IPAddress address, string community, CancellationToken ct)
    {
        var scalars = await SnmpClient.GetRawAsync(address, new[] { SnmpClient.PrtMarkerLifeCount, SnmpClient.HrPrinterStatus, SnmpClient.HrPrinterDetectedErrorState },
            community, 1500, ct).ConfigureAwait(false);
        if (scalars.Count == 0) return null; // SNMP muet (communauté refusée, filtré)
        var supplies = await SnmpClient.WalkAsync(address, SupplyColumns, community, maxRows: 32, timeoutMs: 1500, ct).ConfigureAwait(false);
        var macs = await SnmpClient.WalkAsync(address, new[] { SnmpClient.IfPhysAddress }, community, maxRows: 16, timeoutMs: 1500, ct).ConfigureAwait(false);
        return Interpret(scalars, supplies, macs);
    }

    /// <summary>Interprète les valeurs SNMP lues (logique pure).</summary>
    public static PrinterStatusSnapshot Interpret(IEnumerable<SnmpVarBind> scalars, IEnumerable<SnmpVarBind> supplies, IEnumerable<SnmpVarBind> macs)
    {
        var byOid = scalars.Where(v => !v.IsMissing).GroupBy(v => v.Oid).ToDictionary(g => g.Key, g => g.First());
        long? pages = byOid.TryGetValue(SnmpClient.PrtMarkerLifeCount, out var lc) && lc.Integer is >= 0 ? lc.Integer : null;
        string? state = byOid.TryGetValue(SnmpClient.HrPrinterStatus, out var st) ? StateLabel(st.Integer) : null;
        var alerts = byOid.TryGetValue(SnmpClient.HrPrinterDetectedErrorState, out var es) ? Alerts(es.Raw) : new List<string>();

        return new PrinterStatusSnapshot
        {
            PageCount = pages,
            State = state,
            Alerts = alerts,
            Supplies = ParseSupplies(supplies),
            MacAddress = macs.Where(m => !m.IsMissing).Select(m => m.MacAddress).FirstOrDefault(m => m is not null),
        };
    }

    internal static string? StateLabel(long? code) => code switch
    {
        3 => "prête",
        4 => "en impression",
        5 => "préchauffage",
        1 => "autre",
        _ => null,
    };

    private static readonly string[] AlertLabels =
    {
        "papier bientôt épuisé", "plus de papier", "toner bas", "plus de toner", "capot ouvert", "bourrage papier",
        "hors ligne", "intervention requise", "bac d'alimentation absent", "bac de sortie absent", "consommable absent",
        "bac de sortie presque plein", "bac de sortie plein", "bac d'alimentation vide", "maintenance préventive en retard",
    };

    /// <summary>hrPrinterDetectedErrorState : bit 0 = bit de poids fort du premier octet (RFC 2790 / 3805).</summary>
    internal static List<string> Alerts(byte[] raw)
    {
        var list = new List<string>();
        for (var bit = 0; bit < AlertLabels.Length && bit / 8 < raw.Length; bit++)
            if ((raw[bit / 8] & (0x80 >> (bit % 8))) != 0) list.Add(AlertLabels[bit]);
        return list;
    }

    /// <summary>Lignes de prtMarkerSuppliesTable (index « hrDeviceIndex.supplyIndex »), dans l'ordre des index.</summary>
    internal static List<SupplyLevel> ParseSupplies(IEnumerable<SnmpVarBind> values)
    {
        var rows = new SortedDictionary<string, Dictionary<string, SnmpVarBind>>(Comparer<string>.Create(CompareIndex));
        foreach (var v in values.Where(v => !v.IsMissing))
        {
            foreach (var column in SupplyColumns)
            {
                if (!v.Oid.StartsWith(column + ".", StringComparison.Ordinal)) continue;
                var index = v.Oid[(column.Length + 1)..];
                if (!rows.TryGetValue(index, out var row)) rows[index] = row = new Dictionary<string, SnmpVarBind>();
                row[column] = v;
                break;
            }
        }

        var result = new List<SupplyLevel>();
        foreach (var row in rows.Values)
        {
            var description = row.GetValueOrDefault(SnmpClient.PrtMarkerSuppliesDescription)?.Text?.Trim();
            var max = row.GetValueOrDefault(SnmpClient.PrtMarkerSuppliesMaxCapacity)?.Integer;
            var level = row.GetValueOrDefault(SnmpClient.PrtMarkerSuppliesLevel)?.Integer;
            var type = row.GetValueOrDefault(SnmpClient.PrtMarkerSuppliesType)?.Integer;
            var cls = row.GetValueOrDefault(SnmpClient.PrtMarkerSuppliesClass)?.Integer;
            if (string.IsNullOrWhiteSpace(description) && level is null) continue;

            var kind = KindOf(type, description);
            int? percent = max is > 0 && level is >= 0 ? (int)Math.Clamp(Math.Round(level.Value * 100.0 / max.Value), 0, 100) : null;
            // Certains modèles annoncent une capacité de 100 et un niveau déjà en pourcentage : même calcul.
            result.Add(new SupplyLevel
            {
                Description = Tidy(description) ?? DefaultName(kind),
                Kind = kind,
                IsReceptacle = cls == 4 || kind is SupplyKind.WasteToner or SupplyKind.WasteInk,
                Percent = percent,
                SomeRemaining = percent is null && level == -3,
            });
        }
        return result;
    }

    internal static SupplyKind KindOf(long? type, string? description) => type switch
    {
        3 => SupplyKind.Toner,
        4 => SupplyKind.WasteToner,
        5 or 6 => SupplyKind.Ink,
        7 => SupplyKind.WasteInk,
        9 => SupplyKind.Drum,
        10 => SupplyKind.Developer,
        15 => SupplyKind.Fuser,
        16 or 17 or 18 => SupplyKind.Staples,
        _ => description?.ToLowerInvariant() switch
        {
            { } d when d.Contains("waste") || d.Contains("usagé") || d.Contains("récup") => SupplyKind.WasteToner,
            { } d when d.Contains("toner") => SupplyKind.Toner,
            { } d when d.Contains("drum") || d.Contains("tambour") || d.Contains("opc") => SupplyKind.Drum,
            { } d when d.Contains("ink") || d.Contains("encre") => SupplyKind.Ink,
            { } d when d.Contains("fuser") || d.Contains("four") => SupplyKind.Fuser,
            _ => SupplyKind.Other,
        },
    };

    private static string DefaultName(SupplyKind kind) => kind switch
    {
        SupplyKind.Toner => "Toner",
        SupplyKind.Ink => "Encre",
        SupplyKind.Drum => "Tambour",
        SupplyKind.WasteToner or SupplyKind.WasteInk => "Récupérateur",
        SupplyKind.Fuser => "Unité de fusion",
        SupplyKind.Developer => "Développeur",
        SupplyKind.Staples => "Agrafes",
        _ => "Consommable",
    };

    /// <summary>Descriptions souvent longues (« Black Toner Cartridge HP 89A CF289A ») : espaces normalisés, 60 caractères.</summary>
    private static string? Tidy(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return t.Length > 60 ? t[..57] + "..." : t;
    }

    private static int CompareIndex(string a, string b)
    {
        var x = a.Split('.');
        var y = b.Split('.');
        for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            var c = long.TryParse(x[i], NumberStyles.None, CultureInfo.InvariantCulture, out var xi) &&
                    long.TryParse(y[i], NumberStyles.None, CultureInfo.InvariantCulture, out var yi)
                ? xi.CompareTo(yi)
                : string.CompareOrdinal(x[i], y[i]);
            if (c != 0) return c;
        }
        return x.Length.CompareTo(y.Length);
    }
}
