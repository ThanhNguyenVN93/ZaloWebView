using System.Runtime.InteropServices;
using ZaloWebView.Services;

namespace ZaloWebView.Forms;

public sealed class TrayPopupForm : Form
{
    private const int DwmTnpRectDestination = 0x00000001;
    private const int DwmTnpVisible = 0x00000008;
    private const int DwmTnpSourceClientAreaOnly = 0x00000010;

    [DllImport("dwmapi.dll")]
    private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUnregisterThumbnail(IntPtr thumb);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUpdateThumbnailProperties(IntPtr hThumbnail, ref DwmThumbnailProperties props);

    [StructLayout(LayoutKind.Sequential)]
    private struct DwmThumbnailProperties
    {
        public int dwFlags;
        public Rect rcDestination;
        public Rect rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fSourceClientAreaOnly;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public Rect(int l, int t, int r, int b) { Left = l; Top = t; Right = r; Bottom = b; }
    }

    private readonly List<IntPtr> _thumbnails = new();

    public TrayPopupForm(
        List<(string Profile, string DisplayName, bool IsCurrent, IntPtr WindowHandle)> accounts,
        Action<string> onSelectProfile,
        Action onManageAccounts)
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(30, 32, 38);
        Padding = new Padding(10);

        int count = Math.Max(1, accounts.Count);
        int cardW = 215;
        int cardH = 160;
        int gap = 10;
        int width = 20 + count * cardW + (count - 1) * gap;
        int height = 206;

        Size = new Size(Math.Max(240, width), height);
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 10);

        var lblHeader = new Label
        {
            Text = "ZaloWebView — Cửa sổ tài khoản",
            ForeColor = Color.FromArgb(200, 210, 225),
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            Left = 10, Top = 8, Width = Width - 110, Height = 20
        };
        Controls.Add(lblHeader);

        var btnManage = new Button
        {
            Text = "Quản lý...",
            Left = Width - 88, Top = 5, Width = 78, Height = 24,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(48, 52, 64),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 8f),
            Cursor = Cursors.Hand
        };
        btnManage.FlatAppearance.BorderSize = 0;
        btnManage.Click += (_, _) =>
        {
            Close();
            onManageAccounts();
        };
        Controls.Add(btnManage);

        for (int i = 0; i < accounts.Count; i++)
        {
            var acc = accounts[i];
            int left = 10 + i * (cardW + gap);
            var card = new Panel
            {
                Left = left, Top = 34, Width = cardW, Height = cardH,
                BackColor = acc.IsCurrent ? Color.FromArgb(42, 54, 78) : Color.FromArgb(42, 45, 54),
                Cursor = Cursors.Hand
            };

            var badge = new Label
            {
                Text = "Z",
                BackColor = Color.FromArgb(0, 104, 255),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Left = 8, Top = 8, Width = 24, Height = 24
            };
            var lblName = new Label
            {
                Text = string.IsNullOrWhiteSpace(acc.DisplayName) ? acc.Profile : acc.DisplayName,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                AutoEllipsis = true,
                Left = 38, Top = 7, Width = cardW - 46, Height = 19
            };
            var lblProfile = new Label
            {
                Text = $"[{acc.Profile}]" + (acc.IsCurrent ? " • Chính" : ""),
                ForeColor = Color.FromArgb(165, 175, 190),
                Font = new Font("Segoe UI", 7.8f),
                AutoEllipsis = true,
                Left = 38, Top = 25, Width = cardW - 46, Height = 16
            };

            var previewBox = new Panel
            {
                Left = 8, Top = 46, Width = cardW - 16, Height = cardH - 54,
                BackColor = Color.FromArgb(22, 24, 29),
                Cursor = Cursors.Hand
            };

            if (acc.WindowHandle == IntPtr.Zero)
            {
                string safe = string.Concat(acc.Profile.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
                string snapPath = Path.Combine(FeatureLogger.HiddenRootDir, "previews", $"{safe}.png");
                if (File.Exists(snapPath))
                {
                    try
                    {
                        using var fs = new FileStream(snapPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var img = Image.FromStream(fs);
                        previewBox.BackgroundImage = new Bitmap(img);
                        previewBox.BackgroundImageLayout = ImageLayout.Zoom;
                    }
                    catch { }
                }

                if (previewBox.BackgroundImage == null)
                {
                    var lblHidden = new Label
                    {
                        Text = "Đang ẩn ở Tray\n(Click để mở)",
                        ForeColor = Color.FromArgb(130, 145, 165),
                        Font = new Font("Segoe UI", 8.2f),
                        TextAlign = ContentAlignment.MiddleCenter,
                        Dock = DockStyle.Fill
                    };
                    previewBox.Controls.Add(lblHidden);
                }
            }

            string target = acc.Profile;
            EventHandler clickHandler = (_, _) =>
            {
                Close();
                onSelectProfile(target);
            };

            card.Click += clickHandler;
            previewBox.Click += clickHandler;
            foreach (Control c in new Control[] { badge, lblName, lblProfile, previewBox })
            {
                c.Click += clickHandler;
                c.Cursor = Cursors.Hand;
                card.Controls.Add(c);
            }
            foreach (Control sub in previewBox.Controls) sub.Click += clickHandler;

            Controls.Add(card);

            if (acc.WindowHandle != IntPtr.Zero && acc.WindowHandle != Handle)
            {
                IntPtr srcHwnd = acc.WindowHandle;
                var destRect = new Rect(
                    left + previewBox.Left,
                    34 + previewBox.Top,
                    left + previewBox.Right,
                    34 + previewBox.Bottom);

                Shown += (_, _) => RegisterLiveThumbnail(srcHwnd, destRect);
            }
        }

        Deactivate += (_, _) => Close();
    }

    private void RegisterLiveThumbnail(IntPtr srcHwnd, Rect destRect)
    {
        try
        {
            if (DwmRegisterThumbnail(Handle, srcHwnd, out IntPtr thumb) == 0 && thumb != IntPtr.Zero)
            {
                _thumbnails.Add(thumb);
                var props = new DwmThumbnailProperties
                {
                    dwFlags = DwmTnpVisible | DwmTnpRectDestination | DwmTnpSourceClientAreaOnly,
                    fVisible = true,
                    fSourceClientAreaOnly = true,
                    rcDestination = destRect
                };
                DwmUpdateThumbnailProperties(thumb, ref props);
            }
        }
        catch { }
    }

    protected override void Dispose(bool disposing)
    {
        foreach (IntPtr t in _thumbnails)
        {
            try { DwmUnregisterThumbnail(t); } catch { }
        }
        _thumbnails.Clear();
        base.Dispose(disposing);
    }
}
