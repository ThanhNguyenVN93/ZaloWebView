using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using ZaloWebView.Models;

namespace ZaloWebView.Services;

public static class DownloadService
{
    private static readonly HashSet<string> OfficeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".csv", ".txt"
    };

    private static readonly ConcurrentDictionary<string, (string SourceUrl, DateTimeOffset RecordedAt)> BlobOriginMap = new(StringComparer.Ordinal);
    private static readonly ConcurrentQueue<(string Url, long ContentLength, string? FileName, string? ContentType, DateTimeOffset RecordedAt)> RecentHttpResources = new();
    private static readonly ConcurrentDictionary<string, DateTimeOffset> RecentUrlDedupe = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string> DownloadedFilesIndex = new(StringComparer.OrdinalIgnoreCase);

    public static void RefreshDownloadedIndex(string saveDirectory)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(saveDirectory) || !Directory.Exists(saveDirectory)) return;
            foreach (string file in Directory.EnumerateFiles(saveDirectory, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    DownloadedFilesIndex[name] = file;
                }
            }
        }
        catch
        {
            // Ignore indexing errors
        }
    }

    public static void RegisterDownloadedFile(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath)) return;
        string name = Path.GetFileName(fullPath);
        if (!string.IsNullOrWhiteSpace(name))
        {
            DownloadedFilesIndex[name] = fullPath;
        }
    }

    public static Dictionary<string, string> FindDownloadedPaths(IEnumerable<string> fileNames)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in fileNames)
        {
            string name = Path.GetFileName(raw?.Trim() ?? string.Empty);
            if (string.IsNullOrWhiteSpace(name)) continue;

            if (DownloadedFilesIndex.TryGetValue(name, out string? path) && File.Exists(path))
            {
                result[raw!] = path;
            }
        }
        return result;
    }

    public static List<string> GetRecentDownloadedFiles(int maxCount = 10)
    {
        try
        {
            return DownloadedFilesIndex.Values
                .Where(File.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(File.GetLastWriteTime)
                .Take(maxCount)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    public static bool IsIndexedDownloadedPath(string path, string saveDirectory)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        if (DownloadedFilesIndex.Values.Any(v => string.Equals(v, path, StringComparison.OrdinalIgnoreCase)))
            return true;

        try
        {
            string fullSave = Path.GetFullPath(saveDirectory).TrimEnd('\\') + "\\";
            string fullPath = Path.GetFullPath(path);
            return fullPath.StartsWith(fullSave, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static void RegisterRecentHttpResource(string url, long contentLength, string? headerFileName, string? contentType = null)
    {
        if (string.IsNullOrWhiteSpace(url)) return;

        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (RecentUrlDedupe.TryGetValue(url, out var lastSeen) && (now - lastSeen).TotalSeconds < 3)
        {
            return;
        }
        RecentUrlDedupe[url] = now;
        if (RecentUrlDedupe.Count > 120)
        {
            var cutoff = now.AddSeconds(-15);
            foreach (var kv in RecentUrlDedupe)
            {
                if (kv.Value < cutoff) RecentUrlDedupe.TryRemove(kv.Key, out _);
            }
        }

        RecentHttpResources.Enqueue((url, contentLength, headerFileName, contentType, now));

        while (RecentHttpResources.Count > 60 && RecentHttpResources.TryDequeue(out _)) { }

        FeatureLogger.Info("download", "Observed candidate file HTTP response.",
            $"ContentLength={contentLength}\nContentType={contentType}\nHeaderFile={headerFileName}\nUrl={TruncateUri(url)}");
    }

    public static void RegisterBlobOrigin(string blobUrl, string sourceUrl)
    {
        if (string.IsNullOrWhiteSpace(blobUrl) || string.IsNullOrWhiteSpace(sourceUrl)) return;
        BlobOriginMap[blobUrl] = (sourceUrl, DateTimeOffset.UtcNow);

        // Prune stale entries older than 5 minutes
        DateTimeOffset cutoff = DateTimeOffset.UtcNow.AddMinutes(-5);
        foreach (var kv in BlobOriginMap)
        {
            if (kv.Value.RecordedAt < cutoff)
            {
                BlobOriginMap.TryRemove(kv.Key, out _);
            }
        }

        FeatureLogger.Info("download", "Captured blob origin URL from page.",
            $"BlobUrl={blobUrl}\nSourceUrl={TruncateUri(sourceUrl)}");
    }

    public static async void HandleDownloadStarting(
        CoreWebView2 core,
        CoreWebView2DownloadStartingEventArgs args,
        AppConfig config,
        IWin32Window? owner = null,
        Action<string>? onLocalDownloadCompleted = null)
    {
        var deferral = args.GetDeferral();
        try
        {
            string url = args.DownloadOperation.Uri ?? string.Empty;
            bool isBlob = url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase);

            string rawName = Path.GetFileName(args.ResultFilePath);
            if (string.IsNullOrWhiteSpace(rawName))
            {
                rawName = $"zalo_file_{DateTime.Now:yyyyMMdd_HHmmss}";
            }

            long totalBytes = args.DownloadOperation.TotalBytesToReceive.HasValue
                ? (long)args.DownloadOperation.TotalBytesToReceive.Value
                : -1;

            // Direction 1: Resolve real HTTP/HTTPS URL (direct or captured from blob origin) and hand off to ShieldDM
            string? effectiveHttpUrl = null;
            if (!isBlob && Uri.TryCreate(url, UriKind.Absolute, out var directUri) &&
                (directUri.Scheme == Uri.UriSchemeHttp || directUri.Scheme == Uri.UriSchemeHttps))
            {
                effectiveHttpUrl = url;
            }
            else if (isBlob && BlobOriginMap.TryRemove(url, out var mapped))
            {
                effectiveHttpUrl = mapped.SourceUrl;
                FeatureLogger.Info("download", "Matched blob download to original CDN URL.",
                    $"File={rawName}\nBlobUrl={url}\nSourceUrl={TruncateUri(effectiveHttpUrl)}");
            }
            else if (isBlob)
            {
                effectiveHttpUrl = FindMatchingRecentHttpResource(totalBytes, rawName);
                if (!string.IsNullOrWhiteSpace(effectiveHttpUrl))
                {
                    FeatureLogger.Info("download", "Matched blob download to C# WebResourceResponseReceived URL.",
                        $"File={rawName}\nTotalBytes={totalBytes}\nSourceUrl={TruncateUri(effectiveHttpUrl)}");
                }
                else
                {
                    var recentSummary = string.Join(" | ", RecentHttpResources.ToArray()
                        .Where(x => x.RecordedAt >= DateTimeOffset.UtcNow.AddSeconds(-30))
                        .TakeLast(5)
                        .Select(x => $"{x.ContentLength}B [{x.ContentType}] {x.FileName ?? "-"} {TruncateUri(x.Url)}"));
                    FeatureLogger.Warn("download", "Could not resolve blob download to any HTTP URL.",
                        $"File={rawName}\nTotalBytes={totalBytes}\nRecentCandidates={recentSummary}");
                }
            }

            if (!string.IsNullOrWhiteSpace(effectiveHttpUrl) && config.IntegrateShieldDm)
            {
                string cookies = await BuildCookieHeaderAsync(core, effectiveHttpUrl);
                string ua = core.Settings.UserAgent;
                bool sent = await ShieldDmBridgeService.TrySendDownloadAsync(
                    config,
                    effectiveHttpUrl,
                    rawName,
                    "https://chat.zalo.me/",
                    ua,
                    cookies,
                    totalBytes);

                if (sent)
                {
                    args.Cancel = true;
                    FeatureLogger.Info("download", "Delegated download to ShieldDM.",
                        $"File={rawName}\nSourceType={(isBlob ? "blob->http" : "http")}\nTotalBytes={totalBytes}\nUri={TruncateUri(effectiveHttpUrl)}");
                    return;
                }
            }

            // Direction 2 (Fallback): Save locally via WebView2, then scan/open
            string saveFolder = ResolveTargetFolder(config, rawName);
            Directory.CreateDirectory(saveFolder);

            string cleanName = SanitizeFileName(rawName);
            string baseTarget = Path.Combine(saveFolder, cleanName);

            if (totalBytes > 0 && File.Exists(baseTarget) && new FileInfo(baseTarget).Length == totalBytes)
            {
                if (!config.AskSaveLocation)
                {
                    args.Cancel = true;
                    FeatureLogger.Info("download", "Skipped duplicate download; identical file already exists.",
                        $"File={cleanName}\nTargetPath={baseTarget}\nTotalBytes={totalBytes}");
                    RegisterDownloadedFile(baseTarget);
                    if (config.AutoOpenOfficeFiles && IsOfficeOrPdf(baseTarget))
                    {
                        TryOpenWithDefaultApp(baseTarget);
                    }
                    else
                    {
                        onLocalDownloadCompleted?.Invoke(baseTarget);
                    }
                    return;
                }

                var choice = MessageBox.Show(
                    owner,
                    $"File \"{cleanName}\" đã được tải trước đó tại:\n{baseTarget}\n\n• Yes: Mở file có sẵn ngay\n• No: Chọn nơi lưu bản mới (Save As)\n• Cancel: Hủy",
                    "ZaloWebView - File đã tồn tại",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Information);

                if (choice == DialogResult.Yes)
                {
                    args.Cancel = true;
                    TryOpenWithDefaultApp(baseTarget);
                    return;
                }
                if (choice == DialogResult.Cancel)
                {
                    args.Cancel = true;
                    return;
                }
            }

            string defaultTarget = GetUniquePath(baseTarget);
            string targetPath = defaultTarget;

            if (config.AskSaveLocation)
            {
                using var sfd = new SaveFileDialog
                {
                    InitialDirectory = saveFolder,
                    FileName = Path.GetFileName(defaultTarget),
                    Filter = "All files (*.*)|*.*"
                };
                if (sfd.ShowDialog(owner) != DialogResult.OK || string.IsNullOrWhiteSpace(sfd.FileName))
                {
                    args.Cancel = true;
                    FeatureLogger.Info("download", "User cancelled Save As dialog.", $"File={rawName}");
                    return;
                }
                targetPath = sfd.FileName;
            }

            args.ResultFilePath = targetPath;
            args.Handled = true;

            FeatureLogger.Info("download", "Download started in WebView2 (fallback/local).",
                $"File={Path.GetFileName(targetPath)}\nTargetPath={targetPath}\nSourceType={(isBlob ? "blob" : "http")}\nTotalBytes={totalBytes}\nUri={TruncateUri(url)}");

            var op = args.DownloadOperation;
            op.StateChanged += async (_, _) =>
            {
                if (op.State == CoreWebView2DownloadState.Completed)
                {
                    long received = op.BytesReceived;
                    RegisterDownloadedFile(targetPath);
                    FeatureLogger.Info("download", "Download completed.",
                        $"TargetPath={targetPath}\nBytesReceived={received}");

                    if (isBlob && config.ScanBlobWithDefender)
                    {
                        await ScanWithDefenderAsync(targetPath);
                    }

                    if (config.AutoOpenOfficeFiles && IsOfficeOrPdf(targetPath))
                    {
                        TryOpenWithDefaultApp(targetPath);
                    }
                    else
                    {
                        onLocalDownloadCompleted?.Invoke(targetPath);
                    }
                }
                else if (op.State == CoreWebView2DownloadState.Interrupted)
                {
                    FeatureLogger.Warn("download", "Download interrupted.",
                        $"TargetPath={targetPath}\nReason={op.InterruptReason}");
                }
            };
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("download", "Error while handling DownloadStarting.", ex);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private static string? FindMatchingRecentHttpResource(long totalBytes, string fileName)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset cutoff = now.AddSeconds(-30);
        var items = RecentHttpResources.ToArray();

        for (int i = items.Length - 1; i >= 0; i--)
        {
            var item = items[i];
            if (item.RecordedAt < cutoff) continue;

            if (!string.IsNullOrWhiteSpace(item.FileName) &&
                string.Equals(item.FileName, fileName, StringComparison.OrdinalIgnoreCase))
                return item.Url;

            if (totalBytes > 0 && item.ContentLength == totalBytes)
                return item.Url;
        }

        // Secondary match: decoded URL contains the filename, or single non-image/non-font candidate within 5s
        DateTimeOffset tightCutoff = now.AddSeconds(-5);
        for (int i = items.Length - 1; i >= 0; i--)
        {
            var item = items[i];
            if (item.RecordedAt < tightCutoff) continue;

            string decodedUrl = Uri.UnescapeDataString(item.Url);
            if (!string.IsNullOrWhiteSpace(fileName) &&
                decodedUrl.Contains(fileName, StringComparison.OrdinalIgnoreCase))
                return item.Url;
        }

        var recentNonMedia = items
            .Where(x => x.RecordedAt >= tightCutoff &&
                        (string.IsNullOrWhiteSpace(x.ContentType) ||
                         (!x.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) &&
                          !x.ContentType.StartsWith("font/", StringComparison.OrdinalIgnoreCase))))
            .ToArray();

        if (recentNonMedia.Length == 1)
            return recentNonMedia[0].Url;

        return null;
    }

    private static async Task<string> BuildCookieHeaderAsync(CoreWebView2 core, string url)
    {
        try
        {
            var cookies = await core.CookieManager.GetCookiesAsync(url);
            if (cookies == null || cookies.Count == 0) return string.Empty;
            return string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}"));
        }
        catch
        {
            return string.Empty;
        }
    }

    private static async Task ScanWithDefenderAsync(string filePath)
    {
        string defenderPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Windows Defender",
            "MpCmdRun.exe");

        if (!File.Exists(defenderPath))
        {
            FeatureLogger.Warn("download", "MpCmdRun.exe not found; skipped Defender scan.", $"File={filePath}");
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = defenderPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-Scan");
            psi.ArgumentList.Add("-ScanType");
            psi.ArgumentList.Add("3");
            psi.ArgumentList.Add("-File");
            psi.ArgumentList.Add(filePath);

            using var proc = Process.Start(psi);
            if (proc == null) return;

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await proc.WaitForExitAsync(cts.Token);
            FeatureLogger.Info("download", "Windows Defender scan finished for blob file.",
                $"File={filePath}\nExitCode={proc.ExitCode}");
        }
        catch (Exception ex)
        {
            FeatureLogger.Warn("download", "Defender scan failed or timed out.", $"File={filePath}\nError={ex.Message}");
        }
    }

    public static string GetAccountSaveRoot(AppConfig config)
    {
        string profile = string.IsNullOrWhiteSpace(config.ProfileName) ? "default" : SanitizeFileName(config.ProfileName);
        return Path.Combine(config.SaveDirectory, profile);
    }

    private static string ResolveTargetFolder(AppConfig config, string fileName)
    {
        string accountRoot = GetAccountSaveRoot(config);
        string mode = config.SaveOrganizationMode ?? "ByDateAndType";
        DateTime now = DateTime.Now;
        string category = GetFileCategoryFolder(fileName);

        if (string.Equals(mode, "ByDateAndType", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(accountRoot, now.ToString("yyyy"), now.ToString("yyyy-MM"), now.ToString("yyyy-MM-dd"), category);
        }

        if (string.Equals(mode, "ByDate", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(accountRoot, now.ToString("yyyy"), now.ToString("yyyy-MM"), now.ToString("yyyy-MM-dd"));
        }

        if (string.Equals(mode, "ByMonth", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(accountRoot, now.ToString("yyyy"), now.ToString("yyyy-MM"));
        }

        if (string.Equals(mode, "ByYear", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(accountRoot, now.ToString("yyyy"));
        }

        if (string.Equals(mode, "ByType", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(accountRoot, category);
        }

        return accountRoot;
    }

    private static string GetFileCategoryFolder(string fileName)
    {
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".csv" or ".txt" => "Documents",
            ".mp4" or ".mov" or ".avi" or ".mkv" or ".webm" => "Videos",
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".jxl" => "Images",
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "Archives",
            _ => "Others"
        };
    }

    private static bool IsOfficeOrPdf(string path)
        => OfficeExtensions.Contains(Path.GetExtension(path));

    private static void TryOpenWithDefaultApp(string filePath)
    {
        try
        {
            Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
            FeatureLogger.Info("download", "Auto-opened downloaded office/PDF file.", $"File={filePath}");
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("download", "Failed to auto-open downloaded file.", ex, $"File={filePath}");
        }
    }

    private static string GetUniquePath(string fullPath)
    {
        if (!File.Exists(fullPath)) return fullPath;

        string dir = Path.GetDirectoryName(fullPath)!;
        string name = Path.GetFileNameWithoutExtension(fullPath);
        string ext = Path.GetExtension(fullPath);

        int idx = 1;
        string candidate;
        do
        {
            candidate = Path.Combine(dir, $"{name} ({idx}){ext}");
            idx++;
        } while (File.Exists(candidate));

        return candidate;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }

    private static string TruncateUri(string uri)
        => uri.Length <= 240 ? uri : uri[..240] + "...";
}
