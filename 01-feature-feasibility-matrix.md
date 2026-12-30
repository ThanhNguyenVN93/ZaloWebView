# 01 — Ma trận khả thi: Zalo PC vs Zalo WebView

Tài liệu này đối chiếu **14 tiêu chí** giữa Zalo PC và Zalo Web để xác định rõ phạm vi **làm được**, **làm được một phần**, và **giới hạn cứng từ phía server VNG**.

## 1. Bảng tổng hợp

| # | Tiêu chí | Nhóm | Mức khả thi trên WebView | Cách triển khai / Ghi chú kỹ thuật |
|---:|---|---|---|---|
| 1 | **Gọi thoại & Video (Zalo Call)** | Liên lạc | **Không khả thi** | Phụ thuộc SDK/binary native của Zalo PC và signaling từ server VNG. WebView thuần không tự mở khóa được. |
| 2 | **Chia sẻ màn hình (Screen Share)** | Liên lạc | **Không khả thi** | Đi kèm luồng Zalo Call nội bộ, không mở đầy đủ trên web client. |
| 3 | **Chụp ảnh màn hình nhanh** | Thao tác | **Làm được (100%)** | Đăng ký Global Hotkey (`RegisterHotKey`), mở overlay chọn vùng + vẽ/làm mờ, rồi copy Clipboard hoặc tự paste vào ô chat. |
| 4 | **Gửi ảnh nhanh từ Clipboard** | Thao tác | **Làm được (100%)** | `Ctrl+V` hoạt động sẵn trên Zalo Web; có thể thêm popup cắt/vẽ nhanh ở tầng app trước khi dán. |
| 5 | **Lưu trữ & đồng bộ dữ liệu** | Dữ liệu | **Một phần** | Chỉ cache được tin nhắn/file từ lúc dùng app (intercept network/DOM), không tự đồng bộ lịch sử cũ vượt giới hạn Zalo Web. |
| 6 | **Quản lý dung lượng & thư mục lưu** | Dữ liệu | **Một phần (Chọn thư mục: 100%)** | Chặn `DownloadStarting` để lưu vào thư mục cố định (vd `D:\ZaloFiles`). Không thống kê chính xác dung lượng từng nhóm chat theo GB như PC. |
| 7 | **Sao lưu / Xuất dữ liệu** | Dữ liệu | **Một phần** | Chỉ xuất được phần dữ liệu tự cache cục bộ, không tương thích định dạng backup của Zalo PC. |
| 8 | **Gửi file & thư mục** | Công việc | **Giới hạn bởi Web** | File lẻ bị giới hạn bởi API web. Riêng **gửi cả thư mục** có thể hỗ trợ bằng cách WebView tự nén `.zip` trước khi đẩy vào input file. |
| 9 | **Mở file văn phòng trực tiếp** | Công việc | **Làm được (100%)** | Bắt sự kiện tải xong -> gọi `Process.Start` mở ngay bằng Word/Excel/PDF Viewer mặc định của Windows. |
| 10 | **Thông báo & chạy ngầm** | Hệ thống | **Làm được (100%)** | Ẩn xuống System Tray khi đóng cửa sổ, giữ tiến trình chạy ngầm, đẩy Windows Toast Notification tức thì. |
| 11 | **Khởi động cùng Windows & Taskbar** | Hệ thống | **Làm được (100%)** | Ghi Registry `Run` (tùy chọn), theo dõi tiêu đề tab `(N)` để vẽ badge / nháy Taskbar (`FlashWindowEx`). |
| 12 | **Hoạt động khi đứt mạng tạm thời** | Hệ thống | **Một phần** | Có thể giữ bản nháp đang gõ hoặc cache giao diện gần nhất, nhưng gửi lại hàng đợi khi rớt WebSocket dễ lỗi hơn bản PC. |
| 13 | **Ít xung đột trình duyệt** | Hệ thống | **Làm được (100%)** | WebView2 chạy profile tách biệt hoàn toàn với Chrome/Edge thường, không dính extension chặn quảng cáo hay chế độ ẩn danh. |
| 14 | **Khóa màn hình Zalo** | Bảo mật | **Làm được (100%)** | Tạo lớp phủ Lock Screen ngay trong app yêu cầu mã PIN/mật khẩu (hoặc Windows Hello) trước khi hiển thị WebView. |

## 2. Kết luận phạm vi
- **Làm được trọn vẹn:** **8/14 tiêu chí** (toàn bộ mảng hệ thống, thao tác, bảo mật, mở file).
- **Làm được một phần:** **3/14 tiêu chí** (cache dữ liệu mới, backup cục bộ, giữ nháp offline).
- **Không làm được bằng WebView thuần:** **3/14 tiêu chí** (Zalo Call, Screen Share, vượt trần dung lượng upload của web).
