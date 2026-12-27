# ADR-021 — Một đơn hàng là một trace, và mọi telemetry đi qua Collector

- **Trạng thái:** Chấp nhận · **Người quyết định:** Khoa (SRE), Tuấn (Tech Lead), Vy (Security)
- **Ticket:** SF-4201

## Bối cảnh

Đơn trả bằng ví điện tử bị kẹt nhiều ngày. Mọi dashboard đều xanh, vì service gây lỗi chỉ bỏ qua message chứ không báo lỗi. Tìm nguyên nhân cho
một đơn phải ghép log của ba service bằng tay. Trace có sẵn từ thư viện nhưng đứt ở outbox và Kafka.

## Quyết định

1. Service dùng **OpenTelemetry** và chỉ gửi OTLP tới **Collector**. Nơi lưu (Tempo, Loki, Prometheus) là chi tiết của Collector.
2. Trace đi theo message: header `traceparent` trong Kafka, cột `trace_parent` trong outbox, ghi cùng transaction. Xử lý từng message thì span nhận
   là **con** của span gửi. Xử lý theo lô thì dùng **link**.
3. Mọi span chính và mọi dòng log mang `order.id`. Tên này giống nhau ở mọi service.
4. Metric nghiệp vụ là bắt buộc. Alert đầu tiên đặt trên **"đơn chờ quá lâu"**, không phải trên CPU.
5. Nhãn metric nằm trong **danh sách cho phép** ở `MetricTags`. Id không bao giờ là nhãn metric hay label của Loki.
6. Không ghi dữ liệu cá nhân. Collector che email như lớp thứ hai, và cấu hình đó có test chạy với Collector thật.
7. **Tail sampling:** giữ mọi trace lỗi, mọi trace trên 3 giây, và một phần của phần còn lại. Metric không lấy mẫu.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Gửi thẳng từ service tới nơi lưu | Đổi nơi lưu hay thêm luật che là phải deploy lại mọi service. Không tail sampling được |
| Head sampling | Rẻ hơn, nhưng bỏ mất đúng những trace có lỗi |
| Application Insights | Hợp nếu chạy trên Azure. Code không khoá vào lựa chọn này nên đổi sau được |
| Chỉ tìm log theo mã đơn | Cứu được ticket này, nhưng không thấy được **chỗ đáng ra phải có mà không có** |

## Hệ quả

- Chạy thêm năm container, khoảng 1 GB RAM trong lab, và phải có người trực chúng.
- Ordering tốn thêm khoảng 10% CPU ở 60 đơn/giây.
- Trace chỉ xem được sau khoảng 20 giây (gửi 5 giây, đợi quyết định 10 giây, rồi tới tìm kiếm).
- Chạy hơn một Collector thì phải thêm một lớp chia theo trace id. Chưa làm.
- Collector chết thì mất tầm nhìn nhưng không mất đơn. Cần alert "không có dữ liệu".

## Khi nào xem lại

- Có đơn mất hơn 10 giây mới xong: `decision_wait` không còn đủ, trace lỗi muộn có thể bị bỏ.
- Semantic conventions cho messaging và database đổi: dashboard dựa vào tên cũ sẽ trống.
