using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using ZaloWebView.Models;
using ZaloWebView.Services;

namespace ZaloWebView.Forms;

public sealed class AccountManagerForm : Form
{
    private readonly string _currentProfile;
    private readonly ListView _listView;
    private readonly TextBox _txtNewProfile;
    private readonly Button _btnOpen;
    private readonly Button _btnShortcut;
    private readonly Button _btnDelete;

    public AccountManagerForm(string currentProfile)
    {
        _currentProfile = currentProfile;

        Text = "ZaloWebView - Quản lý tài khoản";
        Size = new Size(610, 430);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9.2f);

        var lblNote = new Label
        {
            Text = "Danh sách các tài khoản (Profile) đã lưu. Lưu ý: Đăng ký nick Zalo mới cần tạo trên app điện thoại trước khi quét QR.",
            Left = 14, Top = 10, Width = 566, Height = 34,
            ForeColor = Color.DimGray
        };

        _listView = new ListView
        {
            Left = 14, Top = 48, Width = 566, Height = 230,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            MultiSelect = false
        };
        _listView.Columns.Add("Profile", 120);
        _listView.Columns.Add("Tên Zalo", 190);
        _listView.Columns.Add("Trạng thái", 120);
        _listView.Columns.Add("Dung lượng", 110);
        _listView.DoubleClick += (_, _) => OpenSelectedProfile();
        _listView.SelectedIndexChanged += (_, _) => UpdateActionButtons();

        var lblNew = new Label { Text = "Tạo tài khoản mới (tên profile):", Left = 14, Top = 290, AutoSize = true };
        _txtNewProfile = new TextBox
        {
            Left = 14, Top = 312, Width = 220,
            PlaceholderText = "Vd: congty, canhan, banhang..."
        };
        var btnCreateAndOpen = new Button { Text = "Thêm & Đăng nhập", Left = 242, Top = 310, Width = 140, Height = 28 };
        btnCreateAndOpen.Click += (_, _) => CreateAndOpenProfile();

        _btnOpen = new Button { Text = "Mở / Chuyển tới", Left = 14, Top = 350, Width = 126, Height = 30 };
        _btnOpen.Click += (_, _) => OpenSelectedProfile();

        _btnShortcut = new Button { Text = "Tạo shortcut Desktop", Left = 148, Top = 350, Width = 148, Height = 30 };
        _btnShortcut.Click += (_, _) => CreateShortcutForSelected();

        _btnDelete = new Button { Text = "Xóa Profile", Left = 304, Top = 350, Width = 100, Height = 30 };
        _btnDelete.Click += (_, _) => DeleteSelectedProfile();

        var btnClose = new Button { Text = "Đóng", Left = 500, Top = 350, Width = 80, Height = 30, DialogResult = DialogResult.Cancel };

        Controls.AddRange(new Control[]
        {
            lblNote, _listView, lblNew, _txtNewProfile, btnCreateAndOpen,
            _btnOpen, _btnShortcut, _btnDelete, btnClose
        });

        CancelButton = btnClose;
        RefreshAccounts();
    }

    private void RefreshAccounts()
    {
        _listView.Items.Clear();
        string profilesRoot = Path.Combine(FeatureLogger.HiddenRootDir, "profiles");
        Directory.CreateDirectory(profilesRoot);

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "default", _currentProfile };
        foreach (string dir in Directory.GetDirectories(profilesRoot))
        {
            string? name = Path.GetFileName(dir);
            if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
        }

        foreach (string profile in names.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            string? zaloName = ReadStoredAccountName(profile);
            bool running = IsProfileRunning(profile);
            string status = string.Equals(profile, _currentProfile, StringComparison.OrdinalIgnoreCase)
                ? "Đang mở (Hiện tại)"
                : (running ? "Đang chạy" : "Đã tắt");

            string profileDir = Path.Combine(profilesRoot, profile);
            double sizeMb = GetDirectorySizeMb(profileDir);

            var lvi = new ListViewItem(profile);
            lvi.SubItems.Add(string.IsNullOrWhiteSpace(zaloName) ? "(Chưa đăng nhập)" : zaloName);
            lvi.SubItems.Add(status);
            lvi.SubItems.Add(Directory.Exists(profileDir) ? $"{sizeMb:F1} MB" : "0 MB");
            lvi.Tag = profile;
            _listView.Items.Add(lvi);
        }

        if (_listView.Items.Count > 0) _listView.Items[0].Selected = true;
        UpdateActionButtons();
    }

    private void UpdateActionButtons()
    {
        string? selected = GetSelectedProfile();
        bool hasSel = !string.IsNullOrWhiteSpace(selected);
        _btnOpen.Enabled = hasSel;
        _btnShortcut.Enabled = hasSel;
        _btnDelete.Enabled = hasSel &&
            !string.Equals(selected, _currentProfile, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(selected, "default", StringComparison.OrdinalIgnoreCase) &&
            !IsProfileRunning(selected!);
    }

    private string? GetSelectedProfile()
        => _listView.SelectedItems.Count > 0 ? _listView.SelectedItems[0].Tag as string : null;

    private void CreateAndOpenProfile()
    {
        string raw = _txtNewProfile.Text.Trim();
        string safe = string.Concat(raw.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_')).Trim('_');
        if (string.IsNullOrWhiteSpace(safe))
        {
            MessageBox.Show(this, "Hãy nhập tên profile hợp lệ (chữ, số, gạch dưới).", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        LaunchOrActivateProfile(safe);
        _txtNewProfile.Clear();
        RefreshAccounts();
    }

    private void OpenSelectedProfile()
    {
        string? profile = GetSelectedProfile();
        if (string.IsNullOrWhiteSpace(profile)) return;
        LaunchOrActivateProfile(profile);
        RefreshAccounts();
    }

    private static void LaunchOrActivateProfile(string profile)
    {
        if (IsProfileRunning(profile))
        {
            try
            {
                using var client = new NamedPipeClientStream(".", Program.GetActivationPipeName(profile), PipeDirection.Out);
                client.Connect(600);
                byte[] bytes = Encoding.UTF8.GetBytes("SHOW");
                client.Write(bytes, 0, bytes.Length);
                client.Flush();
                return;
            }
            catch { }
        }

        try
        {
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ZaloWebView.exe");
            string args = string.Equals(profile, "default", StringComparison.OrdinalIgnoreCase) ? "" : $"--profile={profile}";
            Process.Start(new ProcessStartInfo(exePath, args)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory
            });
            FeatureLogger.Info("app", "Launched profile from Account Manager.", $"Profile={profile}");
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("app", "Failed to launch profile from Account Manager.", ex, $"Profile={profile}");
        }
    }

    private void CreateShortcutForSelected()
    {
        string? profile = GetSelectedProfile();
        if (string.IsNullOrWhiteSpace(profile)) return;

        try
        {
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ZaloWebView.exe");
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            bool isDefault = string.Equals(profile, "default", StringComparison.OrdinalIgnoreCase);
            string lnkName = isDefault ? "ZaloWebView.lnk" : $"ZaloWebView - {profile}.lnk";
            string lnkPath = Path.Combine(desktop, lnkName);
            string args = isDefault ? "" : $"--profile={profile}";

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
            MessageBox.Show(this, $"Đã tạo shortcut: {lnkName}", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể tạo shortcut: {ex.Message}", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void DeleteSelectedProfile()
    {
        string? profile = GetSelectedProfile();
        if (string.IsNullOrWhiteSpace(profile)) return;

        var confirm = MessageBox.Show(
            this,
            $"Bạn có chắc chắn muốn xóa toàn bộ dữ liệu đăng nhập & cấu hình của profile [{profile}]?\n(Thao tác này không xóa tin nhắn trên máy chủ Zalo).",
            "ZaloWebView - Xóa Profile",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (confirm != DialogResult.Yes) return;

        try
        {
            string profileDir = Path.Combine(FeatureLogger.HiddenRootDir, "profiles", profile);
            if (Directory.Exists(profileDir)) Directory.Delete(profileDir, true);

            var sharedCfg = ConfigService.Load(_currentProfile);
            if (sharedCfg.AccountNames.Remove(profile))
            {
                ConfigService.Save(sharedCfg);
            }

            FeatureLogger.Info("app", "Deleted profile from Account Manager.", $"Profile={profile}");
            RefreshAccounts();
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("app", "Failed to delete profile.", ex, $"Profile={profile}");
            MessageBox.Show(this, $"Không thể xóa profile (có thể đang được mở): {ex.Message}", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static bool IsProfileRunning(string profile)
    {
        string safe = string.Concat(profile.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        if (string.IsNullOrWhiteSpace(safe)) safe = "default";
        if (Mutex.TryOpenExisting($@"Local\ZaloWebView_Mutex_{safe}", out var m))
        {
            m.Dispose();
            return true;
        }
        return false;
    }

    private static string? ReadStoredAccountName(string profile)
    {
        try
        {
            if (!File.Exists(ConfigService.ConfigPath)) return null;
            var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigService.ConfigPath));
            if (cfg?.AccountNames != null && cfg.AccountNames.TryGetValue(profile, out var name))
            {
                return name;
            }
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static double GetDirectorySizeMb(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return 0;
            long total = 0;
            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(file).Length; } catch { }
            }
            return total / (1024.0 * 1024.0);
        }
        catch
        {
            return 0;
        }
    }
}
