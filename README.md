# ZaloWebView — Client Zalo Web nhẹ cho Windows

**ZaloWebView** là ứng dụng desktop nhẹ cho Windows bọc `https://chat.zalo.me` bằng **Microsoft Edge WebView2 (.NET)**, bổ sung các tiện ích hệ điều hành còn thiếu của Zalo Web (chạy ngầm System Tray, chống ngủ tab, phím tắt chụp màn hình, khóa mã PIN, quản lý thư mục tải file trực tiếp) và có cầu nối tùy chọn sang **ShieldDM** để tăng tốc tải và quét virus.

## Mục tiêu dự án
- **Nhẹ RAM hơn Zalo PC gốc**, giữ nguyên độ an toàn tài khoản vì toàn bộ phiên đăng nhập và nhắn tin chạy trực tiếp trên trang chính chủ `chat.zalo.me`.
- **Trải nghiệm làm việc gần với Zalo PC** ở những điểm có thể xử lý tại tầng hệ điều hành Windows.
- **Tích hợp ShieldDM** (`D:\code\Download_Manager_Research`) để quản lý file tải về và hậu kiểm mã độc.

## Tài liệu thiết kế
1. **[01-feature-feasibility-matrix.md](./01-feature-feasibility-matrix.md)**
   - Đối chiếu chi tiết 14 tiêu chí giữa Zalo PC, Zalo Web và khả năng đáp ứng của ZaloWebView.
2. **[02-architecture-and-tech-stack.md](./02-architecture-and-tech-stack.md)**
   - Kiến trúc C# (.NET + WebView2), quản lý Multi-Profile, System Tray, Global Hotkey chụp màn hình và màn hình khóa PIN.
3. **[03-download-and-shielddm-bridge.md](./03-download-and-shielddm-bridge.md)**
   - Cơ chế bắt sự kiện tải file trong WebView2 (`DownloadStarting`), xử lý `https://` vs `blob:`, mở file văn phòng trực tiếp và cầu nối sang **ShieldDM**.

## Lộ trình phát triển
- **Phase 1 (MVP):** Cửa sổ WebView2 + Lưu session ổn định + System Tray + Chống ngủ tab + Khởi động cùng Windows + Badge Taskbar + Chọn thư mục lưu & mở file trực tiếp + Khóa PIN.
- **Phase 2 (Tiện ích nâng cao):** Global Hotkey chụp màn hình (`Ctrl+Alt+S` / `Ctrl+Alt+A`) có vẽ/làm mờ + Cắt/vẽ ảnh từ Clipboard + Multi-account + Auto-zip khi kéo thả thư mục.
- **Phase 3 (Tích hợp ShieldDM):** Đẩy link tải HTTP/HTTPS kèm Cookie/Referer sang ShieldDM để tải đa luồng và quét AV tự động.

## Tính năng đã hoàn thiện trong bản build (`dist/ZaloWebView.exe`)
- **Single-Instance & Multi-Profile:** Khóa `Mutex` + Named Pipe theo từng `--profile=...`, hỗ trợ mở tài khoản khác ngay từ menu System Tray và tạo shortcut Desktop riêng.
- **System Tray thông minh:** Icon riêng, vẽ badge số tin chưa đọc trực tiếp lên Tray Icon, chế độ **Không làm phiền**, phím tắt `Ctrl + W` ẩn nhanh xuống Tray, nhớ vị trí/kích thước cửa sổ & mức Zoom (`Ctrl + +` / `-` / `0`), tự theo Dark Mode của Windows cho thanh tiêu đề & màn hình khóa PIN.
- **Bảo mật & Tự phục hồi:** Khóa PIN thủ công (`Ctrl + L`) hoặc tự động theo thời gian nhàn rỗi (`AutoLockMinutes`), tự động tải lại khi mất mạng hoặc WebView2 crash (`ProcessFailed`), dọn log ẩn cũ quá 14 ngày, xóa Disk Cache giữ nguyên đăng nhập.
- **Tải file & ShieldDM Bridge:** Bắt URL `http/https` trực tiếp hoặc giải URL CDN từ `blob:` (JS hook + `WebResourceResponseReceived` + CDP `Network.responseReceived`) đẩy sang `ShieldDM_IPC_Pipe`; fallback lưu gọn vào `<SaveDirectory>\yyyy-MM\`, quét Windows Defender và tự mở file PDF/Office.
