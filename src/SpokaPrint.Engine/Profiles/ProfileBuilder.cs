using SpokaPilote.Core.Printers;
using SpokaPrint.Engine.Discovery;

namespace SpokaPrint.Engine.Profiles;

/// <summary>
/// Construction et enregistrement des profils de déploiement. Le format est celui des profils d'imprimantes de
/// SpokaPilote (mêmes fichiers, même console centrale) : un profil existant s'ouvre et se déploie tel quel.
/// </summary>
public static class ProfileBuilder
{
    /// <summary>Profil à partir des imprimantes réseau de ce poste (poste de référence), avec les imprimantes écartées et leur motif.</summary>
    public static (PrinterProfile Profile, List<(string Name, string Reason)> Skipped) FromThisPc() =>
        PrinterProfileDeployer.Export(PrinterInventory.Read(), Environment.MachineName);

    /// <summary>
    /// Entrée de profil pour une imprimante découverte : nom de la file existante s'il y en a une, sinon « Modèle (adresse) » ;
    /// adresse DNS si <paramref name="preferHostName"/> et qu'un nom complet est connu (survit aux changements d'IP).
    /// </summary>
    public static PrinterProfileEntry EntryFor(NetworkPrinter printer, bool preferHostName = false)
    {
        var address = preferHostName && IsUsableHostName(printer.HostName) ? printer.HostName!.Trim().TrimEnd('.') : printer.Address;
        var name = printer.InstalledAs ?? $"{printer.DisplayName} ({printer.Address})";
        name = SanitizeName(name);
        return new PrinterProfileEntry
        {
            Name = name,
            Address = address,
            Model = string.IsNullOrWhiteSpace(printer.Model) ? null : printer.Model.Trim(),
            Location = string.IsNullOrWhiteSpace(printer.Location) ? null : Truncate(printer.Location.Trim(), 255),
            // Aucun port RAW/LPR, seulement IPP : file IPP (pilote de classe Windows).
            IppOnly = printer.OpenPorts.Count > 0 && printer.OpenPorts.All(p => p == 631),
        };
    }

    /// <summary>Ajoute des imprimantes découvertes à un profil (dans un groupe s'il est nommé), sans doublon de nom ni d'adresse.</summary>
    public static (int Added, List<string> Skipped) AddDiscovered(PrinterProfile profile, IEnumerable<NetworkPrinter> printers, string? groupName = null, bool preferHostName = false)
    {
        var target = Target(profile, groupName);
        var skipped = new List<string>();
        var added = 0;
        foreach (var p in printers)
        {
            var entry = EntryFor(p, preferHostName);
            var all = profile.AllEntries().Select(x => x.Entry).ToList();
            if (all.Any(e => string.Equals(e.Address, entry.Address, StringComparison.OrdinalIgnoreCase) || string.Equals(e.Address, p.Address, StringComparison.OrdinalIgnoreCase)))
            {
                skipped.Add($"{entry.Name} : adresse déjà présente dans le profil");
                continue;
            }
            entry.Name = UniqueName(entry.Name!, all);
            target.Add(entry);
            added++;
        }
        return (added, skipped);
    }

    /// <summary>Liste d'imprimantes d'un groupe (créé s'il n'existe pas) ou liste commune.</summary>
    public static List<PrinterProfileEntry> Target(PrinterProfile profile, string? groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName)) return profile.Printers;
        var group = profile.Groups.FirstOrDefault(g => string.Equals(g.Name, groupName.Trim(), StringComparison.OrdinalIgnoreCase));
        if (group is null)
        {
            group = new PrinterProfileGroup { Name = groupName.Trim() };
            profile.Groups.Add(group);
        }
        return group.Printers ??= new List<PrinterProfileEntry>();
    }

    /// <summary>
    /// Prépare l'enregistrement : version minimale exigée par le contenu (2 avec des critères Active Directory),
    /// listes vides retirées. Retourne la validation (un profil invalide n'est pas enregistré).
    /// </summary>
    public static PrinterProfileValidation Normalize(PrinterProfile profile)
    {
        foreach (var c in AllConditions(profile)) Clean(c);
        foreach (var g in profile.Groups) if (g.When is not null && IsEmpty(g.When)) g.When = null;
        foreach (var (e, _) in profile.AllEntries()) if (e.When is not null && IsEmpty(e.When)) e.When = null;
        if (profile.Version < profile.RequiredVersion) profile.Version = profile.RequiredVersion;
        if (profile.Version > profile.RequiredVersion && profile.Version <= PrinterProfile.CurrentVersion) profile.Version = profile.RequiredVersion;
        return profile.Validate();
    }

    /// <summary>Enregistre le profil (écriture atomique) après validation ; lève <see cref="FormatException"/> s'il est invalide.</summary>
    public static PrinterProfileValidation Save(PrinterProfile profile, string path)
    {
        var validation = Normalize(profile);
        if (!validation.IsValid) throw new FormatException("Profil invalide, non enregistré :\n  " + string.Join("\n  ", validation.Errors));
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = full + ".tmp";
        File.WriteAllText(tmp, profile.ToJson());
        File.Move(tmp, full, overwrite: true);
        return validation;
    }

    public static PrinterProfile Load(string path)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new FileNotFoundException($"Profil introuvable : {full}");
        if (new FileInfo(full).Length > 2 * 1024 * 1024) throw new InvalidDataException("Profil trop volumineux (2 Mo maximum).");
        return PrinterProfile.Parse(File.ReadAllText(full));
    }

    /// <summary>Résumé d'une condition : « sous-réseaux 10.1.0.0/16 · postes COMPTA-* · sauf *-TEST ».</summary>
    public static string Describe(PrinterProfileCondition? c, Func<string, string>? translate = null)
    {
        translate ??= s => s;
        if (c is null) return translate("tous les postes");
        var parts = new List<string>();
        if (c.Subnets is { Count: > 0 }) parts.Add($"{translate("sous-réseaux")} {string.Join(", ", c.Subnets)}");
        if (c.ComputerNames is { Count: > 0 }) parts.Add($"{translate("postes")} {string.Join(", ", c.ComputerNames)}");
        if (c.ExcludeComputerNames is { Count: > 0 }) parts.Add($"{translate("sauf")} {string.Join(", ", c.ExcludeComputerNames)}");
        if (c.AdSites is { Count: > 0 }) parts.Add($"{translate("sites AD")} {string.Join(", ", c.AdSites)}");
        if (c.OrganizationalUnits is { Count: > 0 }) parts.Add(string.Join(" ; ", c.OrganizationalUnits));
        return parts.Count == 0 ? translate("tous les postes") : string.Join(" · ", parts);
    }

    /// <summary>Liste saisie (lignes ou virgules) → valeurs ; null si vide.</summary>
    public static List<string>? ParseList(string? text, bool commaSeparates = true)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var separators = commaSeparates ? new[] { '\n', '\r', ',' } : new[] { '\n', '\r', ';' };
        var list = text.Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return list.Count == 0 ? null : list;
    }

    private static IEnumerable<PrinterProfileCondition> AllConditions(PrinterProfile p) =>
        p.Groups.Select(g => g.When).Concat(p.AllEntries().Select(x => x.Entry.When)).OfType<PrinterProfileCondition>();

    private static void Clean(PrinterProfileCondition c)
    {
        static List<string>? Tidy(List<string>? l) => l?.Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } t ? t : null;
        c.Subnets = Tidy(c.Subnets);
        c.ComputerNames = Tidy(c.ComputerNames);
        c.ExcludeComputerNames = Tidy(c.ExcludeComputerNames);
        c.AdSites = Tidy(c.AdSites);
        c.OrganizationalUnits = Tidy(c.OrganizationalUnits);
    }

    private static bool IsEmpty(PrinterProfileCondition c) =>
        c.Subnets is null && c.ComputerNames is null && c.ExcludeComputerNames is null && c.AdSites is null && c.OrganizationalUnits is null;

    private static bool IsUsableHostName(string? host) =>
        !string.IsNullOrWhiteSpace(host) && host.Contains('.') && !System.Net.IPAddress.TryParse(host, out _) && PrinterProfileRules.IsValidHost(host.TrimEnd('.'));

    internal static string SanitizeName(string name)
    {
        var s = new string(name.Where(c => !char.IsControl(c)).Select(c => c is '\\' or ',' ? '-' : c).ToArray()).Trim();
        return Truncate(s.Length == 0 ? "Imprimante" : s, 220);
    }

    private static string UniqueName(string name, IReadOnlyCollection<PrinterProfileEntry> existing)
    {
        var candidate = name;
        for (var i = 2; existing.Any(e => string.Equals(e.EffectiveName, candidate, StringComparison.OrdinalIgnoreCase)); i++)
            candidate = Truncate(name, 214) + $" ({i})";
        return candidate;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max].TrimEnd();
}
