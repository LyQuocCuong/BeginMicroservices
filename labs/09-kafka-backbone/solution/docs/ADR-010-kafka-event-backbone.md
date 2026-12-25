# ADR-010 — Kafka là xương sống event, topic `orders.v1` key theo mã đơn

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Khoa (SRE), team dữ liệu
- **Ticket:** SF-4091

## Bối cảnh

Phân tích, gợi ý sản phẩm và chống gian lận cùng cần luồng event đơn hàng, mỗi bên một tốc độ. Team dữ liệu cần đọc lại 30 ngày. Queue
RabbitMQ (Lab 08) xoá message sau khi xử lý, nên không tua lại được.

## Quyết định

1. Dùng Kafka cho **event nhiều bên đọc**. RabbitMQ vẫn giữ các việc giao cho **một** worker: gửi email, retry, hẹn giờ.
2. Topic đặt tên `<danh từ số nhiều>.v<n>`: `orders.v1`. 6 partition, 3 bản sao, `min.insync.replicas=2`, giữ 30 ngày.
3. **Key = mã đơn.** Thứ tự chỉ cần đúng trong một đơn. Mọi producer dùng `murmur2`.
4. Producer: `acks=all`, idempotent. Consumer: **lưu rồi mới commit**, chỗ lưu khử trùng theo `eventId`.
5. Mỗi team một group riêng, tên có version (`analytics.v1`). Muốn tính lại thì chạy group `v2` với kho rỗng, rồi chuyển sang.
6. Không tăng partition của topic đang chạy. Cần thêm thì tạo `orders.v2`.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Mỗi team một queue RabbitMQ | Không tua lại được; team mới không có dữ liệu cũ |
| RabbitMQ streams | Tua lại được và ít hạ tầng hơn, nhưng Lab 11 cần Debezium/Kafka Connect, và team dữ liệu dùng công cụ của Kafka |
| Key theo quốc gia | 70% event vào một partition, thêm consumer không giúp gì |
| Transaction của Kafka cho consumer phân tích | Chỉ bao trùm Kafka → Kafka; kết quả nằm ở database nên vẫn phải khử trùng |

## Hệ quả

- Được: thêm team mới không phải sửa Ordering; tính lại báo cáo bất cứ lúc nào trong 30 ngày.
- Mất: thêm một cụm 3 broker phải vận hành; event có thể đến hai lần, mọi consumer phải chịu được.
- Một broker chết đột ngột: ghi dừng cỡ 10 giây, không mất event đã xác nhận (đo ở README).
- Rủi ro còn lại: Ordering ghi database rồi mới gửi event, chết ở giữa là thiếu event. Lab 11 (CDC outbox) xử lý.

## Khi nào xem lại

- Một partition quá tải dù key đã đều: tạo `orders.v2` với nhiều partition hơn.
- Share group (KIP-932) lên GA trong client .NET: xem lại việc nào còn cần RabbitMQ.
