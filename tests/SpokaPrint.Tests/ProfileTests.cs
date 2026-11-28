using System.Net;
using SpokaPilote.Core.Printers;
using SpokaPrint.Engine;
using SpokaPrint.Engine.Discovery;
using SpokaPrint.Engine.Install;
using SpokaPrint.Engine.Profiles;

namespace SpokaPrint.Tests;

public class ProfileBuilderTests
{
    private static NetworkPrinter Printer(string ip, string? installed = null, string? host = null, params int[] ports) => new()
    {
        Address = ip, Manufacturer = "HP", Model = "HP LaserJet M507", Location = "Lyon, 1er", InstalledAs = installed, HostName = host,
        OpenPorts = ports.Length == 0 ? new() { 9100 } : ports.ToList(),
    };

    [Fact]
    public void Entry_from_a_discovered_printer()
    {
        var e = ProfileBuilder.EntryFor(Printer("10.2.0.40", host: "imp-lyon.corp.local."), preferHostName: true);
        Assert.Equal("HP LaserJet M507 (10.2.0.40)", e.Name);
        Assert.Equal("imp-lyon.corp.local", e.Address);
        Assert.Equal("HP LaserJet M507", e.Model);
        Assert.False(e.IppOnly);

        var installed = ProfileBuilder.EntryFor(Printer("10.2.0.41", installed: "Lyon - Accueil"));
        Assert.Equal("Lyon - Accueil", installed.Name);
        Assert.Equal("10.2.0.41", installed.Address);
        Assert.True(ProfileBuilder.EntryFor(Printer("10.2.0.42", ports: 631)).IppOnly);
    }

    [Fact]
    public void Discovered_printers_are_added_once_with_unique_names()
    {
        var profile = new PrinterProfile();
        var (added, skipped) = ProfileBuilder.AddDiscovered(profile, new[] { Printer("10.2.0.40"), Printer("10.2.0.40"), Printer("10.2.0.41") }, "Lyon");
        Assert.Equal(2, added);
        Assert.Single(skipped);
        var group = profile.Groups.Single();
        Assert.Equal("Lyon", group.Name);
        Assert.Equal(2, group.Printers.Count);
        Assert.Empty(profile.Printers);
        Assert.True(profile.Validate().IsValid);

        // Même nom généré pour une autre adresse : suffixe.
        var p = new PrinterProfile { Printers = { new PrinterProfileEntry { Name = "HP LaserJet M507 (10.2.0.50)", Address = "10.9.9.9" } } };
        ProfileBuilder.AddDiscovered(p, new[] { Printer("10.2.0.50") });
        Assert.Equal("HP LaserJet M507 (10.2.0.50) (2)", p.Printers[1].Name);
    }

    [Fact]
    public void Normalize_sets_the_version_required_by_the_content()
    {
        var profile = new PrinterProfile
        {
            Groups = { new PrinterProfileGroup { Name = "Paris", When = new() { AdSites = new() { "PARIS" }, Subnets = new() { " " } },
                Printers = { new PrinterProfileEntry { Name = "A", Address = "10.1.0.1", When = new PrinterProfileCondition { ComputerNames = new() } } } } },
        };
        Assert.True(ProfileBuilder.Normalize(profile).IsValid);
        Assert.Equal(2, profile.Version);
        Assert.Null(profile.Groups[0].When!.Subnets);             // valeurs vides retirées
        Assert.Null(profile.Groups[0].Printers[0].When);           // condition vide retirée

        profile.Groups[0].When = null;
        ProfileBuilder.Normalize(profile);
        Assert.Equal(1, profile.Version);                          // redevient lisible par toutes les versions
    }

    [Fact]
    public void Profiles_from_SpokaPilote_open_and_save_unchanged_in_meaning()
    {
        // Exemple de la documentation de SpokaPilote (docs/IMPRIMANTES-ET-PLANIFICATION.md).
        const string json = """
        {
          "name": "Imprimantes Groupe",
          "printers": [
            { "name": "Direction", "address": "imp-direction.corp.local", "driverName": "HP Universal Printing PCL 6",
              "when": { "computerNames": [ "DIR-*" ] } }
          ],
          "groups": [
            { "name": "Paris", "when": { "subnets": [ "10.1.0.0/16" ] },
              "printers": [
                { "name": "Paris - Accueil", "address": "10.1.0.25", "model": "KYOCERA TASKalfa 3253ci", "location": "Paris, RDC", "setDefault": true },
                { "name": "Paris - Compta", "address": "10.1.0.26", "when": { "computerNames": [ "COMPTA-*" ] } }
              ] },
            { "name": "Nantes", "when": { "subnets": [ "10.3.0.0/16" ] },
              "printers": [ { "name": "Nantes - Atelier", "address": "10.3.0.40", "ippOnly": true } ] }
          ]
        }
        """;
        var path = Path.Combine(Path.GetTempPath(), $"spokaprint-profil-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, json);
            var profile = ProfileBuilder.Load(path);
            ProfileBuilder.Save(profile, path);
            var reloaded = ProfileBuilder.Load(path);
            Assert.Equal(1, reloaded.Version);
            var context = new PrinterProfileContext { ComputerName = "COMPTA-07", Addresses = new[] { IPAddress.Parse("10.1.4.20") } };
            Assert.Equal(new[] { "Paris - Accueil", "Paris - Compta" }, reloaded.ApplicableEntries(context).Select(e => e.Name));
            Assert.True(reloaded.AllEntries().Single(x => x.Entry.Name == "Nantes - Atelier").Entry.IppOnly);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Invalid_profiles_are_never_saved()
    {
        var path = Path.Combine(Path.GetTempPath(), $"spokaprint-invalide-{Guid.NewGuid():N}.json");
        var profile = new PrinterProfile { Printers = { new PrinterProfileEntry { Name = "A,B", Address = "pas une adresse!" } } };
        Assert.Throws<FormatException>(() => ProfileBuilder.Save(profile, path));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Conditions_are_described_in_plain_words()
    {
        Assert.Equal("tous les postes", ProfileBuilder.Describe(null));
        var c = new PrinterProfileCondition { Subnets = new() { "10.1.0.0/16" }, ComputerNames = new() { "COMPTA-*" }, AdSites = new() { "PARIS" }, OrganizationalUnits = new() { "OU=Paris,DC=corp,DC=local" } };
        Assert.Equal("sous-réseaux 10.1.0.0/16 · postes COMPTA-* · sites AD PARIS · OU=Paris,DC=corp,DC=local", ProfileBuilder.Describe(c));
        Assert.Equal("subnets 10.1.0.0/16 · PCs COMPTA-* · AD sites PARIS · OU=Paris,DC=corp,DC=local",
            ProfileBuilder.Describe(c, s => s switch { "sous-réseaux" => "subnets", "postes" => "PCs", "sites AD" => "AD sites", _ => s }));
    }

    [Fact]
    public void Lists_typed_by_the_technician_are_parsed()
    {
        Assert.Equal(new[] { "10.1.0.0/16", "10.2.0.0/16" }, ProfileBuilder.ParseList(" 10.1.0.0/16, 10.2.0.0/16 ,10.1.0.0/16"));
        Assert.Null(ProfileBuilder.ParseList("  "));
        Assert.Equal(new[] { "OU=Paris,DC=corp,DC=local", "OU=Lyon" }, ProfileBuilder.ParseList("OU=Paris,DC=corp,DC=local ; OU=Lyon", commaSeparates: false));
    }
}

public class InstallChoiceTests
{
    private static readonly DiscoveredPrinter Printer = new() { Address = "10.0.0.5", Model = "HP LaserJet M507" };

    private static List<PrinterDriverOption> Options() => new()
    {
        new() { Kind = PrinterDriverOptionKind.MicrosoftCatalog, Label = "HP LaserJet M507 PCL-6 (V4)", Score = 250 },
        new() { Kind = PrinterDriverOptionKind.Installed, DriverName = "HP Universal Printing PCL 6", Label = "HP Universal Printing PCL 6", Score = 200, IsUniversal = true },
        new() { Kind = PrinterDriverOptionKind.IppClass, DriverName = "Microsoft IPP Class Driver", Label = "IPP", Score = 100 },
        new() { Kind = PrinterDriverOptionKind.VendorPage, Label = "Site HP", Url = "https://support.hp.com" },
    };

    [Fact]
    public void Automatic_choice_takes_the_best_verified_driver()
    {
        var choice = PrinterSetup.Choose(Options(), new InstallRequest { Target = "10.0.0.5" }, Printer);
        Assert.Equal(PrinterDriverOptionKind.MicrosoftCatalog, choice!.Kind);
    }

    [Fact]
    public void Ipp_and_explicit_driver_modes()
    {
        Assert.Equal(PrinterDriverOptionKind.IppClass, PrinterSetup.Choose(Options(), new InstallRequest { Target = "x", Mode = ConnectionMode.Ipp }, Printer)!.Kind);
        Assert.Equal("HP Universal Printing PCL 6",
            PrinterSetup.Choose(Options(), new InstallRequest { Target = "x", DriverName = "hp universal printing pcl 6" }, Printer)!.DriverName);
        var notes = new List<string>();
        var store = PrinterSetup.Choose(Options(), new InstallRequest { Target = "x", DriverName = "Pilote du magasin" }, Printer, notes);
        Assert.Equal(PrinterDriverOptionKind.Installed, store!.Kind);
        Assert.Single(notes);
    }

    [Fact]
    public void Tcp_mode_never_picks_the_ipp_class_driver_and_vendor_pages_are_not_installable()
    {
        var onlyIpp = Options().Where(o => o.Kind is PrinterDriverOptionKind.IppClass or PrinterDriverOptionKind.VendorPage).ToList();
        var notes = new List<string>();
        Assert.Null(PrinterSetup.Choose(onlyIpp, new InstallRequest { Target = "x", Mode = ConnectionMode.TcpIp }, Printer, notes));
        Assert.Contains("support.hp.com", notes.Single());
        Assert.Null(PrinterSetup.Choose(Options().Where(o => o.Kind == PrinterDriverOptionKind.VendorPage).ToList(), new InstallRequest { Target = "x", Mode = ConnectionMode.Ipp }, Printer));
    }

    [Fact]
    public async Task Planning_refuses_invalid_input_before_any_network_access()
    {
        var plan = await PrinterSetup.PlanAsync(new InstallRequest { Target = "pas une adresse!" }, new SpokaPilote.Core.Infrastructure.Settings(), new PrintSettings());
        Assert.NotNull(plan.Error);
        Assert.False(plan.IsValid);
        var badName = await PrinterSetup.PlanAsync(new InstallRequest { Target = "10.0.0.5", Name = "A\\B" }, new SpokaPilote.Core.Infrastructure.Settings(), new PrintSettings());
        Assert.Contains("invalide", badName.Error);
        var badNameForKnownPrinter = await PrinterSetup.PlanForAsync(Printer, new InstallRequest { Target = "10.0.0.5", Name = "A,B" }, new SpokaPilote.Core.Infrastructure.Settings());
        Assert.Contains("invalide", badNameForKnownPrinter.Error);
    }

    [Fact]
    public void Suggested_name_uses_model_and_location_and_stays_a_valid_printer_name()
    {
        Assert.Equal("HP LaserJet M507 (10.0.0.5)", PrinterSetup.SuggestName(Printer));
        var located = new DiscoveredPrinter { Address = "10.0.0.6", Manufacturer = "KYOCERA", Model = "TASKalfa 3253ci", Location = "Paris — RDC, accueil\\bureau" };
        var name = PrinterSetup.SuggestName(located);
        Assert.Equal("KYOCERA TASKalfa 3253ci (Paris — RDC accueil bureau)", name);
        Assert.True(PrinterProfileRules.IsValidPrinterName(name));
        var installed = new DiscoveredPrinter { Address = "10.0.0.7", Model = "X", InstalledAs = "Accueil" };
        Assert.Equal("Accueil", PrinterSetup.SuggestName(installed));
        var longLocation = new DiscoveredPrinter { Address = "10.0.0.8", Model = "M", Location = new string('a', 400) };
        Assert.True(PrinterSetup.SuggestName(longLocation).Length <= 120);
    }
}
