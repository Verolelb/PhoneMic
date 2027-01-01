using System.Diagnostics;
using Microsoft.Win32;

namespace PhoneMic;

/// <summary>Désinstalle PhoneMic, ses raccourcis et le micro virtuel VB-Cable qu'il a installé.</summary>
internal static class Uninstaller
{
    public static void Run(bool quiet, bool elevatedRetry)
    {
        if (!VbCableInstaller.IsElevated && !elevatedRetry)
        {
            try
            {
                var args = "--uninstall --elevated" + (quiet ? " --quiet" : "");
                Process.Start(new ProcessStartInfo(Environment.ProcessPath!, args)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                });
            }
            catch (Exception ex)
            {
                if (!quiet) MessageBox.Show(Loc.T("La désinstallation a été annulée : ", "The uninstall was cancelled: ") + ex.Message, "PhoneMic",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return;
        }

        if (!quiet)
        {
            var answer = MessageBox.Show(
                Loc.T("Désinstaller PhoneMic ?\n\nPhoneMic, ses raccourcis et le micro virtuel installé avec lui seront supprimés.",
                      "Uninstall PhoneMic?\n\nPhoneMic, its shortcuts and the virtual microphone installed with it will be removed."),
                Loc.T("Désinstaller PhoneMic", "Uninstall PhoneMic"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
        }

        Log.Info("Désinstallation de PhoneMic");

        // Arrête les autres instances (zone de notification)
        foreach (var p in Process.GetProcessesByName("PhoneMic"))
        {
            if (p.Id == Environment.ProcessId) continue;
            try { p.Kill(); p.WaitForExit(3000); } catch { }
        }

        // Démarrage automatique
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(AppInfo.RunKey, writable: true);
            run?.DeleteValue(AppInfo.RunValueName, throwOnMissingValue: false);
        }
        catch (Exception ex) { Log.Warn("Suppression démarrage auto impossible: " + ex.Message); }

        // Raccourcis
        foreach (var dir in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                     Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                 })
        {
            try
            {
                var lnk = Path.Combine(dir, "PhoneMic.lnk");
                if (File.Exists(lnk)) File.Delete(lnk);
            }
            catch (Exception ex) { Log.Warn("Suppression raccourci impossible: " + ex.Message); }
        }

        // Micro virtuel VB-Cable
        try
        {
            if (File.Exists(AppInfo.VbCableOwnedMarker))
            {
                int code = VbCableInstaller.RunSilentUninstall();
                Log.Info($"VB-Cable désinstallé (code {code})");
            }
            else
            {
                if (File.Exists(AppInfo.VbCableHiddenMarker))
                {
                    var names = File.ReadAllLines(AppInfo.VbCableHiddenMarker).Where(l => l.Trim().Length > 0).ToArray();
                    VbCableInstaller.RestoreUninstallEntries(names);
                }
                else
                {
                    VbCableInstaller.RestoreUninstallEntries(VbCableInstaller.FindUninstallKeyNames());
                }
                Log.Info("Entrée VB-Cable rendue visible");
            }
        }
        catch (Exception ex) { Log.Warn("Nettoyage VB-Cable impossible: " + ex.Message); }

        // Entrée « Applications installées »
        try { Registry.CurrentUser.DeleteSubKeyTree(AppInfo.UninstallKey, throwOnMissingSubKey: false); } catch { }

        // Fichiers
        var installDir = AppInfo.InstallDir;
        var exe = Environment.ProcessPath ?? "";
        bool selfInside = exe.StartsWith(installDir, StringComparison.OrdinalIgnoreCase);

        try
        {
            Directory.CreateDirectory(installDir);
            foreach (var f in Directory.GetFiles(installDir))
            {
                if (selfInside && string.Equals(f, exe, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(f); } catch { }
            }
        }
        catch (Exception ex) { Log.Warn("Suppression des fichiers impossible: " + ex.Message); }

        if (selfInside)
        {
            // Se supprime après la fermeture de ce processus
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe",
                    $"/c ping -n 3 127.0.0.1 > nul & del /f /q \"{exe}\" & rmdir /s /q \"{installDir}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden,
                });
            }
            catch { }
        }
        else
        {
            try { if (Directory.Exists(installDir)) Directory.Delete(installDir, true); } catch { }
        }

        Log.Info("PhoneMic désinstallé");
        if (!quiet)
            MessageBox.Show(Loc.T("PhoneMic a été désinstallé.\n\nRedémarrez Windows si le micro virtuel apparaît encore.",
                                  "PhoneMic has been uninstalled.\n\nRestart Windows if the virtual microphone still appears."),
                "PhoneMic", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
