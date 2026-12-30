# 02 — Kiến trúc & Tech Stack (C# .NET + WebView2)

## 1. Tech Stack đề xuất
- **Runtime:** `.NET 8` / `.NET 10+` (`net8.0-windows`, `UseWindowsForms` hoặc `UseWPF`).
  - **WinForms + WebView2** phù hợp cho MVP vì `NotifyIcon` (System Tray), Global Hotkey (`WndProc`), và Overlay chụp màn hình viết rất gọn, ít overhead.
- **Web Engine:** `Microsoft.Web.WebView2` (tận dụng Edge WebView2 Runtime có sẵn trên Windows 10/11, không phải đóng gói lại cả nhân Chromium như Electron).
- **Lưu cấu hình cục bộ:** JSON (`%LocalAppData%\ZaloWebView\config.json` hoặc chế độ Portable cạnh file `.exe`).

## 2. Sơ đồ thành phần chính

```text
+-------------------------------------------------------------------+
|                        ZaloWebView (.NET)                         |
|                                                                   |
|  +-----------------------+    +--------------------------------+  |
|  | MainForm / HostWindow |<-->| CoreWebView2 (chat.zalo.me)    |  |
|  | - LockScreen Overlay  |    | - Isolated UserDataFolder      |  |
|  | - Taskbar Flash/Badge |    | - DownloadStarting Interceptor |  |
|  +-----------+-----------+    | - DocumentTitleChanged Watcher |  |
|              |                +----------------+---------------+  |
|              v                                 |                  |
|  +-----------------------+                     v                  |
|  | OS Integration Layer  |    +--------------------------------+  |
|  | - System Tray Service |    | Download & ShieldDM Bridge     |  |
|  | - Global Hotkey Hook  |    | - Direct Folder Save & Open    |  |
|  | - Screen Capture UI   |    | - Optional Hand-off to ShieldDM|  |
|  | - Startup Registry    |    +--------------------------------+  |
|  +-----------------------+                                        |
+-------------------------------------------------------------------+
```

## 3. Thiết kế chi tiết từng module

### 3.1. Quản lý Profile & Đa tài khoản (`UserDataFolder`)
- Mỗi tài khoản tương ứng một `profileId` (vd: `default`, `work`, `personal`).
- Mỗi profile khởi tạo `CoreWebView2Environment.CreateAsync(null, profileFolder)` riêng để tách biệt cookie, IndexedDB, LocalStorage.
- Hỗ trợ mở nhiều cửa sổ song song với tham số dòng lệnh `--profile=work`.

### 3.2. System Tray, Chống ngủ & Thông báo
- **Đóng cửa sổ (`FormClosing`):** Nếu người dùng bấm `X` (không phải chọn Exit từ Tray), hủy sự kiện đóng (`e.Cancel = true`) và gọi `Hide()`.
- **Chống sleep/throttle:** Đảm bảo không gọi suspend WebView2 khi ẩn cửa sổ; cấu hình `CoreWebView2Settings` giữ thông báo web (`PermissionRequested` tự động cấp `Notifications` cho `https://chat.zalo.me`).
- **Unread Badge:** Lắng nghe `CoreWebView2.DocumentTitleChanged` để parse số tin chưa đọc `(N)` -> cập nhật icon Tray có chấm đỏ/số và nháy Taskbar khi cửa sổ đang thu nhỏ.

### 3.3. Global Hotkey & Chụp ảnh màn hình (`Ctrl+Alt+S` / `Ctrl+Alt+A`)
- Dùng Win32 API `RegisterHotKey` / `UnregisterHotKey` bắt tổ hợp phím toàn hệ thống kể cả khi app đang ẩn dưới Tray.
- Khi kích hoạt:
  1. Chụp bitmap toàn màn hình (`Graphics.CopyFromScreen`, hỗ trợ multi-DPI).
  2. Mở `CaptureOverlayForm` (`TopMost`, không viền) cho phép kéo chọn vùng, vẽ khung/mũi tên, làm mờ vùng nhạy cảm.
  3. Xác nhận -> Copy ảnh vào `Clipboard` và (nếu người dùng chọn "Dán ngay") đưa cửa sổ ZaloWebView lên foreground + gửi `Ctrl+V` vào khung chat.

### 3.4. Khóa màn hình bằng mã PIN
-Lưu hash của PIN (SHA-256 + salt, không lưu plaintext) trong `config.json`.
- Phím tắt khóa nhanh (vd `Ctrl+L` khi focus app) hoặc tự khóa sau `N` phút không thao tác.
- Khi khóa: ẩn/vô hiệu hóa tương tác WebView, hiện panel nhập PIN phủ kín cửa sổ; ẩn luôn nội dung preview trên Taskbar nếu cần.

### 3.5. Bảo mật WebView2
- Chỉ cho phép điều hướng chính trong các domain tin cậy (`chat.zalo.me`, `id.zalo.me`, `accounts.zalo.me`, `*.zdn.vn`). Các link ngoài (tin tức, website người gửi chia sẻ) mở bằng trình duyệt mặc định của Windows (`Process.Start` với `UseShellExecute = true`) để tránh rủi ro bảo mật ngay trong phiên Zalo.
