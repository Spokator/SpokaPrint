using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using SpokaPilote.Core.Printers;

namespace SpokaPrint.Engine.Discovery;

/// <summary>Adresses à sonder et description lisible de chaque plage.</summary>
public sealed record ScanPlan(IReadOnlyList<IPAddress> Addresses, IReadOnlyList<string> Ranges, IReadOnlyList<string> Warnings)
{
    public int Count => Addresses.Count;
}

/// <summary>
/// Plages à balayer : sous-réseaux locaux détectés, ou liste saisie (CIDR, plages, adresses, noms DNS), une par ligne
/// ou séparées par des virgules. Les plages trop larges sont refusées plutôt que tronquées en silence.
/// </summary>
public static partial class DiscoveryTargets
{
    /// <summary>Préfixe minimal accepté : /16 (65 534 adresses).</summary>
    public const int MinPrefix = 16;
    /// <summary>Nombre maximal d'adresses par balayage (plusieurs sites à la fois).</summary>
    public const int MaxAddresses = 65_536;

    [GeneratedRegex(@"^(?<a>\d{1,3}(\.\d{1,3}){3})\s*-\s*(?<b>\d{1,3}(\.\d{1,3}){3}|\d{1,3})$")]
    private static partial Regex RangeRegex();

    /// <summary>Sous-réseaux IPv4 du poste (interfaces actives avec passerelle, réseaux virtuels écartés).</summary>
    public static ScanPlan LocalSubnets()
    {
        var subnets = PrinterDiscovery.LocalSubnets();
        var addresses = subnets.SelectMany(s => PrinterDiscovery.Hosts(s.Network, s.Prefix)).Distinct().ToList();
        var warnings = new List<string>();
        if (subnets.Count == 0) warnings.Add("Aucun réseau local détecté (poste hors ligne ?) : indiquez une plage.");
        return new ScanPlan(addresses, subnets.Select(s => $"{s.Network}/{s.Prefix} ({s.Interface})").ToList(), warnings);
    }

    /// <summary>Découpe une saisie libre (lignes, virgules, points-virgules ; « # » commente la fin de ligne).</summary>
    public static List<string> SplitSpecs(string text) =>
        text.Replace("\r", "").Split('\n')
            .Select(l => l.Split('#')[0])
            .SelectMany(l => l.Split(new[] { ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();

    /// <summary>
    /// Analyse les plages. Erreurs (plage invalide, trop large, nom introuvable) : <see cref="FormatException"/> qui
    /// les liste toutes, rien n'est balayé.
    /// </summary>
    public static ScanPlan Parse(IEnumerable<string> specs, Func<string, IReadOnlyList<IPAddress>>? resolve = null)
    {
        resolve ??= ResolveHost;
        var addresses = new List<IPAddress>();
        var seen = new HashSet<uint>();
        var ranges = new List<string>();
        var errors = new List<string>();
        var warnings = new List<string>();

        void Add(IPAddress ip)
        {
            if (seen.Add(ToUInt(ip))) addresses.Add(ip);
        }

        foreach (var raw in specs)
        {
            var spec = raw.Trim();
            if (spec.Length == 0) continue;
            var m = RangeRegex().Match(spec);
            if (m.Success)
            {
                if (!TryParseIPv4(m.Groups["a"].Value, out var start)) { errors.Add($"« {spec} » : adresse de début invalide."); continue; }
                var endText = m.Groups["b"].Value;
                IPAddress end;
                if (!endText.Contains('.'))
                {
                    // Forme courte « 10.0.0.10-50 » : même /24.
                    if (!byte.TryParse(endText, out var last)) { errors.Add($"« {spec} » : fin de plage invalide."); continue; }
                    var b = start.GetAddressBytes();
                    end = new IPAddress(new[] { b[0], b[1], b[2], last });
                }
                else if (!TryParseIPv4(endText, out end)) { errors.Add($"« {spec} » : adresse de fin invalide."); continue; }
                var (s, e) = (ToUInt(start), ToUInt(end));
                if (e < s) { errors.Add($"« {spec} » : la fin de plage précède le début."); continue; }
                if (e - s + 1 > MaxAddresses) { errors.Add($"« {spec} » : plage trop large ({e - s + 1:N0} adresses, {MaxAddresses:N0} au plus)."); continue; }
                for (var ip = s; ip <= e; ip++) { Add(FromUInt(ip)); if (ip == uint.MaxValue) break; }
                ranges.Add($"{start}–{end}");
            }
            else if (spec.Contains('/'))
            {
                var parts = spec.Split('/');
                if (parts.Length != 2 || !TryParseIPv4(parts[0], out var network) || !int.TryParse(parts[1], out var prefix) || prefix is < 0 or > 32)
                {
                    errors.Add($"« {spec} » : sous-réseau invalide (format attendu : 10.1.0.0/24).");
                    continue;
                }
                if (prefix < MinPrefix)
                {
                    errors.Add($"« {spec} » : sous-réseau trop large (/{prefix}) : découpez-le en /{MinPrefix} ou plus petits.");
                    continue;
                }
                var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);
                var net = FromUInt(ToUInt(network) & mask);
                if (!net.Equals(network)) warnings.Add($"« {spec} » : compris comme le sous-réseau {net}/{prefix}.");
                foreach (var h in PrinterDiscovery.Hosts(net, prefix)) Add(h);
                ranges.Add($"{net}/{prefix}");
            }
            else if (TryParseIPv4(spec, out var single))
            {
                Add(single);
                ranges.Add(single.ToString());
            }
            else if (IPAddress.TryParse(spec, out var v6) && v6.AddressFamily == AddressFamily.InterNetworkV6)
            {
                errors.Add($"« {spec} » : IPv6 non pris en charge pour la découverte (indiquez l'adresse IPv4 ou le nom DNS).");
            }
            else if (PrinterProfileRules.IsValidHost(spec))
            {
                var resolved = resolve(spec);
                if (resolved.Count == 0) { errors.Add($"« {spec} » : nom introuvable dans le DNS."); continue; }
                foreach (var ip in resolved) Add(ip);
                ranges.Add($"{spec} ({string.Join(", ", resolved)})");
            }
            else
            {
                errors.Add($"« {spec} » : ni adresse, ni plage, ni sous-réseau, ni nom DNS.");
            }

            if (addresses.Count > MaxAddresses)
            {
                errors.Add($"Trop d'adresses au total ({addresses.Count:N0}, {MaxAddresses:N0} au plus) : balayez les sites séparément.");
                break;
            }
        }

        if (errors.Count > 0) throw new FormatException(string.Join(Environment.NewLine, errors));
        return new ScanPlan(addresses, ranges, warnings);
    }

    private static IReadOnlyList<IPAddress> ResolveHost(string host)
    {
        try { return Dns.GetHostAddresses(host).Where(a => a.AddressFamily == AddressFamily.InterNetwork).Distinct().ToList(); }
        catch (SocketException) { return Array.Empty<IPAddress>(); }
    }

    /// <summary>IPv4 en notation pointée stricte (4 nombres de 0 à 255) : « 10.1 » n'est pas accepté.</summary>
    public static bool TryParseIPv4(string text, out IPAddress address)
    {
        address = IPAddress.None;
        var parts = text.Trim().Split('.');
        if (parts.Length != 4) return false;
        var bytes = new byte[4];
        for (var i = 0; i < 4; i++)
            if (parts[i].Length is 0 or > 3 || !parts[i].All(char.IsAsciiDigit) || !byte.TryParse(parts[i], out bytes[i])) return false;
        address = new IPAddress(bytes);
        return true;
    }

    internal static uint ToUInt(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    internal static IPAddress FromUInt(uint v) => new(new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v });
}
