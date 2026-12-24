# Glossary — thuật ngữ microservices

> Bổ sung dần theo lab. Giữ thuật ngữ tiếng Anh, giải thích tiếng Việt. Thuật ngữ DDD: xem BeginDDD `docs/glossary.md`.

| Thuật ngữ | Nghĩa ngắn | Lab |
|---|---|---|
| Monolith / Modular monolith | Một đơn vị deploy; loại "modular" có ranh giới module rõ và được test canh | 00 |
| Microservices | Nhiều service deploy độc lập, mỗi service giữ dữ liệu của mình | 00 |
| Distributed monolith | Nhiều service nhưng phải deploy cùng nhau hoặc chung database: trả đủ giá, không có độc lập | 00 |
| Fallacies of distributed computing | Tám điều hay tưởng đúng về mạng (mạng luôn chạy, độ trễ bằng 0…) | 00 |
| Conway's Law | Kiến trúc hệ thống đi theo cấu trúc giao tiếp của tổ chức | 00 |
| Độ sẵn sàng nối tiếp | Tích độ sẵn sàng của mọi service bắt buộc: 99,9% bốn lần còn khoảng 99,6% | 00 |
| Compensating action (bù trừ) | Lệnh nghiệp vụ hoàn tác việc đã làm, thay cho rollback của transaction | 00 |
| p50 / p95 / p99 | Độ trễ mà 50% / 95% / 99% request nhanh hơn hoặc bằng | 00 |
| Coupling khi thay đổi (change coupling) | Hai phần hay phải sửa và deploy cùng nhau; đo từ lịch sử commit | 01 |
| Coupling lúc chạy (runtime coupling) | Một request cần bao nhiêu service sống cùng lúc và gọi nhau bao nhiêu lần | 01 |
| Co-change strength | Số thay đổi đụng cả A và B ÷ số thay đổi đụng A hoặc B | 01 |
| Common Closure Principle | Những thứ thay đổi vì cùng một lý do nên nằm cùng một chỗ | 01 |
| Chatty API | API quá nhỏ khiến một việc nghiệp vụ cần nhiều lượt gọi mạng | 01 |
| Coarse-grained API | API thô: một lượt gọi mang đủ ngữ cảnh cho một việc nghiệp vụ | 01 |
| ADR | Architecture Decision Record: ghi bối cảnh, quyết định, hệ quả, khi nào xem lại | 01 |
| Database per service | Dữ liệu của service là riêng tư, bên ngoài chỉ lấy được qua API; có thể là bảng riêng, schema riêng hoặc server riêng | 02 |
| Parallel change (expand / contract) | Đổi một giao diện theo 3 bước: thêm cái mới, chuyển dần người dùng, bỏ cái cũ | 02 |
| Dual write | Ghi cùng một thay đổi vào hai nơi; không có transaction chung nên luôn cần so khớp | 02 |
| Backfill | Copy dữ liệu đã có từ trước sang nơi mới, theo lô nhỏ, chạy lại được | 02 |
| Versioned upsert | Ghi đè chỉ khi bản mới có `version` cao hơn, nhờ vậy các bản copy đến theo thứ tự nào cũng đúng | 02 |
| Keyset pagination | Lấy trang kế bằng "khoá lớn hơn khoá cuối" thay cho `OFFSET`; trang nào cũng tốn như nhau | 02 |
| Reconciliation (so khớp) | So từng dòng giữa hai nguồn rồi vá phần lệch | 02 |
| Advisory lock | Khoá do ứng dụng tự đặt tên trong PostgreSQL, không gắn với dòng hay bảng nào | 02 |
| API composition | Ứng dụng gọi từng service rồi tự ghép kết quả, thay cho JOIN | 02 |
| Compensation | Hành động nghiệp vụ hoàn tác một bước đã commit (trả hàng đã giữ), thay cho rollback | 02 |
| Liveness | "Process này có cần restart không?" Chỉ nói về bản thân process, không kiểm database hay hàng xóm | 03 |
| Readiness | "Có nên gửi traffic cho tôi lúc này không?" Kiểm thứ service sở hữu | 03 |
| Cascading restart | Một service chết làm các service khác bị restart theo, do health check hỏi hàng xóm | 03 |
| AppHost (Aspire) | Project mô tả cả hệ thống bằng code: container, service, dây nối; dùng cho máy dev và test | 03 |
| ServiceDefaults | Thư viện nhỏ chứa chuẩn kỹ thuật chung: telemetry, health, log, service discovery; không chứa nghiệp vụ | 03 |
| Service discovery | Gọi service theo tên, nền tảng đổi tên thành địa chỉ | 03 |
| OTLP | Giao thức chuẩn của OpenTelemetry để gửi log, trace, metrics | 03 |
| 12-factor app | Bộ 12 nguyên tắc cho ứng dụng cloud: config ở môi trường, process stateless, log ra stdout… | 03 |
| Dev/prod parity | Giữ môi trường dev và production giống nhau nhất có thể, cùng loại và version backing service | 03 |
| Service template | Mẫu `dotnet new` sinh service mới đúng chuẩn; sinh xong code thuộc về team đó | 03 |
