using System.Diagnostics;
using Microsoft.Win32;

namespace ZaloWebView.Services;

public static class ExplorerMenuService
{
    private const string FileShellKey = @"Software\Classes\*\shell\ZaloWebViewSend";
    private const string DirShellKey = @"Software\Classes\Directory\shell\ZaloWebViewSend";

    public static void Apply(bool enable)
    {
        string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ZaloWebView.exe");
        string sendToShortcut = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.SendTo),
            "ZaloWebView.lnk");

        if (enable)
        {
            bool registryOk = false;
            try
            {
                RegisterVerb(FileShellKey, exePath);
                RegisterVerb(DirShellKey, exePath);
                registryOk = true;
                FeatureLogger.Info("config", "Registered Explorer context menu (HKCU).", $"Exe={exePath}");
            }
            catch (Exception ex)
            {
                FeatureLogger.Warn("config", "HKCU Explorer context menu registration failed; falling back to SendTo.", ex.Message);
            }

            // Always ensure SendTo shortcut exists as a reliable fallback (especially on Windows 11 compact context menu)
            EnsureSendToShortcut(sendToShortcut, exePath, isFallbackOnly: !registryOk);
        }
        else
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(FileShellKey, throwOnMissingSubKey: false);
                Registry.CurrentUser.DeleteSubKeyTree(DirShellKey, throwOnMissingSubKey: false);
                FeatureLogger.Info("config", "Removed Explorer context menu (HKCU).");
            }
            catch (Exception ex)
            {
                FeatureLogger.Warn("config", "Failed to remove HKCU Explorer context menu.", ex.Message);
            }

            try
            {
                if (File.Exists(sendToShortcut))
                {
                    File.Delete(sendToShortcut);
                    FeatureLogger.Info("config", "Removed SendTo fallback shortcut.", $"Shortcut={sendToShortcut}");
                }
            }
            catch { }
        }
    }

    private static void RegisterVerb(string keyPath, string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        key.SetValue(string.Empty, "Gửi qua ZaloWebView");
        key.SetValue("Icon", $"\"{exePath}\",0");

        using var cmd = key.CreateSubKey("command");
        cmd.SetValue(string.Empty, $"\"{exePath}\" --send-file=\"%1\"");
    }

    private static void EnsureSendToShortcut(string lnkPath, string exePath, bool isFallbackOnly)
    {
        try
        {
            if (File.Exists(lnkPath)) return;

            string ps = $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{lnkPath.Replace("'", "''")}');" +
                        $"$s.TargetPath='{exePath.Replace("'", "''")}';" +
                        $"$s.Arguments='--send-file=\"%1\"';" +
                        $"$s.WorkingDirectory='{Path.GetDirectoryName(exePath)!.Replace("'", "''")}';" +
                        "$s.Save()";

            var psi = new ProcessStartInfo("powershell", $"-NoProfile -ExecutionPolicy Bypass -Command \"{ps}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(3500);

            if (File.Exists(lnkPath))
            {
                FeatureLogger.Info("config", isFallbackOnly ? "Registered SendTo fallback shortcut." : "Registered SendTo shortcut.",
                    $"Shortcut={lnkPath}");
            }
        }
        catch (Exception ex)
        {
            FeatureLogger.Warn("config", "Failed to create SendTo shortcut.", ex.Message);
        }
    }
}
