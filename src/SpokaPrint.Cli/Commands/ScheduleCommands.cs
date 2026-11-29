using SpokaPilote.Core.Install;
using SpokaPrint.Engine;
using SpokaPrint.Engine.Automation;

namespace SpokaPrint.Cli;

/// <summary>schedule enable | status | run-now | disable.</summary>
internal static partial class Program
{
    private static string CliPath => Path.Combine(AppContext.BaseDirectory, SpokaPrintProduct.CliExecutable);

    private static async Task<int> ScheduleAsync(Args a, CancellationToken ct)
    {
        switch (a.Positional(0)?.ToLowerInvariant())
        {
            case "enable" or "activer":
            {
                if (!DeployScheduler.IsAvailable)
                {
                    WriteLine("✗ " + StoreEdition.ScheduleRefusal, ConsoleColor.Red);
                    return ExitCodes.Error;
                }
                var source = a.Value("profile") ?? a.Positional(1);
                if (string.IsNullOrWhiteSpace(source)) throw new ArgumentException("Indiquez le profil : --profile <\\\\srv\\partage\\profil.json | https://... | console>.");
                var anyTrigger = a.Flag("at-startup") || a.Flag("at-logon") || a.Value("daily") is not null;
                TimeSpan? daily = null;
                if (a.Value("daily") is { } d)
                    daily = MaintenanceScheduler.ParseTime(d) ?? throw new ArgumentException($"--daily : heure « {d} » invalide (format 07:30).");
                var options = new DeployScheduleOptions
                {
                    ProfileSource = source,
                    AtStartup = !anyTrigger || a.Flag("at-startup"),
                    AtLogon = a.Flag("at-logon"),
                    DailyAt = daily,
                    RandomDelay = TimeSpan.FromMinutes(a.IntValue("random-delay", 0, 240) ?? 30),
                    StartupDelay = TimeSpan.FromMinutes(a.IntValue("startup-delay", 0, 60) ?? 2),
                    LogonDelay = TimeSpan.FromMinutes(a.IntValue("logon-delay", 0, 60) ?? 1),
                    ExecutionLimit = TimeSpan.FromMinutes(a.IntValue("max-duration", 5, 480) ?? 30),
                    RemoveUnlisted = a.Flag("remove-unlisted"),
                    ReportFolder = a.Value("report-dir"),
                };
                var (ok, message) = await DeployScheduler.EnableAsync(options, CliPath, ct);
                WriteLine((ok ? "✓ " : "✗ ") + message, ok ? ConsoleColor.Green : ConsoleColor.Red);
                if (ok) WriteLine("Testez une exécution : spokaprint schedule run-now, puis spokaprint schedule status.", ConsoleColor.Gray);
                return ok ? ExitCodes.Ok : ExitCodes.Error;
            }
            case "disable" or "desactiver" or "désactiver":
            {
                var (ok, message) = await DeployScheduler.DisableAsync(ct);
                WriteLine((ok ? "✓ " : "✗ ") + message, ok ? ConsoleColor.Green : ConsoleColor.Red);
                return ok ? ExitCodes.Ok : ExitCodes.Error;
            }
            case "run-now" or "lancer":
            {
                var (ok, message) = await DeployScheduler.RunNowAsync(ct);
                WriteLine((ok ? "✓ " : "✗ ") + message, ok ? ConsoleColor.Green : ConsoleColor.Red);
                return ok ? ExitCodes.Ok : ExitCodes.Error;
            }
            case "status" or "etat" or "état" or null:
            {
                var s = await DeployScheduler.StatusAsync(ct);
                if (!s.Exists) { WriteLine($"Aucune tâche {DeployScheduler.TaskName} sur ce poste (déploiement automatique désactivé).", ConsoleColor.Gray); return ExitCodes.Ok; }
                WriteLine($"Tâche {DeployScheduler.TaskName} : {s.State ?? "état inconnu"}", ConsoleColor.White);
                WriteLine($"  Déclencheurs : {s.TriggerSummary}", ConsoleColor.Gray);
                WriteLine($"  Commande     : {s.Command} {s.Arguments}", ConsoleColor.Gray);
                WriteLine($"  Prochaine    : {(s.NextRun is { } n ? n.ToString("dddd dd/MM/yyyy HH:mm") : "—")}", ConsoleColor.Gray);
                WriteLine($"  Dernière     : {(s.LastRun is { } l ? $"{l:dd/MM/yyyy HH:mm} — {MaintenanceScheduler.ResultLabel(s.LastResult)}" : "jamais")}", ConsoleColor.Gray);
                WriteLine($"  Journaux     : {SpokaPilote.Core.Infrastructure.AppPaths.Logs}", ConsoleColor.Gray);
                return ExitCodes.Ok;
            }
            default:
                return Usage("schedule");
        }
    }
}
