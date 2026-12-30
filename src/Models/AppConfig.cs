namespace ZaloWebView.Models;

public sealed class AppConfig
{
    public string ProfileName { get; set; } = "default";
    public string SaveDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "ZaloWebViewFiles");
    public string SaveOrganizationMode { get; set; } = "ByDateAndType";
    public bool AutoOpenOfficeFiles { get; set; } = true;
    public bool AskSaveLocation { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool MinimizeToTrayOnMinimize { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
    public bool EnableGlobalScreenshotHotkey { get; set; } = true;
    public bool AutoPasteAfterScreenshot { get; set; } = true;
    public bool IntegrateShieldDm { get; set; } = true;
    public string ShieldDmExePath { get; set; } = string.Empty;
    public bool ScanBlobWithDefender { get; set; } = true;
    public string? PinHash { get; set; }
    public string? PinSalt { get; set; }
    public double ZoomFactor { get; set; } = 1.0;
    public bool DoNotDisturb { get; set; } = false;
    public bool MuteAudio { get; set; } = false;
    public bool SuppressNotificationsInFullScreen { get; set; } = true;
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public int? WindowWidth { get; set; }
    public int? WindowHeight { get; set; }
    public bool IsMaximized { get; set; } = false;
    public int AutoLockMinutes { get; set; } = 0;
    public bool ExplorerContextMenu { get; set; } = true;
    public Dictionary<string, string> AccountNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
