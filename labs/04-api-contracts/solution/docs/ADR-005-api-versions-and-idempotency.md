# ADR-005 — Hai version API chạy song song, contract do CI canh, idempotency nằm chung transaction

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Linh (PO)
- **Ticket:** SF-4041

## Bối cảnh

`total` của v1 bị đổi từ số sang object, app mobile cũ (còn 30% người dùng) crash. Cùng tuần đó, khách bấm "Đặt hàng" hai lần và có
hai đơn. Ta không ép được điện thoại của khách cập nhật, cũng không cấm được khách bấm lại khi mạng chậm.

## Quyết định

1. **Version nằm trong URL** (`/v1`, `/v2`). v1 đóng băng, có DTO riêng, có ngày deprecated và ngày sunset. v2 có `Money`, danh sách bọc
   trong object, cursor, `Idempotency-Key` bắt buộc. Thay đổi chỉ thêm thì **không** tạo version mới.
2. **Contract đã công bố** nằm trong `contracts/`. Mỗi lần build sinh lại OpenAPI; CI so hai file bằng **oasdiff** (container, pin
   `v1.46.0`) với `fail-on: ERR`. Exit code khác 0 thì không merge.
3. **Idempotency:** key, đơn hàng và response đã trả nằm trong **một transaction**; primary key `(customer_id, key)` chọn người thắng.
   Request trùng chờ tối đa 2 giây rồi nhận 409. Key được giữ 24 giờ.
4. Key được lưu **khi và chỉ khi** đơn được lưu. Response lỗi không lưu, nên khách sửa rồi gửi lại bằng cùng key được.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Tự viết tool so OpenAPI bằng C# | Phải tự nghĩ đủ các luật (enum, required, min/max, `$ref`…). Thiếu một luật là gate xanh giả. oasdiff là Apache-2.0, có sẵn các luật đó và chạy không cần mạng |
| Version trong header | URL sạch hơn, nhưng khó thử bằng trình duyệt, khó nhìn trong log và dễ sai cấu hình cache |
| Kiểm tra key rồi mới ghi | Hai request cùng lúc đều thấy "chưa có". Xem số đo trong README |
| Commit key trước, làm việc sau (lease) | Cần khi handler gọi ra ngoài. Ở đây chỉ thêm trạng thái "dở dang" phải dọn khi process chết |
| Lưu key trong Redis | Key và đơn ở hai nơi, không chung transaction: process chết ở giữa là lệch |

## Hệ quả

- Được: không có trạng thái dở dang; process chết thì PostgreSQL tự rollback.
- Mất: một request trùng giữ một connection trong lúc chờ (tối đa 2 giây); mỗi đơn thêm vài lượt gọi database.
- App v1 không gửi key nên v1 vẫn có thể bị đơn đôi. Chỉ hết hẳn khi v1 tắt.
- Diff OpenAPI chỉ thấy **hình dạng**, không thấy **ý nghĩa** (đổi đơn vị tiền mà giữ nguyên kiểu số). Lab 18 bổ sung phần này.

## Khi nào xem lại

- Khi đặt hàng phải gọi cổng thanh toán hoặc service khác trong cùng request: chuyển sang lưu từng bước (Lab 11, Lab 15).
- Khi metric `shopflow.api.requests{api.version="v1"}` về 0, hoặc tới ngày sunset 30/06/2027: xoá v1.
