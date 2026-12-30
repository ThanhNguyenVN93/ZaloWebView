using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.IO.Compression;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;
using ZaloWebView.Models;
using ZaloWebView.Services;

namespace ZaloWebView.Forms;

public sealed class MainForm : Form
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyScreenshotId = 0x1001;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint FlashwAll = 3;
    private const uint FlashwTimerNoFg = 12;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FlashWInfo pwfi);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo plii);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashWInfo
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    private readonly AppConfig _config;
    private readonly WebView2 _webView;
    private readonly NotifyIcon _trayIcon;
    private readonly Panel _lockPanel;
    private readonly Panel _privacyPanel;
    private readonly TextBox _txtPinUnlock;
    private readonly Label _lblLockError;
    private readonly bool _startMinimized;
    private string? _pendingSendFile;
    private readonly bool _openAccountsOnLoad;
    private readonly bool _openSettingsOnLoad;

    private bool _allowExit;
    private bool _isLocked;
    private bool _isPrivacyBlurred;
    private Bitmap? _privacyBlurBitmap;
    private bool _hotkeyRegistered;
    private bool _isWebFullScreen;
    private FormBorderStyle _prevBorderStyle = FormBorderStyle.Sizable;
    private FormWindowState _prevWindowState = FormWindowState.Normal;
    private readonly CancellationTokenSource _pipeCts = new();
    private string _activeHotkeyLabel = "Ctrl+Alt+S";
    private ToolStripMenuItem? _captureMenuItem;
    private ToolStripMenuItem? _dndMenuItem;
    private ToolStripMenuItem? _muteMenuItem;
    private ToolStripMenuItem? _topMostMenuItem;
    private string _lastUnreadCount = string.Empty;
    private readonly Icon _baseTrayIcon;
    private Icon? _badgeIcon;
    private readonly System.Windows.Forms.Timer _idleLockTimer;
    private int _perfTickCounter;
    private bool _loggedInitialPerf;
    private Panel? _toastPanel;
    private System.Windows.Forms.Timer? _toastTimer;

    public MainForm(
        AppConfig config,
        bool startMinimized,
        string? initialSendFile = null,
        bool openAccountsOnLoad = false,
        bool openSettingsOnLoad = false)
    {
        _config = config;
        _startMinimized = startMinimized;
        _pendingSendFile = initialSendFile;
        _openAccountsOnLoad = openAccountsOnLoad;
        _openSettingsOnLoad = openSettingsOnLoad;

        Text = FormatAppTitle(null);
        Size = new Size(1160, 760);
        MinimumSize = new Size(800, 560);
        StartPosition = FormStartPosition.CenterScreen;
        RestoreWindowPlacement();
        KeyPreview = true;

        _webView = new WebView2 { Dock = DockStyle.Fill };
        Controls.Add(_webView);

        // Lock screen overlay panel
        bool isDark = IsWindowsDarkMode();
        ApplyDarkTitleBar(Handle, isDark);

        _lockPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = isDark ? Color.FromArgb(24, 25, 30) : Color.FromArgb(242, 245, 250),
            Visible = false
        };
        var lockCard = new Panel
        {
            Size = new Size(340, 210),
            BackColor = isDark ? Color.FromArgb(36, 38, 46) : Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };
        var lblLockTitle = new Label
        {
            Text = "ZaloWebView đang khóa",
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            ForeColor = isDark ? Color.White : Color.FromArgb(30, 30, 30),
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Top,
            Height = 46
        };
        _txtPinUnlock = new TextBox
        {
            Left = 35, Top = 65, Width = 270,
            Font = new Font("Segoe UI", 11f),
            BackColor = isDark ? Color.FromArgb(48, 50, 60) : Color.White,
            ForeColor = isDark ? Color.White : Color.Black,
            UseSystemPasswordChar = true,
            PlaceholderText = "Nhập mã PIN để mở khóa..."
        };
        var btnUnlock = new Button
        {
            Text = "Mở khóa",
            Left = 35, Top = 108, Width = 270, Height = 36,
            BackColor = Color.FromArgb(0, 104, 255),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold)
        };
        _lblLockError = new Label
        {
            Text = "",
            ForeColor = Color.Crimson,
            Left = 35, Top = 154, Width = 270, Height = 32,
            TextAlign = ContentAlignment.MiddleCenter
        };

        btnUnlock.Click += (_, _) => TryUnlock();
        _txtPinUnlock.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                TryUnlock();
            }
        };

        lockCard.Controls.AddRange(new Control[] { lblLockTitle, _txtPinUnlock, btnUnlock, _lblLockError });
        _lockPanel.Controls.Add(lockCard);
        _lockPanel.Resize += (_, _) =>
        {
            lockCard.Left = (_lockPanel.Width - lockCard.Width) / 2;
            lockCard.Top = (_lockPanel.Height - lockCard.Height) / 2;
        };
        Controls.Add(_lockPanel);
        _lockPanel.BringToFront();

        // Privacy blur overlay (Ctrl+H)
        _privacyPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(24, 26, 32),
            Visible = false,
            Cursor = Cursors.Hand
        };
        var lblPrivacy = new Label
        {
            Text = "Chế độ riêng tư đang bật\nBấm Ctrl + H hoặc click vào màn hình để mở lại",
            ForeColor = Color.White,
            BackColor = Color.FromArgb(180, 20, 22, 28),
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            AutoSize = false,
            Size = new Size(420, 74),
            TextAlign = ContentAlignment.MiddleCenter
        };
        _privacyPanel.Controls.Add(lblPrivacy);
        _privacyPanel.Resize += (_, _) =>
        {
            lblPrivacy.Left = (_privacyPanel.Width - lblPrivacy.Width) / 2;
            lblPrivacy.Top = (_privacyPanel.Height - lblPrivacy.Height) / 2;
        };
        _privacyPanel.Paint += (_, pe) =>
        {
            if (_privacyBlurBitmap != null)
            {
                pe.Graphics.InterpolationMode = InterpolationMode.Bilinear;
                pe.Graphics.DrawImage(_privacyBlurBitmap, new Rectangle(0, 0, _privacyPanel.Width, _privacyPanel.Height));
            }
        };
        _privacyPanel.Click += (_, _) => TogglePrivacyBlur();
        lblPrivacy.Click += (_, _) => TogglePrivacyBlur();
        Controls.Add(_privacyPanel);
        _privacyPanel.BringToFront();

        // System Tray & App Icon
        _baseTrayIcon = CreateAppBaseIcon();
        Icon = _baseTrayIcon;
        _trayIcon = BuildTrayIcon();

        Load += MainForm_Load;
        FormClosing += MainForm_FormClosing;
        Resize += MainForm_Resize;
        KeyDown += MainForm_KeyDown;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        StartActivationPipeServer(Program.GetActivationPipeName(_config.ProfileName), _pipeCts.Token);

        _idleLockTimer = new System.Windows.Forms.Timer { Interval = 15000 };
        _idleLockTimer.Tick += (_, _) => CheckIdleAutoLock();
        _idleLockTimer.Start();
    }

    private NotifyIcon BuildTrayIcon()
    {
        var menu = new ContextMenuStrip();
        var accountsHeader = new ToolStripMenuItem("Tài khoản đang mở") { Enabled = false };
        menu.Items.Add(accountsHeader);
        var sepTop = new ToolStripSeparator();
        menu.Items.Add(sepTop);

        menu.Items.Add("Mở cửa sổ hiện tại", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Tải lại trang (F5)", null, (_, _) => _webView.CoreWebView2?.Reload());
        menu.Items.Add("Quản lý tài khoản...", null, (_, _) => OpenAnotherProfile());
        _captureMenuItem = new ToolStripMenuItem("Chụp màn hình (Ctrl+Alt+S)", null, (_, _) => TriggerScreenCapture());
        menu.Items.Add(_captureMenuItem);
        menu.Items.Add("Tin nhắn mẫu (Ctrl+Q)", null, (_, _) => OpenQuickSnippets());
        menu.Items.Add("Ghi chú & Nhắc việc (Ctrl+N)", null, (_, _) => OpenQuickNotes());
        menu.Items.Add("Làm mờ màn hình (Ctrl+H)", null, (_, _) => TogglePrivacyBlur());
        menu.Items.Add("Nén thư mục gửi Zalo (Ctrl+Shift+Z)", null, (_, _) => SendZippedFolderToZalo());
        menu.Items.Add("Khóa màn hình (Ctrl+L)", null, (_, _) => LockScreen());
        _topMostMenuItem = new ToolStripMenuItem("Ghim cửa sổ luôn nổi (Ctrl+T)")
        {
            CheckOnClick = true
        };
        _topMostMenuItem.CheckedChanged += (_, _) =>
        {
            TopMost = _topMostMenuItem.Checked;
            FeatureLogger.Info("tray", "Always on Top toggled.", $"TopMost={TopMost}");
        };
        menu.Items.Add(_topMostMenuItem);
        _dndMenuItem = new ToolStripMenuItem("Không làm phiền")
        {
            Checked = _config.DoNotDisturb,
            CheckOnClick = true
        };
        _dndMenuItem.CheckedChanged += (_, _) =>
        {
            _config.DoNotDisturb = _dndMenuItem.Checked;
            ConfigService.Save(_config);
            FeatureLogger.Info("tray", "Do Not Disturb toggled.", $"Enabled={_config.DoNotDisturb}");
            _trayIcon.ShowBalloonTip(
                2000,
                "ZaloWebView",
                _config.DoNotDisturb ? "Đã bật chế độ Không làm phiền." : "Đã tắt chế độ Không làm phiền.",
                ToolTipIcon.Info);
        };
        menu.Items.Add(_dndMenuItem);
        _muteMenuItem = new ToolStripMenuItem("Tắt âm thanh (Mute)")
        {
            Checked = _config.MuteAudio,
            CheckOnClick = true
        };
        _muteMenuItem.CheckedChanged += (_, _) =>
        {
            _config.MuteAudio = _muteMenuItem.Checked;
            if (_webView.CoreWebView2 != null)
            {
                _webView.CoreWebView2.IsMuted = _config.MuteAudio;
            }
            ConfigService.Save(_config);
            FeatureLogger.Info("tray", "Mute audio toggled.", $"Muted={_config.MuteAudio}");
        };
        menu.Items.Add(_muteMenuItem);
        menu.Items.Add(new ToolStripSeparator());
        var recentFilesMenu = new ToolStripMenuItem("File tải gần đây");
        recentFilesMenu.DropDownOpening += (_, _) => PopulateRecentFilesMenu(recentFilesMenu);
        menu.Items.Add(recentFilesMenu);
        menu.Items.Add("Mở thư mục tải về", null, (_, _) => OpenFolder(DownloadService.GetAccountSaveRoot(_config), "download"));
        menu.Items.Add("Mở thư mục Log ẩn", null, (_, _) => OpenFolder(Path.Combine(FeatureLogger.LogsRootDir, _config.ProfileName), "app"));
        menu.Items.Add("Cài đặt...", null, (_, _) => OpenSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Thoát tài khoản này", null, (_, _) => ExitApp());
        menu.Items.Add("Thoát tất cả", null, (_, _) => ExitAllProfiles());

        menu.Opening += (_, _) => PopulateRunningAccountsInTrayMenu(menu, sepTop);

        bool shouldShowTray = IsTrayOwner();
        var icon = new NotifyIcon
        {
            Icon = _baseTrayIcon,
            Text = FormatTrayTooltip(null),
            ContextMenuStrip = menu,
            Visible = shouldShowTray
        };
        icon.DoubleClick += (_, _) => RestoreFromTray();
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowTrayQuickPopup();
            }
        };
        icon.BalloonTipClicked += (_, _) => RestoreFromTray();
        return icon;
    }

    private async void MainForm_Load(object? sender, EventArgs e)
    {
        FeatureLogger.Info("app", "MainForm loaded.", $"Profile={_config.ProfileName}\nStartMinimized={_startMinimized}");
        RefreshGlobalHotkey();

        if (SecurityService.HasPin(_config))
        {
            LockScreen();
        }

        if (_startMinimized)
        {
            BeginInvoke(() => HideToTray());
        }

        await InitializeWebViewAsync();

        if (_openAccountsOnLoad)
        {
            BeginInvoke(OpenAnotherProfile);
        }
        else if (_openSettingsOnLoad)
        {
            BeginInvoke(OpenSettings);
        }
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            string profilePath = Path.Combine(FeatureLogger.HiddenRootDir, "profiles", _config.ProfileName);
            Directory.CreateDirectory(profilePath);

            var envOptions = new CoreWebView2EnvironmentOptions(
                additionalBrowserArguments: "--js-flags=--max-old-space-size=256 --enable-features=UseEcoQoSForBackgroundProcess");
            var env = await CoreWebView2Environment.CreateAsync(null, profilePath, envOptions);
            await _webView.EnsureCoreWebView2Async(env);

            var core = _webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = true;
            core.IsMuted = _config.MuteAudio;

            await InstallBlobOriginHookAsync(core);
            await InstallDownloadedFileBadgeScriptAsync(core);
            _ = Task.Run(() => DownloadService.RefreshDownloadedIndex(DownloadService.GetAccountSaveRoot(_config)));
            core.WebMessageReceived += (_, args) => HandleWebMessage(args.WebMessageAsJson);
            core.WebResourceResponseReceived += (_, args) => HandleWebResourceResponse(args);
            await EnableCdpNetworkSnifferAsync(core);

            core.DownloadStarting += (_, args) => DownloadService.HandleDownloadStarting(
                core,
                args,
                _config,
                this,
                filePath => BeginInvoke(() =>
                {
                    ShowDownloadToast(filePath);
                    _ = _webView.CoreWebView2?.ExecuteScriptAsync("window.__zwvScanFilesNow && window.__zwvScanFilesNow();");
                }));

            core.PermissionRequested += (_, args) =>
            {
                if (args.PermissionKind == CoreWebView2PermissionKind.Notifications &&
                    SecurityService.IsTrustedZaloUrl(args.Uri))
                {
                    args.State = _config.DoNotDisturb
                        ? CoreWebView2PermissionState.Deny
                        : CoreWebView2PermissionState.Allow;
                    FeatureLogger.Info("webview", "Handled Notifications permission.",
                        $"Uri={args.Uri}\nState={args.State}");
                }
            };

            core.NotificationReceived += (_, args) =>
            {
                if (_config.DoNotDisturb || (_config.SuppressNotificationsInFullScreen && IsFullScreenOrGameActive()))
                {
                    args.Handled = true;
                    return;
                }

                string title = string.IsNullOrWhiteSpace(args.Notification.Title) ? FormatAppTitle(null) : args.Notification.Title;
                string body = args.Notification.Body ?? string.Empty;
                args.Handled = true;

                BeginInvoke(() =>
                {
                    if (_trayIcon.Visible)
                    {
                        _trayIcon.ShowBalloonTip(5000, title, string.IsNullOrWhiteSpace(body) ? "Bạn có tin nhắn mới trên Zalo" : body, ToolTipIcon.Info);
                    }
                    else
                    {
                        Program.TrySendPipeCommand("default", $"NOTIFY|{title}|{body}");
                    }
                });
                FeatureLogger.Info("tray", "Displayed web notification via Tray.", $"Title={title}");
            };

            core.NewWindowRequested += (_, args) =>
            {
                if (!SecurityService.IsTrustedZaloUrl(args.Uri))
                {
                    args.Handled = true;
                    OpenExternalUrl(args.Uri);
                }
            };

            core.NavigationStarting += (_, args) =>
            {
                if (args.IsUserInitiated && !SecurityService.IsTrustedZaloUrl(args.Uri))
                {
                    args.Cancel = true;
                    OpenExternalUrl(args.Uri);
                }
            };

            core.DocumentTitleChanged += (_, _) => HandleTitleChanged(core.DocumentTitle);
            core.ContainsFullScreenElementChanged += (_, _) => HandleFullScreenChanged(core.ContainsFullScreenElement);
            core.ProcessFailed += (_, args) =>
            {
                FeatureLogger.Error("webview", "WebView2 process failed.",
                    details: $"Kind={args.ProcessFailedKind}\nReason={args.Reason}\nExitCode={args.ExitCode}");
                if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited
                    or CoreWebView2ProcessFailedKind.FrameRenderProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive
                    or CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    BeginInvoke(() =>
                    {
                        try { _webView.CoreWebView2?.Reload(); } catch { }
                    });
                }
            };

            core.NavigationCompleted += async (_, args) =>
            {
                if (args.IsSuccess)
                {
                    FeatureLogger.Info("webview", "Navigation completed.", $"Source={core.Source}");
                    if (!_loggedInitialPerf)
                    {
                        _loggedInitialPerf = true;
                        LogResourceUsage("Startup");
                    }
                    if (!string.IsNullOrWhiteSpace(_pendingSendFile))
                    {
                        string path = _pendingSendFile;
                        _pendingSendFile = null;
                        await Task.Delay(1200);
                        if (!IsDisposed) HandleExternalSendFile(path);
                    }
                }
                else
                {
                    FeatureLogger.Warn("webview", "Navigation failed.", $"Status={args.WebErrorStatus}\nSource={core.Source}");
                    if (args.WebErrorStatus is CoreWebView2WebErrorStatus.Disconnected
                        or CoreWebView2WebErrorStatus.ConnectionAborted
                        or CoreWebView2WebErrorStatus.HostNameNotResolved
                        or CoreWebView2WebErrorStatus.Timeout)
                    {
                        await Task.Delay(5000);
                        if (!IsDisposed && _webView.CoreWebView2 != null)
                        {
                            FeatureLogger.Info("webview", "Auto-retrying navigation after network error.");
                            _webView.CoreWebView2.Reload();
                        }
                    }
                }
            };

            _webView.ZoomFactor = Math.Clamp(_config.ZoomFactor, 0.5, 2.0);
            core.Navigate("https://chat.zalo.me");
            FeatureLogger.Info("webview", "WebView2 initialized and navigating to chat.zalo.me.", $"ProfilePath={profilePath}");
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("webview", "Failed to initialize WebView2.", ex);
            MessageBox.Show(this,
                $"Không thể khởi tạo WebView2. Hãy đảm bảo máy đã cài Microsoft Edge WebView2 Runtime.\n\nChi tiết: {ex.Message}",
                "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static async Task InstallBlobOriginHookAsync(CoreWebView2 core)
    {
        const string script = """
(() => {
  if (window.__zaloBlobHookInstalled) return;
  window.__zaloBlobHookInstalled = true;

  const blobToUrl = new WeakMap();
  const recentUrlsBySize = new Map();

  function rememberSize(size, url) {
    if (!url || !/^https?:/i.test(url) || !size || size <= 0) return;
    recentUrlsBySize.set(size, { url, ts: Date.now() });
    if (recentUrlsBySize.size > 40) {
      const firstKey = recentUrlsBySize.keys().next().value;
      recentUrlsBySize.delete(firstKey);
    }
  }

  const origFetch = window.fetch;
  if (typeof origFetch === "function") {
    window.fetch = async function (...args) {
      const reqUrl = typeof args[0] === "string" ? args[0] : (args[0]?.url || "");
      const resp = await origFetch.apply(this, args);
      try {
        const finalUrl = resp.url || reqUrl;
        if (finalUrl && /^https?:/i.test(finalUrl)) {
          const origBlob = resp.blob.bind(resp);
          resp.blob = async function () {
            const b = await origBlob();
            try {
              blobToUrl.set(b, finalUrl);
              rememberSize(b.size, finalUrl);
            } catch {}
            return b;
          };
          const origArr = resp.arrayBuffer.bind(resp);
          resp.arrayBuffer = async function () {
            const buf = await origArr();
            try { rememberSize(buf.byteLength, finalUrl); } catch {}
            return buf;
          };
          const bodyDesc = Object.getOwnPropertyDescriptor(Response.prototype, "body");
          if (bodyDesc && bodyDesc.get) {
            let hookedStream = null;
            Object.defineProperty(resp, "body", {
              configurable: true,
              get: function () {
                const stream = bodyDesc.get.call(resp);
                if (!stream || hookedStream === stream) return stream;
                const origGetReader = stream.getReader.bind(stream);
                stream.getReader = function () {
                  const reader = origGetReader();
                  const origRead = reader.read.bind(reader);
                  let totalRead = 0;
                  reader.read = async function () {
                    const res = await origRead();
                    try {
                      if (res && res.value && res.value.byteLength) {
                        totalRead += res.value.byteLength;
                      }
                      if (res && res.done && totalRead > 0) {
                        rememberSize(totalRead, finalUrl);
                      }
                    } catch {}
                    return res;
                  };
                  return reader;
                };
                hookedStream = stream;
                return stream;
              }
            });
          }
        }
      } catch {}
      return resp;
    };
  }

  const origOpen = XMLHttpRequest.prototype.open;
  const origSend = XMLHttpRequest.prototype.send;
  XMLHttpRequest.prototype.open = function (method, url) {
    this.__reqUrl = typeof url === "string" ? url : String(url || "");
    return origOpen.apply(this, arguments);
  };
  XMLHttpRequest.prototype.send = function () {
    this.addEventListener("load", function () {
      try {
        const finalUrl = this.responseURL || this.__reqUrl || "";
        if (!finalUrl || !/^https?:/i.test(finalUrl)) return;
        if (this.response instanceof Blob) {
          blobToUrl.set(this.response, finalUrl);
          rememberSize(this.response.size, finalUrl);
        } else if (this.response instanceof ArrayBuffer) {
          rememberSize(this.response.byteLength, finalUrl);
        }
      } catch {}
    });
    return origSend.apply(this, arguments);
  };

  const origCreateObjectURL = URL.createObjectURL;
  URL.createObjectURL = function (obj) {
    const blobUrl = origCreateObjectURL.apply(this, arguments);
    try {
      if (obj instanceof Blob && window.chrome?.webview) {
        let sourceUrl = blobToUrl.get(obj) || "";
        if (!sourceUrl && obj.size > 0) {
          const hit = recentUrlsBySize.get(obj.size);
          if (hit && Date.now() - hit.ts < 15000) {
            sourceUrl = hit.url;
          }
        }
        if (sourceUrl) {
          window.chrome.webview.postMessage({
            type: "blob_origin",
            blobUrl,
            sourceUrl,
            size: obj.size || 0
          });
        }
      }
    } catch {}
    return blobUrl;
  };
})();
""";
        await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
        FeatureLogger.Info("webview", "Installed fetch/XHR/createObjectURL hook for blob origin tracking.");
    }

    private static async Task InstallDownloadedFileBadgeScriptAsync(CoreWebView2 core)
    {
        const string script = """
(() => {
  if (window.__zwvBadgeInstalled) return;
  window.__zwvBadgeInstalled = true;

  const FILE_RE = /^[^\\/:*?"<>|\r\n]{1,180}\.(pdf|docx?|xlsx?|pptx?|csv|txt|mp4|mov|avi|mkv|webm|zip|rar|7z)$/i;
  const knownFiles = new Map(); // fileName -> localPath
  let scanTimer = null;

  function collectVisibleFileElements() {
    const map = new Map();
    const nodes = document.querySelectorAll("span, div, p, a");
    for (const el of nodes) {
      if (el.children.length > 0) continue;
      if (el.closest(".zwv-dl-badge")) continue;
      if (el.closest("#conversationList, [id*='conversation'], .conv-item, .msg-item__preview")) continue;
      const rect = el.getBoundingClientRect();
      if (rect.width < 20 || rect.left < 280) continue;
      const text = (el.textContent || "").trim();
      if (!text || text.length > 190 || !FILE_RE.test(text)) continue;
      if (!map.has(text)) map.set(text, []);
      map.get(text).push(el);
    }
    return map;
  }

  function renderBadges(elementsMap) {
    for (const [name, els] of elementsMap.entries()) {
      const localPath = knownFiles.get(name);
      if (!localPath) continue;

      for (const el of els) {
        const card = el.closest("[data-id], .card, .file-message, .message-content, .chat-message") || el.parentElement;
        if (!card) continue;
        if (card.querySelector(`.zwv-dl-badge[data-file="${CSS.escape(name)}"]`)) continue;

        const badge = document.createElement("div");
        badge.className = "zwv-dl-badge";
        badge.setAttribute("data-file", name);
        badge.style.cssText = "display:inline-flex;flex-wrap:wrap;align-items:center;gap:6px;margin-top:6px;padding:3px 8px;border-radius:6px;background:rgba(16,185,129,0.16);border:1px solid rgba(16,185,129,0.4);font-size:11.5px;color:#10b981;font-weight:600;user-select:none;white-space:nowrap;max-width:100%;box-sizing:border-box;position:relative;z-index:2;";

        const tag = document.createElement("span");
        tag.textContent = "✓ Đã tải";

        const btnOpen = document.createElement("button");
        btnOpen.type = "button";
        btnOpen.textContent = "Mở file";
        btnOpen.style.cssText = "border:none;background:#0068ff;color:#fff;border-radius:4px;padding:2px 8px;font-size:11px;cursor:pointer;font-weight:600;";
        btnOpen.addEventListener("click", (ev) => {
          ev.stopPropagation();
          ev.preventDefault();
          window.chrome?.webview?.postMessage({ type: "open_local_file", path: localPath });
        });

        const btnDir = document.createElement("button");
        btnDir.type = "button";
        btnDir.textContent = "Thư mục";
        btnDir.style.cssText = "border:none;background:rgba(100,116,139,0.32);color:#e2e8f0;border-radius:4px;padding:2px 8px;font-size:11px;cursor:pointer;font-weight:600;";
        btnDir.addEventListener("click", (ev) => {
          ev.stopPropagation();
          ev.preventDefault();
          window.chrome?.webview?.postMessage({ type: "open_local_folder", path: localPath });
        });

        badge.appendChild(tag);
        badge.appendChild(btnOpen);
        badge.appendChild(btnDir);

        card.appendChild(badge);
      }
    }
  }

  function scanNow() {
    const elementsMap = collectVisibleFileElements();
    if (elementsMap.size === 0) return;

    renderBadges(elementsMap);

    const namesToAsk = [];
    for (const name of elementsMap.keys()) {
      if (!knownFiles.has(name)) namesToAsk.push(name);
    }

    if (namesToAsk.length > 0 && window.chrome?.webview) {
      window.chrome.webview.postMessage({
        type: "check_downloaded_files",
        names: namesToAsk.slice(0, 60)
      });
    }
  }

  window.__zwvOnFilesChecked = function (foundMap) {
    if (!foundMap || typeof foundMap !== "object") return;
    let added = false;
    for (const [k, v] of Object.entries(foundMap)) {
      if (v) {
        knownFiles.set(k, v);
        added = true;
      }
    }
    if (added) {
      renderBadges(collectVisibleFileElements());
    }
  };

  window.__zwvScanFilesNow = function () {
    clearTimeout(scanTimer);
    scanTimer = setTimeout(scanNow, 150);
  };

  const observer = new MutationObserver(() => {
    clearTimeout(scanTimer);
    scanTimer = setTimeout(scanNow, 380);
  });

  if (document.documentElement) {
    observer.observe(document.documentElement, { childList: true, subtree: true });
  }
  setTimeout(scanNow, 1500);

  // Detect logged-in Zalo display name for logging and multi-account title
  let lastAccName = "";
  function detectAccountName() {
    try {
      const img = document.querySelector("#main-tab .zavatar img, .nav__tabs__zalo img, [data-id='btn_Avatar'] img, .zavatar-container img");
      const wrap = img?.closest("[title]") || document.querySelector("[data-id='btn_Avatar']");
      const name = (img?.getAttribute("alt") || wrap?.getAttribute("title") || "").trim();
      if (name && name !== lastAccName && name.length <= 60) {
        lastAccName = name;
        window.chrome?.webview?.postMessage({ type: "account_info", name });
      }
    } catch {}
  }
  setInterval(detectAccountName, 5000);
  setTimeout(detectAccountName, 2000);
})();
""";
        await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
        FeatureLogger.Info("webview", "Installed downloaded-file status badge script.");
    }

    private static void HandleWebResourceResponse(CoreWebView2WebResourceResponseReceivedEventArgs args)
    {
        try
        {
            string url = args.Request.Uri ?? string.Empty;
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (args.Response.StatusCode < 200 || args.Response.StatusCode >= 300) return;

            string contentType = string.Empty;
            string contentDisposition = string.Empty;
            long contentLength = -1;

            var headers = args.Response.Headers;
            if (headers.Contains("Content-Type"))
                contentType = headers.GetHeader("Content-Type") ?? string.Empty;
            if (headers.Contains("Content-Disposition"))
                contentDisposition = headers.GetHeader("Content-Disposition") ?? string.Empty;
            if (headers.Contains("Content-Length") &&
                long.TryParse(headers.GetHeader("Content-Length"), out long parsedLen))
            {
                contentLength = parsedLen;
            }

            string ctLower = contentType.ToLowerInvariant();
            bool hasAttachment = contentDisposition.Contains("attachment", StringComparison.OrdinalIgnoreCase) ||
                                 contentDisposition.Contains("filename", StringComparison.OrdinalIgnoreCase);

            bool isLikelyFileType =
                ctLower.Contains("application/pdf") ||
                ctLower.Contains("application/octet-stream") ||
                ctLower.Contains("binary/octet-stream") ||
                ctLower.Contains("application/force-download") ||
                ctLower.Contains("application/x-download") ||
                ctLower.Contains("application/zip") ||
                ctLower.Contains("application/x-rar") ||
                ctLower.Contains("application/x-7z") ||
                ctLower.Contains("application/vnd.") ||
                ctLower.Contains("application/msword");

            bool isIgnoredStaticType =
                ctLower.Contains("text/html") ||
                ctLower.Contains("text/css") ||
                ctLower.Contains("javascript") ||
                ctLower.Contains("application/json") ||
                ctLower.Contains("font/") ||
                url.Contains("/fonts/", StringComparison.OrdinalIgnoreCase) ||
                url.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ||
                url.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ||
                url.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase) ||
                url.EndsWith(".woff", StringComparison.OrdinalIgnoreCase) ||
                url.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase);

            if (isIgnoredStaticType && !hasAttachment) return;

            bool isZaloCdnCandidate =
                !isIgnoredStaticType &&
                !ctLower.StartsWith("image/") &&
                (url.Contains("zdn.vn", StringComparison.OrdinalIgnoreCase) ||
                 url.Contains("zadn.vn", StringComparison.OrdinalIgnoreCase) ||
                 url.Contains("zalo", StringComparison.OrdinalIgnoreCase)) &&
                (contentLength >= 8192 || contentLength == -1);

            if (!hasAttachment && !isLikelyFileType && !isZaloCdnCandidate) return;
            if (contentLength > 0 && contentLength < 1024 && !hasAttachment) return;

            string? headerFile = ExtractFileNameFromDisposition(contentDisposition);
            DownloadService.RegisterRecentHttpResource(url, contentLength, headerFile, contentType);
        }
        catch
        {
            // Ignore malformed headers
        }
    }

    private static async Task EnableCdpNetworkSnifferAsync(CoreWebView2 core)
    {
        try
        {
            await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
            var receiver = core.GetDevToolsProtocolEventReceiver("Network.responseReceived");
            receiver.DevToolsProtocolEventReceived += (_, args) => HandleCdpNetworkResponse(args.ParameterObjectAsJson);
            FeatureLogger.Info("webview", "Enabled CDP Network.responseReceived sniffer.");
        }
        catch (Exception ex)
        {
            FeatureLogger.Warn("webview", "Failed to enable CDP Network sniffer.", ex.Message);
        }
    }

    private static void HandleCdpNetworkResponse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string resourceType = root.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            if (resourceType is "Font" or "Stylesheet" or "Script" or "Document" or "Ping" or "Preflight")
                return;

            if (!root.TryGetProperty("response", out var resp)) return;

            int status = resp.TryGetProperty("status", out var st) ? st.GetInt32() : 0;
            if (status < 200 || status >= 300) return;

            string url = resp.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                return;

            string mimeType = resp.TryGetProperty("mimeType", out var mt) ? mt.GetString() ?? "" : "";
            string mimeLower = mimeType.ToLowerInvariant();
            string contentDisposition = string.Empty;
            long contentLength = -1;

            if (resp.TryGetProperty("headers", out var headers) && headers.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in headers.EnumerateObject())
                {
                    if (prop.Name.Equals("content-disposition", StringComparison.OrdinalIgnoreCase))
                        contentDisposition = prop.Value.GetString() ?? "";
                    else if (prop.Name.Equals("content-length", StringComparison.OrdinalIgnoreCase) &&
                             long.TryParse(prop.Value.GetString(), out long parsedLen))
                        contentLength = parsedLen;
                }
            }

            if (contentLength <= 0 && resp.TryGetProperty("encodedDataLength", out var edl) && edl.ValueKind == JsonValueKind.Number)
            {
                long encLen = edl.GetInt64();
                if (encLen > 0) contentLength = encLen;
            }

            bool hasAttachment = contentDisposition.Contains("attachment", StringComparison.OrdinalIgnoreCase) ||
                                 contentDisposition.Contains("filename", StringComparison.OrdinalIgnoreCase);

            if ((resourceType == "Image" || mimeLower.StartsWith("image/") || mimeLower.StartsWith("audio/")) && !hasAttachment) return;
            if (mimeLower.Contains("json") || mimeLower.Contains("javascript") || mimeLower.Contains("text/html") || mimeLower.Contains("text/css") || mimeLower.Contains("font/"))
                return;

            bool isFileMime =
                mimeLower.Contains("application/pdf") ||
                mimeLower.Contains("application/octet-stream") ||
                mimeLower.Contains("binary/octet-stream") ||
                mimeLower.Contains("application/force-download") ||
                mimeLower.Contains("application/x-download") ||
                mimeLower.Contains("application/zip") ||
                mimeLower.Contains("application/x-rar") ||
                mimeLower.Contains("application/x-7z") ||
                mimeLower.Contains("application/vnd.") ||
                mimeLower.Contains("application/msword");

            bool isZaloFileHost =
                url.Contains("zdn.vn", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("zadn.vn", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("zalo", StringComparison.OrdinalIgnoreCase);

            if (!hasAttachment && !isFileMime && !(isZaloFileHost && (contentLength >= 8192 || contentLength == -1)))
                return;

            if (contentLength > 0 && contentLength < 1024 && !hasAttachment) return;

            string? headerFile = ExtractFileNameFromDisposition(contentDisposition);
            DownloadService.RegisterRecentHttpResource(url, contentLength, headerFile, mimeType);
        }
        catch
        {
            // Ignore malformed CDP payloads
        }
    }

    private static string? ExtractFileNameFromDisposition(string disposition)
    {
        if (string.IsNullOrWhiteSpace(disposition)) return null;
        var m = Regex.Match(disposition, @"filename\*?=(?:UTF-8'')?""?([^"";]+)""?", RegexOptions.IgnoreCase);
        return m.Success ? Uri.UnescapeDataString(m.Groups[1].Value.Trim()) : null;
    }

    private void HandleWebMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            if (type == "blob_origin")
            {
                string blobUrl = root.TryGetProperty("blobUrl", out var b) ? b.GetString() ?? "" : "";
                string sourceUrl = root.TryGetProperty("sourceUrl", out var s) ? s.GetString() ?? "" : "";
                DownloadService.RegisterBlobOrigin(blobUrl, sourceUrl);
            }
            else if (type == "account_info")
            {
                string accName = root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (!string.IsNullOrWhiteSpace(accName) && !string.Equals(FeatureLogger.CurrentAccountName, accName, StringComparison.Ordinal))
                {
                    FeatureLogger.CurrentAccountName = accName;
                    _config.AccountNames[_config.ProfileName] = accName;
                    ConfigService.Save(_config);
                    FeatureLogger.Info("app", "Detected Zalo account display name.", $"Profile={_config.ProfileName}\nAccountName={accName}");
                    BeginInvoke(() =>
                    {
                        Text = FormatAppTitle(_lastUnreadCount);
                        _trayIcon.Text = FormatTrayTooltip(_lastUnreadCount);
                    });
                }
            }
            else if (type == "check_downloaded_files" && root.TryGetProperty("names", out var namesEl) && namesEl.ValueKind == JsonValueKind.Array)
            {
                var names = namesEl.EnumerateArray()
                    .Select(x => x.GetString())
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Cast<string>()
                    .ToList();

                var found = DownloadService.FindDownloadedPaths(names);
                if (found.Count > 0)
                {
                    string payload = JsonSerializer.Serialize(found);
                    BeginInvoke(() =>
                    {
                        _ = _webView.CoreWebView2?.ExecuteScriptAsync($"window.__zwvOnFilesChecked && window.__zwvOnFilesChecked({payload});");
                    });
                }
            }
            else if (type == "open_local_file")
            {
                string path = root.TryGetProperty("path", out var p) ? p.GetString() ?? "" : "";
                if (DownloadService.IsIndexedDownloadedPath(path, DownloadService.GetAccountSaveRoot(_config)))
                {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                }
            }
            else if (type == "open_local_folder")
            {
                string path = root.TryGetProperty("path", out var p) ? p.GetString() ?? "" : "";
                if (DownloadService.IsIndexedDownloadedPath(path, DownloadService.GetAccountSaveRoot(_config)))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                }
            }
        }
        catch (Exception ex)
        {
            FeatureLogger.Warn("webview", "Failed to parse WebMessage.", ex.Message);
        }
    }

    private void HandleTitleChanged(string title)
    {
        var match = Regex.Match(title ?? string.Empty, @"\((\d+)\)");
        string count = match.Success ? match.Groups[1].Value : string.Empty;

        if (count == _lastUnreadCount) return;
        _lastUnreadCount = count;

        if (!string.IsNullOrEmpty(count))
        {
            Text = FormatAppTitle(count);
            _trayIcon.Text = FormatTrayTooltip(count);
            UpdateTrayBadgeIcon(count);
            FeatureLogger.Info("tray", "Unread message badge updated.", $"UnreadCount={count}");

            if (!_config.DoNotDisturb &&
                !(_config.SuppressNotificationsInFullScreen && IsFullScreenOrGameActive()) &&
                (!Visible || WindowState == FormWindowState.Minimized || !ContainsFocus))
            {
                var info = new FlashWInfo
                {
                    cbSize = (uint)Marshal.SizeOf<FlashWInfo>(),
                    hwnd = Handle,
                    dwFlags = FlashwAll | FlashwTimerNoFg,
                    uCount = 3,
                    dwTimeout = 0
                };
                FlashWindowEx(ref info);
            }
        }
        else
        {
            Text = FormatAppTitle(null);
            _trayIcon.Text = FormatTrayTooltip(null);
            UpdateTrayBadgeIcon(string.Empty);
        }
    }

    private void UpdateTrayBadgeIcon(string countText)
    {
        if (string.IsNullOrEmpty(countText))
        {
            _trayIcon.Icon = _baseTrayIcon;
            _badgeIcon?.Dispose();
            _badgeIcon = null;
            return;
        }

        string label = int.TryParse(countText, out int n) && n > 9 ? "9+" : countText;
        try
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawIcon(_baseTrayIcon, new Rectangle(0, 0, 32, 32));

                using var badgeBrush = new SolidBrush(Color.FromArgb(229, 57, 53));
                g.FillEllipse(badgeBrush, 12, 0, 20, 20);

                using var font = new Font("Segoe UI", label.Length > 1 ? 8.5f : 10f, FontStyle.Bold, GraphicsUnit.Pixel);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(label, font, Brushes.White, new RectangleF(12, 0, 20, 20), sf);
            }

            IntPtr hIcon = bmp.GetHicon();
            try
            {
                using var temp = Icon.FromHandle(hIcon);
                var cloned = (Icon)temp.Clone();
                var old = _badgeIcon;
                _badgeIcon = cloned;
                _trayIcon.Icon = cloned;
                old?.Dispose();
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }
        catch
        {
            _trayIcon.Icon = _baseTrayIcon;
        }
    }

    private static Icon CreateAppBaseIcon()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                using var extracted = Icon.ExtractAssociatedIcon(exe);
                if (extracted != null)
                {
                    return (Icon)extracted.Clone();
                }
            }
        }
        catch
        {
            // Fallback to GDI+ icon below
        }

        try
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = new GraphicsPath();
                int r = 7;
                path.AddArc(1, 1, r * 2, r * 2, 180, 90);
                path.AddArc(31 - r * 2, 1, r * 2, r * 2, 270, 90);
                path.AddArc(31 - r * 2, 31 - r * 2, r * 2, r * 2, 0, 90);
                path.AddArc(1, 31 - r * 2, r * 2, r * 2, 90, 90);
                path.CloseFigure();

                using var bg = new SolidBrush(Color.FromArgb(0, 104, 255));
                g.FillPath(bg, path);

                using var font = new Font("Segoe UI", 19f, FontStyle.Bold, GraphicsUnit.Pixel);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString("Z", font, Brushes.White, new RectangleF(0, 1, 32, 31), sf);
            }

            IntPtr hIcon = bmp.GetHicon();
            try
            {
                using var temp = Icon.FromHandle(hIcon);
                return (Icon)temp.Clone();
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }
        catch
        {
            return (Icon)SystemIcons.Application.Clone();
        }
    }

    private void OpenExternalUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            FeatureLogger.Info("webview", "Opened external URL in default browser.", $"Url={url}");
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("webview", "Failed to open external URL.", ex, $"Url={url}");
        }
    }

    private void OpenFolder(string path, string feature)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
            FeatureLogger.Info(feature, "Opened folder in Explorer.", $"Path={path}");
        }
        catch (Exception ex)
        {
            FeatureLogger.Error(feature, "Failed to open folder.", ex, $"Path={path}");
        }
    }

    private void TogglePrivacyBlur()
    {
        if (_isLocked) return;

        if (_isPrivacyBlurred)
        {
            _isPrivacyBlurred = false;
            _privacyPanel.Visible = false;
            _webView.Visible = true;
            _webView.Focus();
            _privacyBlurBitmap?.Dispose();
            _privacyBlurBitmap = null;
            FeatureLogger.Info("security", "Privacy blur disabled.");
            return;
        }

        try
        {
            RestoreFromTray();
            Rectangle bounds = _webView.RectangleToScreen(_webView.ClientRectangle);
            if (bounds.Width > 20 && bounds.Height > 20)
            {
                using var raw = new Bitmap(bounds.Width, bounds.Height);
                using (var g = Graphics.FromImage(raw))
                {
                    g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
                }

                // Downscale + upscale pixelate/blur effect (very fast, <15ms)
                int smallW = Math.Max(16, bounds.Width / 22);
                int smallH = Math.Max(16, bounds.Height / 22);
                var blurred = new Bitmap(smallW, smallH);
                using (var gSmall = Graphics.FromImage(blurred))
                {
                    gSmall.InterpolationMode = InterpolationMode.Bilinear;
                    gSmall.DrawImage(raw, new Rectangle(0, 0, smallW, smallH));
                }
                _privacyBlurBitmap?.Dispose();
                _privacyBlurBitmap = blurred;
            }
        }
        catch
        {
            _privacyBlurBitmap = null;
        }

        _isPrivacyBlurred = true;
        _webView.Visible = false;
        _privacyPanel.Visible = true;
        _privacyPanel.BringToFront();
        _privacyPanel.Invalidate();
        FeatureLogger.Info("security", "Privacy blur enabled (Ctrl+H).");
    }

    private void OpenQuickNotes()
    {
        RestoreFromTray();
        if (_isLocked) return;
        using var dlg = new QuickNotesForm(_config.ProfileName);
        dlg.ShowDialog(this);
    }

    private void OpenQuickSnippets()
    {
        RestoreFromTray();
        if (_isLocked) return;

        using var dlg = new QuickSnippetsForm(_config.ProfileName);
        if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedTextToPaste))
        {
            Clipboard.SetText(dlg.SelectedTextToPaste);
            _webView.Focus();
            BeginInvoke(async () =>
            {
                await Task.Delay(120);
                SendKeys.SendWait("^v");
            });
            FeatureLogger.Info("app", "Pasted quick snippet into Zalo chat.");
        }
    }

    private void OpenSettings()
    {
        RestoreFromTray();
        using var dlg = new SettingsForm(_config, ClearDiskCacheAsync);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            RefreshGlobalHotkey();
        }
    }

    private async Task ClearDiskCacheAsync()
    {
        if (_webView.CoreWebView2?.Profile == null) return;
        await _webView.CoreWebView2.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache);
        FeatureLogger.Info("webview", "Cleared WebView2 DiskCache (preserved cookies and login session).");
    }

    private void RefreshGlobalHotkey()
    {
        SaveWindowPlacement();

        if (_hotkeyRegistered)
        {
            UnregisterHotKey(Handle, HotkeyScreenshotId);
            _hotkeyRegistered = false;
        }

        if (!_config.EnableGlobalScreenshotHotkey)
        {
            if (_captureMenuItem != null) _captureMenuItem.Text = "Chụp màn hình";
            return;
        }

        var candidates = new (uint Modifiers, uint Key, string Label)[]
        {
            (ModControl | ModAlt, (uint)Keys.S, "Ctrl+Alt+S"),
            (ModControl | ModAlt, (uint)Keys.A, "Ctrl+Alt+A"),
            (ModControl | ModShift, (uint)Keys.S, "Ctrl+Shift+S"),
            (ModControl | ModAlt, (uint)Keys.Z, "Ctrl+Alt+Z"),
            (ModControl | ModShift, (uint)Keys.A, "Ctrl+Shift+A"),
            (ModControl, (uint)Keys.F9, "Ctrl+F9"),
            (0, (uint)Keys.F9, "F9")
        };

        foreach (var (mods, key, label) in candidates)
        {
            if (RegisterHotKey(Handle, HotkeyScreenshotId, mods, key))
            {
                _hotkeyRegistered = true;
                _activeHotkeyLabel = label;
                if (_captureMenuItem != null)
                {
                    _captureMenuItem.Text = $"Chụp màn hình ({_activeHotkeyLabel})";
                }
                FeatureLogger.Info("screenshot", $"Registered global hotkey {label}.");
                return;
            }
            FeatureLogger.Warn("screenshot", $"Global hotkey {label} is already in use; trying next fallback.");
        }

        if (_captureMenuItem != null) _captureMenuItem.Text = "Chụp màn hình";
        FeatureLogger.Warn("screenshot", "All global screenshot hotkeys are in use by other apps.");
    }

    private void TriggerScreenCapture()
    {
        try
        {
            using var overlay = new CaptureOverlayForm();
            if (overlay.ShowDialog() == DialogResult.OK)
            {
                if (overlay.IsOcrMode)
                {
                    if (!string.IsNullOrWhiteSpace(overlay.OcrText))
                    {
                        Clipboard.SetText(overlay.OcrText);
                        _trayIcon.ShowBalloonTip(2500, "ZaloWebView OCR", "Đã copy chữ từ vùng chụp vào Clipboard.", ToolTipIcon.Info);
                    }
                    else
                    {
                        _trayIcon.ShowBalloonTip(2500, "ZaloWebView OCR", "Không tìm thấy văn bản trong vùng vừa chọn.", ToolTipIcon.Warning);
                    }
                    return;
                }

                if (overlay.CapturedRegion == null) return;

                Clipboard.SetImage(overlay.CapturedRegion);
                overlay.CapturedRegion.Dispose();
                FeatureLogger.Info("screenshot", "Copied captured image to Clipboard.", $"CopyOnly={overlay.CopyOnly}");

                if (overlay.CopyOnly)
                {
                    _trayIcon.ShowBalloonTip(2000, "ZaloWebView", "Đã chép ảnh chụp vào Clipboard.", ToolTipIcon.Info);
                    return;
                }

                if (_config.AutoPasteAfterScreenshot && !_isLocked)
                {
                    RestoreFromTray();
                    _webView.Focus();
                    BeginInvoke(async () =>
                    {
                        await Task.Delay(120);
                        SendKeys.SendWait("^v");
                        FeatureLogger.Info("screenshot", "Sent Ctrl+V to paste screenshot into Zalo chat.");
                    });
                }
            }
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("screenshot", "Error during screen capture.", ex);
        }
    }

    private void HandleExternalSendFile(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return;
        RestoreFromTray();

        try
        {
            string sendPath = rawPath;
            if (Directory.Exists(rawPath))
            {
                string folderName = Path.GetFileName(rawPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrWhiteSpace(folderName)) folderName = "folder";
                string tempRoot = Path.Combine(Path.GetTempPath(), "ZaloWebViewSend");
                Directory.CreateDirectory(tempRoot);
                CleanupOldTempZips(tempRoot);

                sendPath = Path.Combine(tempRoot, $"{folderName}_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
                ZipFile.CreateFromDirectory(rawPath, sendPath, CompressionLevel.Optimal, includeBaseDirectory: true);
            }
            else if (!File.Exists(rawPath))
            {
                return;
            }

            Clipboard.SetFileDropList(new StringCollection { sendPath });
            FeatureLogger.Info("app", "Prepared Explorer file/folder for Zalo send.", $"Path={sendPath}");

            if (!_isLocked)
            {
                _webView.Focus();
                BeginInvoke(async () =>
                {
                    await Task.Delay(150);
                    SendKeys.SendWait("^v");
                });
            }

            _trayIcon.ShowBalloonTip(2500, "ZaloWebView", $"Đã dán: {Path.GetFileName(sendPath)}", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("app", "Failed to send file from Explorer context menu.", ex, $"RawPath={rawPath}");
        }
    }

    private bool TryHandleFolderPasteFromClipboard()
    {
        try
        {
            if (!Clipboard.ContainsFileDropList()) return false;
            var dropList = Clipboard.GetFileDropList();
            if (dropList == null || dropList.Count == 0) return false;

            var dirs = dropList.Cast<string>().Where(Directory.Exists).ToList();
            if (dirs.Count == 0) return false;

            string firstDir = dirs[0];
            string baseName = Path.GetFileName(firstDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "folder";

            string tempRoot = Path.Combine(Path.GetTempPath(), "ZaloWebViewSend");
            Directory.CreateDirectory(tempRoot);
            CleanupOldTempZips(tempRoot);

            string zipPath = Path.Combine(tempRoot, $"{baseName}_{DateTime.Now:yyyyMMdd_HHmmss}.zip");

            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (string item in dropList.Cast<string>())
                {
                    if (Directory.Exists(item))
                    {
                        string rootFolderName = Path.GetFileName(item.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                        foreach (string file in Directory.EnumerateFiles(item, "*", SearchOption.AllDirectories))
                        {
                            string entryName = Path.Combine(rootFolderName, Path.GetRelativePath(item, file));
                            zip.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
                        }
                    }
                    else if (File.Exists(item))
                    {
                        zip.CreateEntryFromFile(item, Path.GetFileName(item), CompressionLevel.Optimal);
                    }
                }
            }

            Clipboard.SetFileDropList(new StringCollection { zipPath });
            FeatureLogger.Info("app", "Auto-zipped pasted folder(s) from Clipboard.", $"Zip={zipPath}");

            BeginInvoke(async () =>
            {
                await Task.Delay(80);
                SendKeys.SendWait("^v");
            });

            _trayIcon.ShowBalloonTip(2500, "ZaloWebView", $"Đã tự nén thư mục & dán: {Path.GetFileName(zipPath)}", ToolTipIcon.Info);
            return true;
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("app", "Failed to auto-zip folder from Clipboard.", ex);
            return false;
        }
    }

    private void SendZippedFolderToZalo()
    {
        RestoreFromTray();
        using var dlg = new FolderBrowserDialog
        {
            Description = "Chọn thư mục cần nén .zip để gửi vào khung chat Zalo"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath)) return;

        string sourceDir = dlg.SelectedPath;
        string folderName = Path.GetFileName(sourceDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(folderName)) folderName = "folder";

        string tempRoot = Path.Combine(Path.GetTempPath(), "ZaloWebViewSend");
        Directory.CreateDirectory(tempRoot);
        CleanupOldTempZips(tempRoot);

        string zipPath = Path.Combine(tempRoot, $"{folderName}_{DateTime.Now:yyyyMMdd_HHmmss}.zip");

        try
        {
            ZipFile.CreateFromDirectory(sourceDir, zipPath, CompressionLevel.Optimal, includeBaseDirectory: true);
            var files = new StringCollection { zipPath };
            Clipboard.SetFileDropList(files);
            FeatureLogger.Info("app", "Zipped folder and copied to Clipboard for Zalo upload.", $"Zip={zipPath}");

            if (!_isLocked)
            {
                _webView.Focus();
                BeginInvoke(async () =>
                {
                    await Task.Delay(150);
                    SendKeys.SendWait("^v");
                });
            }
            _trayIcon.ShowBalloonTip(2500, "ZaloWebView", $"Đã nén & dán: {Path.GetFileName(zipPath)}", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("app", "Failed to zip folder for Zalo.", ex, $"Source={sourceDir}");
            MessageBox.Show(this, $"Không thể nén thư mục: {ex.Message}", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static void CleanupOldTempZips(string tempRoot)
    {
        try
        {
            DateTime cutoff = DateTime.Now.AddHours(-24);
            foreach (string f in Directory.EnumerateFiles(tempRoot, "*.zip"))
            {
                if (File.GetLastWriteTime(f) < cutoff)
                {
                    try { File.Delete(f); } catch { }
                }
            }
        }
        catch { }
    }

    private void LockScreen()
    {
        if (!SecurityService.HasPin(_config))
        {
            MessageBox.Show(this, "Bạn chưa đặt mã PIN. Hãy vào Cài đặt để thiết lập mã PIN trước.",
                "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _isLocked = true;
        _webView.Visible = false;
        _txtPinUnlock.Text = string.Empty;
        _lblLockError.Text = string.Empty;
        _lockPanel.Visible = true;
        _txtPinUnlock.Focus();
        FeatureLogger.Info("security", "Screen locked.");
    }

    private void TryUnlock()
    {
        if (SecurityService.VerifyPin(_config, _txtPinUnlock.Text))
        {
            _isLocked = false;
            _lockPanel.Visible = false;
            _webView.Visible = true;
            _webView.Focus();
        }
        else
        {
            _lblLockError.Text = "Mã PIN không đúng!";
            _txtPinUnlock.SelectAll();
            _txtPinUnlock.Focus();
        }
    }

    private void HideToTray()
    {
        if (_isWebFullScreen)
        {
            HandleFullScreenChanged(false);
        }
        CaptureTrayPreviewSnapshot();
        try
        {
            _ = _webView.CoreWebView2?.ExecuteScriptAsync("document.querySelectorAll('video').forEach(v => { try { v.pause(); } catch {} });");
        }
        catch { }

        SaveWindowPlacement();
        Hide();
        if (_webView.CoreWebView2 != null)
        {
            _webView.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
        }
        try
        {
            using var proc = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(proc.Handle, (IntPtr)(-1), (IntPtr)(-1));
        }
        catch { }
        FeatureLogger.Info("tray", "Window minimized to System Tray (MemoryUsageTargetLevel=Low).");
        LogResourceUsage("HideToTray");
    }

    private string FormatAppTitle(string? unreadCount)
    {
        string accLabel = GetAccountDisplayLabel();
        string profileSuffix = string.IsNullOrEmpty(accLabel) ? string.Empty : $" [{accLabel}]";
        return string.IsNullOrEmpty(unreadCount)
            ? $"ZaloWebView{profileSuffix}"
            : $"({unreadCount}) ZaloWebView{profileSuffix}";
    }

    private string FormatTrayTooltip(string? unreadCount)
    {
        string accLabel = GetAccountDisplayLabel();
        string profileSuffix = string.IsNullOrEmpty(accLabel) ? string.Empty : $" [{accLabel}]";
        string text = string.IsNullOrEmpty(unreadCount)
            ? $"ZaloWebView{profileSuffix}"
            : $"ZaloWebView{profileSuffix} ({unreadCount} tin chưa đọc)";
        return text.Length <= 63 ? text : text[..63];
    }

    private string GetAccountDisplayLabel()
    {
        string? name = FeatureLogger.CurrentAccountName;
        bool isDefault = string.Equals(_config.ProfileName, "default", StringComparison.OrdinalIgnoreCase);
        if (isDefault) return string.IsNullOrWhiteSpace(name) ? string.Empty : name;
        return string.IsNullOrWhiteSpace(name) ? _config.ProfileName : $"{_config.ProfileName} - {name}";
    }

    private void RestoreWindowPlacement()
    {
        if (_config.WindowWidth is >= 800 && _config.WindowHeight is >= 560)
        {
            Size = new Size(_config.WindowWidth.Value, _config.WindowHeight.Value);
        }

        if (_config.WindowX.HasValue && _config.WindowY.HasValue)
        {
            var candidate = new Rectangle(_config.WindowX.Value, _config.WindowY.Value, Size.Width, Size.Height);
            bool visibleOnAnyScreen = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(candidate));
            if (visibleOnAnyScreen)
            {
                StartPosition = FormStartPosition.Manual;
                Location = new Point(_config.WindowX.Value, _config.WindowY.Value);
            }
        }

        if (_config.IsMaximized)
        {
            WindowState = FormWindowState.Maximized;
        }
    }

    private void SaveWindowPlacement()
    {
        try
        {
            _config.IsMaximized = WindowState == FormWindowState.Maximized;
            Rectangle bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (bounds.Width >= 800 && bounds.Height >= 560)
            {
                _config.WindowX = bounds.X;
                _config.WindowY = bounds.Y;
                _config.WindowWidth = bounds.Width;
                _config.WindowHeight = bounds.Height;
            }
            ConfigService.Save(_config);
        }
        catch
        {
            // Ignore placement save errors
        }
    }

    private void MainForm_Resize(object? sender, EventArgs e)
    {
        if (_config.MinimizeToTrayOnMinimize && WindowState == FormWindowState.Minimized && Visible)
        {
            BeginInvoke(() =>
            {
                if (WindowState == FormWindowState.Minimized && Visible)
                {
                    HideToTray();
                }
            });
        }
    }

    private void RestoreFromTray()
    {
        Show();
        if (_webView.CoreWebView2 != null)
        {
            _webView.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
        }
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = _config.IsMaximized ? FormWindowState.Maximized : FormWindowState.Normal;
        }
        Activate();
        _webView.Invalidate(true);
        try
        {
            _ = _webView.CoreWebView2?.ExecuteScriptAsync("window.dispatchEvent(new Event('resize'));");
        }
        catch { }
        FeatureLogger.Info("tray", "Window restored from System Tray.");
        LogResourceUsage("RestoreFromTray");
    }

    private void HandleFullScreenChanged(bool fullScreen)
    {
        if (_isWebFullScreen == fullScreen) return;
        _isWebFullScreen = fullScreen;

        if (fullScreen)
        {
            _prevBorderStyle = FormBorderStyle;
            _prevWindowState = WindowState;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
        }
        else
        {
            FormBorderStyle = _prevBorderStyle;
            WindowState = _prevWindowState;
        }
    }

    private void ExitApp()
    {
        _allowExit = true;
        FeatureLogger.Info("app", "User requested full exit from System Tray.");
        Close();
    }

    private void MainForm_FormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_allowExit && _config.MinimizeToTrayOnClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        SaveWindowPlacement();

        if (_hotkeyRegistered)
        {
            UnregisterHotKey(Handle, HotkeyScreenshotId);
            _hotkeyRegistered = false;
        }

        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _badgeIcon?.Dispose();
        _baseTrayIcon.Dispose();
        _privacyBlurBitmap?.Dispose();
        _idleLockTimer.Stop();
        _idleLockTimer.Dispose();
        _toastTimer?.Stop();
        _toastTimer?.Dispose();
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _pipeCts.Cancel();
        _pipeCts.Dispose();
        FeatureLogger.Info("app", "Application closing.");
    }

    private void StartActivationPipeServer(string pipeName, CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        pipeName,
                        PipeDirection.In,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(ct);

                    using var reader = new StreamReader(server, Encoding.UTF8);
                    string? cmd = (await reader.ReadToEndAsync(ct))?.Trim();
                    if (string.IsNullOrEmpty(cmd) || IsDisposed) continue;

                    if (string.Equals(cmd, "SHOW", StringComparison.OrdinalIgnoreCase))
                    {
                        BeginInvoke(() =>
                        {
                            RestoreFromTray();
                            if (_isLocked) _txtPinUnlock.Focus();
                        });
                    }
                    else if (string.Equals(cmd, "ACCOUNTS", StringComparison.OrdinalIgnoreCase))
                    {
                        BeginInvoke(OpenAnotherProfile);
                    }
                    else if (string.Equals(cmd, "SETTINGS", StringComparison.OrdinalIgnoreCase))
                    {
                        BeginInvoke(OpenSettings);
                    }
                    else if (cmd.StartsWith("SEND|", StringComparison.OrdinalIgnoreCase))
                    {
                        string path = cmd["SEND|".Length..].Trim();
                        BeginInvoke(() => HandleExternalSendFile(path));
                    }
                    else if (cmd.StartsWith("NOTIFY|", StringComparison.OrdinalIgnoreCase))
                    {
                        string[] parts = cmd.Split('|', 3);
                        string title = parts.Length > 1 ? parts[1] : "ZaloWebView";
                        string body = parts.Length > 2 ? parts[2] : "Bạn có tin nhắn mới trên Zalo";
                        BeginInvoke(() =>
                        {
                            if (_trayIcon.Visible)
                            {
                                _trayIcon.ShowBalloonTip(5000, title, body, ToolTipIcon.Info);
                            }
                        });
                    }
                    else if (string.Equals(cmd, "EXIT", StringComparison.OrdinalIgnoreCase))
                    {
                        BeginInvoke(ExitApp);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(200, ct);
                }
            }
        }, ct);
    }

    private void MainForm_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.L && !_isLocked && SecurityService.HasPin(_config))
        {
            e.SuppressKeyPress = true;
            LockScreen();
            return;
        }

        if (_isLocked) return;

        if (e.KeyCode == Keys.Escape)
        {
            if (_isWebFullScreen)
            {
                e.SuppressKeyPress = true;
                _ = _webView.CoreWebView2?.ExecuteScriptAsync("if (document.fullscreenElement) document.exitFullscreen();");
                return;
            }
            _ = _webView.CoreWebView2?.ExecuteScriptAsync("""
                (() => {
                  const btn = document.querySelector('[data-id="btn_Close_ImgViewer"], .image-show__close, .btn-close-preview, [title="Đóng"], [aria-label="Đóng"]');
                  if (btn) btn.click();
                })();
                """);
            return;
        }

        if (e.Control && e.KeyCode == Keys.W && _config.MinimizeToTrayOnClose)
        {
            e.SuppressKeyPress = true;
            HideToTray();
            return;
        }

        if (e.Control && !e.Shift && e.KeyCode == Keys.V)
        {
            if (TryHandleFolderPasteFromClipboard())
            {
                e.SuppressKeyPress = true;
                return;
            }
        }

        if (e.Control && e.Shift && e.KeyCode == Keys.Z)
        {
            e.SuppressKeyPress = true;
            SendZippedFolderToZalo();
            return;
        }

        if (e.Control && !e.Shift && e.KeyCode == Keys.H)
        {
            e.SuppressKeyPress = true;
            TogglePrivacyBlur();
            return;
        }

        if (e.Control && !e.Shift && e.KeyCode == Keys.N)
        {
            e.SuppressKeyPress = true;
            OpenQuickNotes();
            return;
        }

        if (e.Control && !e.Shift && e.KeyCode == Keys.Q)
        {
            e.SuppressKeyPress = true;
            OpenQuickSnippets();
            return;
        }

        if (e.Control && !e.Shift && e.KeyCode == Keys.T)
        {
            e.SuppressKeyPress = true;
            if (_topMostMenuItem != null) _topMostMenuItem.Checked = !TopMost;
            else TopMost = !TopMost;
            return;
        }

        if (e.KeyCode == Keys.F5 || (e.Control && e.KeyCode == Keys.R))
        {
            e.SuppressKeyPress = true;
            _webView.CoreWebView2?.Reload();
            return;
        }

        if (e.KeyCode == Keys.F12)
        {
            e.SuppressKeyPress = true;
            _webView.CoreWebView2?.OpenDevToolsWindow();
            return;
        }

        if (e.Control && (e.KeyCode == Keys.Oemplus || e.KeyCode == Keys.Add))
        {
            e.SuppressKeyPress = true;
            ApplyZoom(_config.ZoomFactor + 0.1);
        }
        else if (e.Control && (e.KeyCode == Keys.OemMinus || e.KeyCode == Keys.Subtract))
        {
            e.SuppressKeyPress = true;
            ApplyZoom(_config.ZoomFactor - 0.1);
        }
        else if (e.Control && (e.KeyCode == Keys.D0 || e.KeyCode == Keys.NumPad0))
        {
            e.SuppressKeyPress = true;
            ApplyZoom(1.0);
        }
    }

    private void ApplyZoom(double zoom)
    {
        double clamped = Math.Round(Math.Clamp(zoom, 0.5, 2.0), 2);
        _config.ZoomFactor = clamped;
        _webView.ZoomFactor = clamped;
        ConfigService.Save(_config);
    }

    private void CheckIdleAutoLock()
    {
        bool shouldShowTray = IsTrayOwner();
        if (_trayIcon.Visible != shouldShowTray)
        {
            _trayIcon.Visible = shouldShowTray;
        }

        _perfTickCounter++;
        if (_perfTickCounter >= 20) // 20 * 15s = 5 minutes
        {
            _perfTickCounter = 0;
            LogResourceUsage("Periodic5m");
        }

        if (!_config.DoNotDisturb && !(_config.SuppressNotificationsInFullScreen && IsFullScreenOrGameActive()))
        {
            var due = QuickNotesForm.CheckDueReminders(_config.ProfileName);
            foreach (var note in due)
            {
                _trayIcon.ShowBalloonTip(5000, "Nhắc việc ZaloWebView", note.Text, ToolTipIcon.Info);
                FeatureLogger.Info("app", "Triggered scheduled note reminder.", $"Text={note.Text}");
            }
        }

        if (_isLocked || _config.AutoLockMinutes <= 0 || !SecurityService.HasPin(_config)) return;

        var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info)) return;

        uint idleMs = unchecked((uint)Environment.TickCount - info.dwTime);
        if (idleMs >= (uint)_config.AutoLockMinutes * 60_000)
        {
            FeatureLogger.Info("security", "Auto-locked screen due to user inactivity.", $"IdleMinutes={_config.AutoLockMinutes}");
            LockScreen();
        }
    }

    private void OpenAnotherProfile()
    {
        RestoreFromTray();
        using var dlg = new AccountManagerForm(_config.ProfileName);
        dlg.ShowDialog(this);
    }

    private void ShowDownloadToast(string filePath)
    {
        try
        {
            _toastTimer?.Stop();
            if (_toastPanel != null)
            {
                Controls.Remove(_toastPanel);
                _toastPanel.Dispose();
                _toastPanel = null;
            }

            string fileName = Path.GetFileName(filePath);
            var panel = new Panel
            {
                Width = 370,
                Height = 54,
                BackColor = Color.FromArgb(28, 32, 42),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                Padding = new Padding(8)
            };
            panel.Location = new Point(Math.Max(12, ClientSize.Width - panel.Width - 18), Math.Max(12, ClientSize.Height - panel.Height - 56));

            var lbl = new Label
            {
                Text = $"Đã tải xong: {fileName}",
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                AutoEllipsis = true,
                Left = 10,
                Top = 16,
                Width = 195,
                Height = 22
            };

            var btnOpen = new Button
            {
                Text = "Mở file",
                Left = 212,
                Top = 12,
                Width = 72,
                Height = 30,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(0, 104, 255),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnOpen.FlatAppearance.BorderSize = 0;
            btnOpen.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true }); } catch { }
                HideDownloadToast();
            };

            var btnFolder = new Button
            {
                Text = "Thư mục",
                Left = 290,
                Top = 12,
                Width = 70,
                Height = 30,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(55, 60, 74),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.5f),
                Cursor = Cursors.Hand
            };
            btnFolder.FlatAppearance.BorderSize = 0;
            btnFolder.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true }); } catch { }
                HideDownloadToast();
            };

            panel.Controls.AddRange(new Control[] { lbl, btnOpen, btnFolder });
            _toastPanel = panel;
            Controls.Add(panel);
            panel.BringToFront();

            _toastTimer ??= new System.Windows.Forms.Timer { Interval = 6000 };
            _toastTimer.Tick -= ToastTimer_Tick;
            _toastTimer.Tick += ToastTimer_Tick;
            _toastTimer.Start();
        }
        catch
        {
            // Ignore toast UI errors
        }
    }

    private void ToastTimer_Tick(object? sender, EventArgs e) => HideDownloadToast();

    private void HideDownloadToast()
    {
        _toastTimer?.Stop();
        if (_toastPanel != null)
        {
            Controls.Remove(_toastPanel);
            _toastPanel.Dispose();
            _toastPanel = null;
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock && !_isLocked && SecurityService.HasPin(_config))
        {
            BeginInvoke(() =>
            {
                if (!_isLocked)
                {
                    FeatureLogger.Info("security", "Auto-locked screen on Windows session lock (Win+L).");
                    LockScreen();
                }
            });
        }
    }

    private void PopulateRecentFilesMenu(ToolStripMenuItem parent)
    {
        parent.DropDownItems.Clear();
        var files = DownloadService.GetRecentDownloadedFiles(10);
        if (files.Count == 0)
        {
            parent.DropDownItems.Add(new ToolStripMenuItem("(Chưa có file nào)") { Enabled = false });
            return;
        }

        foreach (string path in files)
        {
            string name = Path.GetFileName(path);
            var item = new ToolStripMenuItem(name) { ToolTipText = path };
            item.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
                catch (Exception ex) { FeatureLogger.Error("download", "Failed to open recent file from Tray.", ex, $"File={path}"); }
            };
            parent.DropDownItems.Add(item);
        }
    }

    private bool IsTrayOwner()
    {
        if (string.Equals(_config.ProfileName, "default", StringComparison.OrdinalIgnoreCase))
            return true;

        return !Program.IsProfileRunning("default");
    }

    private List<string> GetRunningProfiles()
    {
        var result = new List<string>();
        string profilesRoot = Path.Combine(FeatureLogger.HiddenRootDir, "profiles");
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "default", _config.ProfileName };
        if (Directory.Exists(profilesRoot))
        {
            foreach (string dir in Directory.GetDirectories(profilesRoot))
            {
                string? name = Path.GetFileName(dir);
                if (!string.IsNullOrWhiteSpace(name)) candidates.Add(name);
            }
        }

        foreach (string profile in candidates.OrderBy(p => string.Equals(p, "default", StringComparison.OrdinalIgnoreCase) ? "" : p))
        {
            if (Program.IsProfileRunning(profile))
            {
                result.Add(profile);
            }
        }
        return result;
    }

    private void PopulateRunningAccountsInTrayMenu(ContextMenuStrip menu, ToolStripSeparator sepTop)
    {
        // Remove previous dynamic account items between index 1 and sepTop
        int sepIdx = menu.Items.IndexOf(sepTop);
        while (sepIdx > 1)
        {
            menu.Items.RemoveAt(1);
            sepIdx--;
        }

        var running = GetRunningProfiles();
        int insertAt = 1;
        foreach (string profile in running)
        {
            string label = _config.AccountNames.TryGetValue(profile, out var accName) && !string.IsNullOrWhiteSpace(accName)
                ? $"{accName} [{profile}]"
                : profile;

            if (string.Equals(profile, _config.ProfileName, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(_lastUnreadCount))
            {
                label += $" ({_lastUnreadCount})";
            }

            var item = new ToolStripMenuItem($"● {label}")
            {
                Font = string.Equals(profile, _config.ProfileName, StringComparison.OrdinalIgnoreCase)
                    ? new Font(menu.Font, FontStyle.Bold)
                    : menu.Font
            };
            string target = profile;
            item.Click += (_, _) =>
            {
                if (string.Equals(target, _config.ProfileName, StringComparison.OrdinalIgnoreCase))
                {
                    RestoreFromTray();
                }
                else
                {
                    Program.TrySendPipeCommand(target, "SHOW");
                }
            };
            menu.Items.Insert(insertAt++, item);
        }
    }

    private void ShowTrayQuickPopup()
    {
        var running = GetRunningProfiles();
        if (running.Count <= 1)
        {
            RestoreFromTray();
            return;
        }

        var zaloProcs = Process.GetProcessesByName("ZaloWebView");
        var hwndByProfile = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in zaloProcs)
        {
            try
            {
                if (p.MainWindowHandle != IntPtr.Zero)
                {
                    string title = p.MainWindowTitle ?? string.Empty;
                    foreach (string prof in running)
                    {
                        if (string.Equals(prof, "default", StringComparison.OrdinalIgnoreCase) && !title.Contains('['))
                            hwndByProfile[prof] = p.MainWindowHandle;
                        else if (title.Contains($"[{prof}", StringComparison.OrdinalIgnoreCase))
                            hwndByProfile[prof] = p.MainWindowHandle;
                    }
                }
            }
            catch { }
            finally { p.Dispose(); }
        }

        var list = running.Select(p =>
        {
            string display = _config.AccountNames.TryGetValue(p, out var n) && !string.IsNullOrWhiteSpace(n) ? n : p;
            bool isCurr = string.Equals(p, _config.ProfileName, StringComparison.OrdinalIgnoreCase);
            IntPtr hwnd = isCurr && Visible ? Handle : (hwndByProfile.TryGetValue(p, out var h) ? h : IntPtr.Zero);
            return (p, display, isCurr, hwnd);
        }).ToList();

        var popup = new TrayPopupForm(
            list,
            selectedProfile =>
            {
                if (string.Equals(selectedProfile, _config.ProfileName, StringComparison.OrdinalIgnoreCase))
                {
                    RestoreFromTray();
                }
                else
                {
                    Program.TrySendPipeCommand(selectedProfile, "SHOW");
                }
            },
            OpenAnotherProfile);

        popup.Show();
        popup.Activate();
    }

    private void CaptureTrayPreviewSnapshot()
    {
        try
        {
            if (!Visible || WindowState == FormWindowState.Minimized) return;
            Rectangle bounds = _webView.RectangleToScreen(_webView.ClientRectangle);
            if (bounds.Width < 50 || bounds.Height < 50) return;

            string dir = Path.Combine(FeatureLogger.HiddenRootDir, "previews");
            Directory.CreateDirectory(dir);
            string safe = string.Concat(_config.ProfileName.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
            string outPath = Path.Combine(dir, $"{safe}.png");

            using var raw = new Bitmap(bounds.Width, bounds.Height);
            using (var g = Graphics.FromImage(raw))
            {
                g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
            }

            using var thumb = new Bitmap(220, 120);
            using (var gt = Graphics.FromImage(thumb))
            {
                gt.InterpolationMode = InterpolationMode.HighQualityBicubic;
                gt.DrawImage(raw, new Rectangle(0, 0, 220, 120));
            }
            thumb.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
        }
        catch
        {
            // Ignore snapshot errors
        }
    }

    private void ExitAllProfiles()
    {
        foreach (string profile in GetRunningProfiles())
        {
            if (!string.Equals(profile, _config.ProfileName, StringComparison.OrdinalIgnoreCase))
            {
                Program.TrySendPipeCommand(profile, "EXIT");
            }
        }
        ExitApp();
    }

    private void LogResourceUsage(string trigger)
    {
        try
        {
            using var self = Process.GetCurrentProcess();
            self.Refresh();
            double appMb = self.WorkingSet64 / (1024.0 * 1024.0);
            double appPrivateMb = self.PrivateMemorySize64 / (1024.0 * 1024.0);

            uint browserPid = _webView.CoreWebView2?.BrowserProcessId ?? 0;
            var webProcs = Process.GetProcessesByName("msedgewebview2");
            double webTotalMb = 0;
            int webCount = webProcs.Length;
            foreach (var p in webProcs)
            {
                try
                {
                    webTotalMb += p.WorkingSet64 / (1024.0 * 1024.0);
                }
                catch { }
                finally
                {
                    p.Dispose();
                }
            }

            string memTarget = _webView.CoreWebView2?.MemoryUsageTargetLevel.ToString() ?? "Unknown";
            string windowState = Visible ? WindowState.ToString() : "Hidden(Tray)";

            FeatureLogger.Info("performance", "Resource usage snapshot.",
                $"Trigger={trigger}\nWindowState={windowState}\nMemoryTarget={memTarget}\nAppWorkingSetMB={appMb:F1}\nAppPrivateMB={appPrivateMb:F1}\nWebViewBrowserPid={browserPid}\nWebViewProcesses={webCount}\nWebViewTotalWorkingSetMB={webTotalMb:F1}\nCombinedWorkingSetMB={(appMb + webTotalMb):F1}");
        }
        catch
        {
            // Never fail on telemetry logging
        }
    }

    private static bool IsFullScreenOrGameActive()
    {
        try
        {
            // 2 = QUNS_BUSY (full-screen app), 3 = QUNS_RUNNING_D3D_FULL_SCREEN (game), 4 = QUNS_PRESENTATION_MODE, 6 = QUNS_QUIET_TIME
            if (SHQueryUserNotificationState(out int state) == 0)
            {
                return state is 2 or 3 or 4 or 6;
            }
        }
        catch { }
        return false;
    }

    private static bool IsWindowsDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            object? val = key?.GetValue("AppsUseLightTheme");
            return val is int i && i == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void ApplyDarkTitleBar(IntPtr hwnd, bool enabled)
    {
        try
        {
            int useDark = enabled ? 1 : 0;
            // DWMWA_USE_IMMERSIVE_DARK_MODE = 20 (Windows 10 2004+ & Windows 11)
            if (DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(hwnd, 19, ref useDark, sizeof(int));
            }
        }
        catch
        {
            // Ignore on older Windows versions
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey && m.WParam.ToInt32() == HotkeyScreenshotId)
        {
            TriggerScreenCapture();
            return;
        }
        base.WndProc(ref m);
    }
}
