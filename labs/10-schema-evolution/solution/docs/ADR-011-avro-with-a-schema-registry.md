# ADR-011 — Event đơn hàng dùng Avro, registry chặn schema làm vỡ người đọc

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Khoa (SRE), anh Nam (kế toán)
- **Ticket:** SF-4101

## Bối cảnh

Ordering đổi `amount` từ số sang object để bán ở nước ngoài. Bốn consumer kẹt ở event đầu tiên có dạng mới, và khởi động lại không giúp gì. Producer không biết ai đang đọc. Topic
`orders.v1` giữ event 30 ngày, nên code mới cũng phải đọc được event cũ.

## Quyết định

1. Event trong Kafka dùng **Avro**, schema nằm trong **Apicurio Registry**, client .NET của Confluent gọi qua API tương thích (`/apis/ccompat/v7`).
2. Luật chung là **`BACKWARD_TRANSITIVE`**: consumer nâng trước, producer sau.
3. Mỗi pull request đổi `.avsc` phải qua `SchemaCheck check`. Bước này so với **mọi** version, và từ chối khi subject không tồn tại, khi mức là `NONE`, hoặc khi không gọi được registry.
4. Producer không được tự đăng ký schema (`AutoRegisterSchemas = false`).
5. `amount` thành union `["long", Money]` trong **cùng topic**. Consumer có một upcaster: số cũ là tiền Việt.
6. Event hỏng sang topic `<topic>.<group>.dlq`, giữ nguyên byte và key. Billing đỗ cả đơn (`ParkOrder`) để giữ thứ tự.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Giữ `amount`, thêm `total` | Consumer cũ đọc đơn SGD thành tiền đồng mà không báo lỗi |
| Topic `orders.v2` | Mọi team phải chuyển, mất thứ tự giữa hai topic; để dành cho lúc đổi key hoặc số partition |
| JSON Schema | Thêm field tuỳ chọn chỉ tương thích một chiều (đo với Apicurio) |
| Protobuf | Cũng tốt; team dữ liệu đã dùng công cụ Avro |
| Bỏ qua event hỏng, chỉ ghi log | Sổ kế toán thiếu mà không ai biết |

## Hệ quả

- Được: thay đổi làm vỡ bị chặn trước khi merge; tua lại từ đầu topic luôn chạy được.
- Mất: thêm một service phải sống. Registry sập thì consumer nào chưa nhớ schema phải chờ.
- Union phải giữ lại chừng nào còn event version 1. Bản chỉ có `Money` bị registry từ chối.
- Registry không kiểm **ý nghĩa**: đổi đơn vị tiền mà giữ kiểu thì vẫn lọt. Review và contract test (Lab 18) lo phần đó.

## Khi nào xem lại

- Đổi key hoặc số partition của `orders.v1`: làm `orders.v2` chỉ có `Money`, bỏ union luôn.
- Registry thành điểm nghẽn: chạy nhiều bản với PostgreSQL, là kiểu lưu trữ trang chủ Apicurio khuyên cho production.
