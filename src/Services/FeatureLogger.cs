using System.Runtime.InteropServices;
using System.Text;

namespace ZaloWebView.Services;

/// <summary>
/// Writes structured, daily log files into a hidden ".zalowebview\logs\{feature}\{yyyy-MM-dd}.log" folder.
/// </summary>
public static class FeatureLogger
{
    private static readonly object SyncLock = new();
    private static string? _hiddenRootDir;
    private static string? _logsRootDir;

    public static string CurrentProfile { get; set; } = "default";
    public static string? CurrentAccountName { get; set; }

    public static string HiddenRootDir
    {
        get
        {
            EnsureInitialized();
            return _hiddenRootDir!;
        }
    }

    public static string LogsRootDir
    {
        get
        {
            EnsureInitialized();
            return _logsRootDir!;
        }
    }

    private static void EnsureInitialized()
    {
        if (_hiddenRootDir != null && _logsRootDir != null) return;

        lock (SyncLock)
        {
            if (_hiddenRootDir != null && _logsRootDir != null) return;

            string baseDir = AppContext.BaseDirectory;
            string localAppRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ZaloWebView");
            string pointerFile = File.Exists(Path.Combine(baseDir, "data-root.path"))
                ? Path.Combine(baseDir, "data-root.path")
                : Path.Combine(localAppRoot, "data-root.path");
            string candidate = Path.Combine(baseDir, ".zalowebview");

            if (File.Exists(pointerFile))
            {
                try
                {
                    string custom = File.ReadAllText(pointerFile).Trim();
                    if (!string.IsNullOrWhiteSpace(custom))
                    {
                        candidate = custom;
                    }
                }
                catch { }
            }

            try
            {
                Directory.CreateDirectory(candidate);
                SetHiddenAttribute(candidate);
                // Probe write access
                string probe = Path.Combine(candidate, ".write_test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
            }
            catch
            {
                candidate = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ZaloWebView",
                    ".zalowebview");
                Directory.CreateDirectory(candidate);
                SetHiddenAttribute(candidate);
            }

            // Resolve Junction / ReparsePoint to real physical path using Win32 GetFinalPathNameByHandleW
            candidate = ResolveFinalPhysicalPath(candidate);

            _hiddenRootDir = candidate;
            _logsRootDir = Path.Combine(_hiddenRootDir, "logs");
            Directory.CreateDirectory(_logsRootDir);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetFinalPathNameByHandleW(
        IntPtr hFile,
        StringBuilder lpszFilePath,
        uint cchFilePath,
        uint dwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private static string ResolveFinalPhysicalPath(string path)
    {
        try
        {
            const uint fileReadEa = 0x0008;
            const uint fileShareAll = 0x0001 | 0x0002 | 0x0004;
            const uint openExisting = 3;
            const uint flagBackupSemantics = 0x02000000;

            IntPtr h = CreateFileW(path, fileReadEa, fileShareAll, IntPtr.Zero, openExisting, flagBackupSemantics, IntPtr.Zero);
            if (h == IntPtr.Zero || h == new IntPtr(-1)) return path;
            try
            {
                var sb = new StringBuilder(1024);
                uint len = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, 0);
                if (len > 0 && len < sb.Capacity)
                {
                    string resolved = sb.ToString();
                    if (resolved.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                        resolved = @"\\" + resolved[8..];
                    else if (resolved.StartsWith(@"\\?\", StringComparison.Ordinal))
                        resolved = resolved[4..];

                    if (Directory.Exists(resolved))
                        return resolved;
                }
            }
            finally
            {
                CloseHandle(h);
            }
        }
        catch { }
        return path;
    }

    private static void SetHiddenAttribute(string dirPath)
    {
        try
        {
            var info = new DirectoryInfo(dirPath);
            if ((info.Attributes & FileAttributes.Hidden) == 0)
            {
                info.Attributes |= FileAttributes.Hidden;
            }
        }
        catch
        {
            // Ignore if filesystem does not allow setting Hidden attribute
        }
    }

    public static void Info(string feature, string message, string? details = null)
        => Write("INFO", feature, message, details);

    public static void CleanupOldLogs(int keepDays = 14)
    {
        try
        {
            EnsureInitialized();
            DateTime cutoff = DateTime.Now.AddDays(-Math.Max(1, keepDays));
            int deleted = 0;

            foreach (string file in Directory.EnumerateFiles(_logsRootDir!, "*.log", SearchOption.AllDirectories))
            {
                try
                {
                    if (File.GetLastWriteTime(file) < cutoff)
                    {
                        File.Delete(file);
                        deleted++;
                    }
                }
                catch
                {
                    // Ignore locked or inaccessible log files
                }
            }

            if (deleted > 0)
            {
                Info("app", "Cleaned up expired log files.", $"Deleted={deleted}\nKeepDays={keepDays}");
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    public static void Warn(string feature, string message, string? details = null)
        => Write("WARN", feature, message, details);

    public static void Error(string feature, string message, Exception? ex = null, string? details = null)
    {
        string? combined = details;
        if (ex != null)
        {
            string exText = $"{ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}";
            combined = string.IsNullOrWhiteSpace(combined) ? exText : $"{combined}\n{exText}";
        }
        Write("ERROR", feature, message, combined);
    }

    private static void Write(string level, string feature, string message, string? details)
    {
        try
        {
            EnsureInitialized();
            string safeProfile = SanitizeFolderName(CurrentProfile);
            string safeFeature = SanitizeFolderName(feature);
            string featureDir = Path.Combine(_logsRootDir!, safeProfile, safeFeature);
            Directory.CreateDirectory(featureDir);

            DateTimeOffset now = DateTimeOffset.Now;
            string logPath = Path.Combine(featureDir, $"{now:yyyy-MM-dd}.log");

            string accTag = string.IsNullOrWhiteSpace(CurrentAccountName)
                ? safeProfile
                : $"{safeProfile} | {CurrentAccountName}";

            var sb = new StringBuilder();
            sb.Append('[').Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz")).Append("] ");
            sb.Append('[').Append(level).Append("] ");
            sb.Append('[').Append(accTag).Append("] ");
            sb.Append('[').Append(safeFeature).Append("] ");
            sb.AppendLine(message);

            if (!string.IsNullOrWhiteSpace(details))
            {
                foreach (string line in details.Replace("\r\n", "\n").Split('\n'))
                {
                    sb.Append("    ").AppendLine(line);
                }
            }

            lock (SyncLock)
            {
                File.AppendAllText(logPath, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Never crash the app because of logging I/O
        }
    }

    private static string SanitizeFolderName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "general";
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Trim().ToLowerInvariant().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "general" : cleaned;
    }
}
