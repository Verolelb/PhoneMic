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

    private static string T(string fr, string en) => Loc.T(fr, en);

    private readonly Label[] _steps = new Label[4];
    private readonly string[] _stepTexts =
    {
        T("Application PhoneMic sur le PC", "PhoneMic app on the PC"),
        T("Démarrage automatique avec Windows", "Start automatically with Windows"),
        T("Micro virtuel VB-Cable (pilote audio gratuit)", "Virtual microphone VB-Cable (free audio driver)"),
        T("Raccourci dans le menu Démarrer", "Start menu shortcut"),
    };
    private readonly TextBox _log;
    private readonly Button _btnInstall;
    private readonly Button _btnClose;
    private bool _busy;
    private readonly bool _silent;

    public SetupForm(bool silent = false)
    {
        _silent = silent;
        Text = T("Installation de PhoneMic", "PhoneMic Setup");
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
            Text = T("Installer PhoneMic", "Install PhoneMic"),
            Font = new Font("Segoe UI Semibold", 20f), ForeColor = TextMain,
            AutoSize = true, Location = new Point(28, 20)
        });
        Controls.Add(new Label
        {
            Text = T("Transforme votre téléphone Android en micro sans fil pour ce PC.",
                     "Turns your Android phone into a wireless microphone for this PC."),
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
            Text = T("Installer", "Install"),
            FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Color.White,
            Location = new Point(30, 408), Size = new Size(200, 40), Font = new Font("Segoe UI Semibold", 11f)
        };
        _btnInstall.FlatAppearance.BorderSize = 0;
        _btnInstall.Click += async (s, e) => await InstallAsync();
        Controls.Add(_btnInstall);

        _btnClose = new Button
        {
            Text = T("Fermer", "Close"),
            FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = TextMain,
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
                AddLog(T("→ Extraction de l'application depuis l'installeur…",
                         "→ Extracting the app from the installer…"));
                sourceExe = await Task.Run(() => ExtractAppPayload());
                extracted = true;
            }

            // 1. Copie de l'application
            SetStep(0, 0);
            AddLog(T("→ Copie de PhoneMic.exe vers ", "→ Copying PhoneMic.exe to ") + AppInfo.InstallDir);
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
            AddLog(T("✔ Démarrage automatique activé (au prochain démarrage de Windows).",
                     "✔ Start with Windows enabled (on the next Windows start)."));
            SetStep(1, 1);

            // 3. Micro virtuel VB-Cable
            SetStep(2, 0);
            bool installedByUs = false;
            if (VbCableInstaller.IsDriverInstalled())
            {
                AddLog(VbCableInstaller.HasCableEndpoint()
                    ? T("✔ VB-Cable déjà installé : « CABLE Input » est prêt.",
                        "✔ VB-Cable already installed: \"CABLE Input\" is ready.")
                    : T("✔ VB-Cable déjà installé. « CABLE Input » apparaîtra après un redémarrage de Windows.",
                        "✔ VB-Cable already installed. \"CABLE Input\" will appear after a Windows restart."));
                SetStep(2, 1);
            }
            else
            {
                AddLog(T("→ Téléchargement de VB-Cable depuis vb-audio.com…",
                         "→ Downloading VB-Cable from vb-audio.com…"));
                var dir = await Task.Run(() => VbCableInstaller.DownloadAsync());
                AddLog(T("→ Installation du pilote (acceptez la fenêtre Windows qui demande les droits administrateur)…",
                         "→ Installing the driver (accept the Windows window that asks for administrator rights)…"));
                int code = await Task.Run(() => VbCableInstaller.RunSilentInstall(dir));
                installedByUs = true;
                AddLog(T($"  Fin de l'installation VB-Cable (code {code}).",
                         $"  End of the VB-Cable install (code {code})."));
                AddLog(T("→ Attente de l'apparition du micro virtuel dans Windows…",
                         "→ Waiting for the virtual microphone to appear in Windows…"));
                bool ready = await VbCableInstaller.WaitForEndpointAsync(20);
                if (ready || VbCableInstaller.IsDriverInstalled())
                {
                    AddLog(ready
                        ? T("✔ Micro virtuel VB-Cable installé : « CABLE Input » est prêt.",
                            "✔ VB-Cable virtual microphone installed: \"CABLE Input\" is ready.")
                        : T("✔ Pilote VB-Cable installé. Redémarrez Windows si « CABLE Input » n'apparaît pas.",
                            "✔ VB-Cable driver installed. Restart Windows if \"CABLE Input\" does not appear."));
                    SetStep(2, 1);
                }
                else
                {
                    AddLog(T("✖ Pilote non détecté. Vous pourrez l'installer plus tard depuis l'application PhoneMic.",
                             "✖ Driver not found. You can install it later from the PhoneMic app."));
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
                return hidden.Count > 0
                    ? T("✔ Micro virtuel prêt. VB-Cable est géré par PhoneMic (pas d'entrée séparée dans « Applications installées »).",
                        "✔ Virtual microphone ready. VB-Cable is managed by PhoneMic (no separate entry in Installed apps).")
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
            AddLog(T("✔ Raccourcis créés (menu Démarrer et Bureau).",
                     "✔ Shortcuts created (Start menu and Desktop)."));
            AddLog(T("✔ PhoneMic ajouté à « Applications installées » (désinstallation depuis les paramètres Windows).",
                     "✔ PhoneMic added to Installed apps (uninstall from Windows Settings)."));
            SetStep(3, 1);

            AddLog("");
            AddLog(T("Installation terminée. PhoneMic démarre maintenant.",
                     "Installation complete. PhoneMic starts now."));
            _btnInstall.Text = T("Relancer PhoneMic", "Restart PhoneMic");
            _btnInstall.Click += (s, e) => StartApp();
            await Task.Delay(800);
            StartApp();
        }
        catch (Exception ex)
        {
            AddLog(T("✖ Erreur : ", "✖ Error: ") + ex.Message);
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
            ?? throw new InvalidOperationException(T("PhoneMic.exe est absent de l'installeur.",
                                                     "PhoneMic.exe is missing from the installer."));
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
        var type = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException(T("WScript.Shell indisponible", "WScript.Shell unavailable"));
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic lnk = shell.CreateShortcut(lnkPath);
        lnk.TargetPath = target;
        lnk.WorkingDirectory = Path.GetDirectoryName(target);
        lnk.Description = T("PhoneMic — micro sans fil", "PhoneMic — wireless microphone");
        lnk.Save();
    }
}
