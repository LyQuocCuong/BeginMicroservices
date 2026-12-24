# Interview bank — câu hỏi phỏng vấn microservices

> Gom từ mục 🎤 của các lab. Che cột phải, trả lời thành tiếng, rồi so ý chính. Câu trả lời đầy đủ nằm trong README của lab.

| Lab | Câu hỏi | Ý chính |
|---|---|---|
| 00 | Khi nào bạn khuyên không dùng microservices? | Team nhỏ, ranh giới còn đổi, chưa có deploy tự động và giám sát. Đề xuất modular monolith. |
| 00 | Dấu hiệu của distributed monolith? | Deploy cùng nhau, chung database, không test riêng được từng service. |
| 00 | Microservices có nhanh hơn không? | Không tự nhiên nhanh hơn; nó cho scale riêng phần nóng. |
| 00 | Bốn service 99,9% nối tiếp thì cả luồng bao nhiêu? | Khoảng 99,6%, nếu lỗi độc lập; giảm lời gọi đồng bộ để cải thiện. |
| 00 | Payment lỗi sau khi đã giữ hàng: xử lý thế nào? | Bù trừ bằng token riêng, ghi ý định vào nơi bền để làm lại, reservation có hạn. |
| 01 | Bạn quyết định ranh giới service thế nào? | Từ subdomain/bounded context, kiểm chứng bằng lịch sử commit và trace, rồi xét team, tải, bảo mật. Phân vân thì chọn thô. |
| 01 | Service nên to cỡ nào? | Một team tự làm chủ được, đa số thay đổi không ra khỏi nó. Không tính bằng số dòng code. |
| 01 | Khi nào gộp hai service? | Luôn đổi cùng nhau, gọi nhau dồn dập, cần transaction chung, cùng team. |
| 01 | Hai service gọi nhau 7 lần mỗi request, sửa sao? | Hỏi ranh giới trước; sai thì gộp, đúng thì dùng API thô hoặc giữ bản sao dữ liệu qua event. |
| 01 | "Product" thuộc service nào? | Mỗi context giữ phần của mình, nối bằng SKU. |
| 01 | Conway's Law ảnh hưởng gì? | Kiến trúc sao chép cách các team giao tiếp; chia team theo tầng kỹ thuật thì mọi tính năng thành việc liên team. |
| 01 | Làm sao chứng minh một bản chia là tốt? | Chạy lại lịch sử thay đổi: tỉ lệ gọn trong một service cao, không cặp nào đổi cùng nhau thường xuyên, không service nào ôm hết. |
| 02 | Tách một bảng sang database khác mà không dừng hệ thống, làm thế nào? | Dual write, backfill theo lô, so khớp, chuyển đọc, chuyển ghi, rồi mới bỏ bảng cũ. Mỗi bước deploy riêng và lùi được. |
| 02 | Vì sao dual write không đủ để tin là hai bên giống nhau? | Hai lần ghi không chung transaction: lần thứ hai có thể lỗi hoặc process chết ở giữa. Cần so khớp và vá. |
| 02 | Backfill chạy song song với đơn mới thì tránh ghi đè dữ liệu mới bằng cách nào? | Dòng mang version, chỉ ghi khi version cao hơn. |
| 02 | Rollback migration dữ liệu thế nào? | Sau khi đổi database chính vẫn copy ngược về bên cũ, để lùi được mà không mất đơn. Bỏ bảng cũ là điểm không quay lại, nên làm sau cùng. |
| 02 | Báo cáo cần dữ liệu của 5 service thì làm sao? | Ít dữ liệu, cần số mới: API composition, gọi theo lô. Nhiều dữ liệu hoặc lọc, sắp xếp chéo: một read model/kho báo cáo nhận event (CQRS). Không mở quyền đọc thẳng database. |
| 02 | Database per service có bắt buộc mỗi service một server không? | Không. Schema hoặc database riêng trên cùng server, kèm user và quyền riêng, là đủ để giữ ranh giới. Tách server khi tải đòi hỏi. |
| 02 | Mất transaction chung giữa đơn hàng và tồn kho thì sao? | Giữ hàng trước (idempotent theo mã đơn), ghi đơn sau, lỗi thì trả hàng. Process chết ở giữa thì cần outbox hoặc saga. |
| 02 | Connection pool cạn dù CPU rảnh, nghi gì? | Request đang giữ một connection lại xin thêm một connection từ chính pool đó. Đủ nhiều request cùng lúc thì tất cả chờ nhau tới timeout. |
| 03 | Liveness và readiness khác gì? | Liveness hỏng thì bị restart, readiness hỏng thì bị rút khỏi load balancer nhưng vẫn sống. |
| 03 | Có nên kiểm database trong liveness? | Không. Restart không sửa được database, chỉ làm mọi instance khởi động lại cùng lúc. Để ở readiness. |
| 03 | Readiness có nên kiểm service hàng xóm? | Thường là không: phần không cần hàng xóm vẫn phục vụ được. Xử lý ở từng request bằng timeout, 503, circuit breaker. |
| 03 | Nên chia sẻ code gì giữa các service? | Phần kỹ thuật cắt ngang ít đổi. Không chia sẻ domain model hay data access. |
| 03 | Khi nào thư viện chung thành gánh nặng? | Khi đổi nó buộc deploy nhiều service cùng lúc, hoặc nó bắt đầu biết nghiệp vụ. |
| 03 | Service discovery hoạt động thế nào? | Code gọi theo tên; Aspire tiêm địa chỉ qua cấu hình, Kubernetes dùng DNS của Service. |
| 03 | Aspire khác Docker Compose và Kubernetes ra sao? | Aspire phục vụ vòng lặp dev và test bằng code; Compose dựng container bằng YAML; Kubernetes là runtime production. |
| 03 | Service nên làm gì khi database chưa lên? | Vẫn khởi động, báo "not ready", tự thử lại; không tự thoát để rơi vào vòng lặp restart. |
