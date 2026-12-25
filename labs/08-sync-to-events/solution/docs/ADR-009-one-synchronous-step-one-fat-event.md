# ADR-009 — Checkout chỉ chờ Inventory; phần còn lại nghe một event dày

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Linh (PO), Khoa (SRE)
- **Ticket:** SF-4081

## Bối cảnh

Checkout gọi nối tiếp Catalog, Inventory, Payment, Notification, Loyalty. Một service hỏng là không ai mua được hàng. Mỗi team mới
phải nhờ Ordering thêm một lời gọi và chờ Ordering release.

## Quyết định

1. **Đồng bộ chỉ còn giữ hàng.** Khách cần biết ngay là còn hàng hay không. Payment, Notification, Loyalty nghe event `order-placed`.
2. Đơn ở trạng thái `Pending` cho tới khi Payment trả lời bằng event `payment-settled`. Bị từ chối thì đơn huỷ và hàng được trả lại.
3. **Event dày, không có dữ liệu cá nhân**: đủ dòng hàng, giá, tổng tiền, và chỉ `customerId`. Email, địa chỉ thì service nào cần tự giữ.
4. Đơn và event ghi trong **một transaction** bằng outbox của Wolverine. Gửi sang RabbitMQ chạy sau commit và khách không phải chờ.
5. Ordering giữ **bản sao giá**. Tới 5 phút: dùng luôn. Cũ hơn: hỏi Catalog. Catalog im lặng: bán theo bản sao tới 60 phút, sau đó từ chối.
6. Hợp đồng là file AsyncAPI, có test so với message thật. **Không** dùng chung thư viện chứa kiểu event.
7. Consumer chống trùng bằng khoá nghiệp vụ `orderId`, không chỉ dựa vào inbox.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Giữ chuỗi gọi, thêm retry và circuit breaker (Lab 07) | Che được lỗi ngắn; vẫn phải sửa Ordering khi có team mới |
| Event mỏng chỉ có `orderId` | Mỗi đơn thành 5 lượt gọi ngược về Ordering; Ordering tắt thì consumer cũng dừng |
| Trừ tiền đồng bộ | Khách biết kết quả ngay, nhưng cổng thẻ hỏng là dừng bán. Xem lại nếu nhiều đơn bị từ chối |
| Kafka | Chưa ai cần đọc lại event cũ; RabbitMQ đang vận hành sẵn (Lab 09) |

## Hệ quả

- Được: team mới tự gắn queue của mình; Loyalty hay Payment hỏng thì khách vẫn đặt được hàng.
- Mất: luồng đơn hàng không còn nằm ở một chỗ trong code; mọi bước sau đó là eventual consistency; phải theo dõi độ dài queue và DLQ.
- Thêm một field vào event thì dễ, bỏ một field thì khó: mọi subscriber có thể đang dùng nó (Lab 10).

## Khi nào xem lại

- Luồng có thêm bước phụ thuộc nhau, ví dụ chờ duyệt hay hẹn giờ: chuyển sang orchestration (Lab 15).
- Cần đọc lại event cũ hoặc nhiều consumer tốc độ khác nhau: Kafka (Lab 09).
