# Postmortem: bản phát hành `coral`

*Số liệu từ Drill ngày 2026-12-27: 2 CPU, pool 20 kết nối, `Timeout=5`. "Giây" là giây của Drill.*

## Tóm tắt

Mỗi lần có khách mở trang của một sản phẩm **ngừng bán**, shop mượn một kết nối database và không trả. Sau 20 lần như vậy thì không trang nào mở được nữa.
Đã sửa: kết nối luôn được trả, dù trang kết thúc kiểu gì.

## Ảnh hưởng

Khoảng 30 giây đầu hoàn hảo (p99 dưới 20 ms). Sau đó **100%** trang lỗi, mỗi trang sau đúng 5 giây. Không tự hồi phục. Mọi sản phẩm đều chết, dù chỉ 1% sản phẩm gây ra.

## Bằng chứng

1. p50 là 5.006 ms. Số tròn như vậy là một timeout. `Timeout=5` nằm trong connection string: thời gian đợi một kết nối trống.
2. `dotnet-counters --counters Npgsql`: `used` = **20**, `idle` = 0, `max` = 20, khoảng 50 trang đang chờ. Không đổi trong 12 giây liền.
3. Hỏi phía bên kia, `pg_stat_activity`: 20 kết nối đều **`idle`**, đã lâu tới 50 giây, câu cuối cùng đều là `SELECT warehouse, quantity FROM stock …`.

Shop nói "đang dùng", PostgreSQL nói "đang rảnh". Hai bên chỉ mâu thuẫn như vậy khi có người mượn mà quên trả.

Giả thuyết đã loại: *pool quá nhỏ* (theo định luật Little, 120 trang/giây × 2 ms chưa cần tới 1 kết nối), *truy vấn chậm* (không câu nào đang chạy), *thread pool starvation*
(`dotnet-stack` chỉ thấy 12 thread, không thread nào đứng trong code của ta: các trang chờ bằng `await`).

## Nguyên nhân

`Releases/Coral.cs`: `return "Not sold any more"` nằm **trước** hai dòng `DisposeAsync`. Đường đi đó chỉ chạy khi sản phẩm không có tồn kho, tức là 1% sản phẩm.
Exception hay khách đóng trình duyệt giữa chừng cũng rò rỉ y như vậy.

Vì sao không ai thấy: test có kiểm tra trang ngừng bán, và trang đó **đúng**. Rò rỉ chỉ lộ ra ở lần thứ 21.

## Việc cần làm

- **Sửa:** `await using` cho kết nối, command và reader.
- **Phát hiện sớm:** alert khi `db.client.connection.count{state=used}` bằng `max` quá 30 giây.
- **Ngăn cả loại lỗi:** analyzer CA2000 cho object phải dispose; test gọi mỗi đường đi nhiều lần hơn kích thước pool (`Coral_survives_the_evening`).
