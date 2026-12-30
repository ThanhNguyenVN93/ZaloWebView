using System.Diagnostics;
using System.IO.Compression;
using ZaloWebView.Models;
using ZaloWebView.Services;

namespace ZaloWebView.Forms;

public sealed class SettingsForm : Form
{
    private readonly AppConfig _config;
    private readonly Func<Task>? _onClearCache;

    private readonly TextBox _txtSaveDir;
    private readonly ComboBox _cboSaveOrg;
    private readonly CheckBox _chkAskSaveLocation;
    private readonly CheckBox _chkAutoOpenOffice;
    private readonly CheckBox _chkScanBlobDefender;
    private readonly CheckBox _chkIntegrateShieldDm;
    private readonly TextBox _txtShieldDmPath;

    private readonly CheckBox _chkMinimizeToTray;
    private readonly CheckBox _chkMinimizeToTrayOnMinimize;
    private readonly CheckBox _chkStartWithWindows;
    private readonly CheckBox _chkExplorerMenu;
    private readonly CheckBox _chkSuppressFullScreen;

    private readonly CheckBox _chkGlobalHotkey;
    private readonly CheckBox _chkAutoPasteCapture;
    private readonly TextBox _txtNewPin;
    private readonly NumericUpDown _numAutoLock;

    public SettingsForm(AppConfig config, Func<Task>? onClearCache = null)
    {
        _config = config;
        _onClearCache = onClearCache;

        Text = $"ZaloWebView - Cài đặt [{_config.ProfileName}]";
        Size = new Size(640, 652);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9.2f);

        // 1. Nhóm Tải file & Lưu trữ
        var grpDownload = new GroupBox
        {
            Text = "1. Tải file & Lưu trữ",
            Left = 14, Top = 10, Width = 596, Height = 198,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        };
        var normalFont = new Font("Segoe UI", 9.2f, FontStyle.Regular);

        var lblSave = new Label { Text = "Thư mục gốc:", Left = 14, Top = 26, AutoSize = true, Font = normalFont };
        _txtSaveDir = new TextBox { Left = 14, Top = 47, Width = 290, Text = _config.SaveDirectory, Font = normalFont };
        var btnBrowse = new Button { Text = "Chọn...", Left = 310, Top = 45, Width = 68, Height = 26, Font = normalFont };
        btnBrowse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { SelectedPath = _txtSaveDir.Text };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _txtSaveDir.Text = dlg.SelectedPath;
            }
        };

        _cboSaveOrg = new ComboBox
        {
            Left = 384, Top = 46, Width = 198,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = normalFont
        };
        _cboSaveOrg.Items.AddRange(new object[]
        {
            "Theo ngày + loại (Năm\\Tháng\\Ngày\\Loại)",
            "Theo ngày (Năm\\Tháng\\Ngày)",
            "Theo tháng (Năm\\Tháng)",
            "Theo năm (Năm)",
            "Theo loại file",
            "Lưu thẳng vào thư mục"
        });
        _cboSaveOrg.SelectedIndex = _config.SaveOrganizationMode switch
        {
            "ByDate" => 1,
            "ByMonth" => 2,
            "ByYear" => 3,
            "ByType" => 4,
            "Direct" => 5,
            _ => 0
        };

        _chkAskSaveLocation = new CheckBox
        {
            Text = "Hỏi nơi lưu mỗi lần tải (Save As)",
            Left = 14, Top = 82, Width = 270, Checked = _config.AskSaveLocation, Font = normalFont
        };
        _chkAutoOpenOffice = new CheckBox
        {
            Text = "Tự mở PDF / Word / Excel khi tải xong",
            Left = 296, Top = 82, Width = 286, Checked = _config.AutoOpenOfficeFiles, Font = normalFont
        };
        _chkScanBlobDefender = new CheckBox
        {
            Text = "Quét Windows Defender cho file blob:",
            Left = 14, Top = 108, Width = 270, Checked = _config.ScanBlobWithDefender, Font = normalFont
        };
        _chkIntegrateShieldDm = new CheckBox
        {
            Text = "Đẩy link HTTP/HTTPS sang ShieldDM",
            Left = 296, Top = 108, Width = 286, Checked = _config.IntegrateShieldDm, Font = normalFont
        };

        var lblShieldPath = new Label { Text = "Đường dẫn ShieldDM.exe (để trống = tự dò):", Left = 14, Top = 138, AutoSize = true, Font = normalFont };
        _txtShieldDmPath = new TextBox
        {
            Left = 14, Top = 158, Width = 490, Font = normalFont,
            Text = _config.ShieldDmExePath,
            PlaceholderText = ShieldDmBridgeService.ResolveShieldDmExe(_config) ?? "Tự động dò..."
        };
        var btnBrowseShield = new Button { Text = "Chọn...", Left = 510, Top = 156, Width = 72, Height = 26, Font = normalFont };
        btnBrowseShield.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog { Filter = "ShieldDM.exe|ShieldDM.exe|Executable|*.exe" };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _txtShieldDmPath.Text = dlg.FileName;
            }
        };

        grpDownload.Controls.AddRange(new Control[]
        {
            lblSave, _txtSaveDir, btnBrowse, _cboSaveOrg,
            _chkAskSaveLocation, _chkAutoOpenOffice,
            _chkScanBlobDefender, _chkIntegrateShieldDm,
            lblShieldPath, _txtShieldDmPath, btnBrowseShield
        });

        // 2. Nhóm Hệ thống & Thông báo
        var grpSystem = new GroupBox
        {
            Text = "2. Hệ thống & Thông báo",
            Left = 14, Top = 216, Width = 596, Height = 118,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        };

        _chkMinimizeToTray = new CheckBox
        {
            Text = "Thu nhỏ xuống System Tray khi bấm (X)",
            Left = 14, Top = 24, Width = 275, Checked = _config.MinimizeToTrayOnClose, Font = normalFont
        };
        _chkMinimizeToTrayOnMinimize = new CheckBox
        {
            Text = "Thu nhỏ xuống Tray khi bấm Minimize (_)",
            Left = 296, Top = 24, Width = 292, Checked = _config.MinimizeToTrayOnMinimize, Font = normalFont
        };
        _chkStartWithWindows = new CheckBox
        {
            Text = "Tự khởi động cùng Windows (chạy ngầm)",
            Left = 14, Top = 52, Width = 275, Checked = _config.StartWithWindows, Font = normalFont
        };
        _chkExplorerMenu = new CheckBox
        {
            Text = "Menu chuột phải Explorer (Gửi qua Zalo)",
            Left = 296, Top = 52, Width = 286, Checked = _config.ExplorerContextMenu, Font = normalFont
        };
        _chkSuppressFullScreen = new CheckBox
        {
            Text = "Tắt thông báo khi chơi game / toàn màn hình",
            Left = 14, Top = 80, Width = 350, Checked = _config.SuppressNotificationsInFullScreen, Font = normalFont
        };

        grpSystem.Controls.AddRange(new Control[]
        {
            _chkMinimizeToTray, _chkMinimizeToTrayOnMinimize, _chkStartWithWindows, _chkExplorerMenu, _chkSuppressFullScreen
        });

        // 3. Nhóm Chụp màn hình & Bảo mật
        var grpSecurity = new GroupBox
        {
            Text = "3. Chụp màn hình & Bảo mật",
            Left = 14, Top = 342, Width = 596, Height = 122,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        };

        _chkGlobalHotkey = new CheckBox
        {
            Text = "Phím tắt chụp màn hình (Ctrl+Alt+S...)",
            Left = 14, Top = 26, Width = 275, Checked = _config.EnableGlobalScreenshotHotkey, Font = normalFont
        };
        _chkAutoPasteCapture = new CheckBox
        {
            Text = "Tự dán (Ctrl+V) vào chat sau khi chụp",
            Left = 296, Top = 26, Width = 286, Checked = _config.AutoPasteAfterScreenshot, Font = normalFont
        };

        var lblPin = new Label
        {
            Text = SecurityService.HasPin(_config)
                ? "Đổi mã PIN khóa màn hình (để trống = giữ nguyên):"
                : "Đặt mã PIN khóa màn hình (tùy chọn):",
            Left = 14, Top = 58, AutoSize = true, Font = normalFont
        };
        _txtNewPin = new TextBox
        {
            Left = 14, Top = 80, Width = 200, UseSystemPasswordChar = true,
            PlaceholderText = "Nhập mã PIN mới...", Font = normalFont
        };
        var btnClearPin = new Button { Text = "Xóa PIN", Left = 222, Top = 78, Width = 80, Height = 26, Font = normalFont };
        btnClearPin.Click += (_, _) =>
        {
            SecurityService.SetPin(_config, null);
            _txtNewPin.Text = string.Empty;
            MessageBox.Show(this, "Đã xóa mã PIN khóa màn hình.", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        var lblAutoLock = new Label { Text = "Tự khóa khi vắng mặt (phút, 0=tắt):", Left = 316, Top = 82, AutoSize = true, Font = normalFont };
        _numAutoLock = new NumericUpDown
        {
            Left = 524, Top = 79, Width = 58, Minimum = 0, Maximum = 120,
            Value = Math.Clamp(_config.AutoLockMinutes, 0, 120), Font = normalFont
        };

        grpSecurity.Controls.AddRange(new Control[]
        {
            _chkGlobalHotkey, _chkAutoPasteCapture, lblPin, _txtNewPin, btnClearPin, lblAutoLock, _numAutoLock
        });

        // 4. Nhóm Dữ liệu & Bảo trì
        var grpData = new GroupBox
        {
            Text = "4. Dữ liệu & Bảo trì",
            Left = 14, Top = 472, Width = 596, Height = 92,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        };

        var btnOpenLogs = new Button { Text = "Mở thư mục Log ẩn", Left = 14, Top = 24, Width = 142, Height = 28, Font = normalFont };
        btnOpenLogs.Click += (_, _) =>
        {
            try
            {
                string profileLogDir = Path.Combine(FeatureLogger.LogsRootDir, _config.ProfileName);
                Directory.CreateDirectory(profileLogDir);
                Process.Start(new ProcessStartInfo("explorer.exe", profileLogDir) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                FeatureLogger.Error("config", "Failed to open hidden logs folder from Settings.", ex);
            }
        };

        var btnClearCache = new Button { Text = "Xóa Cache (giữ login)", Left = 162, Top = 24, Width = 142, Height = 28, Font = normalFont };
        btnClearCache.Click += async (_, _) =>
        {
            if (_onClearCache == null) return;
            btnClearCache.Enabled = false;
            try
            {
                await _onClearCache();
                MessageBox.Show(this, "Đã xóa Disk Cache (phiên đăng nhập Zalo vẫn được giữ nguyên).", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                FeatureLogger.Error("webview", "Failed to clear disk cache.", ex);
                MessageBox.Show(this, $"Không thể xóa cache: {ex.Message}", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                btnClearCache.Enabled = true;
            }
        };

        var btnShortcut = new Button { Text = "Tạo shortcut Desktop", Left = 310, Top = 24, Width = 140, Height = 28, Font = normalFont };
        btnShortcut.Click += (_, _) => CreateDesktopShortcut();

        var btnBackupProfile = new Button { Text = "Sao lưu (.zip)", Left = 456, Top = 24, Width = 126, Height = 28, Font = normalFont };
        btnBackupProfile.Click += (_, _) => BackupProfileZip();

        var btnRestoreProfile = new Button { Text = "Khôi phục Profile (.zip)...", Left = 14, Top = 56, Width = 180, Height = 28, Font = normalFont };
        btnRestoreProfile.Click += (_, _) => RestoreProfileZip();

        var btnMoveData = new Button { Text = "Chuyển dữ liệu sang ổ khác (Junction)...", Left = 202, Top = 56, Width = 250, Height = 28, Font = normalFont };
        btnMoveData.Click += (_, _) => MoveDataDirectory();

        var btnAccounts = new Button { Text = "Quản lý tài khoản...", Left = 456, Top = 56, Width = 126, Height = 28, Font = normalFont };
        btnAccounts.Click += (_, _) =>
        {
            using var dlg = new AccountManagerForm(_config.ProfileName);
            dlg.ShowDialog(this);
        };

        grpData.Controls.AddRange(new Control[]
        {
            btnOpenLogs, btnClearCache, btnShortcut, btnBackupProfile, btnRestoreProfile, btnMoveData, btnAccounts
        });

        var btnSave = new Button { Text = "Lưu cài đặt", Left = 412, Top = 574, Width = 104, Height = 32, DialogResult = DialogResult.OK };
        var btnCancel = new Button { Text = "Hủy", Left = 524, Top = 574, Width = 86, Height = 32, DialogResult = DialogResult.Cancel };
        btnSave.Click += (_, _) => SaveChanges();

        Controls.AddRange(new Control[]
        {
            grpDownload, grpSystem, grpSecurity, grpData, btnSave, btnCancel
        });

        AcceptButton = btnSave;
        CancelButton = btnCancel;
    }

    private void SaveChanges()
    {
        if (!string.IsNullOrWhiteSpace(_txtSaveDir.Text))
        {
            _config.SaveDirectory = _txtSaveDir.Text.Trim();
        }
        _config.SaveOrganizationMode = _cboSaveOrg.SelectedIndex switch
        {
            1 => "ByDate",
            2 => "ByMonth",
            3 => "ByYear",
            4 => "ByType",
            5 => "Direct",
            _ => "ByDateAndType"
        };
        _config.AskSaveLocation = _chkAskSaveLocation.Checked;
        _config.AutoOpenOfficeFiles = _chkAutoOpenOffice.Checked;
        _config.ScanBlobWithDefender = _chkScanBlobDefender.Checked;
        _config.IntegrateShieldDm = _chkIntegrateShieldDm.Checked;
        _config.ShieldDmExePath = _txtShieldDmPath.Text.Trim();

        _config.MinimizeToTrayOnClose = _chkMinimizeToTray.Checked;
        _config.MinimizeToTrayOnMinimize = _chkMinimizeToTrayOnMinimize.Checked;
        _config.StartWithWindows = _chkStartWithWindows.Checked;
        _config.ExplorerContextMenu = _chkExplorerMenu.Checked;
        _config.SuppressNotificationsInFullScreen = _chkSuppressFullScreen.Checked;

        _config.EnableGlobalScreenshotHotkey = _chkGlobalHotkey.Checked;
        _config.AutoPasteAfterScreenshot = _chkAutoPasteCapture.Checked;
        _config.AutoLockMinutes = (int)_numAutoLock.Value;

        if (!string.IsNullOrWhiteSpace(_txtNewPin.Text))
        {
            SecurityService.SetPin(_config, _txtNewPin.Text);
        }

        ExplorerMenuService.Apply(_config.ExplorerContextMenu);
        StartupService.Apply(_config.StartWithWindows);
        ConfigService.Save(_config);
    }

    private void CreateDesktopShortcut()
    {
        try
        {
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ZaloWebView.exe");
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            bool isDefault = string.Equals(_config.ProfileName, "default", StringComparison.OrdinalIgnoreCase);
            string lnkName = isDefault ? "ZaloWebView.lnk" : $"ZaloWebView - {_config.ProfileName}.lnk";
            string lnkPath = Path.Combine(desktop, lnkName);
            string args = isDefault ? "" : $"--profile={_config.ProfileName}";

            string ps = $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{lnkPath.Replace("'", "''")}');" +
                        $"$s.TargetPath='{exePath.Replace("'", "''")}';" +
                        $"$s.Arguments='{args.Replace("'", "''")}';" +
                        $"$s.WorkingDirectory='{Path.GetDirectoryName(exePath)!.Replace("'", "''")}';" +
                        "$s.Save()";

            var psi = new ProcessStartInfo("powershell", $"-NoProfile -ExecutionPolicy Bypass -Command \"{ps}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(4000);
            FeatureLogger.Info("app", "Created Desktop shortcut.", $"Shortcut={lnkPath}");
            MessageBox.Show(this, $"Đã tạo shortcut: {lnkName}", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("app", "Failed to create Desktop shortcut.", ex);
            MessageBox.Show(this, $"Không thể tạo shortcut: {ex.Message}", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void BackupProfileZip()
    {
        string profileDir = Path.Combine(FeatureLogger.HiddenRootDir, "profiles", _config.ProfileName);
        if (!Directory.Exists(profileDir))
        {
            MessageBox.Show(this, "Chưa có dữ liệu profile để sao lưu.", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Filter = "ZIP Archive|*.zip",
            FileName = $"ZaloWebView_{_config.ProfileName}_{DateTime.Now:yyyyMMdd_HHmm}.zip"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            if (File.Exists(sfd.FileName)) File.Delete(sfd.FileName);

            int copied = 0;
            int skipped = 0;
            using (var zip = ZipFile.Open(sfd.FileName, ZipArchiveMode.Create))
            {
                foreach (string file in Directory.EnumerateFiles(profileDir, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetRelativePath(profileDir, file);
                    if (rel.Contains("Cache", StringComparison.OrdinalIgnoreCase) ||
                        rel.EndsWith("LOCK", StringComparison.OrdinalIgnoreCase) ||
                        rel.EndsWith("lockfile", StringComparison.OrdinalIgnoreCase))
                    {
                        skipped++;
                        continue;
                    }

                    try
                    {
                        var entry = zip.CreateEntry(rel, CompressionLevel.Optimal);
                        using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        using var dst = entry.Open();
                        src.CopyTo(dst);
                        copied++;
                    }
                    catch
                    {
                        skipped++;
                    }
                }
            }

            FeatureLogger.Info("config", "Backed up profile archive.",
                $"Target={sfd.FileName}\nCopied={copied}\nSkipped={skipped}");
            MessageBox.Show(this,
                $"Đã sao lưu profile ({copied} tệp, bỏ qua {skipped} tệp tạm/đang khóa):\n{sfd.FileName}",
                "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("config", "Failed to back up profile archive.", ex);
            MessageBox.Show(this, $"Không thể sao lưu profile: {ex.Message}", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void MoveDataDirectory()
    {
        string currentRoot = FeatureLogger.HiddenRootDir;
        using var dlg = new FolderBrowserDialog
        {
            Description = $"Chọn thư mục/ổ đĩa mới để chuyển dữ liệu (.zalowebview)\nHiện tại: {currentRoot}"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath)) return;

        string targetRoot = Path.Combine(dlg.SelectedPath.Trim(), ".zalowebview");
        if (string.Equals(Path.GetFullPath(currentRoot).TrimEnd('\\'), Path.GetFullPath(targetRoot).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Thư mục đích trùng với thư mục hiện tại.", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"ZaloWebView sẽ tạm đóng để chuyển toàn bộ dữ liệu (Profile + Logs) từ:\n{currentRoot}\n\nsang:\n{targetRoot}\n\nSau đó tạo Symbolic Link / Junction (mklink /J) và tự mở lại ngay. Tiếp tục?",
            "ZaloWebView - Chuyển thư mục dữ liệu",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (confirm != DialogResult.Yes) return;

        try
        {
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ZaloWebView.exe");
            int pid = Environment.ProcessId;
            string arg = $"--migrate-data=\"{currentRoot}|{targetRoot}|{pid}\"";

            Process.Start(new ProcessStartInfo(exePath, arg)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory
            });

            DialogResult = DialogResult.Cancel;
            Close();
            Application.Exit();
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("app", "Failed to start data migration process.", ex);
            MessageBox.Show(this, $"Không thể khởi chạy tiến trình chuyển dữ liệu: {ex.Message}", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RestoreProfileZip()
    {
        using var ofd = new OpenFileDialog
        {
            Filter = "ZIP Archive|*.zip",
            Title = "Chọn file sao lưu Profile (.zip)"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(ofd.FileName)) return;

        string profileDir = Path.Combine(FeatureLogger.HiddenRootDir, "profiles", _config.ProfileName);
        var confirm = MessageBox.Show(
            this,
            $"ZaloWebView sẽ tạm đóng để khôi phục dữ liệu cho profile [{_config.ProfileName}] từ:\n{Path.GetFileName(ofd.FileName)}\n\n(Phiên đăng nhập hiện tại của profile này sẽ được thay bằng bản sao lưu). Tiếp tục?",
            "ZaloWebView - Khôi phục Profile",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (confirm != DialogResult.Yes) return;

        try
        {
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ZaloWebView.exe");
            int pid = Environment.ProcessId;
            string arg = $"--restore-profile=\"{ofd.FileName}|{profileDir}|{pid}\"";

            Process.Start(new ProcessStartInfo(exePath, arg)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory
            });

            DialogResult = DialogResult.Cancel;
            Close();
            Application.Exit();
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("config", "Failed to start profile restore process.", ex);
            MessageBox.Show(this, $"Không thể khởi chạy tiến trình khôi phục: {ex.Message}", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
