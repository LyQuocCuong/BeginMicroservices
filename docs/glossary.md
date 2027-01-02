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
| Breaking change | Thay đổi khiến client làm đúng contract cũ có thể ngừng chạy: xoá, đổi tên, đổi kiểu, siết luật | 04 |
| Additive change | Thay đổi chỉ thêm (field, tham số không bắt buộc, endpoint mới); client cũ không cần sửa | 04 |
| Contract gate | Bước CI so contract mới với contract đã công bố, trả exit code khác 0 khi có breaking change | 04 |
| `Deprecation` / `Sunset` | Hai header báo version cũ không nên dùng từ khi nào (RFC 9745) và ngừng trả lời khi nào (RFC 8594) | 04 |
| ProblemDetails | Format lỗi chuẩn `application/problem+json` (RFC 9457); client nhận diện lỗi bằng `type` | 04 |
| Idempotent | Gọi nhiều lần cho kết quả như gọi một lần | 04 |
| `Idempotency-Key` | Mã client tạo cho một ý định và gửi lại y nguyên khi thử lại, để server nhận ra request trùng | 04 |
| Fingerprint | Hash của method, path, body; phát hiện một key bị dùng cho hai request khác nhau | 04 |
| Check-then-write | Kiểm tra rồi mới ghi bằng hai lệnh; hai request cùng lúc đều thấy "chưa có" | 04 |
| Cursor pagination | Lấy trang kế bằng vị trí của dòng cuối đã xem, gửi ra dạng chuỗi mờ | 04 |
| gRPC | Cách gọi hàm qua mạng: hợp đồng viết trong file `.proto`, dữ liệu mã hoá bằng Protobuf, chạy trên HTTP/2 | 05 |
| Protobuf | Định dạng nhị phân; trên dây chỉ có **số** của field, không có tên | 05 |
| Unary / server streaming | Một hỏi một đáp / một hỏi, server gửi nhiều message cho tới khi hết hoặc client huỷ | 05 |
| N+1 | Lấy danh sách rồi gọi thêm một lần cho từng phần tử; cách sửa là gọi theo lô (batch) | 05 |
| Deadline | **Thời điểm** (UTC) mà sau đó người gọi không chờ nữa; đi kèm request sang service kế tiếp | 05 |
| Cancellation propagation | Người gọi bỏ cuộc thì mọi lời gọi con cũng dừng theo | 05 |
| Reserved field | Số và tên của field đã xoá, `protoc` cấm dùng lại | 05 |
| Field presence (`optional`) | Phân biệt được "không gửi" với "gửi giá trị 0" | 05 |
| L4 / L7 load balancer | L4 chia theo **kết nối** TCP; L7 hiểu HTTP nên chia được theo từng **request** | 05 |
| Client-side load balancing | Client biết mọi replica (resolver) và tự chọn cho từng lời gọi (`round_robin`) | 05 |
| API gateway | Một cửa vào chung: nhận request của client rồi chuyển tới đúng service, kèm các việc kỹ thuật dùng chung | 06 |
| Backend for Frontend (BFF) | Backend riêng cho một loại client (web, mobile), do chính team frontend đó sở hữu | 06 |
| Gateway offloading | Đưa việc kỹ thuật giống nhau (nhận diện client, giới hạn, TLS, log) ra gateway để từng service khỏi làm lại | 06 |
| Cluster / destination (YARP) | Cluster là một service đích; destination là một địa chỉ cụ thể của nó | 06 |
| Partial response | Trả phần đã có, kèm danh sách nói rõ phần nào thiếu và vì sao | 06 |
| Rate limiting | Giới hạn số request mỗi client được gửi trong một khoảng thời gian; quá thì trả 429 | 06 |
| Fixed window | Đếm trong từng ô thời gian cố định; đơn giản nhưng cho phép dồn cục ở đầu ô và ở ranh giới hai ô | 06 |
| Noisy neighbour | Một client dùng quá nhiều tài nguyên chung làm các client khác chậm theo | 06 |
| Fail open / fail closed | Khi bộ kiểm tra hỏng: cho qua, hay từ chối | 06 |
| `Retry-After` | Header cho client biết bao nhiêu giây nữa hãy gọi lại | 06 |
| Cascading failure (sập dây chuyền) | Một phần hỏng làm phần khác quá tải rồi hỏng theo, càng lúc càng lan rộng | 07 |
| Little's law | Số việc đang dở = tốc độ đến × thời gian mỗi việc. 40 đơn/giây × 5 giây = 200 đơn đang dở | 07 |
| Timeout budget / deadline propagation | Thời gian còn lại của một request được truyền xuống mọi service phía sau, để không ai làm việc cho người đã bỏ đi | 07 |
| Backoff + jitter | Chờ lâu dần giữa các lần thử lại, cộng một phần ngẫu nhiên để các client không quay lại cùng lúc | 07 |
| Retry budget | Giới hạn retry theo tỷ lệ lưu lượng (ví dụ 10%), nên khi mọi thứ đều lỗi thì tải không tăng gấp ba | 07 |
| Circuit breaker | Lỗi quá nhiều thì ngừng gọi một thời gian, rồi thử lại bằng một lời gọi | 07 |
| Bulkhead (vách ngăn) | Giới hạn số lời gọi cùng lúc tới một dependency, để nó không chiếm hết tài nguyên chung | 07 |
| Load shedding | Server quá tải tự từ chối sớm một phần request, thay vì để tất cả cùng chậm | 07 |
| Hedging | Sau một lúc chưa có trả lời thì gửi thêm một request giống hệt, lấy câu trả lời đến trước. Chỉ dùng cho việc đọc | 07 |
| Metastable failure | Nguyên nhân gốc đã hết nhưng hệ thống vẫn hỏng, vì tải do chính sự cố sinh ra tự nuôi nó | 07 |
| Temporal coupling | Hai service phải sống cùng lúc thì việc mới xong; gọi đồng bộ nối tiếp tạo ra nó, event qua queue bỏ nó đi | 08 |
| Event notification (event mỏng) | Event chỉ báo "có chuyện vừa xảy ra" kèm mã; bên nhận gọi lại để lấy chi tiết | 08 |
| Event-carried state transfer (event dày) | Event mang đủ dữ liệu để bên nhận làm việc hoặc tự giữ một bản sao mà không cần gọi lại | 08 |
| Heartbeat (của luồng event) | Tin nhắn định kỳ "tới giờ này tôi đã kể hết"; nhờ nó phân biệt được "không có gì đổi" với "đường event bị đứt" | 08 |
| Transactional outbox | Ghi event vào cùng transaction với dữ liệu, gửi sau commit; Wolverine quản lý bảng và việc gửi lại | 08 |
| Inbox | Bảng lưu message đã nhận để bỏ qua bản gửi lại cùng `id`; Wolverine mặc định nhớ 5 phút | 08 |
| Khoá nghiệp vụ (business key) | Mã có nghĩa trong nghiệp vụ như `orderId`, dùng để chống trùng khi cùng một việc đến trong message khác | 08 |
| AsyncAPI | Tài liệu máy đọc được cho API dạng message: kênh, message, chiều gửi/nhận; vai trò như OpenAPI với REST | 08 |
| CloudEvents | Chuẩn metadata chung cho event: `id`, `source`, `type`, `specversion` bắt buộc | 08 |
| Choreography | Các service tự phản ứng với event của nhau, không có nơi điều khiển chung; ngược với orchestration | 08 |
| Topic, partition | Topic là một log chỉ ghi thêm, chia thành nhiều partition. Thứ tự chỉ được giữ trong **một** partition | 09 |
| Offset | Số thứ tự của event trong partition. Offset đã commit là event **kế tiếp** cần đọc, không phải event cuối đã làm | 09 |
| Consumer group | Các consumer cùng `group.id` chia nhau partition; mỗi partition chỉ thuộc một consumer của group. Mỗi group có vị trí đọc riêng | 09 |
| Lag | Số event đã ghi mà group chưa làm xong: cuối log trừ offset đã commit | 09 |
| Rebalance | Chia lại partition khi consumer vào, ra hoặc chết. KIP-848 là giao thức mới: broker chia, chỉ partition bị chuyển mới dừng | 09 |
| ISR (in-sync replicas) | Các bản sao đang theo kịp leader. `acks=all` nghĩa là chờ mọi bản trong ISR | 09 |
| `min.insync.replicas` | Số bản sao tối thiểu phải có event thì ghi mới được nhận (chỉ có tác dụng với `acks=all`) | 09 |
| Retention, compaction | Retention xoá event cũ theo thời gian hoặc dung lượng; compaction giữ ít nhất giá trị cuối của mỗi key | 09 |
| Hot partition | Partition nhận phần lớn event vì key phân bố lệch; thêm consumer không giúp được | 09 |
| Tombstone | Bản ghi có key và value `null`: lệnh xoá key trong topic compacted | 09 |
| Schema registry | Service giữ mọi version của schema và từ chối version làm vỡ người đọc; event chỉ mang id của schema | 10 |
| Subject | Tên một dòng version trong registry; mặc định là `<topic>-value` hoặc `<topic>-key` | 10 |
| Backward compatible | Người đọc mới hiểu dữ liệu cũ; nâng consumer trước | 10 |
| Forward compatible | Người đọc cũ hiểu dữ liệu mới; nâng producer trước | 10 |
| Full compatible | Cả backward lẫn forward; bên nào nâng trước cũng được | 10 |
| Transitive | So với mọi version cũ, không chỉ version cuối | 10 |
| Writer schema / reader schema | Schema lúc ghi event / schema mà consumer được build cùng; Avro cần cả hai để đọc | 10 |
| Upcaster | Đoạn code đổi event kiểu cũ thành kiểu hôm nay, là nơi duy nhất biết về version cũ | 10 |
| Poison message | Event thử bao nhiêu lần cũng lỗi; không xử lý thì chặn cả partition | 10 |
| Dead-letter topic (DLQ) | Topic thường chứa bản sao event đã chịu thua, kèm header nói lý do và vị trí gốc | 10 |
| WAL (write-ahead log) | Nhật ký mọi thay đổi của PostgreSQL, ghi trước khi sửa bảng; chung cho cả server, không chia theo database | 11 |
| CDC (change data capture) | Lấy thay đổi của database từ log của nó, thay vì hỏi bảng theo nhịp | 11 |
| Logical replication | Dịch WAL thành thay đổi theo dòng (INSERT, UPDATE, DELETE) để gửi ra ngoài; cần `wal_level=logical` | 11 |
| Publication | Danh sách bảng và loại thao tác mà PostgreSQL cho phép gửi ra qua logical replication | 11 |
| Replication slot | Dấu trang của một người đọc WAL. PostgreSQL phải giữ mọi WAL từ dấu trang trở đi, kể cả khi không ai đọc | 11 |
| `max_slot_wal_keep_size` | Lượng WAL tối đa một slot được giữ. Vượt quá thì slot bị bỏ (`lost`) để cứu đĩa; mặc định không giới hạn | 11 |
| Kafka Connect, connector, task | Connect là tiến trình chạy connector. Connector là cấu hình, **task** là phần làm việc thật; task chết thì connector vẫn báo `RUNNING` | 11 |
| Outbox Event Router | Bước xử lý (SMT) của Debezium biến một dòng outbox thành event: chọn topic, key, header, nội dung | 11 |
| Heartbeat (Debezium) | Câu lệnh nhỏ chạy theo nhịp trên database nguồn, để slot tiến lên dù bảng được theo dõi không có gì mới | 11 |
| Lớp dịch cho hệ cũ | Anti-corruption layer giữa CDC thô và event công khai: nơi duy nhất biết tên cột và mã của bảng cũ | 11 |
| CQRS | Tách model để ghi khỏi model để đọc. Không bắt buộc hai database, cũng không bắt buộc event sourcing | 12 |
| Read model (materialized view) | Bản dữ liệu ghép sẵn theo đúng màn hình cần, cập nhật từ event, xoá đi dựng lại được | 12 |
| Projection | Hàm biến "document cũ + event" thành document mới | 12 |
| Version theo đơn | Số thứ tự event do service chủ của đơn đánh; read model chỉ áp dụng số kế tiếp | 12 |
| Gap | Event ở giữa chưa tới. Event đến sớm được cất lại, đơn đứng yên và được báo cáo | 12 |
| Read your own writes | Người vừa ghi phải đọc thấy thay đổi của mình; ở đây là gửi kèm mã đơn + version và chờ có giới hạn | 12 |
| Optimistic UI | Giao diện hiện kết quả ngay, đánh dấu "đang xử lý", rồi xác nhận sau | 12 |
| Thế hệ (blue/green read model) | Mỗi lần dựng là một collection, index và consumer group riêng; so khớp rồi mới đổi con trỏ, alias | 12 |
| External version | Elasticsearch nhận số version từ bên ngoài và từ chối bản không cao hơn (409) | 12 |
| Crypto-shredding | Mã hoá dữ liệu cá nhân bằng khoá riêng từng người; xoá khoá là mọi bản sao trong log không đọc được nữa | 12 |
| Cache-aside | Ứng dụng tự tìm trong cache, không có thì đọc nguồn rồi tự ghi vào cache | 13 |
| Cache stampede (thundering herd) | Một trang hết hạn, mọi request đang đến cùng lúc đều thấy trống và cùng gọi nguồn dữ liệu | 13 |
| TTL jitter | Cộng trừ một phần ngẫu nhiên vào thời gian sống, để các key lưu cùng lúc không hết hạn cùng lúc | 13 |
| Single flight (request coalescing) | Nhiều request cần cùng một key thì một request đi lấy, số còn lại chờ kết quả đó | 13 |
| L1 / L2 | L1 là bộ nhớ của từng process, nhanh nhất nhưng mỗi replica một bản; L2 là cache dùng chung (Redis) | 13 |
| HybridCache | Thư viện .NET gộp L1 và L2, có single flight trong một process và xoá theo tag | 13 |
| Tag invalidation | Đánh dấu "mọi thứ có tag này và cũ hơn thời điểm X là không hợp lệ"; dữ liệu cũ vẫn nằm đó tới khi hết TTL | 13 |
| Backplane | Kênh để một replica báo các replica khác xoá bản trong bộ nhớ của chúng | 13 |
| Stale-while-revalidate / fail-safe | Trả ngay bản cũ và lấy bản mới ở phía sau; lấy lỗi thì tiếp tục dùng bản cũ tới một hạn chót | 13 |
| Negative caching | Cache cả câu trả lời "không tồn tại", để request sai không đi tới database mỗi lần | 13 |
| Lost update | Hai người cùng đọc một giá trị rồi cùng ghi đè; một lần ghi biến mất mà không có lỗi nào | 14 |
| Pessimistic lock | Khoá trước khi đọc (`SELECT … FOR UPDATE`), người sau phải đứng chờ, tay vẫn giữ connection | 14 |
| Optimistic concurrency | Không khoá khi đọc; lúc ghi kiểm tra `version` còn như cũ không, thua thì đọc lại từ đầu | 14 |
| Lease | Khoá có thời hạn: hết hạn là tự mở, kể cả khi người giữ vẫn đang làm | 14 |
| Fencing token | Số tăng dần phát kèm mỗi lần cấp khoá; nơi lưu dữ liệu từ chối token cũ hơn token đã thấy | 14 |
| Redlock | Thuật toán lấy khoá trên đa số của N Redis độc lập; tính an toàn dựa vào giả định về thời gian | 14 |
| Consumer group (Redis Streams) | Nhiều worker chia nhau một stream; tin đã giao mà chưa `XACK` nằm trong danh sách pending | 14 |
| Waiting room (admission queue) | Phát số thứ tự và cho vào cửa theo nhịp cố định, để phần sau không nhận nhiều hơn sức của nó | 14 |
| Open model (tải) | Khách đến theo nhịp riêng, không chờ người trước xong; ngược lại là closed model, hệ thống chậm thì tải tự giảm | 14 |
| AOF, `appendfsync` | Redis ghi mỗi lệnh thay đổi vào file; `always` đẩy xuống đĩa trước khi trả lời, `everysec` mỗi giây một lần | 14 |
| Durable execution | Hàm chạy tiếp được sau khi process chết, vì kết quả từng bước được lưu lại và hàm được chạy lại từ đầu với các kết quả đó | 15 |
| Event history | Danh sách mọi việc đã xảy ra với một workflow; trạng thái được dựng lại từ đây | 15 |
| Replay | Chạy lại code workflow từ dòng đầu, lấy kết quả cũ từ history thay vì làm lại | 15 |
| Activity | Bước chạm ra ngoài (HTTP, database); chạy ít nhất một lần nên cần khoá idempotency | 15 |
| Tất định (determinism) | Cùng history thì code phải ra cùng quyết định: không đồng hồ máy, không random, không I/O | 15 |
| Heartbeat (Temporal) | Activity báo "còn sống"; server dựa vào đó để biết worker chết và để chuyển lệnh huỷ | 15 |
| Signal / Update / Query | Gửi không chờ / gửi và chờ kết quả / chỉ đọc, với một workflow đang chạy | 15 |
| Patch (`Workflow.Patched`) | Rẽ nhánh cho đơn cũ và đơn mới khi sửa quy trình đang chạy | 15 |
| Retention | Thời gian Temporal còn nhớ workflow đã xong | 15 |
| Zero trust | Không tin ai chỉ vì họ đứng trong mạng nội bộ; mỗi service kiểm tra mọi request | 16 |
| Audience (`aud`) | Token này làm ra cho ai; service chỉ nhận token có tên mình | 16 |
| `azp` | Client đã được cấp token, tức là service đang gọi | 16 |
| Client credentials | Service lấy token nhân danh chính nó, không có user | 16 |
| Token exchange (RFC 8693) | Đổi token của user lấy token mới: vẫn user đó, nhưng cho service khác và ít quyền hơn | 16 |
| Confused deputy | Thành phần có quyền bị lợi dụng để làm việc cho người không có quyền | 16 |
| Fallback policy | Policy cho endpoint không khai báo gì; dùng để đóng theo mặc định | 16 |
| JWKS | Danh sách khoá công khai của nơi phát hành; service tải về và nhớ để kiểm tra chữ ký | 16 |
| Client scope (Keycloak) | Gói quyền và audience mà một client được xin | 16 |
| RBAC / ABAC / ReBAC | Quyền theo vai trò / theo thuộc tính / theo quan hệ giữa người và vật | 17 |
| Zanzibar | Hệ thống phân quyền chung của Google; OpenFGA, SpiceDB làm theo ý tưởng này | 17 |
| Tuple (OpenFGA) | Một sự thật: ai có quan hệ gì với vật nào | 17 |
| Authorization model | Luật biến quan hệ thành quyền; không sửa được, chỉ thêm phiên bản | 17 |
| Contextual tuple | Sự thật gửi kèm một câu hỏi, không lưu lại | 17 |
| Condition (OpenFGA) | Điều kiện gắn vào quan hệ, ví dụ "tới 18:00" | 17 |
| `ListObjects` | Câu hỏi ngược: người này có quyền trên những vật nào; mặc định cắt ở 1.000 | 17 |
| Cửa sổ thu hồi | Thời gian từ lúc thu hồi quyền tới lúc quyền cũ hết tác dụng | 17 |
| Fail open / fail closed | Khi không kiểm tra được thì cho qua / thì chặn | 17 |
| Consumer / provider (contract test) | Bên dùng / bên cung cấp. Với event, consumer là bên đọc message | 18 |
| Consumer-driven contract | Contract do bên dùng viết: chỉ gồm thứ mình thật sự cần | 18 |
| Pact | File JSON chứa contract, và tên bộ công cụ tạo và kiểm tra nó | 18 |
| Provider state | Điều phải đúng ở provider trước khi gửi request, viết trong `Given` | 18 |
| Pact Broker | Nơi giữ pact, kết quả kiểm tra, và bản nào đang ở môi trường nào | 18 |
| `can-i-deploy` | Câu hỏi trước khi deploy: bản này có hợp với những bản đang chạy không | 18 |
| Pending pact | Pact mà provider chưa từng đáp ứng: báo đỏ nhưng không làm hỏng build | 18 |
| Component test | Test cả một service qua API và queue của nó, với database thật và hàng xóm giả | 19 |
| Test double / stub / fake | Thứ đứng thay một thành phần thật trong test | 19 |
| Flaky test | Test lúc xanh lúc đỏ dù code không đổi | 19 |
| Quarantine (test) | Khu riêng cho test flaky, có ticket và hạn, để bộ test chính luôn đáng tin | 19 |
| Testing honeycomb | Cách chia test của Spotify: phần lớn là test một service qua ranh giới của nó | 19 |
| Fault injection (trong test) | Cố ý làm hàng xóm lỗi, im lặng hoặc đứt giữa chừng | 19 |
| Span / trace | Một việc có bắt đầu và kết thúc / cả cây span của một câu chuyện | 20 |
| `traceparent` | Chuỗi mang trace id và span id qua ranh giới service | 20 |
| Span link | Quan hệ "có liên quan" giữa các trace, dùng khi xử lý một lô message | 20 |
| OTLP / Collector | Giao thức chung của OpenTelemetry / trạm trung gian nhận, lọc, che và chuyển telemetry | 20 |
| Head / tail sampling | Quyết định giữ trace lúc bắt đầu / sau khi đã xong | 20 |
| Cardinality | Số tổ hợp giá trị nhãn; mỗi tổ hợp là một time series | 20 |
| Exemplar | Một số đo nhớ kèm trace id của nó: cầu nối từ biểu đồ sang trace | 20 |
| Structured metadata (Loki) | Trường tìm kiếm được nhưng không tạo stream mới; chỗ của mã đơn và trace id | 20 |
| SLI / SLO / SLA | Số đo (việc tốt / tổng) / mục tiêu cho số đo đó / hợp đồng, vỡ thì đền | 21 |
| Error budget | Phần được phép hỏng: 100% − SLO. 99,9% là 43 phút mỗi 30 ngày | 21 |
| Burn rate | Tốc độ tiêu error budget; 1 là vừa hết đúng kỳ | 21 |
| Cảnh báo nhiều cửa sổ | Cửa sổ dài: chuyện đáng kể. Cửa sổ ngắn: còn đang xảy ra | 21 |
| RED / USE | Rate, errors, duration cho service / utilization, saturation, errors cho tài nguyên | 21 |
| Runbook | Trang hướng dẫn người trực làm gì trước khi một cảnh báo kêu | 21 |
| Backtest (luật cảnh báo) | Chạy luật trên số liệu quá khứ để xem nó đã gọi đúng chưa | 21 |
| Dead man's switch | Cảnh báo luôn kêu; bên ngoài báo động khi nó ngừng tới | 21 |
| Inhibition / silence | Tắt cảnh báo này khi cảnh báo kia đang kêu / tắt bằng tay trong một thời gian | 21 |
| Open / closed model | Khách tới theo tốc độ định trước / user mới chỉ vào khi user cũ xong | 22 |
| Coordinated omission | Công cụ đo đứng chờ cùng hệ thống, nên bỏ mất các mẫu ở lúc tệ nhất | 22 |
| Định luật Little | Số người bên trong = số người tới mỗi giây × thời gian ở lại | 22 |
| Demand | Số giây của một tài nguyên mà một lượt khách dùng, không tính lúc chờ | 22 |
| Utilisation | Phần thời gian một tài nguyên bận: tốc độ × demand / số đơn vị | 22 |
| Điểm gãy (breakpoint) | Tải thấp nhất mà lời hứa với khách bị vỡ | 22 |
| Goodput | Phần throughput trả lời đúng và còn kịp cho khách dùng | 22 |
| Soak / spike test | Tải vừa trong nhiều giờ / tải tăng vọt trong vài giây | 22 |
| Thread pool starvation | Mọi thread của pool bị chặn, việc mới phải xếp hàng dù CPU rảnh | 23 |
| Sync-over-async | Gọi API bất đồng bộ rồi đứng chờ bằng `.Result` hoặc `.Wait()` | 23 |
| Rò rỉ kết nối | Mượn kết nối từ pool mà có đường đi không trả | 23 |
| Large Object Heap (LOH) | Nơi chứa object từ 85.000 byte, chỉ được thu trong gen2 GC | 23 |
| GC root | Điểm bắt đầu mà GC dùng để biết object nào còn sống | 23 |
| Dump / gcdump | Ảnh chụp toàn bộ bộ nhớ / chỉ đồ thị object trên heap | 23 |
| Continuous profiling | Lấy mẫu CPU và bộ nhớ liên tục trên production, xem lại được quá khứ | 23 |
| Blameless postmortem | Bản ghi sự cố tìm lỗ hổng của hệ thống, không tìm người có lỗi | 23 |
| Multi-stage build | Dockerfile có nhiều `FROM`: build ở stage này, chỉ chép kết quả sang stage cuối | 24 |
| Chiseled / distroless | Image chỉ còn phần app cần để chạy: không shell, không trình quản lý gói | 24 |
| Exec form | Viết `ENTRYPOINT ["dotnet", "x.dll"]` để app là process số 1 và tự nhận SIGTERM | 24 |
| Secret mount | Đưa bí mật vào đúng một lệnh `RUN`, không để lại trong layer hay history | 24 |
| Digest | Mã băm của image. Không đổi được, khác với tag | 24 |
| Native AOT | Biên dịch sẵn ra mã máy, không JIT. Khởi động nhanh, mất phần lớn reflection | 24 |
| Trimming | Cắt code mà trình biên dịch không thấy ai dùng | 24 |
| ICU / tzdata | Dữ liệu ngôn ngữ và múi giờ. Image `-extra` mới có | 24 |
| Readiness probe | "Nhận khách được chưa?" Hỏng thì ngừng gửi khách, pod vẫn sống | 25 |
| Liveness probe | "Có cần khởi động lại không?" Hỏng thì container bị giết | 25 |
| `preStop` | Việc chạy trước SIGTERM. Thường là ngủ vài giây để load balancer kịp biết pod sắp đi | 25 |
| Grace period | Thời gian tối đa từ lúc pod bị xoá đến SIGKILL, tính cả `preStop` | 25 |
| EndpointSlice | Danh sách pod đứng sau một Service, kèm `ready`, `serving`, `terminating` | 25 |
| PodDisruptionBudget (PDB) | Số pod tối thiểu phải còn khi có người đuổi pod để bảo trì | 25 |
| Drain | Đuổi mọi pod khỏi một node để bảo trì | 25 |
| `maxSurge` / `minReadySeconds` | Số pod được thêm khi deploy / thời gian pod mới phải ổn định rồi mới thay tiếp | 25 |
| Gateway API | Chuẩn thay cho Ingress: GatewayClass, Gateway, HTTPRoute | 25 |
| Panic mode (Envoy) | Dưới 50% pod khoẻ thì Envoy bỏ qua sức khoẻ và gửi cho mọi pod | 25 |
| OOMKilled | Container bị kernel giết vì vượt limit RAM, exit 137 | 25 |
| Drift | Cluster không còn giống những gì đã khai báo, thường vì có người sửa tay | 26 |
| GitOps | Trạng thái mong muốn nằm trong Git; một agent trong cluster tự kéo về và liên tục so sánh | 26 |
| Self-heal / prune | Kéo thay đổi bằng tay về như Git / xoá thứ không còn trong Git | 26 |
| App of apps, ApplicationSet | Một Application chứa các Application khác / khuôn sinh Application từ danh sách hay thư mục | 26 |
| Sync wave, `PreSync` | Thứ tự trong một lần đồng bộ / bước chạy trước khi áp dụng manifest, hợp cho migration | 26 |
| Expand / contract (parallel change) | Tách thay đổi phá vỡ thành thêm mới, chuyển dần, rồi xoá cũ | 26 |
| Advisory lock | Khoá PostgreSQL do ứng dụng tự đặt nghĩa; loại theo session phải tự nhả | 26 |
| Supply chain (phần mềm) | Mọi thứ nằm giữa mã nguồn và pod đang chạy: thư viện, pipeline, action, registry | 27 |
| Digest | Hash của image (`sha256:…`). Khác tag, không ai dời được | 27 |
| Provenance / attestation | Lời khai đã ký về việc image build từ commit nào, ở đâu / dạng chung của mọi lời khai đã ký | 27 |
| SBOM | Danh sách thành phần bên trong một phần mềm | 27 |
| SLSA | Thang đo độ tin cậy của quá trình build: L1 có provenance, L2 nền tảng build ký, L3 bước build không chạm được khoá | 27 |
| Keyless signing (Fulcio, Rekor) | Ký bằng khoá sống vài phút, gắn với danh tính OIDC, ghi vào log công khai | 27 |
| Admission policy | Luật được hỏi trước khi API server nhận một object, vd Kyverno | 27 |
| Secret động (dynamic secret) | Tài khoản được tạo khi có người xin và tự hết hạn, thay vì một password dùng mãi | 28 |
| Lease, TTL | Hợp đồng thuê của một secret trong OpenBao / thời gian nó còn sống; hết hạn hoặc bị thu hồi thì secret bị xoá | 28 |
| Seal / unseal | Kho secret luôn khởi động ở trạng thái khoá, phải có khoá mới đọc được dữ liệu của chính nó | 28 |
| External Secrets | Operator chép secret từ kho bên ngoài vào Kubernetes Secret, lặp lại theo chu kỳ | 28 |
| Encryption at rest | Mã hoá dữ liệu trên đĩa, vd Secret trong etcd; mặc định Kubernetes không bật | 28 |
| HPA (HorizontalPodAutoscaler) | Bộ phận của Kubernetes đổi số pod theo metric: số pod × giá trị đo ÷ mục tiêu, làm tròn lên | 29 |
| KEDA, ScaledObject | Đưa số việc đang chờ (Kafka, RabbitMQ, lịch…) cho HPA, và tự lo khoảng 0 ↔ 1 pod | 29 |
| Scale to zero | Không có việc thì không có pod nào; việc đầu tiên phải chờ pod khởi động | 29 |
| Stabilization window | Khoảng thời gian HPA nhìn lại và lấy số pod lớn nhất, để không giảm rồi lại tăng | 29 |
| Ngân sách kết nối | Số pod tối đa × cỡ connection pool, phải nhỏ hơn phần `max_connections` dành cho service đó | 29 |
| Deploy / release | Deploy đưa code tới máy chủ; release đưa hành vi mới tới khách. Tách ra thì cái đầu nhàm chán, cái sau tắt được ngay | 30 |
| Canary | Cho một phần nhỏ khách dùng bản mới, đo, rồi mới tăng dần | 30 |
| Blue/green | Hai bản cùng chạy, chỉ một bản có khách; thử xong thì chuyển hết một lần | 30 |
| Phép chấm (AnalysisRun) | Argo Rollouts hỏi Prometheus rồi quyết định: đi tiếp, quay về, hoặc `Inconclusive` là dừng chờ người | 30 |
| Feature flag, kill switch | Một câu `if` đổi được khi đang chạy; kill switch là cờ để tắt một phần hệ thống lúc có sự cố | 30 |
| Targeting key, fractional | Băm tên cờ cùng mã khách để chia nhóm; cùng một khách luôn nhận một câu trả lời, không cần lưu | 30 |
| Nợ cờ (flag debt) | Cờ đã quyết xong mà không gỡ: hai nhánh code phải nuôi mãi | 30 |
| Service mesh | Lớp proxy giữa các service, lo mã hoá, danh tính, luật gọi và số liệu thay cho code | 31 |
| mTLS | TLS mà cả hai đầu đều có chứng chỉ, nên server cũng biết client là ai | 31 |
| Sidecar, ambient | Hai kiểu đặt proxy: một Envoy trong mỗi pod, hoặc một ztunnel cho mỗi máy | 31 |
| ztunnel, waypoint | ztunnel mã hoá và biết ai nối với ai (tầng 4); waypoint là Envoy đọc được HTTP (tầng 7), chỉ đặt ở service cần | 31 |
| SPIFFE ID | Tên của một workload trong chứng chỉ: `spiffe://cluster.local/ns/shop/sa/ordering` | 31 |
| PERMISSIVE, STRICT | Nhận cả kết nối không mã hoá (để dọn vào mesh), hoặc từ chối chúng | 31 |
| Chaos engineering | Thí nghiệm có dự đoán viết trước, để biết hệ thống chịu lỗi tới đâu | 32 |
| Steady state | Một hai con số về kết quả cho khách, cho biết hệ thống đang chạy tốt | 32 |
| Blast radius | Phạm vi bị ảnh hưởng nếu thí nghiệm (hoặc thay đổi) đi sai | 32 |
| Stop condition, guardrail | Metric chạm ngưỡng thì thí nghiệm tự dừng | 32 |
| Game day | Một buổi cả đội cùng phá thử có kiểm soát, xem cả alert và runbook có dùng được không | 32 |
| Gray failure (hỏng một phần) | Không chết hẳn: chậm, mất gói, lệch giờ. Khó thấy vì không ai báo lỗi | 32 |
| RPO | Được phép mất bao nhiêu dữ liệu, tính bằng thời gian | 33 |
| RTO | Được phép ngừng bao lâu cho tới khi chạy lại | 33 |
| WAL | Nhật ký ghi trước của PostgreSQL: mọi thay đổi vào đây trước khi vào bảng | 33 |
| PITR | Khôi phục bản sao đầy đủ rồi phát lại WAL tới đúng một thời điểm | 33 |
| Timeline | Nhánh lịch sử mới sau mỗi lần khôi phục, để không ghi đè lịch sử cũ | 33 |
| Đối soát (reconciliation) | So sổ của các service với nhau để tìm chỗ lệch | 33 |
| Diễn tập khôi phục (restore drill) | Khôi phục thử theo lịch, đo RPO, RTO thật và xem có thiếu gì | 33 |
| GraphQL federation | Nhiều service, mỗi cái góp một phần schema; client thấy một graph | 34 |
| Subgraph | Service GraphQL của một team, góp field vào graph chung | 34 |
| Entity / Lookup | Kiểu có khoá chung giữa các subgraph; lookup là cửa để gateway vào lấy nó theo khoá | 34 |
| Composition | Bước ghép và kiểm các schema trước khi chạy; hai team giành một field thì hỏng ở đây | 34 |
| N+1 | Một câu lấy danh sách, rồi thêm một câu cho từng dòng | 34 |
| DataLoader | Gom các khoá được hỏi trong một request rồi hỏi database một lần | 34 |
| Trusted documents (persisted queries) | Danh sách query đã duyệt; client chỉ gửi mã hash | 34 |
| Query cost | Ước tính giá của query từ schema, tính trước khi chạy | 34 |
