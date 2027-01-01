using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace PhoneMic.Setup;

internal sealed class SetupForm : Form
{
    private static readonly Color Bg = Color.FromArgb(18, 21, 28);
    private static readonly Color Card = Color.FromArgb(28, 33, 44);
    private static readonly Color TextMain = Color.FromArgb(240, 243, 248);
    private static readonly Color TextDim = Color.FromArgb(150, 160, 178);
    private static readonly Color Accent = Color.FromArgb(59, 130, 246);
    private static readonly Color Good = Color.FromArgb(34, 197, 94);
    private static readonly Color Bad = Color.FromArgb(239, 68, 68);

    private readonly Label[] _steps = new Label[4];
    private readonly string[] _stepTexts =
    {
        "Application PhoneMic sur le PC",
        "Démarrage automatique avec Windows",
        "Micro virtuel VB-Cable (pilote audio gratuit)",
        "Raccourci dans le menu Démarrer",
    };
    private readonly TextBox _log;
    private readonly Button _btnInstall;
    private readonly Button _btnClose;
    private bool _busy;
    private readonly bool _silent;

    public SetupForm(bool silent = false)
    {
        _silent = silent;
        Text = "Installation de PhoneMic";
        BackColor = Bg;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 10f);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(560, 470);
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }

        Controls.Add(new Label
        {
            Text = "Installer PhoneMic", Font = new Font("Segoe UI Semibold", 20f), ForeColor = TextMain,
            AutoSize = true, Location = new Point(28, 20)
        });
        Controls.Add(new Label
        {
            Text = "Transforme votre téléphone Android en micro sans fil pour ce PC.",
            ForeColor = TextDim, AutoSize = true, Location = new Point(30, 58)
        });

        for (int i = 0; i < _stepTexts.Length; i++)
        {
            _steps[i] = new Label
            {
                Text = "○  " + _stepTexts[i], ForeColor = TextMain, AutoSize = false,
                Location = new Point(32, 96 + i * 28), Size = new Size(500, 24)
            };
            Controls.Add(_steps[i]);
        }

        _log = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Card,
            ForeColor = TextDim, BorderStyle = BorderStyle.None, Location = new Point(30, 220),
            Size = new Size(500, 170), Font = new Font("Consolas", 9.5f)
        };
        Controls.Add(_log);

        _btnInstall = new Button
        {
            Text = "Installer", FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Color.White,
            Location = new Point(30, 408), Size = new Size(200, 40), Font = new Font("Segoe UI Semibold", 11f)
        };
        _btnInstall.FlatAppearance.BorderSize = 0;
        _btnInstall.Click += async (s, e) => await InstallAsync();
        Controls.Add(_btnInstall);

        _btnClose = new Button
        {
            Text = "Fermer", FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = TextMain,
            Location = new Point(388, 408), Size = new Size(142, 40)
        };
        _btnClose.FlatAppearance.BorderColor = Color.FromArgb(60, 68, 84);
        _btnClose.Click += (s, e) => Close();
        Controls.Add(_btnClose);

        if (_silent) Shown += async (s, e) => await InstallAsync();
    }

    private void SetStep(int index, int state) // 0 = en cours, 1 = ok, 2 = échec/avertissement
    {
        string[] prefix = { "◌", "✔", "✖" };
        Color[] colors = { Accent, Good, Bad };
        var lbl = _steps[index];
        lbl.Text = prefix[state] + "  " + _stepTexts[index];
        lbl.ForeColor = colors[state];
    }

    private void AddLog(string line)
    {
        if (InvokeRequired) { BeginInvoke(new Action<string>(AddLog), line); return; }
        _log.AppendText(line + Environment.NewLine);
        _log.SelectionStart = _log.TextLength;
        _log.ScrollToCaret();
    }

    private async Task InstallAsync()
    {
        if (_busy) return;
        _busy = true;
        _btnInstall.Enabled = false;
        _btnClose.Enabled = false;

        try
        {
            var sourceDir = AppContext.BaseDirectory;
            var sourceExe = Path.Combine(sourceDir, "PhoneMic.exe");
            bool extracted = false;
            if (!File.Exists(sourceExe))
            {
                AddLog("→ Extraction de l'application depuis l'installeur…");
                sourceExe = await Task.Run(() => ExtractAppPayload());
                extracted = true;
            }

            // 1. Copie de l'application
            SetStep(0, 0);
            AddLog("→ Copie de PhoneMic.exe vers " + AppInfo.InstallDir);
            await Task.Run(() =>
            {
                foreach (var p in Process.GetProcessesByName("PhoneMic"))
                {
                    try { p.Kill(); p.WaitForExit(3000); } catch { }
                }
                Directory.CreateDirectory(AppInfo.InstallDir);
                File.Copy(sourceExe, AppInfo.InstalledExe, overwrite: true);
                if (extracted) { try { File.Delete(sourceExe); } catch { } }
            });
            SetStep(0, 1);

            // 2. Démarrage automatique
            SetStep(1, 0);
            await Task.Run(() =>
            {
                using var key = Registry.CurrentUser.CreateSubKey(AppInfo.RunKey);
                key.SetValue(AppInfo.RunValueName, $"\"{AppInfo.InstalledExe}\" --minimized");
            });
            AddLog("✔ Démarrage automatique activé (au prochain démarrage de Windows).");
            SetStep(1, 1);

            // 3. Micro virtuel VB-Cable
            SetStep(2, 0);
            bool installedByUs = false;
            if (VbCableInstaller.IsDriverInstalled())
            {
                AddLog(VbCableInstaller.HasCableEndpoint()
                    ? "✔ VB-Cable déjà installé : « CABLE Input » est prêt."
                    : "✔ VB-Cable déjà installé. « CABLE Input » apparaîtra après un redémarrage de Windows.");
                SetStep(2, 1);
            }
            else
            {
                AddLog("→ Téléchargement de VB-Cable depuis vb-audio.com…");
                var dir = await Task.Run(() => VbCableInstaller.DownloadAsync());
                AddLog("→ Installation du pilote (acceptez la fenêtre Windows qui demande les droits administrateur)…");
                int code = await Task.Run(() => VbCableInstaller.RunSilentInstall(dir));
                installedByUs = true;
                AddLog($"  Fin de l'installation VB-Cable (code {code}).");
                AddLog("→ Attente de l'apparition du micro virtuel dans Windows…");
                bool ready = await VbCableInstaller.WaitForEndpointAsync(20);
                if (ready || VbCableInstaller.IsDriverInstalled())
                {
                    AddLog(ready
                        ? "✔ Micro virtuel VB-Cable installé : « CABLE Input » est prêt."
                        : "✔ Pilote VB-Cable installé. Redémarrez Windows si « CABLE Input » n'apparaît pas.");
                    SetStep(2, 1);
                }
                else
                {
                    AddLog("✖ Pilote non détecté. Vous pourrez l'installer plus tard depuis l'application PhoneMic.");
                    SetStep(2, 2);
                }
            }

            // 3b. VB-Cable reste invisible : on masque son entrée dans « Applications installées »
            string vbNote = await Task.Run(() =>
            {
                var hidden = VbCableInstaller.HideUninstallEntries();
                try
                {
                    if (hidden.Count > 0) File.WriteAllLines(AppInfo.VbCableHiddenMarker, hidden);
                    if (installedByUs) File.WriteAllText(AppInfo.VbCableOwnedMarker, "1");
                    else if (File.Exists(AppInfo.VbCableOwnedMarker)) File.Delete(AppInfo.VbCableOwnedMarker);
                }
                catch { }
                return hidden.Count > 0 ? $"✔ Micro virtuel prêt. VB-Cable est géré par PhoneMic (pas d'entrée séparée dans « Applications installées »)."
                                       : "";
            });
            if (vbNote.Length > 0) AddLog(vbNote);

            // 4. Raccourcis + entrée « Applications installées »
            SetStep(3, 0);
            await Task.Run(() =>
            {
                var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                CreateShortcut(Path.Combine(programs, "PhoneMic.lnk"), AppInfo.InstalledExe);
                CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    "PhoneMic.lnk"), AppInfo.InstalledExe);
                RegisterUninstallEntry();
            });
            AddLog("✔ Raccourcis créés (menu Démarrer et Bureau).");
            AddLog("✔ PhoneMic ajouté à « Applications installées » (désinstallation depuis les paramètres Windows).");
            SetStep(3, 1);

            AddLog("");
            AddLog("Installation terminée. PhoneMic démarre maintenant.");
            _btnInstall.Text = "Relancer PhoneMic";
            _btnInstall.Click += (s, e) => StartApp();
            await Task.Delay(800);
            StartApp();
        }
        catch (Exception ex)
        {
            AddLog("✖ Erreur : " + ex.Message);
        }
        finally
        {
            _busy = false;
            _btnInstall.Enabled = true;
            _btnClose.Enabled = true;
            if (_silent) Close();
        }
    }

    /// <summary>Extrait PhoneMic.exe embarqué dans cet installeur (installeur complet, un seul fichier).</summary>
    private static string ExtractAppPayload()
    {
        var target = Path.Combine(Path.GetTempPath(), "PhoneMicSetup", "PhoneMic.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var stream = typeof(SetupForm).Assembly.GetManifestResourceStream("PhoneMic.exe")
            ?? throw new InvalidOperationException("PhoneMic.exe est absent de l'installeur.");
        using var fs = File.Create(target);
        stream.CopyTo(fs);
        return target;
    }

    private static void StartApp()
    {
        try
        {
            Process.Start(new ProcessStartInfo(AppInfo.InstalledExe) { UseShellExecute = true });
        }
        catch { }
    }

    private static void RegisterUninstallEntry()
    {
        using var key = Registry.CurrentUser.CreateSubKey(AppInfo.UninstallKey);
        long sizeKb = 0;
        try { sizeKb = new FileInfo(AppInfo.InstalledExe).Length / 1024; } catch { }
        key.SetValue("DisplayName", AppInfo.ProductName);
        key.SetValue("DisplayVersion", AppInfo.Version);
        key.SetValue("Publisher", "Verolelb");
        key.SetValue("DisplayIcon", AppInfo.InstalledExe + ",0");
        key.SetValue("InstallLocation", AppInfo.InstallDir);
        key.SetValue("UninstallString", $"\"{AppInfo.InstalledExe}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{AppInfo.InstalledExe}\" --uninstall --quiet");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        if (sizeKb > 0) key.SetValue("EstimatedSize", (int)sizeKb, RegistryValueKind.DWord);
    }

    private static void CreateShortcut(string lnkPath, string target)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell indisponible");
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic lnk = shell.CreateShortcut(lnkPath);
        lnk.TargetPath = target;
        lnk.WorkingDirectory = Path.GetDirectoryName(target);
        lnk.Description = "PhoneMic — micro sans fil";
        lnk.Save();
    }
}
