using System.Diagnostics;
using System.IO.Compression;
using System.IO.Pipes;
using System.Text;
using ZaloWebView.Forms;
using ZaloWebView.Services;

namespace ZaloWebView;

internal static class Program
{
    public static string GetActivationPipeName(string profileName)
    {
        string safe = string.Concat(profileName.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        if (string.IsNullOrWhiteSpace(safe)) safe = "default";
        return $"ZaloWebView_Activate_{safe}";
    }

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        string? migrateArg = args.FirstOrDefault(a => a.StartsWith("--migrate-data=", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(migrateArg))
        {
            RunDataMigration(migrateArg["--migrate-data=".Length..]);
            return;
        }

        string? restoreArg = args.FirstOrDefault(a => a.StartsWith("--restore-profile=", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(restoreArg))
        {
            RunProfileRestore(restoreArg["--restore-profile=".Length..]);
            return;
        }

        string? profileArg = args.FirstOrDefault(a => a.StartsWith("--profile=", StringComparison.OrdinalIgnoreCase));
        string profileName = !string.IsNullOrWhiteSpace(profileArg)
            ? profileArg["--profile=".Length..].Trim()
            : "default";
        if (string.IsNullOrWhiteSpace(profileName)) profileName = "default";

        FeatureLogger.CurrentProfile = profileName;
        var config = ConfigService.Load(profileName);

        string? sendFileArg = args.FirstOrDefault(a => a.StartsWith("--send-file=", StringComparison.OrdinalIgnoreCase));
        string? sendFilePath = !string.IsNullOrWhiteSpace(sendFileArg)
            ? sendFileArg["--send-file=".Length..].Trim().Trim('"')
            : null;

        string safeProfile = string.Concat(config.ProfileName.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        if (string.IsNullOrWhiteSpace(safeProfile)) safeProfile = "default";

        bool openAccounts = args.Any(a => a.Equals("--accounts", StringComparison.OrdinalIgnoreCase));
        bool openSettings = args.Any(a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase));

        using var singleInstanceMutex = new Mutex(true, $@"Local\ZaloWebView_Mutex_{safeProfile}", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            string signal = !string.IsNullOrWhiteSpace(sendFilePath)
                ? $"SEND|{sendFilePath}"
                : (openAccounts ? "ACCOUNTS" : (openSettings ? "SETTINGS" : "SHOW"));
            TrySignalExistingInstance(GetActivationPipeName(config.ProfileName), signal);
            FeatureLogger.Info("app", "Second instance detected; signaled active instance.", $"Signal={signal}");
            return;
        }

        JumpListService.RegisterTaskbarTasks();

        ExplorerMenuService.Apply(config.ExplorerContextMenu);
        FeatureLogger.CleanupOldLogs(14);
        FeatureLogger.Info("app", "ZaloWebView starting.",
            $"Args={string.Join(" ", args)}\nHiddenRoot={FeatureLogger.HiddenRootDir}");

        bool startMinimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        Application.ThreadException += (_, e) =>
            FeatureLogger.Error("app", "Unhandled UI thread exception.", e.Exception);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            FeatureLogger.Error("app", "Unhandled domain exception.", e.ExceptionObject as Exception);

        Application.Run(new MainForm(config, startMinimized, sendFilePath, openAccounts, openSettings));
    }

    public static bool IsProfileRunning(string profileName)
    {
        string safe = string.Concat(profileName.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        if (string.IsNullOrWhiteSpace(safe)) safe = "default";
        if (Mutex.TryOpenExisting($@"Local\ZaloWebView_Mutex_{safe}", out var m))
        {
            m.Dispose();
            return true;
        }
        return false;
    }

    public static bool TrySendPipeCommand(string profileName, string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", GetActivationPipeName(profileName), PipeDirection.Out);
            client.Connect(500);
            byte[] bytes = Encoding.UTF8.GetBytes(command);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TrySignalExistingInstance(string pipeName, string signal)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            client.Connect(800);
            byte[] bytes = Encoding.UTF8.GetBytes(signal);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
        }
        catch
        {
            // Ignore if existing instance is still initializing or closing
        }
    }

    private static void RunDataMigration(string spec)
    {
        string[] parts = spec.Split('|');
        if (parts.Length < 3) return;

        string source = parts[0].Trim();
        string target = parts[1].Trim();
        int.TryParse(parts[2], out int parentPid);

        try
        {
            if (parentPid > 0)
            {
                try
                {
                    using var parent = Process.GetProcessById(parentPid);
                    parent.WaitForExit(10000);
                }
                catch { }
            }

            // Ensure all other ZaloWebView instances (e.g., secondary profiles) are closed so WebView2 releases file locks
            int selfPid = Environment.ProcessId;
            foreach (var proc in Process.GetProcessesByName("ZaloWebView"))
            {
                try
                {
                    if (proc.Id != selfPid)
                    {
                        proc.CloseMainWindow();
                        if (!proc.WaitForExit(3000))
                        {
                            proc.Kill(entireProcessTree: true);
                            proc.WaitForExit(3000);
                        }
                    }
                }
                catch { }
                finally { proc.Dispose(); }
            }

            Thread.Sleep(1000);

            if (Directory.Exists(source))
            {
                CopyDirectoryWithRetry(source, target);
                DeleteDirectoryOrJunction(source);
            }
            else
            {
                Directory.CreateDirectory(target);
            }

            string pointerFile = Path.Combine(AppContext.BaseDirectory, "data-root.path");
            string localPointer = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ZaloWebView",
                "data-root.path");

            bool junctionCreated = TryCreateJunction(source, target);
            if (!junctionCreated)
            {
                try
                {
                    File.WriteAllText(pointerFile, target, Encoding.UTF8);
                }
                catch
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(localPointer)!);
                    File.WriteAllText(localPointer, target, Encoding.UTF8);
                }
            }
            else
            {
                try { if (File.Exists(pointerFile)) File.Delete(pointerFile); } catch { }
                try { if (File.Exists(localPointer)) File.Delete(localPointer); } catch { }
            }

            FeatureLogger.Info("app", "Migrated data directory successfully.",
                $"Source={source}\nTarget={target}\nMethod={(junctionCreated ? "Junction(mklink /J)" : "PointerFile")}");

            MessageBox.Show(
                $"Đã chuyển dữ liệu ZaloWebView sang:\n{target}\n\nPhương thức: {(junctionCreated ? "Directory Junction (mklink /J)" : "Cấu hình đường dẫn trực tiếp")}",
                "ZaloWebView",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Không thể chuyển toàn bộ thư mục dữ liệu:\n{ex.Message}",
                "ZaloWebView",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ZaloWebView.exe");
            try
            {
                Process.Start(new ProcessStartInfo(exePath)
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory
                });
            }
            catch { }
        }
    }

    private static void CopyDirectoryWithRetry(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (string dir in Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, dir);
            Directory.CreateDirectory(Path.Combine(targetDir, rel));
        }

        foreach (string file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, file);
            string dest = Path.Combine(targetDir, rel);
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    File.Copy(file, dest, overwrite: true);
                    break;
                }
                catch when (attempt < 4)
                {
                    Thread.Sleep(400);
                }
            }
        }
    }

    private static void DeleteDirectoryOrJunction(string path)
    {
        var info = new DirectoryInfo(path);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            Directory.Delete(path, false);
        }
        else
        {
            Directory.Delete(path, true);
        }
    }

    private static bool TryCreateJunction(string linkPath, string targetPath)
    {
        try
        {
            string? parent = Path.GetDirectoryName(linkPath);
            if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);

            var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkPath}\" \"{targetPath}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            proc.WaitForExit(5000);
            return proc.ExitCode == 0 && Directory.Exists(linkPath);
        }
        catch
        {
            return false;
        }
    }

    private static void RunProfileRestore(string spec)
    {
        string[] parts = spec.Split('|');
        if (parts.Length < 3) return;

        string zipPath = parts[0].Trim();
        string profileDir = parts[1].Trim();
        int.TryParse(parts[2], out int parentPid);

        try
        {
            if (parentPid > 0)
            {
                try
                {
                    using var parent = Process.GetProcessById(parentPid);
                    parent.WaitForExit(10000);
                }
                catch { }
            }

            // Ensure all other ZaloWebView instances (e.g., secondary profiles) are closed so WebView2 releases file locks
            int selfPid = Environment.ProcessId;
            foreach (var proc in Process.GetProcessesByName("ZaloWebView"))
            {
                try
                {
                    if (proc.Id != selfPid)
                    {
                        proc.CloseMainWindow();
                        if (!proc.WaitForExit(3000))
                        {
                            proc.Kill(entireProcessTree: true);
                            proc.WaitForExit(3000);
                        }
                    }
                }
                catch { }
                finally { proc.Dispose(); }
            }

            Thread.Sleep(1000);

            if (!File.Exists(zipPath))
            {
                throw new FileNotFoundException("Không tìm thấy file sao lưu .zip.", zipPath);
            }

            if (Directory.Exists(profileDir))
            {
                for (int i = 0; i < 5; i++)
                {
                    try
                    {
                        Directory.Delete(profileDir, true);
                        break;
                    }
                    catch when (i < 4)
                    {
                        Thread.Sleep(400);
                    }
                }
            }

            Directory.CreateDirectory(profileDir);
            ZipFile.ExtractToDirectory(zipPath, profileDir, overwriteFiles: true);

            FeatureLogger.Info("config", "Restored profile from backup archive.",
                $"Zip={zipPath}\nProfileDir={profileDir}");

            MessageBox.Show(
                $"Đã khôi phục dữ liệu profile thành công từ:\n{Path.GetFileName(zipPath)}",
                "ZaloWebView",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Không thể khôi phục profile:\n{ex.Message}",
                "ZaloWebView",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ZaloWebView.exe");
            try
            {
                Process.Start(new ProcessStartInfo(exePath)
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory
                });
            }
            catch { }
        }
    }
}
