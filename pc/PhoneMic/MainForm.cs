using System.Drawing.Drawing2D;
using NAudio.Wave;

namespace PhoneMic;

internal sealed class MainForm : Form
{
    private static readonly Color Bg = Color.FromArgb(18, 21, 28);
    private static readonly Color Card = Color.FromArgb(28, 33, 44);
    private static readonly Color TextMain = Color.FromArgb(240, 243, 248);
    private static readonly Color TextDim = Color.FromArgb(150, 160, 178);
    private static readonly Color Accent = Color.FromArgb(59, 130, 246);
    private static readonly Color Good = Color.FromArgb(34, 197, 94);
    private static readonly Color Warn = Color.FromArgb(245, 158, 11);
    private static readonly Color Kofi = Color.FromArgb(255, 94, 91);

    private static string T(string fr, string en) => Loc.T(fr, en);

    private readonly Config _config;
    private readonly AudioOutput _output = new();
    private readonly MicServer _server;
    private readonly NotifyIcon _tray;
    private readonly Icon _iconIdle = AppIcon.LoadIdle();
    private readonly Icon _iconActive = AppIcon.Create(Color.FromArgb(34, 197, 94));
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private readonly System.Windows.Forms.Timer _vuTimer = new() { Interval = 40 };
    private bool _reallyExit;
    private bool _installing;
    private bool _loading = true;

    // UI
    private Label _lblStatus = null!, _lblDetail = null!, _lblCable = null!;
    private Panel _dot = null!;
    private VuMeter _meter = null!;
    private ComboBox _cmbDevice = null!;
    private Button _btnInstallCable = null!;
    private CheckBox _chkStart = null!, _chkEcho = null!;
    private long _lastBytes;
    private DateTime _lastSample = DateTime.Now;
    private DateTime _lastDeviceRefresh = DateTime.MinValue;
    private string _deviceSignature = "";

    public MainForm(Config config)
    {
        _config = config;
        _server = new MicServer(_output, _config.TcpPort);

        Text = "PhoneMic";
        BackColor = Bg;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 10f);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(560, 606);
        Icon = _iconIdle;

        // Titre
        Controls.Add(new Label
        {
            Text = "PhoneMic", Font = new Font("Segoe UI Semibold", 22f), ForeColor = TextMain,
            AutoSize = true, Location = new Point(28, 22)
        });
        Controls.Add(new Label
        {
            Text = T("Votre téléphone devient le micro de ce PC, sans fil.",
                     "Your phone becomes the microphone of this PC, wirelessly."), ForeColor = TextDim,
            AutoSize = true, Location = new Point(30, 64)
        });

        // Bouton de soutien (Ko-fi)
        var btnKofi = new Button
        {
            Text = "☕ Buy Me a Coffee", FlatStyle = FlatStyle.Flat, BackColor = Kofi,
            ForeColor = Color.White, Location = new Point(372, 30), Size = new Size(160, 34),
            Font = new Font("Segoe UI Semibold", 9.5f), Cursor = Cursors.Hand, TabStop = false
        };
        btnKofi.FlatAppearance.BorderSize = 0;
        btnKofi.Click += (s, e) => OpenKofi();
        Controls.Add(btnKofi);

        // Carte de statut
        var card = new RoundedPanel { BackColor = Card, Location = new Point(28, 100), Size = new Size(504, 164) };
        _dot = new Panel { BackColor = Accent, Location = new Point(22, 28), Size = new Size(16, 16) };
        _dot.Paint += (s, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(_dot.BackColor);
            e.Graphics.FillEllipse(b, 0, 0, _dot.Width - 1, _dot.Height - 1);
        };
        _dot.BackColorChanged += (s, e) => _dot.Invalidate();
        card.Controls.Add(_dot);
        _lblStatus = new Label
        {
            Text = T("Démarrage…", "Starting…"), Font = new Font("Segoe UI Semibold", 14f), ForeColor = TextMain,
            AutoSize = true, Location = new Point(50, 22)
        };
        card.Controls.Add(_lblStatus);
        _lblDetail = new Label
        {
            Text = "", ForeColor = TextDim, AutoSize = false, Location = new Point(52, 56),
            Size = new Size(436, 44)
        };
        card.Controls.Add(_lblDetail);
        _meter = new VuMeter { Location = new Point(52, 108), Size = new Size(428, 38) };
        card.Controls.Add(_meter);
        Controls.Add(card);

        // Sortie audio
        Controls.Add(new Label
        {
            Text = T("Sortie audio (le micro virtuel apparaît comme entrée dans Windows)",
                     "Audio output (the virtual microphone appears as an input in Windows)"), ForeColor = TextDim,
            AutoSize = true, Location = new Point(30, 284)
        });
        _cmbDevice = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
            BackColor = Card, ForeColor = TextMain, Location = new Point(28, 310), Size = new Size(444, 32),
            DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 26
        };
        _cmbDevice.DrawItem += (s, e) =>
        {
            e.DrawBackground();
            if (e.Index >= 0)
            {
                bool sel = (e.State & DrawItemState.Selected) != 0;
                using var b = new SolidBrush(sel ? Accent : Card);
                e.Graphics.FillRectangle(b, e.Bounds);
                var text = _cmbDevice.Items[e.Index]?.ToString() ?? "";
                TextRenderer.DrawText(e.Graphics, text, _cmbDevice.Font, new Point(e.Bounds.X + 8, e.Bounds.Y + 4), TextMain);
            }
        };
        _cmbDevice.SelectedIndexChanged += (s, e) =>
        {
            if (_loading || _cmbDevice.SelectedItem == null) return;
            var dev = (OutputDevice)_cmbDevice.SelectedItem;
            _config.DeviceId = dev.Id;
            _config.Save();
            Log.Info("Sortie choisie: " + dev.Name);
            _output.SwitchDevice(dev.Id);
            UpdateCableWarning();
        };
        Controls.Add(_cmbDevice);

        var btnRefresh = new Button
        {
            Text = "↻", FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = TextMain,
            Location = new Point(478, 310), Size = new Size(54, 32), TabStop = false,
            Font = new Font("Segoe UI", 12f)
        };
        btnRefresh.FlatAppearance.BorderColor = Color.FromArgb(60, 68, 84);
        btnRefresh.Click += (s, e) => RefreshDevices(force: true);
        Controls.Add(btnRefresh);

        // Avertissement micro virtuel
        _lblCable = new Label
        {
            Text = "", ForeColor = Warn, AutoSize = false, Location = new Point(30, 350), Size = new Size(430, 40)
        };
        Controls.Add(_lblCable);
        _btnInstallCable = new Button
        {
            Text = T("Installer le micro virtuel", "Install the virtual microphone"), FlatStyle = FlatStyle.Flat, BackColor = Warn,
            ForeColor = Color.FromArgb(30, 20, 0), Location = new Point(30, 388), Size = new Size(220, 34),
            Visible = false, Font = new Font("Segoe UI Semibold", 10f)
        };
        _btnInstallCable.FlatAppearance.BorderSize = 0;
        _btnInstallCable.Click += async (s, e) => await InstallVbCableAsync();
        Controls.Add(_btnInstallCable);

        // Aide
        Controls.Add(new Label
        {
            Text = T(
                   "1. Installez l'application PhoneMic sur votre téléphone (Android).\n" +
                   "2. Ouvrez-la et activez « Connexion automatique ».\n" +
                   "3. Dès que le téléphone arrive sur le Wi-Fi de ce PC, le micro se connecte seul.\n" +
                   "   Dans vos applications (Discord, Zoom, Jeux…), choisissez « CABLE Output ».",
                   "1. Install the PhoneMic app on your phone (Android).\n" +
                   "2. Open it and turn on \"Automatic connection\".\n" +
                   "3. When the phone joins the Wi-Fi of this PC, the microphone connects by itself.\n" +
                   "   In your apps (Discord, Zoom, Games…), select \"CABLE Output\"."),
            ForeColor = TextDim, AutoSize = false, Location = new Point(30, 434), Size = new Size(504, 84),
            Font = new Font("Segoe UI", 9.5f)
        });

        // Bas de fenêtre
        _chkEcho = new CheckBox
        {
            Text = T("Réduction d'écho (enlève le son du PC entendu par le téléphone)",
                     "Echo reduction (removes PC sound picked up by the phone)"),
            ForeColor = TextMain, AutoSize = true,
            Location = new Point(30, 524), Checked = _config.EchoCancellation
        };
        _chkEcho.CheckedChanged += (s, e) =>
        {
            if (_loading) return;
            _config.EchoCancellation = _chkEcho.Checked;
            _config.Save();
            _output.EchoCancellation = _chkEcho.Checked;
            Log.Info("Réduction d'écho: " + (_chkEcho.Checked ? "activée" : "coupée"));
        };
        Controls.Add(_chkEcho);

        _chkStart = new CheckBox
        {
            Text = T("Lancer au démarrage de Windows", "Start with Windows"), ForeColor = TextMain, AutoSize = true,
            Location = new Point(30, 562), Checked = Autostart.IsEnabled()
        };
        _chkStart.CheckedChanged += (s, e) =>
        {
            if (_loading) return;
            Autostart.Set(_chkStart.Checked);
            _config.StartWithWindows = _chkStart.Checked;
            _config.Save();
        };
        Controls.Add(_chkStart);

        var btnHide = new Button
        {
            Text = T("Réduire dans la zone de notification", "Minimize to the notification area"), FlatStyle = FlatStyle.Flat, BackColor = Card,
            ForeColor = TextMain, Location = new Point(272, 556), Size = new Size(260, 34)
        };
        btnHide.FlatAppearance.BorderColor = Color.FromArgb(60, 68, 84);
        btnHide.Click += (s, e) => Hide();
        Controls.Add(btnHide);

        // Zone de notification
        var menu = new ContextMenuStrip();
        menu.Items.Add(T("Ouvrir PhoneMic", "Open PhoneMic"), null, (s, e) => ShowFromTray());
        menu.Items.Add("☕ Buy Me a Coffee", null, (s, e) => OpenKofi());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(T("Quitter", "Quit"), null, (s, e) => ExitApp());
        _tray = new NotifyIcon { Icon = _iconIdle, Text = T("PhoneMic — en attente", "PhoneMic — waiting"), Visible = true, ContextMenuStrip = menu };
        _tray.DoubleClick += (s, e) => ShowFromTray();

        Load += (s, e) =>
        {
            RefreshDevices(force: true);
            _output.EchoCancellation = _chkEcho.Checked;
            _loading = false;
            _server.Start();
            _lastSample = DateTime.Now;
            _lastBytes = 0;
            _timer.Tick += (s, e) => OnTick();
            _timer.Start();
            _vuTimer.Tick += (s, e) =>
            {
                var cur = _server.Current;
                var live = cur != null && (DateTime.Now - cur.LastFrameAt).TotalMilliseconds < 2500;
                _meter.Level = live ? cur!.Level : 0;
            };
            _vuTimer.Start();
        };
        FormClosing += (s, e) =>
        {
            if (e.CloseReason == CloseReason.WindowsShutDown || _reallyExit) return;
            e.Cancel = true;
            HideToTray();
        };
        Shown += (s, e) =>
        {
            if (Environment.GetCommandLineArgs().Contains("--minimized") && _config.StartMinimized)
                BeginInvoke(new Action(HideToTray));
        };
    }

    private static void OpenKofi()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppInfo.KofiUrl) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn("Ouverture Ko-fi impossible: " + ex.Message); }
    }

    private void HideToTray()
    {
        Hide();
        _tray.ShowBalloonTip(1500, "PhoneMic",
            T("PhoneMic continue de fonctionner en arrière-plan. Le micro reste prêt.",
              "PhoneMic keeps running in the background. The microphone stays ready."), ToolTipIcon.Info);
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void ExitApp()
    {
        _reallyExit = true;
        _timer.Stop();
        _vuTimer.Stop();
        _tray.Visible = false;
        _server.Dispose();
        _output.Dispose();
        Close();
        Application.Exit();
    }

    // ---------- Sortie audio ----------

    private void RefreshDevices(bool force = false)
    {
        if (!force && _cmbDevice.DroppedDown) return;
        var devices = _output.GetDevices();
        var sig = string.Join("|", devices.Select(d => d.Name));
        if (!force && sig == _deviceSignature) return;
        _deviceSignature = sig;

        var previous = _loading ? _config.DeviceId : (_cmbDevice.SelectedItem as OutputDevice)?.Id;
        string? target = _output.ResolveDevice(previous);
        if (target == null && devices.Count == 0) return;

        _loading = true;
        _cmbDevice.Items.Clear();
        int index = -1;
        for (int i = 0; i < devices.Count; i++)
        {
            _cmbDevice.Items.Add(devices[i]);
            if (devices[i].Id == target) index = i;
        }
        if (index >= 0) _cmbDevice.SelectedIndex = index;
        _loading = false;

        if (target != null && _output.ActiveDeviceName == null)
            _output.Start(target, new WaveFormat(48000, 16, 1));
        else if (target != null && previous != target)
            _output.SwitchDevice(target);

        UpdateCableWarning(devices);
    }

    private void UpdateCableWarning(List<OutputDevice>? devices = null)
    {
        devices ??= _output.GetDevices();
        var hasCable = devices.Any(d => d.Name.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase));
        if (hasCable || _installing)
        {
            _lblCable.Text = "";
            _btnInstallCable.Visible = false;
        }
        else
        {
            _lblCable.Text = T("Micro virtuel (VB-Cable) non détecté. Sans lui, le son sort par vos haut-parleurs seulement.",
                                "Virtual microphone (VB-Cable) not found. Without it, the sound only goes to your speakers.");
            _btnInstallCable.Visible = true;
        }
    }

    private async Task InstallVbCableAsync()
    {
        if (_installing) return;
        _installing = true;
        _btnInstallCable.Enabled = false;
        _lblCable.ForeColor = TextDim;
        var progress = new Progress<string>(m => _lblCable.Text = m);
        try
        {
            _lblCable.Text = T("Installation du micro virtuel…", "Installing the virtual microphone…");
            var dir = await Task.Run(() => VbCableInstaller.DownloadAsync(progress));
            UseWaitCursor = true;
            var code = await Task.Run(() => VbCableInstaller.RunSilentInstall(dir));
            UseWaitCursor = false;
            Log.Info($"Installation VB-Cable terminée (code {code})");
            _lblCable.Text = T("Micro virtuel installé. Recherche de « CABLE Input »…",
                                "Virtual microphone installed. Looking for \"CABLE Input\"…");
            bool ready = await VbCableInstaller.WaitForEndpointAsync(20);
            _deviceSignature = "";
            RefreshDevices(force: true);
            if (_output.ActiveIsVirtualCable)
            {
                _lblCable.ForeColor = Good;
                _lblCable.Text = T("Micro virtuel prêt : « CABLE Input » est sélectionné.",
                                    "Virtual microphone ready: \"CABLE Input\" is selected.");
            }
            else if (VbCableInstaller.IsDriverInstalled())
            {
                _lblCable.Text = T("Pilote installé. Redémarrez Windows si « CABLE Input » n'apparaît pas.",
                                    "Driver installed. Restart Windows if \"CABLE Input\" does not appear.");
            }
        }
        catch (Exception ex)
        {
            UseWaitCursor = false;
            Log.Error("Installation VB-Cable: " + ex.Message);
            _lblCable.ForeColor = Warn;
            _lblCable.Text = T("Installation impossible : ", "Installation failed: ") + ex.Message;
        }
        finally
        {
            _installing = false;
            _btnInstallCable.Enabled = true;
            _btnInstallCable.Visible = !_output.ActiveIsVirtualCable || !_output.GetDevices().Any(d => d.Name.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase));
            _btnInstallCable.Text = T("Réessayer l'installation", "Try the installation again");
        }
    }

    // ---------- Statut ----------

    private void OnTick()
    {
        if ((DateTime.Now - _lastDeviceRefresh).TotalSeconds > 3)
        {
            _lastDeviceRefresh = DateTime.Now;
            if (!_installing) RefreshDevices();
        }

        var info = _server.Current;
        var now = DateTime.Now;
        if (info != null && (now - info.LastFrameAt).TotalMilliseconds < 2500)
        {
            var dt = (now - _lastSample).TotalSeconds;
            double kbps = dt > 0.2 ? (info.Bytes - _lastBytes) * 8.0 / 1000.0 / dt : 0;
            _lastSample = now;
            _lastBytes = info.Bytes;

            _dot.BackColor = Good;
            _lblStatus.Text = T("Micro actif", "Microphone active");
            _lblDetail.Text = T(
                $"Téléphone connecté ({info.RemoteAddress}) · {info.SampleRate / 1000.0:0.#} kHz · {info.Channels} canal{(info.Channels > 1 ? "x" : "")} · {kbps:0} kbit/s",
                $"Phone connected ({info.RemoteAddress}) · {info.SampleRate / 1000.0:0.#} kHz · {info.Channels} channel{(info.Channels > 1 ? "s" : "")} · {kbps:0} kbit/s");
            _tray.Icon = _iconActive;
            _tray.Text = T("PhoneMic — micro actif", "PhoneMic — microphone active");
        }
        else if (info != null)
        {
            _dot.BackColor = Warn;
            _lblStatus.Text = T("Connexion figée…", "Connection stalled…");
            _lblDetail.Text = T(
                $"Le téléphone ({info.RemoteAddress}) n'envoie plus de son. Vérifiez le Wi-Fi.",
                $"The phone ({info.RemoteAddress}) sends no more sound. Check the Wi-Fi.");
            _tray.Icon = _iconIdle;
            _tray.Text = T("PhoneMic — connexion figée", "PhoneMic — connection stalled");
        }
        else
        {
            _dot.BackColor = Accent;
            _lblStatus.Text = T("En attente du téléphone", "Waiting for the phone");
            _lblDetail.Text = T("Prêt. Le téléphone se connecte tout seul dès qu'il arrive sur le Wi-Fi de ce PC.",
                                "Ready. The phone connects by itself as soon as it joins the Wi-Fi of this PC.");
            _tray.Icon = _iconIdle;
            _tray.Text = T("PhoneMic — en attente", "PhoneMic — waiting");
            _lastBytes = 0;
            _lastSample = now;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _vuTimer.Dispose();
            _tray.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Vu-mètre horizontal : niveau du micro sur une échelle de -60 à 0 dB.</summary>
internal sealed class VuMeter : Control
{
    private double _shown;
    private double _peak;
    private DateTime _peakAt = DateTime.MinValue;

    public VuMeter()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
    }

    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Level
    {
        get => _shown;
        set
        {
            if (Math.Abs(value - _shown) < 0.005) return;
            _shown = value;
            if (value >= _peak) { _peak = value; _peakAt = DateTime.Now; }
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        const int labelW = 52;
        int barX = 0, barY = 4, barW = Width - labelW, barH = 12;

        using (var bg = new SolidBrush(Color.FromArgb(15, 18, 25)))
        using (var path = RoundedPanel.Rounded(new Rectangle(barX, barY, barW - 1, barH - 1), 4))
            g.FillPath(bg, path);

        // Graduations
        using (var pen = new Pen(Color.FromArgb(55, 65, 82), 1))
        {
            for (int i = 1; i < 6; i++)
            {
                int x = barX + (int)((barW - 1) * i / 6.0);
                g.DrawLine(pen, x, barY, x, barY + barH - 1);
            }
        }

        if (_peakAt != DateTime.MinValue && (DateTime.Now - _peakAt).TotalMilliseconds > 900)
            _peak = Math.Max(0, _peak - 0.03);

        // Barre de niveau
        int w = (int)Math.Round((barW - 1) * Math.Clamp(_shown, 0, 1));
        if (w > 0)
        {
            var clip = g.Clip;
            g.SetClip(new Rectangle(barX, barY, w, barH));
            using var b = new LinearGradientBrush(new Point(barX, 0), new Point(barX + barW, 0),
                Color.FromArgb(34, 197, 94), Color.FromArgb(239, 68, 68));
            g.FillRectangle(b, barX, barY, barW - 1, barH);
            g.Clip = clip;
        }
        // Témoin de crête
        if (_peak > 0.01)
        {
            int px = barX + (int)Math.Round((barW - 1) * Math.Clamp(_peak, 0, 1));
            using var pen = new Pen(Color.FromArgb(240, 243, 248), 2);
            g.DrawLine(pen, px, barY - 1, px, barY + barH);
        }

        // Valeur en dB
        double db = _shown <= 0.001 ? -60 : _shown * 60 - 60;
        var txt = _shown <= 0.001 ? "−∞ dB" : (db > -60 ? $"{db:0} dB" : "−60 dB");
        using var tb = new SolidBrush(_shown > 0.85 ? Color.FromArgb(248, 113, 113) : Color.FromArgb(150, 160, 178));
        using var f = new Font("Segoe UI", 8.5f);
        g.DrawString(txt, f, tb, barX + barW + 6, barY - 2);

        using var dl = new SolidBrush(Color.FromArgb(150, 160, 178));
        using var f2 = new Font("Segoe UI", 7.5f);
        g.DrawString("−60", f2, dl, barX, barY + barH + 1);
        g.DrawString(Loc.T("Niveau d'entrée", "Input level"), f2, dl, barX + barW / 2 - 38, barY + barH + 1);
        g.DrawString("0", f2, dl, barX + barW - 8, barY + barH + 1);
    }
}

/// <summary>Panneau avec coins arrondis.</summary>
internal sealed class RoundedPanel : Panel
{
    public RoundedPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Rounded(rect, 14);
        using var b = new SolidBrush(BackColor);
        e.Graphics.FillPath(b, path);
        using var pen = new Pen(Color.FromArgb(48, 56, 72), 1);
        e.Graphics.DrawPath(pen, path);
    }

    public static GraphicsPath Rounded(Rectangle r, int radius)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
