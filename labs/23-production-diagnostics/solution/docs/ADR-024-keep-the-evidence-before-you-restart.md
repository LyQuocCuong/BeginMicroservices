# ADR-024 — Giữ bằng chứng trước, restart sau

- **Trạng thái:** Chấp nhận · **Người quyết định:** Khoa (SRE), Tuấn (Tech Lead)
- **Ticket:** SF-4230

## Bối cảnh

Trang sản phẩm chậm dần rồi chết, restart thì khỏi. Ba tuần liền ca trực restart ngay, nên ba tuần liền không ai biết vì sao. Trên máy dev không
tái hiện được: 32 luồng CPU, không giới hạn RAM, và không ai để app chạy sáu tiếng.

## Quyết định

1. **Một phút bằng chứng rồi mới restart**: `dotnet-counters` 10 giây, `dotnet-stack`, rồi một dump. Còn replica khác gánh được khách thì rút replica bệnh
   khỏi load balancer và để nó sống.
2. **Tự động thu thập** bằng `dotnet-monitor` với luật: hàng đợi thread pool dài, hoặc heap lớn quá mức. Mỗi luật chỉ chạy một lần, để công cụ không làm sập thêm.
3. Metric luôn bật: số thread và hàng đợi của thread pool, heap sau GC, thời gian GC dừng, kết nối **đang dùng** và **đang chờ** của Npgsql.
4. Quy tắc code rút ra từ bốn sự cố: `await` suốt đường đi; `await using` cho mọi kết nối; ai đăng ký event của một singleton thì phải huỷ đăng ký; mọi
   thứ giữ trong bộ nhớ phải có **giới hạn tính được**.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Restart định kỳ mỗi đêm | Che lỗi, và không cứu được lỗi nổ sau 15 phút cao điểm. Chỉ dùng tạm trong lúc sửa |
| Tăng pool, tăng RAM, tăng `MinThreads` | Lời sự cố lại vài giờ, nguyên nhân còn nguyên |
| Continuous profiling (Pyroscope) ngay bây giờ | Rất đáng có, nhưng thêm một hệ thống phải vận hành. Xem lại khi có hơn mười service |

## Hệ quả

- Dump chứa **toàn bộ bộ nhớ**: token, mật khẩu, dữ liệu khách. Lưu ở nơi có phân quyền, tự xoá sau 14 ngày, không gửi qua chat.
- Dump và gcdump làm process dừng lại một lúc. Chỉ lấy ở một replica.
- Container cần quyền `ptrace` cho `dotnet-dump`, và công cụ cần chung `/tmp` với service (Module 5).
