using Microsoft.Win32;

namespace SpokaPrint.Engine.Profiles;

/// <summary>
/// Redémarrage en attente signalé par Windows (maintenance des composants, Windows Update). Le déploiement compare
/// l'état avant et après : seul un redémarrage devenu nécessaire pendant l'opération donne le code 3010.
/// </summary>
public static class RebootState
{
    public static bool IsPending()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
            using (var cbs = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
                if (cbs is not null) return true;
            using (var wu = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
                if (wu is not null) return true;
            return false;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
