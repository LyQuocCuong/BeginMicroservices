# ADR-022 — Chỉ đánh thức người khi lời hứa với khách đang vỡ

- **Trạng thái:** Chấp nhận · **Người quyết định:** Khoa (SRE), Tuấn (Tech Lead), chị Hà (CSKH)
- **Ticket:** SF-4211

## Bối cảnh

Khoảng 60 cảnh báo CPU và RAM mỗi đêm, người trực đã tắt chuông. Cùng tháng đó có 40 phút không đơn nào được xác nhận mà không cảnh báo nào kêu.

## Quyết định

1. ShopFlow có **hai lời hứa**, tính trên 30 ngày trượt: 99,9% checkout có câu trả lời tốt trong 1 giây; 99% đơn được xác nhận hoặc từ chối
   trong 2 phút.
2. Lỗi 5xx, 429 và câu trả lời quá 1 giây là **hỏng**. Các lỗi 4xx khác là câu trả lời tốt.
3. Đơn quá hạn mà chưa có câu trả lời được đếm là hỏng **ngay lúc hết hạn**, và mỗi đơn được đếm đúng một lần.
4. Cảnh báo theo **burn rate hai cửa sổ**, bốn mức như Google SRE workbook, cộng điều kiện ít nhất 10 việc hỏng. Hai mức nhanh gọi điện, hai mức chậm
   tạo ticket.
5. Mỗi lời hứa có thêm cảnh báo **"không có số liệu"**, vì service chết thì không báo lỗi.
6. CPU và RAM chỉ còn trên dashboard. Mỗi alert phải có runbook, có test kiểm tra.
7. Luật được **sinh từ code**, có test bằng `promtool`, và được chạy thử trên số liệu tháng trước mỗi khi thay đổi.

## Chính sách error budget

| Budget còn lại | Việc phải làm |
|---|---|
| Trên 25% | Deploy bình thường |
| 0–25% | Bản rủi ro cao phải đi canary và có người canh |
| Hết | Chỉ deploy sửa lỗi gấp và bảo mật, tới khi quay lại trong mục tiêu |

Một sự cố ăn hơn 20% budget thì phải có postmortem. Tranh cãi thì Tuấn quyết định.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Nâng ngưỡng CPU lên 95% | Ít cuộc gọi hơn, nhưng vẫn không thấy đơn kẹt |
| Lỗi > 0,1% trong 10 phút | 257 cuộc gọi trong 30 ngày của bản chạy thử, 242 cuộc vô ích |
| Burn rate một cửa sổ | Bỏ sót lỗi âm ỉ; kêu thêm gần một giờ sau khi đã sửa xong |
| Sloth hoặc Pyrra | Hợp lý cho production. Lab tự viết để hiểu các con số |

## Hệ quả

- Deploy hỏng 3% được phát hiện sau 23,5 phút, chậm hơn luật cũ (5 phút). Canary phải lo phần này.
- Đo trong service nên không thấy lỗi ở gateway và mạng. Khi ghép vào `system/` thì xem lại việc đo ở Gateway.
- Prometheus phải giữ số liệu ít nhất 30 ngày, lab đặt 45.

## Khi nào xem lại

- Budget luôn còn trên 80%, hoặc hết hai tháng liền: mục tiêu đặt sai.
- Có SLO từ 90% trở xuống: burn rate 14,4 không thể xảy ra, phải chọn lại ngưỡng.
