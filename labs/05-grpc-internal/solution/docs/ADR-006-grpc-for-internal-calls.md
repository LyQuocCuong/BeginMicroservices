# ADR-006 — Batch trước, gRPC cho lời gọi nội bộ, cân bằng tải ở client

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Khoa (SRE), team Cart và Catalog
- **Ticket:** SF-4051

## Bối cảnh

Trang giỏ hàng gọi Catalog 40 lần nối tiếp. Có hai đề xuất: "chuyển sang gRPC" và "thêm API theo lô". Chúng tôi đo cả hai, riêng và chung (số đo trong README).
Lời gọi nội bộ cũng chưa có giới hạn thời gian, và bản thử gRPC đầu tiên dồn mọi lời gọi vào một trong ba replica.

## Quyết định

1. **API đọc nào hay dùng cho danh sách thì có method theo lô**, REST hay gRPC cũng vậy: giới hạn 200, một câu query, phần tử lạ được báo riêng chứ không làm hỏng cả lô.
2. **gRPC cho lời gọi giữa các service của mình** khi cần hợp đồng chặt, deadline hoặc streaming. REST giữ lại cho trình duyệt và đối tác.
3. **Mọi lời gọi có deadline**, trừ stream cố ý mở lâu. Service truyền tiếp bằng `EnableCallContextPropagation`.
4. **Client tự cân bằng tải**: resolver + `round_robin`. Không đặt load balancer L4 trước gRPC.
5. **`.proto` chỉ thêm, không sửa.** Xoá field qua hai lần release (gửi cả hai, rồi mới xoá), số và tên cũ thành `reserved`. Buộc phải vỡ thì mở `shopflow.catalog.v2`.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| gRPC nhưng vẫn gọi từng cái | Round trip còn nguyên; đo được 94 – 97 ms, REST từng cái là 90 – 92 ms |
| Chỉ REST batch | Đủ cho ticket này. Loại vì deadline xuyên chuỗi và stream tồn kho sẽ phải tự viết |
| Proxy L7 (Envoy, YARP) để chia tải | Chạy tốt, client đơn giản; thêm một chặng mạng và một thứ phải vận hành |
| Event thay cho lời gọi | Giỏ hàng cần giá ngay lúc này (xem Lab 08) |

## Hệ quả

- Được: 40 lời gọi còn 1; service treo không giữ tài nguyên của service gọi nó; tải tới đủ mọi replica.
- Mất: vận hành hai giao thức; body nhị phân, `curl` không đọc được; client nào cũng phải cấu hình cân bằng tải.
- Rủi ro còn lại: client quên deadline thì chờ mãi. Cần cấu hình client dùng chung và review.

## Khi nào xem lại

- Khi có service mesh (Lab 31): để mesh chia tải và bỏ `round_robin` ở client.
- Khi một method chỉ còn trình duyệt gọi: REST hoặc JSON transcoding đơn giản hơn.
