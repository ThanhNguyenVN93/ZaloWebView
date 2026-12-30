using System.Text.Json;
using ZaloWebView.Models;

namespace ZaloWebView.Services;

public static class ConfigService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static readonly object SyncLock = new();

    public static string ConfigPath => Path.Combine(FeatureLogger.HiddenRootDir, "config.json");

    public static AppConfig Load(string activeProfile = "default")
    {
        string profile = string.IsNullOrWhiteSpace(activeProfile) ? "default" : activeProfile;
        lock (SyncLock)
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    string json = File.ReadAllText(ConfigPath);
                    var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOpts);
                    if (cfg != null)
                    {
                        cfg.ProfileName = profile;
                        cfg.AccountNames ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        FeatureLogger.Info("config", "Loaded shared app configuration.", $"Path={ConfigPath}\nActiveProfile={profile}\nSaveDir={cfg.SaveDirectory}");
                        return cfg;
                    }
                }
            }
            catch (Exception ex)
            {
                FeatureLogger.Error("config", "Failed to load configuration; using defaults.", ex);
            }

            var defaults = new AppConfig { ProfileName = profile };
            Save(defaults);
            return defaults;
        }
    }

    public static void Save(AppConfig config)
    {
        lock (SyncLock)
        {
            try
            {
                Directory.CreateDirectory(FeatureLogger.HiddenRootDir);
                string json = JsonSerializer.Serialize(config, JsonOpts);
                File.WriteAllText(ConfigPath, json);
                FeatureLogger.Info("config", "Saved shared app configuration.",
                    $"Path={ConfigPath}\nActiveProfile={config.ProfileName}\nMinimizeToTray={config.MinimizeToTrayOnClose}\nMinimizeToTrayOnMin={config.MinimizeToTrayOnMinimize}");
            }
            catch (Exception ex)
            {
                FeatureLogger.Error("config", "Failed to save configuration.", ex);
            }
        }
    }
}
