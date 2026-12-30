# 03 — Luồng tải file & Cầu nối tích hợp ShieldDM

Tài liệu này mô tả cách **ZaloWebView** xử lý việc tải file từ `chat.zalo.me` để đạt trải nghiệm giống Zalo PC (lưu gọn vào thư mục cố định, bấm là mở ngay) và tùy chọn đẩy sang **ShieldDM** (`D:\code\Download_Manager_Research`) để tải đa luồng + quét mã độc.

## 1. Phân loại các tình huống tải file trên Zalo Web
Khi người dùng bấm tải file trên Zalo Web trong WebView2, sự kiện `CoreWebView2.DownloadStarting` sẽ được kích hoạt với 2 nhóm URL chính:
1. **URL HTTP/HTTPS trực tiếp (`https://...`):** Phần lớn file gửi qua chat trả về link CDN của Zalo kèm token/cookie phiên.
2. **URL `blob:` / `data:`:** Một số trường hợp JS tải dữ liệu ngầm vào bộ nhớ trình duyệt rồi tạo `blob:` URL để kích hoạt tải xuống.

## 2. Pipeline xử lý trong `DownloadStarting`

```text
CoreWebView2.DownloadStarting(args)
   │
   ├── Kiểm tra URL
   │     ├── Nếu là https:// và bật "Dùng ShieldDM"
   │     │     ├── Trích xuất: URL, FileName, Referer, UserAgent, Cookies (CookieManager)
   │     │     ├── Gửi sang ShieldDM (NativeHost / Pipe / CLI)
   │     │     └── Nếu ShieldDM nhận thành công -> args.Cancel = true
   │     │
   │     └── Nếu là blob: hoặc tắt ShieldDM (hoặc ShieldDM không chạy)
   │           ├── Ghi đè args.ResultFilePath -> "<SaveRoot>\<YYYY-MM>\<FileName>"
   │           ├── Ẩn popup download mặc định của Edge (args.Handled = true nếu tự hiện UI)
   │           └── Lắng nghe DownloadOperation.StateChanged
   │                 └── Khi Completed + bật "Mở trực tiếp" -> Process.Start(ResultFilePath)
```

## 3. Chi tiết các tính năng tải file giống Zalo PC

### 3.1. Lưu vào thư mục cố định thay vì `Downloads`
- Người dùng chọn thư mục gốc (vd `D:\ZaloWebView\Files`).
- Tự động phân nhóm theo ngày hoặc loại file (`Documents`, `Images`, `Archives`) và xử lý trùng tên (`file (1).pdf`).

### 3.2. Mở file văn phòng trực tiếp (Word, Excel, PDF, PowerPoint)
- Khi người dùng bấm vào file có đuôi `.pdf`, `.docx`, `.xlsx`, `.pptx`:
  - Lưu vào thư mục đã chọn (hoặc thư mục `TempOpen` nếu chỉ muốn xem nhanh).
  - Sau khi `DownloadOperation.State == CoreWebView2DownloadState.Completed`, gọi:
    ```csharp
    Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
    ```
  - Trải nghiệm đạt ~95% giống Zalo PC: bấm một phát là mở ngay bằng Foxit/Adobe/Word/Excel.

### 3.3. Gửi cả thư mục (Auto-Zip)
- Zalo Web không hỗ trợ upload nguyên thư mục ổn định như Zalo PC.
- Ở tầng WebView, khi phát hiện người dùng kéo thả **Directory** vào cửa sổ, app hỏi nhanh *"Nén thành .zip và gửi?"* -> dùng `System.IO.Compression.ZipFile.CreateFromDirectory` tạo file `.zip` tạm rồi đẩy vào luồng thả file của trang web.

## 4. Cầu nối sang ShieldDM (`D:\code\Download_Manager_Research`)
Để tận dụng lõi tải đa luồng và lá chắn quét virus (`MpCmdRun` / `AMSI` / `ArchiveShieldService`) của **ShieldDM**:

### Cách 1: Gọi qua `ShieldDM.NativeHost` hoặc `SingleInstanceService`
- Trong WebView2, lấy cookie cho URL tải file qua `CoreWebView2.CookieManager.GetCookiesAsync(url)`.
- Đóng gói payload JSON tương thích với schema mà `ShieldDM.Extension` đang gửi (`action: "download"`, `url`, `fileName`, `referrer`, `userAgent`, `cookies`).
- Gửi qua Named Pipe / CLI tới `ShieldDM.exe` (hoặc gọi `ShieldDM.NativeHost.exe`).

### Cách 2: Lưu ý với `blob:` URL
- `blob:` URL chỉ tồn tại trong bộ nhớ của tiến trình WebView2, ứng dụng ngoài như ShieldDM không tải trực tiếp từ URL `blob:` được.
- Do đó, đối với `blob:`, WebView2 sẽ lưu file ra đĩa trước; nếu bật chế độ bảo vệ nâng cao, ZaloWebView có thể truyền đường dẫn file vừa lưu sang ShieldDM để chạy bước hậu kiểm AV.
