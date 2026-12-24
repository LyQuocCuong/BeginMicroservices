# ADR-003 — Inventory có database riêng, chuyển dần khi shop vẫn bán

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), chị Hoa (kho), Khoa (SRE)
- **Ticket:** SF-4021

## Bối cảnh

Báo cáo của kho JOIN thẳng `ordering.orders` với `inventory.stock`. Mỗi lần một team đổi bảng, team kia gãy. Kho cần đổi model tồn
kho trong quý tới. Shop nhận đơn 24/7 nên không có khung giờ dừng hệ thống.

## Quyết định

1. Inventory chuyển sang database `inventory` riêng, **chung server** PostgreSQL. Chưa cần server riêng.
2. Đi qua 5 phase: `OldOnly → DualWrite → ReadNew → NewPrimary → NewOnly`. Mỗi lần một bước, lùi được cho tới trước `NewOnly`.
3. Luôn có **một** database chính. Ghi sang bản sao mà lỗi thì không làm hỏng đơn; `verify` và `repair` vá lại.
4. Dòng tồn kho mang `version`, bản cao hơn thắng. Backfill và dual write nhờ vậy đến theo thứ tự nào cũng đúng.
5. Khoá khi chuyển phase là **advisory lock**, không phải `SELECT … FOR SHARE` trên dòng trạng thái.
6. Báo cáo JOIN thay bằng API composition: Ordering đưa ra sản phẩm bán chạy, Inventory trả tồn kho trong một lượt gọi.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Dừng shop, `pg_dump`, mở lại | Mất đơn trong lúc dừng; lùi lại cũng phải dừng |
| Chỉ tách schema + phân quyền | Đủ để chặn JOIN, nhưng kho muốn dump, khôi phục riêng và sau này dời sang server khác dễ hơn |
| Transaction phân tán (2PC) | Hai database cùng phải sống thì mới đặt được đơn |
| CDC (Debezium) ngay từ đầu | Tốt khi bảng lớn hoặc không sửa được code ghi; ở đây thêm Kafka Connect chỉ cho hai bảng (Lab 11) |
| `FOR SHARE` làm khoá | Đo với 16 writer liên tục: 3/3 lần chuyển bị timeout 3 giây; advisory lock chờ 4–10 ms |

## Hệ quả

- Được: đổi model kho mà không hỏi team Ordering; sao lưu và khôi phục riêng.
- Mất: foreign key giữa đơn hàng và tồn kho; transaction chung. Đặt hàng giờ là *giữ hàng → ghi đơn → trả hàng nếu lỗi*.
- Rủi ro còn lại: process chết giữa "giữ hàng" và "ghi đơn" thì hàng bị giữ mãi. Lab 11 (outbox) và Lab 15 (saga) xử lý.
- Mỗi lượt ghi chậm hơn vài mili-giây trong lúc dual write.

## Khi nào xem lại

- Chuyển sang `NewOnly` sau ít nhất một chu kỳ báo cáo tháng chạy ổn ở `NewPrimary`. Sau đó mới xoá bảng cũ.
- Tách server riêng khi tải của Inventory làm chậm Ordering, có số đo chứng minh.
