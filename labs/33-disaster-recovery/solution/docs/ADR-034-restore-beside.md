# ADR-034 — Khôi phục bên cạnh, rồi để database tự đọc tiếp; và mỗi tuần một lần diễn tập

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Khoa (SRE), Hà (Kho), Mai (Product)
- **Ticket:** SF-4331

## Bối cảnh

Một câu `DELETE` thiếu `WHERE` xoá sạch Inventory. Standby xoá theo ngay. Bản `pg_dump` hằng đêm thiếu ba bảng mà không ai biết. Và khi khôi phục được Inventory về phút trước sự cố, hơn một nghìn đơn
đặt sau phút đó không được giữ hàng, trong khi khách đã trả tiền và Kafka báo "đã đọc hết".

## Quyết định

1. **Lưu trữ WAL liên tục ra S3 và backup đầy đủ mỗi đêm** (CloudNativePG, plugin Barman Cloud). RPO: 5 phút nếu mất cả cluster. Giữ 30 ngày.
2. **Luôn khôi phục thành một database mới.** Database hỏng giữ lại cho tới khi đối soát xong; nó có dữ liệu không ở đâu khác có.
3. **Vị trí đọc Kafka nằm trong database của service**, cùng transaction với dữ liệu. Khôi phục database là khôi phục luôn vị trí.
4. **Thiếu event thì dừng và kêu** (`AutoOffsetReset.Error`), không nhảy qua.
5. **Đối soát ba sổ mỗi giờ**, và sau mọi lần khôi phục. Ordering là sổ gốc. Máy chỉ tự sửa phần giữ hàng; chuyện tiền thì người quyết định.
6. **Sửa dữ liệu qua API có ticket và người duyệt**, không `UPDATE` bằng tay. Danh sách sửa chỉ thêm được.
7. **Diễn tập khôi phục tự động mỗi tuần.** Chủ: Khoa. Không đạt RTO 15 phút hoặc thiếu bảng thì là sự cố.
8. **Tài khoản của người được ghi log mọi câu lệnh**, và chỉ được đọc. Muốn ghi thì xin quyền có thời hạn (Lab 28).

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Chỉ dựa vào standby | Lặp lại `DELETE` trong tích tắc |
| Standby chạy trễ một giờ | Cứu được lần này, nhưng vẫn cần backup cho lỗi phát hiện sau một giờ. Xem lại khi RTO phải dưới 5 phút |
| Khôi phục cả ba service về cùng một phút | Mất đơn và tiền thật của khách ở hai service đang khoẻ |
| Đặt lại offset Kafka bằng tay | Phải tính đúng offset của từng partition, lúc ba giờ sáng |
| `pg_dump` hằng đêm | RPO 24 giờ, và phải nhớ thêm bảng mới |

## Hệ quả

- Công cụ đo lag theo consumer group (kể cả KEDA, Lab 29) không thấy Inventory nữa. Phải dùng `/lag` của chính nó.
- Kafka giữ event 7 ngày, backup giữ 30 ngày. Quay về quá 7 ngày thì phải sửa từ sổ của Ordering.
- Kho S3 phải nằm ở tài khoản khác, vùng khác, và không ai xoá được trong thời gian giữ. Trong lab nó nằm cùng cluster.
- Backup chứa dữ liệu khách hàng: mã hoá, và tính nó vào yêu cầu xoá dữ liệu.
