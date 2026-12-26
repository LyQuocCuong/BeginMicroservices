# ADR-012 — Debezium đọc WAL thay cho relay quét bảng outbox

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Khoa (SRE)
- **Ticket:** SF-4111

## Bối cảnh

Relay của Ordering hỏi bảng outbox theo nhịp: nhịp dày thì tốn database, nhịp thưa thì event trễ. Chương trình kho năm 2009 cũng cần phát event
nhưng không ai sửa được code. Kafka và Kafka Connect sẽ dùng cho nhiều service, không riêng Ordering.

## Quyết định

1. **Bảng outbox vẫn giữ nguyên vai trò**: ghi cùng transaction với đơn. Chỉ thay người gửi: Debezium 3.8, plugin `pgoutput`, SMT Outbox Event Router.
2. Publication và login `cdc` do chủ database tạo: chỉ `INSERT`, chỉ bảng outbox. Connector không được tự tạo publication.
3. Giữ dòng outbox **7 ngày**, chia partition theo ngày, dọn bằng `DETACH` + `DROP`. Không xoá ngay sau khi ghi.
4. `max_slot_wal_keep_size` luôn có giá trị. **Đĩa của shop quan trọng hơn slot.** Mất slot thì bỏ slot, snapshot lại từ bảng outbox.
5. Mọi connector có heartbeat ghi vào WAL. Cảnh báo theo **task** và theo **slot**, không theo trạng thái connector.
6. Bảng legacy: CDC ra topic thô, chỉ một adapter được đọc. Bên ngoài chỉ thấy `shipments.v1`.
7. Consumer khử trùng theo `eventId`. Không ai được đọc CDC thẳng từ bảng nội bộ của service khác.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Giữ relay, thêm partial index | Hết nóng database, nhưng vẫn trễ theo nhịp, và không giúp được chương trình kho |
| Outbox của Wolverine (Lab 08) | Rất hợp khi service là .NET và tự gửi được. Kho không phải .NET và không sửa được |
| CDC thẳng bảng `orders` | Mỗi cột thành hợp đồng công khai; đổi tên một cột làm doanh thu về 0 mà không có lỗi |
| Xoá dòng outbox trong cùng transaction | Bảng luôn rỗng, nhưng mất slot là mất event vĩnh viễn |

## Hệ quả

- Được: Ordering không còn biết Kafka là gì; event tới trong khoảng 0,1 giây; service cũ phát được event.
- Mất: thêm một JVM phải vận hành, và một slot **có thể làm đầy đĩa database** nếu không ai trông.
- Đổi cấu trúc bảng outbox nay là việc có hai bên: phải thử với connector trước khi deploy.

## Khi nào xem lại

- Chỉ còn một service cần gửi event: relay trong service rẻ hơn cả cụm Connect.
- PostgreSQL lên cụm nhiều máy: bật failover slot (`slot.failover`, có từ PostgreSQL 17).
