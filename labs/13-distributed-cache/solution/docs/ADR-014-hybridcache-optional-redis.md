# ADR-014 — Trang sản phẩm dùng HybridCache; Redis là phụ thuộc tuỳ chọn

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Khoa (SRE), anh Nam (kế toán)
- **Ticket:** SF-4131

## Bối cảnh

Trang sản phẩm tốn một câu truy vấn nặng. Trang của 300 sản phẩm khuyến mãi được nạp vào Redis cùng lúc, hết hạn cùng lúc, và database nhận
toàn bộ tải đúng 12 giờ. Giá đổi thì ba replica hiện ba giá khác nhau. Có đơn bị tính theo giá cũ.

## Quyết định

1. Trang công khai đi qua `HybridCache` 10.x (bộ nhớ + Redis), TTL cộng trừ 20%.
2. Đổi giá: commit database → `RemoveByTagAsync` → **báo các replica khác** qua Redis pub/sub. TTL là lưới đỡ khi mất tin.
3. Redis là phụ thuộc **tuỳ chọn**: timeout 200 ms, circuit breaker 5 giây, `BacklogPolicy.FailFast`. Health check không kiểm tra Redis.
4. Mỗi replica chạy tối đa 4 câu truy vấn trang, 40 câu chờ. Dư thì trả `503` hoặc trang cũ.
5. Trang cũ được giữ thêm 10 phút (stale-while-revalidate), tự viết khoảng 80 dòng trên `HybridCache`.
6. **Thanh toán đọc giá từ database**, không đi qua cache. Giá khác giá khách đã thấy thì hỏi lại. Giá riêng của khách không vào cache chung.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Tự viết cache-aside + khoá Redis | Phải tự lo stampede, tag, serialize; khoá phân tán có bẫy riêng (Lab 14) |
| Chỉ cache trong RAM | Số truy vấn tăng theo số replica; mỗi lần deploy là cache trống |
| FusionCache 2.x (MIT) | Có sẵn fail-safe, backplane, khoá phân tán. Lựa chọn tốt; lab dùng hàng của Microsoft để thấy rõ phần thiếu |
| Xoá cache trước rồi mới commit | Người đọc chen vào giữa sẽ nạp lại giá cũ |

## Hệ quả

- Redis chết 10 giây (đo 3 lần, 900 trang + 20 đơn mỗi giây): 100% trang và đơn thành công. Chỉ có quyết định 3 mà thiếu 4 thì đơn thành công còn 9 – 9,5%, nên hai quyết định này đi cùng nhau. Đo với PostgreSQL 1 CPU, đã chỉnh cho gần ngưỡng; ở lần đo đầu với 2 CPU và nửa số dữ liệu (một lần chạy), thiếu 4 vẫn đạt 100%.
- Một câu truy vấn đang chạy lúc đổi giá vẫn có thể ghi giá cũ vào cache. Chấp nhận, vì TTL ngắn và thanh toán không tin cache.
- Bộ nhớ mỗi replica lớn hơn, vì giữ cả trang cũ.
- Phải tự bảo trì `StalePages`.

## Khi nào xem lại

- Cần thêm tính năng (fail-safe theo từng loại trang, khoá phân tán, refresh sớm): chuyển sang FusionCache, nó có adapter `AsHybridCache()`.
- Hệ thống đã có bus event với fan-out tới từng replica: thay pub/sub của Redis bằng event `PriceChanged`.
