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

    /// <summary>Lance l'installeur VB-Cable en mode silencieux avec élévation (fenêtre UAC).</summary>
    public static int RunSilentInstall(string extractedDir)
    {
        var exe = Path.Combine(extractedDir, "VBCABLE_Setup_x64.exe");
        if (!File.Exists(exe)) throw new FileNotFoundException("VBCABLE_Setup_x64.exe introuvable", exe);

        var psi = new ProcessStartInfo(exe, "-i -h")
        {
            WorkingDirectory = extractedDir,
            UseShellExecute = true,
            Verb = "runas", // demande l'élévation (UAC)
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Impossible de lancer l'installeur VB-Cable.");
        p.WaitForExit();
        return p.ExitCode;
    }
}
