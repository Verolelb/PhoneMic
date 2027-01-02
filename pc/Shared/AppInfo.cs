namespace PhoneMic;

/// <summary>Constantes partagées entre l'application PC, l'installeur et le protocole.</summary>
public static class AppInfo
{
    public const string ProductName = "PhoneMic";
    public const string Version = "1.1.0";
    public const int TcpPort = 47811; // audio (TCP)
    public const int UdpPort = 47812; // découverte (UDP broadcast)
    public const string BeaconPrefix = "PHONEMIC|1|";
    public const string ProbeMessage = "PHONEMIC_PROBE";
    public const string Magic = "PMIC";
    public const string KofiUrl = "https://ko-fi.com/Y1S32DARR7";

    public static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductName);

    public static string ConfigPath => Path.Combine(DataDir, "config.json");
    public static string LogPath => Path.Combine(DataDir, "phonemic.log");

    public static string InstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", ProductName);

    public static string InstalledExe => Path.Combine(InstallDir, "PhoneMic.exe");

    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RunValueName = "PhoneMic";

    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PhoneMic";
    public static string VbCableOwnedMarker => Path.Combine(InstallDir, "vbcable.owned");
    public static string VbCableHiddenMarker => Path.Combine(InstallDir, "vbcable.hidden");
}
