using Microsoft.Win32;

namespace PhoneMic;

internal static class Autostart
{
    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AppInfo.RunKey);
            return key?.GetValue(AppInfo.RunValueName) != null;
        }
        catch { return false; }
    }

    public static void Set(bool enabled, string? exePath = null)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(AppInfo.RunKey);
            if (enabled)
            {
                exePath ??= Environment.ProcessPath ?? AppInfo.InstalledExe;
                key.SetValue(AppInfo.RunValueName, $"\"{exePath}\" --minimized");
            }
            else
            {
                key.DeleteValue(AppInfo.RunValueName, false);
            }
        }
        catch (Exception ex) { Log.Warn("Autostart: " + ex.Message); }
    }
}
