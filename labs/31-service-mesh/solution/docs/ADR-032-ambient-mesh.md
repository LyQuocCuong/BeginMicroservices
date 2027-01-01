# ADR-032 — Mã hoá và danh tính giữa các service do mesh lo; retry vẫn nằm trong code

- **Trạng thái:** Chấp nhận · **Người quyết định:** Hương (Security), Khoa (SRE), Tuấn (Tech Lead)
- **Ticket:** SF-4311

## Bối cảnh

Audit đọc được số thẻ trên mạng nội bộ và yêu cầu mã hoá mọi kết nối, kể cả tới database, trong hai tuần. Hệ thống có tám service, sắp có hai ngôn ngữ. Cùng lúc,
một script của đội khác hoàn tiền nhầm được vì Payment không biết ai đang gọi mình.

## Quyết định

1. **Istio ở chế độ ambient**: ztunnel mã hoá mọi kết nối TCP và gắn danh tính cho hai đầu. Không thêm container vào pod, không sửa code.
2. **`STRICT` cho cả mesh**, bật sau khi log không còn dòng `plain text` nào.
3. **Từ chối mặc định, rồi danh sách cho phép** theo service account. Mỗi service một account riêng. Không viết luật kiểu "cấm X".
4. **Waypoint chỉ cho service cần luật theo HTTP.** Hiện tại là Payment. Pod của nó chỉ nhận lời gọi từ waypoint.
5. **Retry, timeout, circuit breaker ở trong code** (ADR-008). Mesh không có `VirtualService` nào ở production.
6. **JWT của người dùng vẫn được kiểm trong service** (Lab 16, 17). Mesh không biết khách hàng là ai.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| TLS trong từng app | Mỗi ngôn ngữ làm một kiểu, và ai đó phải đổi chứng chỉ cho tám service, PostgreSQL, Kafka, Redis |
| Mã hoá ở CNI (WireGuard) | Rẻ nhất, và đủ nếu chỉ cần mã hoá. Nhưng nó chỉ biết *máy*, không biết *service*, nên không chặn được Reports |
| Istio sidecar | Chín hơn và đủ tính năng hơn. Nhưng thêm một Envoy cho mỗi pod, và phải khởi động lại mọi pod mỗi lần nâng cấp |
| Waypoint cho cả namespace | Thêm một chặng Envoy trên đường đi của mọi lời gọi, trong khi chỉ một service cần |

## Hệ quả

- Thêm một hệ thống phải nâng cấp vài tháng một lần. Cần người trực biết đọc log của ztunnel.
- ztunnel là điểm chung của mọi pod trên một máy. Nâng cấp nó theo từng máy, như nâng cấp máy.
- istiod cần từ hai bản trở lên. Không phát hành khi nó chết: pod mới báo `Ready` mà không có mạng, và rolling update thay hết pod cũ bằng chúng.
- Service account thành danh tính: ai tạo được pod trong namespace `shop` thì mượn được nó. RBAC và GitOps (ADR-027) phải đủ chặt.
- PostgreSQL bật keepalive, vì vào và ra khỏi mesh làm đứt kết nối mà server không biết.
- Chưa có nhiều cluster. Khi cần (Lab 37) phải xem lại ambient đã hỗ trợ tới đâu.
