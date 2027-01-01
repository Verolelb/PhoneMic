using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using Microsoft.Win32;

namespace PhoneMic;

/// <summary>Télécharge et installe le micro virtuel gratuit VB-Cable (pilote audio signé).</summary>
public static class VbCableInstaller
{
    // Dernier paquet officiel connu (vb-audio.com/Cable). Plusieurs essais par sécurité.
    private static readonly string[] Candidates =
    {
        "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip",
        "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack45.zip",
        "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack43.zip",
    };

    private const string DeviceNameValue = "{a45c254e-df1c-4efd-8020-67d146a850e0},2";

    /// <summary>Vrai si le pilote VB-Cable est installé (service noyau ou point de lecture CABLE Input).</summary>
    public static bool IsDriverInstalled()
    {
        foreach (var name in new[] { "VBAudioVACWDM", "VBAudioVACMME", "VB-Cable" })
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
                if (key != null) return true;
            }
            catch { }
        }
        return HasCableEndpoint();
    }

    /// <summary>Vrai si Windows expose le point de lecture "CABLE Input" (ce que l'app utilise).</summary>
    public static bool HasCableEndpoint()
    {
        try
        {
            using var render = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render");
            if (render == null) return false;
            foreach (var id in render.GetSubKeyNames())
            {
                try
                {
                    using var props = render.OpenSubKey(id + @"\Properties");
                    var value = props?.GetValue(DeviceNameValue);
                    if (value is string s && s.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase)) return true;
                    if (value is string[] arr && arr.Any(a => a.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase))) return true;
                }
                catch { }
            }
        }
        catch { }
        return false;
    }

    /// <summary>Attend que Windows expose "CABLE Input" après l'installation (le pilote met quelques secondes).</summary>
    public static async Task<bool> WaitForEndpointAsync(int timeoutSeconds, CancellationToken ct = default)
    {
        var end = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (true)
        {
            if (HasCableEndpoint()) return true;
            if (DateTime.UtcNow >= end) return false;
            try { await Task.Delay(700, ct); } catch (TaskCanceledException) { return false; }
        }
    }

    /// <summary>Télécharge le paquet VB-Cable dans un dossier temporaire. Retourne le dossier extrait.</summary>
    public static async Task<string> DownloadAsync(IProgress<string>? log = null, CancellationToken ct = default)
    {
        var dir = Path.Combine(Path.GetTempPath(), "PhoneMicVbCable");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PhoneMic/1.0");

        Exception? last = null;
        foreach (var url in Candidates)
        {
            try
            {
                log?.Report("Téléchargement de VB-Cable…");
                var zipPath = Path.Combine(dir, "vbcable.zip");
                using (var resp = await http.GetAsync(url, ct))
                {
                    resp.EnsureSuccessStatusCode();
                    await using var fs = File.Create(zipPath);
                    await resp.Content.CopyToAsync(fs, ct);
                }
                ZipFile.ExtractToDirectory(zipPath, dir, true);
                File.Delete(zipPath);
                return dir;
            }
            catch (Exception ex) { last = ex; }
        }
        throw new Exception("Téléchargement de VB-Cable impossible : " + last?.Message);
    }

    private const string UninstallRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <summary>Clés de désinstallation de VB-Cable trouvées dans le registre Windows.</summary>
    public static List<string> FindUninstallKeyNames()
    {
        var list = new List<string>();
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(UninstallRoot);
            if (root == null) return list;
            foreach (var name in root.GetSubKeyNames())
            {
                try
                {
                    using var k = root.OpenSubKey(name);
                    if (k == null) continue;
                    var dn = k.GetValue("DisplayName") as string ?? "";
                    var us = k.GetValue("UninstallString") as string ?? "";
                    if (dn.Contains("VBCABLE", StringComparison.OrdinalIgnoreCase) ||
                        us.Contains("VBCABLE", StringComparison.OrdinalIgnoreCase))
                        list.Add(name);
                }
                catch { }
            }
        }
        catch { }
        return list;
    }

    /// <summary>Masque l'entrée VB-Cable de « Applications installées » (SystemComponent=1). Droits administrateur requis.</summary>
    public static List<string> HideUninstallEntries()
    {
        var hidden = new List<string>();
        foreach (var name in FindUninstallKeyNames())
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(UninstallRoot + "\\" + name, writable: true);
                if (k == null) continue;
                k.SetValue("SystemComponent", 1, RegistryValueKind.DWord);
                hidden.Add(name);
            }
            catch { }
        }
        return hidden;
    }

    /// <summary>Rend de nouveau visible l'entrée VB-Cable (retire SystemComponent). Droits administrateur requis.</summary>
    public static void RestoreUninstallEntries(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(UninstallRoot + "\\" + name, writable: true);
                k?.DeleteValue("SystemComponent", throwOnMissingValue: false);
            }
            catch { }
        }
    }

    /// <summary>Désinstalle VB-Cable en silence. Droits administrateur requis.</summary>
    public static int RunSilentUninstall()
    {
        string? exe = null;
        foreach (var dir in new[] { @"C:\Program Files\VB\CABLE", @"C:\Program Files (x86)\VB\CABLE" })
        {
            var setup = Path.Combine(dir, "VBCABLE_Setup_x64.exe");
            if (File.Exists(setup)) { exe = setup; break; }
        }
        if (exe == null)
        {
            foreach (var name in FindUninstallKeyNames())
            {
                try
                {
                    using var k = Registry.LocalMachine.OpenSubKey(UninstallRoot + "\\" + name);
                    var us = (k?.GetValue("UninstallString") as string ?? "").Trim().Trim('"');
                    if (File.Exists(us)) { exe = us; break; }
                }
                catch { }
            }
        }
        if (exe == null) return -1;

        var psi = new ProcessStartInfo(exe, "-u -h") { WorkingDirectory = Path.GetDirectoryName(exe)! };
        if (!IsElevated) { psi.UseShellExecute = true; psi.Verb = "runas"; }
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Impossible de lancer la désinstallation VB-Cable.");
        p.WaitForExit();
        return p.ExitCode;
    }

    public static bool IsElevated
    {
        get
        {
            try
            {
                using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                return new System.Security.Principal.WindowsPrincipal(id)
                    .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    /// <summary>Lance l'installeur VB-Cable en mode silencieux avec élévation (fenêtre UAC si non administrateur).</summary>
    public static int RunSilentInstall(string extractedDir)
    {
        var exe = Path.Combine(extractedDir, "VBCABLE_Setup_x64.exe");
        if (!File.Exists(exe)) throw new FileNotFoundException("VBCABLE_Setup_x64.exe introuvable", exe);

        var psi = new ProcessStartInfo(exe, "-i -h") { WorkingDirectory = extractedDir };
        if (!IsElevated) { psi.UseShellExecute = true; psi.Verb = "runas"; } // demande l'élévation (UAC)
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Impossible de lancer l'installeur VB-Cable.");
        p.WaitForExit();
        return p.ExitCode;
    }
}
