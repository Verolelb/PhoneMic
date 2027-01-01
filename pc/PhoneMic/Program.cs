namespace PhoneMic;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            Uninstaller.Run(quiet: args.Any(a => string.Equals(a, "--quiet", StringComparison.OrdinalIgnoreCase)),
                elevatedRetry: args.Any(a => string.Equals(a, "--elevated", StringComparison.OrdinalIgnoreCase)));
            return;
        }

        using var mutex = new Mutex(true, "PhoneMic.Server.SingleInstance", out bool createdNew);
        if (!createdNew) return; // déjà lancé (zone de notification)

        ApplicationConfiguration.Initialize();
        Log.Info($"PhoneMic {AppInfo.Version} démarre (PID {Environment.ProcessId})");
        try
        {
            var config = Config.Load();
            if (config.StartWithWindows && Autostart.IsEnabled())
            {
                // rien : l'entrée de démarrage est déjà en place
            }
            Application.Run(new MainForm(config));
        }
        catch (Exception ex)
        {
            Log.Error("Erreur fatale: " + ex);
            MessageBox.Show(Loc.T("PhoneMic a rencontré une erreur :\n", "PhoneMic encountered an error:\n") + ex.Message, "PhoneMic",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
