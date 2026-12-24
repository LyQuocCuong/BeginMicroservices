# ADR-004: Aspire AppHost cho máy dev, một thư viện chuẩn nhỏ cho mọi service

- **Trạng thái:** Accepted · 24/12/2026 · Ticket SF-4031

## Bối cảnh

Ba service, ba kiểu health check và log. Dựng hệ thống bằng tay cần 7 lệnh và 5 giá trị cấu hình. Một service chết từng khiến hai service khác bị restart.

## Quyết định

1. Mô tả hệ thống local bằng **Aspire AppHost**. AppHost dùng cho máy dev và test, không phục vụ traffic production.
2. `ShopFlow.ServiceDefaults` chứa **chỉ phần kỹ thuật**: telemetry, service discovery, log request, health, kết nối database. Không có kiểu dữ liệu nghiệp vụ.
3. `/health/live` không chạy check nào. `/health/ready` chỉ kiểm thứ service sở hữu. Không endpoint nào hỏi hàng xóm.
4. Service mới sinh từ template `shopflow-service` và phải có mặt trong `ServiceStandardTests`.

## Phương án đã loại

- **Docker Compose:** phải build lại image khi sửa code, tự nối dây và tự thêm telemetry. Vẫn hợp lý nếu sau này đa số service không phải .NET.
- **Kubernetes local ngay từ đầu:** giống production nhất nhưng vòng lặp sửa–chạy chậm nhất. Dùng từ Module 5 để kiểm manifest và probe.
- **Mỗi team tự viết:** chính là tình trạng hiện tại.

## Hệ quả

- (+) Một lệnh chạy cả hệ thống; dây nối được test tự động.
- (+) Một service chết chỉ khiến chính nó bị restart.
- (−) Khởi động chậm hơn script viết tay: 10,8–17,8 s so với 3,4–4,1 s.
- (−) ServiceDefaults là điểm chung: thay đổi phá vỡ sẽ đụng mọi service. Khi tách repo phải phát hành thành package có version.
- (−) Phải theo nhịp nâng version của Aspire (đang ghim YamlDotNet 18.1.2 vì lỗ hổng ở bản bắc cầu).

## Xem lại khi

Có service không phải .NET chiếm đa số, ServiceDefaults cần biết nghiệp vụ, hoặc phải deploy mọi service chỉ vì thư viện này đổi.
