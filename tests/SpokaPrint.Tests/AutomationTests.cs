using System.Net;
using System.Xml.Linq;
using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Install;
using SpokaPilote.Core.Printers;
using SpokaPrint.Engine;
using SpokaPrint.Engine.Automation;
using SpokaPrint.Engine.Inventory;
using SpokaPrint.Engine.Profiles;

namespace SpokaPrint.Tests;

// Même collection que StoreEditionTests : l'édition simulée (statique) ne doit pas fausser ces tests en parallèle.
[Collection(StoreEditionTests.Collection)]
public class DeploySchedulerTests
{
    private static DeployScheduleOptions Options(string source = @"\\srv\deploiement\imprimantes.json") => new() { ProfileSource = source };

    [Theory]
    [InlineData(@"\\srv\deploiement\imprimantes.json", true)]
    [InlineData(@"C:\Deploiement\imprimantes.json", true)]
    [InlineData("https://intranet.corp.fr/imprimantes.json", true)]
    [InlineData("console", true)]
    [InlineData("imprimantes.json", false)]                    // relatif : la tâche SYSTEM n'a pas le même dossier courant
    [InlineData("http://intranet.corp.fr/imprimantes.json", false)]
    public void Profile_source_is_checked(string source, bool ok) => Assert.Equal(ok, DeployScheduler.Validate(Options(source)) is null);

    [Fact]
    public void At_least_one_trigger_is_required()
    {
        Assert.NotNull(DeployScheduler.Validate(new DeployScheduleOptions { ProfileSource = "console", AtStartup = false }));
        Assert.Null(DeployScheduler.Validate(new DeployScheduleOptions { ProfileSource = "console", AtStartup = false, DailyAt = TimeSpan.FromHours(7) }));
    }

    [Fact]
    public void Task_runs_spokaprint_deploy_as_system_with_the_chosen_triggers()
    {
        var o = new DeployScheduleOptions
        {
            ProfileSource = @"\\srv\deploiement\imprimantes groupe.json", AtStartup = true, AtLogon = true, DailyAt = new TimeSpan(7, 30, 0),
            RandomDelay = TimeSpan.FromMinutes(20), RemoveUnlisted = true, ReportFolder = @"\\srv\rapports",
        };
        var xml = DeployScheduler.BuildTaskXml(o, @"C:\Program Files\SpokaPrint\spokaprint.exe", new DateTime(2026, 12, 1));
        var ns = MaintenanceScheduler.TaskNamespace;
        var doc = XDocument.Parse(xml);
        Assert.Equal(new[] { "BootTrigger", "LogonTrigger", "CalendarTrigger" }, doc.Descendants(ns + "Triggers").Single().Elements().Select(e => e.Name.LocalName));
        Assert.Equal("PT20M", doc.Descendants(ns + "RandomDelay").Single().Value);
        Assert.Equal("2026-12-01T07:30:00", doc.Descendants(ns + "StartBoundary").Single().Value);
        Assert.Equal("S-1-5-18", doc.Descendants(ns + "UserId").Single().Value);
        Assert.Equal("SpokaPrint", doc.Descendants(ns + "Author").Single().Value);
        Assert.Equal(DeployScheduler.TaskName, doc.Descendants(ns + "URI").Single().Value);
        var (command, arguments, trigger) = MaintenanceScheduler.ParseDefinition(xml);
        Assert.Equal(@"C:\Program Files\SpokaPrint\spokaprint.exe", command);
        Assert.Equal(@"deploy ""\\srv\deploiement\imprimantes groupe.json"" --yes --scheduled --remove-unlisted --report-dir \\srv\rapports", arguments);
        Assert.Contains("ouverture de session", trigger);
        Assert.Equal(@"\SpokaPrint\Deploiement", DeployScheduler.TaskName);
    }

    [Fact]
    public void Only_the_installed_cli_can_be_scheduled()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Assert.Null(DeployScheduler.ValidateExecutable(Path.Combine(pf, "SpokaPrint", "spokaprint.exe")));
        Assert.NotNull(DeployScheduler.ValidateExecutable(@"C:\Users\tech\Desktop\spokaprint.exe"));
        Assert.NotNull(DeployScheduler.ValidateExecutable(Path.Combine(pf, "SpokaPrint", "spokapilote.exe")));
        Assert.NotNull(DeployScheduler.ValidateExecutable(Path.Combine(AppContext.BaseDirectory, "spokaprint.exe")));
    }

    [Fact]
    public void Trigger_label_is_readable()
    {
        var label = DeployScheduler.TriggerLabel(new DeployScheduleOptions { ProfileSource = "console", AtLogon = true, DailyAt = new TimeSpan(7, 30, 0) });
        Assert.Contains("au démarrage", label);
        Assert.Contains("ouverture de session", label);
        Assert.Contains("07:30", label);
    }
}

public class DeploymentTests
{
    private static PrinterProfileContext Context() => new() { ComputerName = "PC-TEST-01", Addresses = new[] { IPAddress.Parse("198.51.100.20") } };

    [Fact]
    public async Task Invalid_profiles_are_rejected_before_any_change()
    {
        var profile = new PrinterProfile { Printers = { new PrinterProfileEntry { Name = "A", Address = "10.0.0.1", When = new() { Subnets = new() { "10.0.0.0/99" } } } } };
        var outcome = await DeploymentRunner.RunAsync(new DeploymentOptions { Profile = profile, DryRun = true, Context = Context() }, new Settings());
        Assert.Equal(ExitCodes.Error, outcome.ExitCode);
        Assert.Null(outcome.Report);
        Assert.Contains("invalide", outcome.Summary);
    }

    [Fact]
    public async Task Missing_profile_file_is_an_error_not_a_crash()
    {
        var outcome = await DeploymentRunner.RunAsync(new DeploymentOptions { Source = @"C:\inexistant\profil.json", DryRun = true, Context = Context() }, new Settings());
        Assert.Equal(ExitCodes.Error, outcome.ExitCode);
        Assert.Contains("introuvable", outcome.Error);
    }

    [Fact]
    public async Task Simulation_of_a_profile_that_does_not_apply_changes_nothing()
    {
        // Conditions jamais remplies par le contexte simulé : aucune identification réseau, aucun changement.
        var profile = new PrinterProfile
        {
            Groups = { new PrinterProfileGroup { Name = "Ailleurs", When = new() { Subnets = new() { "203.0.113.0/24" } },
                Printers = { new PrinterProfileEntry { Name = "Imprimante lointaine", Address = "203.0.113.10" } } } },
        };
        var outcome = await DeploymentRunner.RunAsync(new DeploymentOptions { Profile = profile, DryRun = true, Context = Context() }, new Settings());
        Assert.Equal(ExitCodes.Ok, outcome.ExitCode);
        Assert.Equal(0, outcome.Report!.Applicable);
        Assert.Equal(1, outcome.Report.NotApplicable);
        Assert.Empty(outcome.Report.Items);
        Assert.Contains("Aucune imprimante applicable", outcome.Summary);
    }

    [Fact]
    public void Exit_codes_follow_the_report()
    {
        DeploymentOutcome With(params PrinterDeployStatus[] statuses)
        {
            var report = new PrinterDeployReport { Context = Context() };
            foreach (var s in statuses) report.Items.Add(new PrinterDeployItem { Name = s.ToString(), Status = s });
            return new DeploymentOutcome { Context = Context(), Report = report, Validation = new PrinterProfileValidation() };
        }
        Assert.Equal(ExitCodes.Ok, With(PrinterDeployStatus.Created, PrinterDeployStatus.UpToDate).ExitCode);
        Assert.Equal(ExitCodes.Partial, With(PrinterDeployStatus.Created, PrinterDeployStatus.Failed).ExitCode);
        Assert.Equal(ExitCodes.Error, With(PrinterDeployStatus.Failed, PrinterDeployStatus.Failed).ExitCode);
        var reboot = With(PrinterDeployStatus.Updated);
        Assert.Equal(ExitCodes.RebootRequired, new DeploymentOutcome { Context = reboot.Context, Report = reboot.Report, RebootRequired = true }.ExitCode);
        Assert.Equal("1 créée · 1 à jour", With(PrinterDeployStatus.Created, PrinterDeployStatus.UpToDate).Summary);
    }

    [Fact]
    public void Reports_dropped_in_a_folder_are_consolidated()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"spokaprint-rapports-{Guid.NewGuid():N}");
        try
        {
            foreach (var (pc, statuses) in new[] { ("PC-A", new[] { PrinterDeployStatus.Created }), ("PC-B", new[] { PrinterDeployStatus.UpToDate, PrinterDeployStatus.Failed }) })
            {
                var report = new PrinterDeployReport { Context = new PrinterProfileContext { ComputerName = pc, Addresses = Array.Empty<IPAddress>() } };
                foreach (var s in statuses) report.Items.Add(new PrinterDeployItem { Name = $"Imp-{s}", Status = s, Message = s == PrinterDeployStatus.Failed ? "pilote introuvable" : "" });
                DeploymentRunner.WriteReportToFolder(new DeploymentOutcome { Context = report.Context, Report = report, Profile = new PrinterProfile { Name = "Groupe" } }, folder);
            }
            File.WriteAllText(Path.Combine(folder, "abime.json"), "{");
            var (lines, unreadable) = FleetReport.Read(folder);
            Assert.Equal(new[] { "PC-B", "PC-A" }, lines.Select(l => l.Computer)); // échecs d'abord
            Assert.Equal(ExitCodes.Partial, lines[0].ExitCode);
            Assert.Contains("pilote introuvable", lines[0].Failures);
            Assert.Equal(1, lines[1].Created);
            Assert.Equal(new[] { "abime.json" }, unreadable);
            var csv = Path.Combine(folder, "parc.csv");
            FleetReport.WriteCsv(csv, lines, ';');
            Assert.Equal(3, File.ReadAllLines(csv).Length);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

public class CleanupTests
{
    private static LocalInventorySnapshot Snapshot()
    {
        var used = new InstalledPrinter { Name = "Accueil", DriverName = "KX DRIVER for Universal Printing", PortName = "IP_10.0.0.5", PortKind = InstalledPortKind.TcpIp, Host = "10.0.0.5", Protocol = "raw", PortNumber = 9100 };
        return new LocalInventorySnapshot
        {
            Queues = { new QueueInfo(used, "prête", 0) },
            Ports =
            {
                new PortInfo(new InstalledPort("IP_10.0.0.5", "10.0.0.5", "raw", 9100, null), new[] { "Accueil" }),
                new PortInfo(new InstalledPort("IP_10.0.0.9", "10.0.0.9", "raw", 9100, null), Array.Empty<string>()),
                new PortInfo(new InstalledPort("LPR_10.0.0.7_lp", "10.0.0.7", "lpr", 515, "lp"), Array.Empty<string>()),
            },
            Drivers =
            {
                new DriverInfo("KX DRIVER for Universal Printing", "Windows x64", 3, @"C:\Windows\System32\DriverStore\FileRepository\oemsetup.inf_amd64_1\oemsetup.inf", "Kyocera", new[] { "Accueil" }),
                new DriverInfo("HP Universal Printing PCL 6", "Windows x64", 3, @"C:\Windows\System32\DriverStore\FileRepository\hpcu270u.inf_amd64_2\hpcu270u.inf", "HP", Array.Empty<string>()),
                new DriverInfo("Microsoft IPP Class Driver", "Windows x64", 4, @"C:\Windows\System32\DriverStore\FileRepository\prnms006.inf_amd64_3\prnms006.inf", "Microsoft", Array.Empty<string>()),
                new DriverInfo("Generic / Text Only", "Windows x64", 3, @"C:\Windows\System32\DriverStore\FileRepository\ntprint.inf_amd64_4\ntprint.inf", "Generic", Array.Empty<string>()),
            },
        };
    }

    [Fact]
    public void Only_unused_ports_and_unused_third_party_drivers_are_proposed()
    {
        var plan = CleanupPlan.From(Snapshot());
        Assert.Equal(new[] { "IP_10.0.0.9", "LPR_10.0.0.7_lp" }, plan.Ports.Select(p => p.Name));
        Assert.Equal(new[] { "HP Universal Printing PCL 6" }, plan.Drivers.Select(d => d.Name));
        Assert.Empty(CleanupPlan.From(Snapshot(), ports: false).Ports);
        Assert.Empty(CleanupPlan.From(Snapshot(), drivers: false).Drivers);
    }

    [Theory]
    [InlineData("Microsoft Print To PDF", "Microsoft", null, true)]
    [InlineData("Remote Desktop Easy Print", null, null, true)]
    [InlineData("Brother Generic", "Brother", @"C:\x\ntprint.inf_amd64\ntprint.inf", true)]
    [InlineData("HP Universal Printing PCL 6", "HP", @"C:\x\hpcu270u.inf_amd64\hpcu270u.inf", false)]
    public void Windows_drivers_are_never_cleaned(string name, string? manufacturer, string? inf, bool inbox) =>
        Assert.Equal(inbox, LocalInventory.IsInboxDriver(name, manufacturer, inf));

    [Fact]
    public void Restore_script_recreates_ports_and_drivers()
    {
        var plan = CleanupPlan.From(Snapshot());
        var script = OrphanCleanup.BuildRestoreScript(plan, new Dictionary<string, string> { ["x"] = @"paquets\hpcu270u.inf_amd64_2\hpcu270u.inf" });
        Assert.Contains("Add-PrinterPort -Name 'IP_10.0.0.9' -PrinterHostAddress '10.0.0.9' -PortNumber 9100", script);
        Assert.Contains("-LprHostAddress '10.0.0.7' -LprQueueName 'lp'", script);
        Assert.Contains(@"pnputil.exe /add-driver 'paquets\hpcu270u.inf_amd64_2\hpcu270u.inf'", script);
        Assert.Contains("Add-PrinterDriver -Name 'HP Universal Printing PCL 6' -PrinterEnvironment 'Windows x64'", script);
    }

    [Fact]
    public void Backup_folder_contains_inventory_and_restore_script()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"spokaprint-sauvegarde-{Guid.NewGuid():N}");
        try
        {
            OrphanCleanup.WriteBackup(CleanupPlan.From(Snapshot()), folder);
            Assert.True(File.Exists(Path.Combine(folder, "ports.json")));
            Assert.True(File.Exists(Path.Combine(folder, "drivers.json")));
            Assert.Contains("Add-PrinterDriver", File.ReadAllText(Path.Combine(folder, "restaurer.ps1")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Queue_states_are_readable()
    {
        Assert.Equal("hors ligne", LocalInventory.StateLabel(3, offline: true, error: null));
        Assert.Equal("bourrage", LocalInventory.StateLabel(3, offline: false, error: 8));
        Assert.Equal("impression", LocalInventory.StateLabel(4, offline: false, error: 2));
        Assert.Equal("prête", LocalInventory.StateLabel(null, offline: false, error: null));
    }
}
