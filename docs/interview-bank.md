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
| 04 | Thiết kế API thanh toán an toàn khi client retry? | Client gửi `Idempotency-Key`; server giành key bằng unique constraint, so fingerprint, lưu kết quả để trả lại. Có gọi cổng thanh toán thì lưu trạng thái từng bước và truyền một key cố định sang cổng. |
| 04 | Vì sao "kiểm tra rồi ghi" vẫn tạo hai đơn? | Giữa hai lệnh có một khoảng hở dài bằng thời gian xử lý. Hai request cùng lúc đều thấy chưa có. Phải kiểm tra và giành chỗ trong một thao tác nguyên tử. |
| 04 | Có unique constraint rồi, process chết giữa đường thì sao? | Nếu key và đơn commit riêng thì vẫn sai. Đặt chung một transaction thì cả hai cùng rollback, và lần gửi lại chạy như lần đầu. |
| 04 | Khi nào trả 409, khi nào 422? | 409: request đầu với key đó còn đang chạy, cứ gửi lại y nguyên. 422: key đã dùng cho một request khác, client phải tạo key mới. |
| 04 | Thêm giá trị enum vào response có phải breaking change? | Có, nếu contract không nói trước là danh sách sẽ còn dài ra: client cũ có thể không có nhánh xử lý. |
| 04 | Tắt một version API cũ như thế nào? | Công bố ngày, gửi `Deprecation` và `Sunset`, đo lưu lượng theo version, tìm ai còn dùng, tắt thử vài phút, hết lưu lượng mới xoá. |
| 04 | OpenAPI diff không bắt được gì? | Thay đổi về ý nghĩa mà giữ nguyên hình dạng, ví dụ đổi đơn vị tiền. Cần contract test (Pact). |
| 05 | gRPC nhanh hơn REST bao nhiêu? | Tuỳ hình dạng lời gọi. Lab này đo: gọi từng cái thì gRPC không nhanh hơn REST; phần lợi lớn đến từ batch. gRPC cho thêm body nhỏ hơn, hợp đồng chặt, deadline và streaming. |
| 05 | Vì sao load balancer L4 không chia đều gRPC? | Nó chia kết nối. gRPC dồn mọi lời gọi vào một kết nối HTTP/2 sống lâu, nên một replica nhận hết. Dùng load balancer L7 hoặc cân bằng tải phía client. |
| 05 | Trình duyệt gọi gRPC được không? | Không trực tiếp, vì trình duyệt không cho điều khiển HTTP/2 đủ sâu. Dùng gRPC-Web, JSON transcoding, hoặc để BFF đứng giữa. |
| 05 | Deadline khác timeout thế nào? | Timeout là khoảng thời gian của một lời gọi. Deadline là một thời điểm, truyền được qua nhiều service nên cả chuỗi dùng chung một ngân sách thời gian. |
| 05 | Quên deadline thì sao? | gRPC không có giá trị mặc định. Service phía sau treo thì lời gọi, bộ nhớ và stream của mọi tầng phía trước bị giữ theo. |
| 05 | Xoá một field trong `.proto` thế nào cho an toàn? | Gửi song song field cũ và mới, chờ client cũ biến mất, xoá field rồi `reserved` cả số lẫn tên. Dùng lại số cũ cho giá trị sai mà không báo lỗi. |
| 05 | Khi nào không dùng gRPC? | API cho trình duyệt hoặc đối tác, team nhỏ ít service, hoặc khi event hợp hơn. REST batch đã đủ cho phần lớn trang chậm vì N+1. |
| 06 | API gateway và BFF khác nhau thế nào? | Gateway lo việc kỹ thuật chung cho mọi client: định tuyến, nhận diện, giới hạn. BFF ghép dữ liệu cho một loại client và do team frontend sở hữu. |
| 06 | Gateway có phải điểm chết duy nhất không? | Có, nếu chỉ chạy một bản. Chạy nhiều replica không giữ trạng thái sau load balancer, để trạng thái chung ở Redis và có đường lui khi Redis hỏng. |
| 06 | Logic nào không được đặt ở gateway? | Luật nghiệp vụ. Người gọi nội bộ không đi qua gateway nên nhận kết quả khác, và mọi team phải chờ team gateway. |
| 06 | Rate limit trong RAM với N replica thì sao? | Mỗi bản đếm riêng nên giới hạn thực gấp N. Đếm chung ở Redis bằng một script nguyên tử. |
| 06 | Redis chết thì rate limiter làm gì? | Tuỳ endpoint. Shop thì chuyển sang bộ đếm tại chỗ với giới hạn chia cho số replica; chống dò mật khẩu thì từ chối. Phải có deadline ngắn để không treo theo Redis. |
| 06 | Một service lỗi thì trang ghép từ ba service trả gì? | Phân loại phần bắt buộc và phần phụ. Phần phụ lỗi thì trả 200 kèm danh sách phần thiếu; phần bắt buộc lỗi thì 503. |
| 06 | Fixed window có nhược điểm gì? | Dồn cục: cả hạn mức có thể đi hết trong vài phần mười giây đầu, và hai ô liền nhau cho gấp đôi ở ranh giới. Dùng ô nhỏ hơn, sliding window hoặc token bucket. |
| 07 | Một service chậm nguy hiểm hơn một service chết ở điểm nào? | Chết thì lời gọi lỗi ngay và trả lại tài nguyên. Chậm thì mỗi lời gọi giữ connection, bộ nhớ, chỗ trong pool suốt thời gian chờ, tới khi phần không liên quan cũng hết tài nguyên. |
| 07 | Khi nào không được retry? | Lỗi vĩnh viễn (4xx, thẻ bị từ chối); thao tác không idempotent; server báo quá tải; hết ngân sách thời gian; một tầng khác đã retry rồi. |
| 07 | Vì sao chỉ retry ở một tầng? | Số lần thử nhân với nhau: 3 tầng × 3 lần là 27 lời gọi. Chọn tầng ngay trên nơi lỗi và biết thao tác có idempotent không. |
| 07 | Timeout chọn bao nhiêu? | Lấy percentile của service phía sau ứng với tỷ lệ timeout nhầm chấp nhận được (0,1% → p99,9), rồi kiểm tra tổng cả chuỗi không vượt thời gian khách chịu chờ. |
| 07 | Circuit breaker khác bulkhead thế nào? | Bulkhead giới hạn số lời gọi cùng lúc, có tác dụng từ giây đầu. Breaker cần đủ lỗi mới mở, sau đó ngừng gọi hẳn để cả hai bên được nghỉ. Breaker không thấy "chậm" nếu thiếu timeout. |
| 07 | Hệ thống không tự hồi phục dù nguyên nhân gốc đã hết, làm gì? | Giảm mạnh tải hoặc tắt retry, bỏ hàng chờ cũ, rồi mở lại dần. Chỉ restart thì cơn retry đang chờ sẽ đè service mới. Về lâu dài: deadline, hàng chờ ngắn, retry budget. |
| 07 | Gọi thanh toán bị timeout thì trả lời khách thế nào? | Kết quả là "không biết", không phải "lỗi". Lưu đơn ở trạng thái chờ thanh toán, hỏi lại sau với cùng idempotency key. |
| 08 | Bước nào của checkout bắt buộc đồng bộ? | Bước mà câu trả lời làm thay đổi điều nói với khách ngay lúc đó, thường là giữ hàng. Mail, điểm, thống kê là hệ quả nên đi bằng event. Trừ tiền tuỳ nghiệp vụ. |
| 08 | 5 service nối tiếp, mỗi cái 99,9%: độ sẵn sàng? | 0,999⁵ ≈ 99,5%, khoảng 216 phút lỗi trong 30 ngày thay vì 43 (giả định lỗi độc lập). Bớt mắt xích phải chờ hiệu quả hơn nâng từng service. |
| 08 | Event mỏng hay event dày? | Mặc định dày vừa đủ để bên nhận không phải gọi lại. Mỏng khi dữ liệu lớn, nhạy cảm hoặc phải mới nhất. Mỏng tạo tải ngược và làm bên nhận phụ thuộc bên gửi; dày thì khó đổi cấu trúc và nhân bản dữ liệu. |
| 08 | Framework đã có inbox, sao vẫn cần khoá nghiệp vụ? | Inbox nhận ra message theo id và chỉ nhớ một thời gian. Cùng một đơn trong message mới (phát lại, replay) thì chỉ `orderId` mới bắt được. |
| 08 | Service giữ bản sao dữ liệu của service khác, làm sao biết bản sao còn dùng được? | Đo tuổi của luồng event bằng heartbeat, không phải tuổi của từng dòng. Có luật viết ra: mới thì dùng, cũ thì hỏi, quá hạn thì từ chối. |
| 08 | Broker chết thì API có chết theo không? | Có outbox thì không, với điều kiện request không chờ bước gửi. Broker bị treo nguy hiểm hơn broker tắt hẳn, vì lời gọi không trả lỗi mà cứ đứng đó. |
| 08 | Khi nào choreography nên đổi sang orchestration? | Khi không ai trả lời được đơn đang ở bước nào, khi một bước phải chờ nhiều bước khác, có hẹn giờ hay chờ duyệt, hoặc khi event thật ra là mệnh lệnh. |
| 08 | Vì sao không chia sẻ DLL chứa class event? | Mọi service phải nâng cấp cùng nhau. Dùng tên `type` có version và một tài liệu AsyncAPI có test; mỗi bên khai báo field mình cần và bỏ qua field lạ. |
| 09 | Kafka giữ thứ tự ở mức nào? | Trong một partition. Cùng key thì cùng partition, miễn là số partition không đổi và mọi producer dùng chung cách băm. |
| 09 | Consumer nhiều hơn partition thì sao? | Phần dư ngồi chờ. Số partition là mức song song tối đa của một group. |
| 09 | Commit offset lúc nào? | Sau khi đã lưu kết quả. Crash ở giữa thì event đến lần nữa, nên chỗ lưu phải idempotent. Commit trước thì crash là mất, mà lag vẫn về 0. |
| 09 | Exactly-once của Kafka có thật không? | Có, trong phạm vi đọc Kafka → xử lý → ghi Kafka bằng transaction. Ra database hay gọi API thì không: phải lưu offset cùng transaction với kết quả, hoặc khử trùng theo mã event. |
| 09 | `acks=all` đã đủ an toàn chưa? | Chưa. ISR có thể chỉ còn một mình leader. Cần thêm `min.insync.replicas=2` với 3 bản sao. |
| 09 | Lag tăng, bạn làm gì? | Xem theo từng partition. Tăng đều thì thêm consumer (tới bằng số partition); chỉ một partition tăng thì là hot key hoặc một event lỗi chặn cả hàng. |
| 09 | Tăng số partition có rủi ro gì? | Key đổi partition nên thứ tự vỡ với các đối tượng đang dở. Tạo topic mới, cho consumer đọc hết topic cũ rồi mới chuyển. |
| 09 | Kafka hay RabbitMQ? | Nhiều bên đọc cùng luồng, cần tua lại, cần thứ tự theo key: Kafka. Giao việc từng message với retry, trễ, ưu tiên: RabbitMQ. |
| 10 | Xoá một field khỏi event đang có 10 consumer: các bước? | Tìm ai dùng field, thêm default trước (bản này FULL), đợi cả 10 consumer nâng, rồi producer mới bỏ field. Xoá thẳng vẫn qua luật BACKWARD nhưng consumer cũ chết. |
| 10 | Backward và forward: nâng ai trước? | Backward thì consumer trước, forward thì producer trước, full thì tuỳ. Kafka hay chọn backward vì event cũ còn trong topic. |
| 10 | Vì sao cần `_TRANSITIVE`? | Topic giữ event của mọi version. Luật thường chỉ so với version cuối, nên v3 có thể đọc được v2 mà chết ở v1 khi tua lại. |
| 10 | Schema registry có chặn được mọi lỗi không? | Không. Nó so hình dạng, không so ý nghĩa: đổi đồng thành cent vẫn lọt. Nó cũng không chặn producer thường gửi byte bất kỳ. |
| 10 | Consumer gặp event không đọc được thì làm gì? | Phân biệt lỗi của event với sự cố xung quanh. Sự cố thì chờ, thử lại. Event hỏng thì chép sang DLQ, đợi xác nhận, rồi mới dời offset. |
| 10 | DLQ ảnh hưởng thứ tự ra sao? | Bỏ qua event 2 mà làm event 3 là vỡ thứ tự của key. Cần thứ tự thì đỗ luôn các event sau của key đó tới khi sửa xong. |
| 10 | Version mới trong topic cũ hay topic mới? | Upcaster nối được cũ với mới thì ở lại topic cũ. Đổi key, số partition hoặc ý nghĩa thì tạo topic mới và chạy song song. |
| 11 | CDC có thay được domain event không? | Không. CDC nói cột nào đổi, không nói vì sao, và biến cấu trúc bảng thành hợp đồng công khai. Dùng CDC để chuyển event đã viết sẵn trong outbox. |
| 11 | Replication slot nguy hiểm ở đâu? | Nó cấm PostgreSQL xoá WAL. Không ai đọc thì đĩa đầy và cả database dừng. Đặt `max_slot_wal_keep_size`, cảnh báo theo WAL bị giữ, xoá slot bỏ không. |
| 11 | Mất slot thì làm gì? | Dừng connector, bỏ slot, chạy lại với snapshot. Event còn trong bảng outbox được gửi lại, consumer khử trùng. Dòng outbox đã xoá thì phải đối soát với bảng đơn. |
| 11 | Khi nào polling đủ tốt? | Một service, trễ cỡ giây chấp nhận được, có partial index cho dòng chưa gửi. CDC đáng tiền khi nhiều nguồn, cần nhanh, hoặc nguồn không sửa được code. |
| 11 | Vì sao consumer vẫn phải idempotent khi dùng Debezium? | Khi khôi phục sau lỗi hoặc snapshot lại, event được gửi lần nữa. Lưu mã event trong cùng transaction với kết quả. |
| 11 | Connector đang `RUNNING` mà WAL vẫn phình, vì sao? | Bảng được theo dõi im lặng còn bảng khác ghi nhiều. WAL chung cả server, slot chỉ tiến khi có gì để xác nhận. Thêm heartbeat ghi vào WAL. |
| 11 | Lấy event từ một hệ cũ không sửa được code? | CDC bảng của nó ra topic thô, một adapter dịch thành event có tên nghiệp vụ và mã tất định; gặp dữ liệu lạ thì dừng chứ không đoán. |
| 12 | Khách vừa đặt xong mà không thấy đơn, xử lý thế nào? | Trang xác nhận dùng dữ liệu lệnh ghi trả về; trang lịch sử gửi mã đơn + version và chờ có giới hạn; quá hạn thì báo "đang xử lý". |
| 12 | API composition hay read model? | Composition trước, nhớ gộp lượt gọi. Read model khi phải lọc, sắp xếp, đếm qua nhiều service, đọc nhiều, hoặc phải sống khi service nguồn hỏng. |
| 12 | `OrderShipped` đến trước `OrderPaid` thì sao? | Áp dụng theo số thứ tự của đơn: nhỏ hơn là trùng, kế tiếp thì làm, lớn hơn thì cất và báo thiếu. Event mang toàn bộ trạng thái thì chỉ cần giữ version cao nhất. |
| 12 | Kafka giữ thứ tự theo key rồi, sao còn cần version? | Nó giữ thứ tự **ghi vào**. Gửi lại, hai relay, dead letter đẩy lại hay tăng partition làm sai thứ tự từ trước đó; at-least-once làm event trùng. |
| 12 | Đổi analyzer hoặc cấu trúc read model mà không downtime? | Dựng thế hệ mới bằng consumer group mới, so khớp từng document, đổi alias trong một request, giữ thế hệ cũ chạy tiếp để quay lui. |
| 12 | Dựng lại từ topic có gì cần để ý? | Topic còn đủ event từ đầu không. Lag bằng 0 không chứng minh là đủ, phải so khớp. Thiếu thì dùng snapshot rồi đọc tiếp. |
| 12 | Xoá dữ liệu cá nhân khi event nằm trong Kafka? | Crypto-shredding: xoá khoá trước, rồi lau mọi read model, cache, kho dữ liệu; nhớ bản sao lưu của kho khoá. |
| 12 | Ghi hai kho (MongoDB và Elasticsearch) mà không có transaction chung thì sao? | Ghi cả hai rồi mới commit offset, mỗi lần ghi đều idempotent, lô nào lỗi thì chạy lại cả lô. |
| 13 | Cache stampede là gì, chống thế nào? | Một key nóng hết hạn và mọi request cùng đi lấy lại. Một key: single flight, hoặc trả bản cũ và làm mới ở phía sau. Nhiều key hết hạn cùng lúc: jitter. Hai bệnh khác nhau, cần cả hai thuốc. |
| 13 | HybridCache bảo vệ tới đâu? | Trong một process: một key chỉ một lần load. N replica vẫn có thể load N lần, và xoá theo key hay tag không chạm tới bộ nhớ của replica khác. |
| 13 | Vì sao xoá cache khó? | Dữ liệu nằm ở nhiều nơi, tin báo có thể mất, và một câu truy vấn đang chạy có thể ghi lại giá cũ sau khi đã xoá. Vì vậy: commit trước, xoá sau, báo mọi replica, và luôn có TTL làm lưới đỡ. |
| 13 | Redis chết thì hệ thống nên làm gì? | Chạy tiếp mà không có nó: timeout ngắn, breaker, giới hạn số truy vấn xuống database, trả bản cũ. Không dồn hết tải xuống database, và không đưa Redis vào health check. |
| 13 | Dữ liệu nào không nên cache? | Giá và tồn kho lúc thanh toán, dữ liệu riêng của một khách dưới key chung, và dữ liệu hiếm khi được đọc lại lần thứ hai. |
| 13 | Thêm timeout cho Redis có luôn tốt hơn không? | Không. Bỏ Redis nhanh nghĩa là database nhận tải nhanh. Phải có giới hạn cho database trước hoặc cùng lúc. |
| 13 | Hit ratio 95% là tốt? | Chưa đủ để biết. Nhìn thêm số truy vấn tới database mỗi giây và chuyện gì xảy ra khi hit ratio về 0. Từ 95% xuống 90% là số truy vấn tăng gấp đôi. |
| 13 | Khi nào không cần cache? | Khi database còn thừa sức và câu truy vấn đã có index đúng. Cache thêm một nguồn sai lệch và một thứ có thể hỏng. |
| 14 | Thiết kế flash sale 100 chiếc, 10.000 người bấm? | Phòng chờ cho vào theo nhịp; trừ tồn nguyên tử ở một chỗ (một câu `UPDATE` có điều kiện, hoặc Lua trong Redis khi cần nhanh hơn); mỗi khách một chiếc bằng khoá chính; phần sau (thanh toán, email) đi bất đồng bộ; đối soát sau sự cố. |
| 14 | Redis lock có đủ an toàn cho tiền không? | Tự nó thì không. Người giữ khoá có thể dừng lâu hơn thời hạn và vẫn ghi. Cần database kiểm tra fencing token hoặc điều kiện ghi; khi đó khoá chỉ còn để đỡ tốn công. |
| 14 | `SELECT FOR UPDATE` đúng, sao vẫn làm sập shop? | Người xếp hàng giữ connection. Pool cạn thì trang không liên quan cũng phải chờ. Sửa: câu lệnh ngắn hơn, pool riêng, hoặc phòng chờ. |
| 14 | Optimistic hay pessimistic? | Ít va chạm: optimistic. Hàng nóng: phần lớn lần thử bị vứt đi; dùng một câu `UPDATE` có điều kiện để database tự tính. |
| 14 | Redis trừ tồn xong thì process chết, làm sao không mất hàng? | Trừ và ghi vào stream trong cùng một script. Worker ghi PostgreSQL rồi mới `XACK`; worker khác nhận lại tin bỏ dở; ghi lặp lại vô hại. |
| 14 | Redis khởi động lại và mất dữ liệu? | Thiếu key tồn kho nghĩa là đóng cửa, không phải còn đủ hàng. Tính lại từ PostgreSQL: tổng − đã bán. Ai đã được hứa mà hàng hết thì phải xử lý bằng tay. |
| 14 | Kleppmann và antirez bất đồng ở đâu? | Kleppmann: Redlock dựa vào thời gian và không có token tăng dần, nên không dùng khi sai là hỏng dữ liệu. antirez: giả định về thời gian là hợp lý, và nơi lưu kiểm tra được token thì đâu cần khoá mạnh. Cả hai cùng dẫn tới: với tiền, để nơi lưu dữ liệu quyết định. |
| 14 | Vì sao kết quả load test đẹp mà ngày sale vẫn sập? | Hay gặp vì dùng closed model: người ảo chờ trả lời rồi mới bấm tiếp, nên hệ thống chậm thì tải tự giảm. Dùng open model. |
| 15 | Temporal khác message queue ở đâu? | Queue giao một message rồi quên; Temporal nhớ cả quy trình: đã làm gì, đang chờ gì, hẹn giờ nào. Báo tin cho nhiều service vẫn là việc của Kafka. |
| 15 | Khi nào Temporal quá nặng? | Một transaction và một event (outbox là đủ), quy trình ngắn, khách đang chờ câu trả lời, hoặc không ai vận hành thêm một cụm. |
| 15 | Chạy lại từ đầu mà sao không trừ tiền hai lần? | Bước đã có kết quả thì không chạy lại. Worker chết trước khi báo kết quả thì activity chạy lại thật, nên cần khoá idempotency không đổi. |
| 15 | Vì sao code workflow phải tất định? | Trạng thái được dựng lại bằng cách so từng lệnh với history. .NET không có sandbox, nên cần replay test trong CI. |
| 15 | Sửa quy trình khi còn hàng nghìn đơn đang chạy? | `Patched` hoặc Worker Versioning, chạy replay test với history thật trước khi deploy. Deploy hỏng thì đơn đứng yên, không mất. |
| 15 | Hoàn tác trong saga hay sai ở đâu? | Đăng ký sau khi làm (mất dấu bước tưởng lỗi mà đã chạy), hoàn tác không chịu được "chưa có gì", và hoàn tác bị huỷ theo khi workflow bị huỷ. |
| 16 | Service B biết gì về user và về service A? | Với token exchange: `sub` và `roles` là user, `azp` là service A, `aud` là chính B, `scope` là việc A được xin. |
| 16 | Có gateway rồi sao service còn kiểm tra token? | Kẻ đã vào mạng nội bộ không đi qua gateway, và quyền trên từng thao tác chỉ service đó biết. |
| 16 | Confused deputy là gì? | Service có quyền làm thay cho người không có quyền, vì nơi quyết định chỉ thấy service. Mang danh tính user tới nơi quyết định. |
| 16 | Message trong Kafka thì xác thực ra sao? | Broker xác thực kết nối, ACL cho phép ghi topic nào. Không bỏ access token vào message. |
| 16 | Thu hồi quyền bao lâu có hiệu lực? | JWT kiểm tại chỗ thì tới khi hết hạn, cộng dung sai đồng hồ (mặc định .NET là 5 phút). Cần nhanh hơn thì token ngắn hoặc introspection. |
| 16 | Có mTLS rồi thì cần token không? | mTLS chứng minh máy nào gọi; không nói user nào và được phép làm gì. |
| 17 | Phân quyền tập trung hay phân tán? | Luật và quan hệ tập trung, việc chặn ở từng service vì chỉ nó biết tài nguyên. |
| 17 | Khi nào RBAC không đủ? | Khi tên role bắt đầu chứa tên kho hoặc tên khách hàng. Lúc đó cái thiếu là quan hệ. |
| 17 | Thu hồi quyền bao lâu có hiệu lực? | Độ trễ đồng bộ, cộng thời gian nhớ ở service, cộng cache của engine. Thao tác thay đổi thì không dùng câu trả lời cũ. |
| 17 | Dịch vụ phân quyền chết thì sao? | Thay đổi thì 503. Xem thì dùng câu trả lời gần đây trong thời hạn đã thống nhất. Không trả 403 cho "không biết". |
| 17 | Lọc danh sách theo quyền thế nào? | Hỏi engine các cấp cha (kho, thư mục), để database lọc và phân trang. Để ý trần kết quả. |
| 17 | Đồng bộ quyền từ database của mình sang OpenFGA? | Outbox, đúng thứ tự, idempotent, để riêng dòng hỏng, và đối soát định kỳ. |
| 18 | Contract test thay được integration test không? | Thay được phần hai bên hiểu nhau (đường dẫn, field, kiểu, mã lỗi), không thay được nghiệp vụ, mạng, cấu hình. |
| 18 | Pact khác gì so OpenAPI? | OpenAPI không biết ai dùng field nào. Pact chỉ chứa thứ consumer dùng, nên biết field nào bỏ được. |
| 18 | `can-i-deploy` hơn build xanh ở đâu? | Nó so với bản đang ở production, không phải bản mới nhất. Chỉ đúng khi mọi lần deploy đều được ghi lại. |
| 18 | Bỏ một field đang có người dùng thế nào? | Consumer thôi dùng và deploy trước, `can-i-deploy` của provider xanh rồi mới bỏ. |
| 18 | Vì sao nhiều team bỏ Pact? | Contract quá chặt, không bật pending, dùng để kiểm tra nghiệp vụ, hoặc chỉ một bên tham gia. |
| 19 | Chia tỉ lệ test thế nào cho 8 service? | Phần lớn là component test cho từng service, unit test cho chỗ nhiều nhánh tính toán, contract cho mỗi cặp gọi nhau, vài test toàn hệ thống cho luồng ra tiền. |
| 19 | Xử lý test flaky thế nào? | Đo tỉ lệ đỏ, cách ly có ticket và hạn, tìm nguyên nhân (chờ cố định, dữ liệu chung, đồng hồ, thứ tự). Không tự động chạy lại cho xanh. |
| 19 | Test bất đồng bộ mà không `sleep`? | Hỏi lại điều kiện với giới hạn dài. Muốn chứng minh "không có gì xảy ra" thì gửi thêm một message phía sau rồi đợi message đó. |
| 19 | Mock hàng xóm có đáng tin không? | Chỉ khi câu trả lời của mock được bên thật kiểm tra (contract). Không thì test xanh mà hệ thống hỏng. |
| 19 | Khi nào dùng `Aspire.Hosting.Testing`, khi nào `WebApplicationFactory`? | Aspire để kiểm tra các service tìm thấy và hiểu nhau. `WebApplicationFactory` khi cần thay hàng xóm hay đồng hồ. |
| 20 | Khách đưa một mã đơn đang kẹt, tìm service lỗi thế nào? | Tìm trace theo mã đơn, xem câu chuyện dừng ở đâu (span đáng ra phải có mà không có), mở log của span cuối, rồi dùng metric để biết bao nhiêu đơn khác bị. |
| 20 | Trace đi qua Kafka và outbox bằng cách nào? | `traceparent` trong header message, và một cột trong bảng outbox ghi cùng transaction. Xử lý theo lô thì dùng span link. |
| 20 | Head hay tail sampling? | Head rẻ nhưng chưa biết có lỗi. Tail giữ được mọi lỗi, đổi lại Collector giữ trạng thái và mọi span của một trace phải về cùng một Collector. |
| 20 | Cardinality làm sập Prometheus thế nào? | Mỗi tổ hợp nhãn là một series trong RAM, histogram còn nhân thêm số bucket. Id để trong trace và log, không làm nhãn. |
| 20 | Biểu đồ đều xanh mà khách phàn nàn, thiếu gì? | Metric nghiệp vụ, nhất là số việc đáng ra phải xong mà chưa xong. |
| 21 | 99,9% cho phép hỏng bao lâu mỗi tháng? | 43 phút sập hoàn toàn trong 30 ngày; thêm một số 9 thì chia mười. Nhưng lỗi âm ỉ mới hay ăn hết budget: 0,5% trong 30 giờ là khoảng 21%. |
| 21 | Hết error budget thì làm gì? | Theo chính sách thống nhất trước: dừng phát hành rủi ro, chỉ sửa lỗi gấp và bảo mật. Không phải hình phạt. |
| 21 | Vì sao không cảnh báo trên CPU? | CPU cao không có nghĩa khách bị ảnh hưởng, và ngược lại. Cảnh báo theo triệu chứng, để CPU trên dashboard. |
| 21 | Giải thích burn rate nhiều cửa sổ. | Cửa sổ dài nói chuyện này đáng kể, cửa sổ ngắn nói nó còn đang xảy ra để cảnh báo tắt sớm. Nhanh thì gọi người, chậm thì tạo ticket. |
| 21 | SLO cho luồng bất đồng bộ? | Đo từ lúc khách bắt đầu tới lúc có kết quả, và đếm chậm nhất là lúc hết hạn. Đếm lúc xong thì đơn kẹt mãi không bao giờ được đếm. |
| 22 | Tăng replica mà throughput không tăng: vì sao? | Nút thắt là thứ dùng chung: dòng bị khoá, CPU database, một partition. Đo mỗi request giữ từng tài nguyên bao lâu, cái nào gần 100% là nó. |
| 22 | Open model khác closed model thế nào? | Open: tới theo tốc độ định trước. Closed: user mới đợi user cũ xong, nên hệ thống chậm thì tải tự giảm và báo cáo đẹp hơn sự thật. Web công khai là open. |
| 22 | Coordinated omission là gì? | Công cụ đợi câu trả lời rồi mới gửi tiếp, nên không gửi những request rơi vào lúc tệ nhất. Gửi theo lịch và đếm cả request bị bỏ. |
| 22 | Tính số máy cho cao điểm thế nào? | Lượt khách mỗi giây × số giây CPU mỗi lượt, chia cho 60% công suất một replica, làm tròn lên, cộng dự phòng. Rồi xem trần của thứ dùng chung, và load test để xác nhận. |
| 22 | CPU 30% mà vẫn chậm, tìm ở đâu? | Có ai đang đợi: khoá, connection pool, thread pool, gọi ra ngoài, throttling. `pg_stat_activity`: ai `Lock`, ai `idle in transaction`. |
| 23 | Thread pool starvation nhận ra thế nào? | Độ trễ tăng vọt mà CPU thấp, thread tăng chậm và đều, hàng đợi không rỗng. `dotnet-stack`: hàng loạt thread cùng một đỉnh. Sửa bằng `await`, không phải tăng số thread. |
| 23 | .NET có GC, sao vẫn rò rỉ bộ nhớ? | Có thứ sống lâu còn giữ tham chiếu: event của singleton, static, cache không giới hạn. Hai gcdump để xem loại nào tăng, `gcroot` để biết ai giữ. |
| 23 | "Connection pool exhausted": làm gì? | Chưa tăng pool. Hỏi database các kết nối đó `active`, `idle in transaction` hay `idle`. `idle` mà app báo đang dùng là rò rỉ. |
| 23 | Chọn counters, stack, trace, gcdump hay dump? | Theo câu hỏi, rẻ trước đắt sau: cái gì cạn, thread ở đâu, thời gian đi đâu, object nào nhiều, ai giữ nó. |
| 23 | Lấy dump trên production có rủi ro gì? | Process dừng, disk đầy, và dump chứa token, mật khẩu, dữ liệu khách. Lấy ở một replica đã rút khỏi load balancer, lưu có phân quyền. |
| 24 | Vì sao không nên chạy root trong container? | Chung kernel với máy chủ; thoát container hoặc mount nhầm là root thật. Dù không thoát, root sửa được app và cài thêm công cụ. `USER` bằng số, `runAsNonRoot`, filesystem chỉ đọc. |
| 24 | Chiseled hay Alpine? | Cỡ ngang nhau. Alpine: musl, có shell. Chiseled: glibc, không shell, ít gói hơn. Cần văn hoá hay múi giờ thì dùng `-extra`. |
| 24 | Native AOT đánh đổi gì? | Khởi động nhanh, ít RAM. Mất reflection, build lâu, mỗi bản tải lại cả file, máy quét image không thấy runtime. |
| 24 | Máy quét báo 40 lỗ hổng, làm gì? | Lọc cái nghiêm trọng đã có bản vá, build lại với image nền mới, rồi giảm số gói. Báo 0 thì hỏi: máy quét có thấy hết không? |
| 24 | Container mất đúng 10 giây mới tắt? | SIGTERM không tới app vì process số 1 là `sh`. Dùng exec form. Exit 137 là bị giết. |
| 25 | Từ `kubectl apply` đến lúc pod nhận request? | API server lưu etcd, controller tạo ReplicaSet rồi Pod, scheduler chọn node, kubelet chạy container và probe, readiness xanh thì vào EndpointSlice, kube-proxy và gateway bắt đầu gửi khách. |
| 25 | Deploy không rớt request thế nào? | Readiness đúng câu hỏi, graceful shutdown, `preStop` vì endpoint được gỡ song song với SIGTERM, grace period lớn hơn tổng. Rồi đo dưới tải. |
| 25 | Readiness khác liveness? | Hỏng readiness: ngừng gửi khách. Hỏng liveness: khởi động lại. Đừng cho liveness kiểm tra database. |
| 25 | Pod bị OOMKilled thì xem gì? | Lý do và exit 137 trong `describe`, biểu đồ RAM so với limit: tăng đều là rò rỉ, vọt lên là limit thấp. Chưa tăng limit khi chưa biết loại nào. |
| 25 | PDB không bảo vệ khỏi cái gì? | Node chết, `kubectl delete pod`, và rolling update. Một replica với `minAvailable: 1` thì chặn luôn bảo trì. |
| 25 | Bốn service có cần Kubernetes? | Thường chưa. Không ai trực cluster và không cần operator hay mesh thì Azure Container Apps là đủ. |
| 26 | Rollback code thì dễ, rollback database thì sao? | Không rollback database. Mỗi release chạy được với schema ngay trước và ngay sau; thay đổi phá vỡ tách thành expand, migrate, contract. Dữ liệu hỏng là chuyện của backup. |
| 26 | GitOps khác CI/CD thường ở đâu? | Khai báo trong Git, agent tự kéo về và liên tục so với thực tế. Pipeline kết thúc bằng một commit, không giữ quyền vào cluster. |
| 26 | Vì sao tách repo code và repo deploy? | Tránh pipeline tự kích hoạt, quyền khác nhau, lịch sử đọc như nhật ký vận hành. |
| 26 | Chạy migration ở đâu? | Job trước đợt deploy, cùng image. Hỏng thì deploy dừng, pod cũ vẫn chạy. Không chạy lúc app khởi động. |
| 26 | HPA và Argo CD giành nhau `replicas`? | Mỗi field một chủ: bỏ `replicas` khỏi Git hoặc `ignoreDifferences`. |
| 26 | Đưa staging lên production thế nào? | Chép tag, không build lại. Mỗi môi trường một thư mục, không phải một nhánh. |
| 27 | Thiết kế CI/CD cho 20 service? | Một workflow chung, build service bị ảnh hưởng theo đồ thị phụ thuộc, so với bản đang chạy. Build một lần, quét, ký, commit digest vào repo deploy. Dưới 10 phút, vì chậm thì người ta đi vòng. |
| 27 | Làm sao biết pod đang chạy code nào? | `imageID` → digest → provenance đã ký → commit. Tag và label ai push được image cũng ghi được. |
| 27 | Chữ ký, SBOM, provenance khác nhau thế nào? | Ai bảo chứng / bên trong có gì / build từ đâu. Không cái nào nói phần mềm an toàn. |
| 27 | Keyless signing là gì? | Khoá sống vài phút, Fulcio gắn nó với danh tính OIDC, Rekor ghi công khai. Phải kiểm đúng danh tính, vì ai cũng ký được. Repo riêng tư thì lộ tên. |
| 27 | Vì sao ghim GitHub Action theo SHA? | Tag dời được; vụ tj-actions (2025) và Trivy (2026) đều dời tag cũ sang mã độc. |
| 27 | Admission controller sập thì sao? | Đóng: an toàn nhưng không thay được pod chết. Mở: ngược lại. Chạy ba bản, loại trừ namespace hệ thống, và thử thật cả hai kiểu sập. |
| 28 | Lộ secret lúc 2 giờ sáng: làm gì trước? | Vô hiệu hoá nó. Cấp mới, chờ service chuyển, thu hồi cũ và ngắt phiên đang mở; đang bị lấy dữ liệu thì thu hồi ngay. Rồi audit log, rồi mới tới nguyên nhân. |
| 28 | Kubernetes Secret có an toàn không? | Mặc định chỉ là base64 trong etcd, ai tạo được pod trong namespace cũng đọc được. Cần encryption at rest, RBAC, secret sống ngắn. |
| 28 | Xoay password không downtime thế nào? | Có lúc hai credential cùng đúng. App đọc lại khi đang chạy, thử trước, đổi cả pool, đóng pool cũ sau một khoảng chờ. |
| 28 | Đổi password xong mọi thứ vẫn xanh. Xong chưa? | Chưa. Kết nối cũ không bị hỏi lại. Kiểm bằng kết nối mới và xem ai còn dùng tài khoản cũ. |
| 28 | Secret động: giá phải trả? | Kho secret thành phụ thuộc sống còn; TTL là thời gian nó được phép hỏng. |
| 28 | Secret đầu tiên để vào kho secret ở đâu? | Không có. Nền tảng chứng nhận danh tính: service account token, hoặc managed identity. |
| 29 | Vì sao autoscale không cứu được đợt tăng tải trong 10 giây? | Đo, tính, xếp pod, khởi động: mỗi bước vài giây tới 15 giây. Mười giây đầu do pod đang chạy sẵn gánh: dự phòng, hàng đợi, từ chối sớm, chuẩn bị trước theo lịch. |
| 29 | Consumer CPU 20% mà lag tăng. Làm gì? | Nó đang chờ. Tăng song song trong pod trước, rồi co giãn theo lag, và kiểm tra thứ đứng sau trước khi nâng trần. |
| 29 | 50 pod có nhanh gấp 4 lần 12 pod không? | Chỉ khi nút thắt là pod. Trần là số partition và số kết nối database; vượt qua thì không nhanh hơn mà service khác mất chỗ. |
| 29 | Chọn `lagThreshold` thế nào? | Tốc độ đo được của một pod × thời gian chờ chấp nhận được. |
| 29 | Khi nào không nên scale về 0? | Khi có người đang đợi trước màn hình, hoặc khi autoscaler mù mà không có `fallback`. |
| 29 | Dùng HPA và KEDA cho cùng một Deployment? | Không. KEDA đã tạo một HPA; khai nhiều trigger trong một ScaledObject, số lớn nhất thắng. |
| 30 | Deploy và release khác nhau thế nào? | Code tới máy chủ, và hành vi tới khách. Tách bằng trọng số ở gateway (theo request, cả image) hoặc cờ (theo khách, từng tính năng). |
| 30 | Canary xanh mà doanh thu giảm. Vì sao? | Nó chỉ hỏi về HTTP. Thêm metric nghiệp vụ, so bản mới với bản cũ trong cùng một phút. |
| 30 | Đêm ít khách, canary còn ý nghĩa không? | Không đủ mẫu thì trả lời "chưa biết" và dừng lại, không coi "không thấy gì" là "tốt". |
| 30 | Canary hay blue/green? | Blue/green khi hai bản không chạy chung được, là worker, hoặc chưa có metric tốt. Canary khi lỗi chỉ lộ ra với khách thật và đủ khách để đo. |
| 30 | Canary cho consumer Kafka? | Không có gateway: chia theo pod và partition, theo cờ cho từng key, hoặc chạy bóng không ghi. Cần idempotent và metric theo bản phát hành. |
| 30 | Feature flag có giá gì? | Hai nhánh code, hai lần kiểm, một hệ thống phải sống. Cờ nào cũng có chủ, ngày gỡ, và mặc định là hành vi cũ. |
| 31 | Bao nhiêu service thì đáng dùng mesh? | Không có con số. Hỏi: nhiều ngôn ngữ hoặc nhiều đội không, có ai bắt buộc mTLS không, có người vận hành không. Dưới mười service cùng ngôn ngữ thường là chưa. |
| 31 | Sidecar hay ambient? | Sidecar: proxy mỗi pod, cách ly, đủ tính năng, tốn RAM, nâng cấp là khởi động lại pod. Ambient: ztunnel mỗi máy, waypoint khi cần HTTP; nhẹ, nhưng ztunnel chết thì cả máy chịu. |
| 31 | Có mTLS rồi còn cần JWT không? | Có. mTLS nói service nào gọi, JWT nói người dùng nào đứng sau. |
| 31 | Retry ở mesh hay trong code? | Một nơi thôi, và là nơi biết lời gọi lặp lại được: code. Cả hai thì 3 × 3 = 9 lời gọi. |
| 31 | Bật STRICT trên hệ thống đang chạy? | Vào mesh ở PERMISSIVE, đọc log tìm ai còn nói không mã hoá, rồi STRICT từng namespace. Nhớ gateway và kết nối database cũ. |
| 31 | Control plane của mesh chết thì sao? | Đường dữ liệu vẫn chạy, mọi thứ mới thì đứng. Pod mới vẫn `Ready` mà không có mạng, nên đừng phát hành. |
| 32 | Chaos engineering khác gì test? | Test kiểm điều đã biết. Thí nghiệm hỏi điều chưa chắc về cả hệ thống; phát hiện của nó trở thành test. |
| 32 | Vì sao "chậm" nguy hiểm hơn "chết"? | Không có exception nên breaker không đếm, kết nối bị giữ, phía trước xếp hàng. Timeout phải nằm trong breaker. |
| 32 | Giới hạn ảnh hưởng ở production thế nào? | Nhắm bằng nhãn, một pod trước, tự dừng theo metric của khách, có `duration`, chặn namespace, hết error budget thì không chạy. |
| 32 | Thí nghiệm xanh thì tin chưa? | Chưa. Lỗi có chạm vào traffic thật không, chạy lại có giống không, lúc đó có đủ khách không. |
| 32 | Trừ tiền trước hay ghi đơn trước? | Ghi đơn `pending` trước. Hỏng ở đâu cũng còn dấu vết để làm tiếp, cùng mã đơn nên không trừ hai lần. |
| 32 | Truyền deadline giữa các service thế nào? | Gửi khoảng thời gian còn lại, không gửi giờ. Đồng hồ hai máy không bao giờ khớp. |
| 33 | Replica có phải là backup không? | Không. Replica là bản sao của hiện tại, kể cả cái sai; backup cho bạn quá khứ. Cần cả hai. |
| 33 | RPO và RTO? | RPO: mất bao nhiêu dữ liệu. RTO: ngừng bao lâu. Nghiệp vụ chọn sau khi biết giá, riêng cho từng loại dữ liệu. |
| 33 | Khôi phục một service khi các service khác đã đi tiếp? | Không kéo các service khác lùi theo. Khôi phục bên cạnh, đọc lại event từ vị trí nằm trong database, rồi đối soát. |
| 33 | Vì sao cất offset trong database? | Offset và dữ liệu đổi cùng transaction nên khôi phục cùng nhau. Giá: công cụ đo lag theo consumer group không thấy. |
| 33 | Phát lại event có gì nguy hiểm? | Tác động ra ngoài bị lặp, event đã bị xoá, và quyết định khác với lần đầu. |
| 33 | Làm sao biết backup dùng được? | Khôi phục nó theo lịch: đủ bảng không, mất bao nhiêu phút dữ liệu, mất bao lâu. |
| 34 | Khi nào GraphQL là lựa chọn sai? | Một client, một team; service gọi service; nội dung công khai cần CDN; hoặc chưa sẵn sàng lo chi phí query và N+1. |
| 34 | Federation hơn một server GraphQL ở đâu? | Quyền sở hữu: nhiều team deploy độc lập. Không nhanh hơn, và thêm một gateway phải trực. |
| 34 | N+1 trong GraphQL? | Resolver chạy cho từng phần tử. DataLoader gom khoá, hỏi một lần. Canh bằng test đếm số câu SQL. |
| 34 | Bảo vệ API GraphQL thế nào? | Client của mình: chỉ query đã đăng ký. Bên ngoài: khoá, chi phí, độ sâu, phân trang, giới hạn lập kế hoạch. Timeout một mình không đủ. |
| 34 | Kiểm quyền ở gateway hay subgraph? | Gateway: bạn là ai. Subgraph: bạn được xem dòng này không. Một đối tượng có nhiều đường đi tới. |
| 34 | Một subgraph chết thì sao? | Field nullable thì mất field; non-null thì null lan lên và mất cả trang. |
| 34 | Xoá một field an toàn? | Deprecated, xem query nào còn dùng, chờ về 0. Ghép schema xanh không có nghĩa là client không hỏng. |
| `system/` | Service có hai pod, một node chết, vẫn sập. Vì sao? | Hai pod nằm cùng node. Topology spread chỉ tính lúc tạo pod; sau một lần `drain` thì không ai dàn lại. Cấm nằm chung, hoặc dàn lại sau bảo trì. |
| `system/` | Giữ hàng xong rồi chết trước khi lưu đơn, làm sao để không mất hàng? | Ghi ý định trước khi giữ, xoá nó trong cùng transaction với đơn. Dòng nào còn sót quá hạn thì đánh dấu bỏ, rồi trả hàng. |
