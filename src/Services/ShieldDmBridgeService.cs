using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using ZaloWebView.Models;

namespace ZaloWebView.Services;

public static class ShieldDmBridgeService
{
    private const string PipeName = "ShieldDM_IPC_Pipe";

    public static string? ResolveShieldDmExe(AppConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.ShieldDmExePath) && File.Exists(config.ShieldDmExePath))
            return config.ShieldDmExePath;

        string[] candidates =
        {
            @"D:\code\Download_Manager_Research\dist\ShieldDM.exe",
            @"D:\code\Download_Manager_Research\src\ShieldDM\bin\Release\net8.0\ShieldDM.exe",
            @"D:\code\Download_Manager_Research\src\ShieldDM\bin\Debug\net8.0\ShieldDM.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ShieldDM", "ShieldDM.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ShieldDM", "ShieldDM.exe")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    public static async Task<bool> TrySendDownloadAsync(
        AppConfig config,
        string url,
        string? fileName,
        string? referrer,
        string? userAgent,
        string? cookies,
        long sizeBytes)
    {
        if (!config.IntegrateShieldDm) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        string payload = JsonSerializer.Serialize(new
        {
            type = "extension_download",
            url,
            fileName,
            referrer,
            userAgent,
            cookies,
            sizeBytes = sizeBytes > 0 ? sizeBytes : 0L,
            showDialog = true
        });

        if (await TrySendToPipeAsync(payload, 800))
        {
            FeatureLogger.Info("shielddm", "Forwarded HTTP download to running ShieldDM instance.",
                $"File={fileName}\nUrl={Truncate(url)}");
            return true;
        }

        string? exePath = ResolveShieldDmExe(config);
        if (string.IsNullOrWhiteSpace(exePath))
        {
            FeatureLogger.Warn("shielddm", "ShieldDM.exe not found; falling back to WebView2 download.",
                $"Url={Truncate(url)}");
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(exePath)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory
            });
            FeatureLogger.Info("shielddm", "Launched ShieldDM.exe to receive download.", $"Exe={exePath}");
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("shielddm", "Failed to launch ShieldDM.exe.", ex, $"Exe={exePath}");
            return false;
        }

        for (int i = 0; i < 10; i++)
        {
            await Task.Delay(400);
            if (await TrySendToPipeAsync(payload, 600))
            {
                FeatureLogger.Info("shielddm", "Forwarded HTTP download to ShieldDM after launch.",
                    $"File={fileName}\nUrl={Truncate(url)}");
                return true;
            }
        }

        FeatureLogger.Warn("shielddm", "Timed out waiting for ShieldDM_IPC_Pipe; falling back to WebView2.");
        return false;
    }

    private static async Task<bool> TrySendToPipeAsync(string jsonPayload, int timeoutMs)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            await client.ConnectAsync(timeoutMs);
            byte[] bytes = Encoding.UTF8.GetBytes(jsonPayload);
            await client.WriteAsync(bytes);
            await client.FlushAsync();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string Truncate(string s)
        => s.Length <= 240 ? s : s[..240] + "...";
}
