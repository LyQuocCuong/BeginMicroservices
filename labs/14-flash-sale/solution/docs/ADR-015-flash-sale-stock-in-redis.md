# ADR-015 — Flash sale: Redis quyết định ai được mua, PostgreSQL giữ kết quả

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Khoa (SRE), Mai (Marketing), anh Nam (kế toán)
- **Ticket:** SF-4141

## Bối cảnh

Đợt sale trước bán lố, và cả shop đứng theo vì hàng nghìn request giữ connection để xếp hàng trước **một dòng** tồn kho. Đợt tới có 100 chiếc và
khoảng 10.000 người bấm trong vài giây. Mỗi khách mua tối đa một chiếc.

## Quyết định

1. **Mặc định cho việc bán hàng hằng ngày: một câu `UPDATE … WHERE stock > 0`** trong PostgreSQL. Không khoá phân tán, không retry.
2. Riêng flash sale: tồn kho nằm trong Redis. Một script Lua kiểm tra khách, trừ tồn và ghi vào stream trong **cùng một bước**.
3. Worker (consumer group) chép stream sang PostgreSQL: **ghi trước, `XACK` sau**, và ghi lặp lại không đổi gì nhờ khoá chính `(item_id, customer_id)`.
4. PostgreSQL là sự thật. Redis mất dữ liệu thì đóng sale, chạy `Reconciler`: tồn = tổng − số đã bán. Không bao giờ nạp lại con số ban đầu.
5. Redis của sale chạy AOF `everysec`, `noeviction`, tách khỏi Redis làm cache (Lab 13).
6. Có phòng chờ trước nút mua: thẻ vào cửa ký HMAC, có hạn, gắn với khách.
7. Ở đâu vẫn dùng khoá Redis thì phải có **fencing token do PostgreSQL kiểm tra**, từ lúc đọc.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| `SELECT … FOR UPDATE` | Đúng số lượng, nhưng ai cũng giữ connection khi xếp hàng; trang khác của shop chờ theo |
| Optimistic với `version` | Đúng số lượng; ở hàng nóng phần lớn công sức bị vứt đi |
| Khoá Redis quanh đoạn đọc–ghi | Bán tuần tự từng chiếc, phần lớn khách nhận "thử lại"; tự nó không đủ an toàn |
| Redlock trên 5 Redis | Thêm 5 node mà vẫn cần fencing token cho dữ liệu tiền |
| AOF `always` | An toàn hơn khi mất điện, nhưng mỗi lần bán phải chờ đĩa; xem lại nếu một lời hứa mất là không chấp nhận được |

## Hệ quả

- Khách nhận `202 Reserved` trước khi PostgreSQL có dòng mua. Trang "đơn của tôi" phải chịu được độ trễ này.
- Máy chủ Redis mất điện: có thể mất khoảng một giây lời hứa. `Reconciler` không để bán lố, nhưng có người phải nhận lời xin lỗi.
- Thêm việc vận hành: theo dõi độ dài stream, số tin chờ xác nhận, diễn tập đối soát trước ngày sale.

## Khi nào xem lại

- Số đo của `Conditional` đủ cho lượng khách thật: bỏ Redis khỏi đường bán, hệ thống bớt hẳn một phần.
- Bán vé có chọn chỗ hoặc giữ chỗ có hạn: cần thêm bước trả hàng (Lab 15).
