using System.Text.Json;

namespace PhoneMic;

internal sealed class Config
{
    public string? DeviceId { get; set; } = null;
    public bool StartWithWindows { get; set; } = true;
    public bool StartMinimized { get; set; } = true;
    public bool EchoCancellation { get; set; } = true;
    public int TcpPort { get; set; } = AppInfo.TcpPort;

    public static Config Load()
    {
        try
        {
            if (File.Exists(AppInfo.ConfigPath))
                return JsonSerializer.Deserialize<Config>(File.ReadAllText(AppInfo.ConfigPath)) ?? new Config();
        }
        catch (Exception ex) { Log.Warn("Config illisible: " + ex.Message); }
        return new Config();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppInfo.DataDir);
            File.WriteAllText(AppInfo.ConfigPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Log.Warn("Écriture config impossible: " + ex.Message); }
    }
}
