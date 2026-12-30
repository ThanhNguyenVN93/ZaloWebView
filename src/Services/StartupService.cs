using Microsoft.Win32;

namespace ZaloWebView.Services;

public static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "ZaloWebView";

    public static void Apply(bool enabled)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key == null)
            {
                FeatureLogger.Warn("startup", "Could not open HKCU Run registry key.");
                return;
            }

            if (enabled)
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    FeatureLogger.Warn("startup", "ProcessPath is empty; cannot register startup.");
                    return;
                }
                string cmd = $"\"{exePath}\" --minimized";
                key.SetValue(AppValueName, cmd);
                FeatureLogger.Info("startup", "Registered app to start with Windows.", $"Command={cmd}");
            }
            else
            {
                if (key.GetValue(AppValueName) != null)
                {
                    key.DeleteValue(AppValueName, throwOnMissingValue: false);
                    FeatureLogger.Info("startup", "Removed app from Windows startup.");
                }
            }
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("startup", $"Failed to update Windows startup (enabled={enabled}).", ex);
        }
    }
}
