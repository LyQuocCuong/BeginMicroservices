# Troubleshooting — lỗi thường gặp

> Bổ sung dần theo lab. Lỗi `NotImplementedException: TODO Lab NN (n)` nghĩa là bạn chưa làm TODO đó.

| Lỗi | Nguyên nhân | Cách sửa | Lab |
|---|---|---|---|
| Gọi service đã tắt mất 2–4 giây mới báo lỗi (Windows) | Kết nối bị từ chối mất ~2 giây mỗi địa chỉ, `localhost` có hai địa chỉ | Đặt timeout ngắn (Lab 07) | 00 |
| k6 trong Docker không gọi được host | Dùng `localhost` bên trong container | Dùng `host.docker.internal` (script `load/run.ps1` đã làm) | 00 |
| Hết hàng mà API trả 503 | `EnsureSuccessStatusCode` chạy trước khi xét 409 | Xét câu trả lời nghiệp vụ trước | 00 |
| Phân tích repo thật ra 100% ở mọi cặp | Commit quá to hoặc quá ít | Chọn repo commit theo ticket, chỉnh `--max-files` | 01 |
| `address already in use 127.0.0.1:5110` | Lần chạy `chatty` trước chưa tắt | Tắt process đang giữ cổng 5110 | 01 |
| Độ trễ giả lập 1 ms đo ra 10–15 ms | `Task.Delay(1)` trên Windows chờ nhịp đồng hồ kế tiếp | Dùng busy-wait cho độ trễ nhỏ | 01 |
| `git log failed … exit code 128` | Đường dẫn không phải repo git | Trỏ `--git` vào thư mục có `.git` | 01 |
| `REFUSED DualWrite -> ReadNew: … rows differ` | Chưa backfill, hoặc có lần copy bị lỗi | `backfill`, rồi `verify`, còn lệch thì `repair` | 02 |
| `The connection pool has been exhausted` khi đơn bị từ chối dồn dập | Giữ connection này lại xin connection khác từ cùng pool | Đọc trên cùng connection/transaction, hoặc trả connection trước | 02 |
| Lệnh chuyển phase chờ mãi khi có tải | Dùng `FOR SHARE`: người đọc mới liên tục chen lên trước | Dùng advisory lock | 02 |
| `verify` báo lệch khi shop đang bán, chạy lại thì hết | Đọc hai database ở hai thời điểm | Đọc lại các dòng nghi ngờ một lần nữa rồi mới kết luận | 02 |
| `port is already allocated` ở 5434 | Có PostgreSQL khác dùng cổng này | Đổi cổng trong `docker-compose.yml`; đặt `LAB02_SERVER` (Migrator) và `Database__Server` (API) | 02 |
| `ConnectionStrings:database is not configured` | Chạy service trực tiếp, không qua AppHost | Chạy AppHost hoặc đặt `ConnectionStrings__database` | 03 |
| `No such host is known (catalog)` | Thiếu `AddServiceDefaults()` hoặc `WithReference(catalog)` | Thêm phần thiếu, xem biến môi trường trong dashboard | 03 |
| `ASPIRE012`, `AddProject` obsolete | Code mẫu trước Aspire 17 | `Microsoft.NET.Sdk` + `Aspire.Hosting.Dotnet`, `AddDotnetProject` | 03 |
| `NU1903` YamlDotNet 18.1.0 | Package bắc cầu của Aspire 17.0.2 | Ghim 18.1.2 trong `Directory.Packages.props` và tham chiếu từ AppHost; bỏ khi Aspire nâng | 03 |
| Còn container `postgres-xxxxxxxx` | AppHost bị kill thay vì `Ctrl+C` | Xem `docker ps`, xoá đúng container đó | 03 |
| Số đo khởi động nhỏ vô lý | Service cũ còn chiếm cổng và trả lời thay | Tắt service cũ; script đo phải kiểm cổng trước | 03 |
| Gate in breaking change mà CI vẫn xanh | `oasdiff` thiếu `fail-on: ERR` nên luôn trả exit code 0 | Thêm vào `.oasdiff.yaml` | 04 |
| `Sunset` lệch một ngày so với ngày đã khai báo | `Effective(năm, tháng, ngày)` lấy múi giờ của server | Truyền `DateTimeOffset` với offset bằng 0 | 04 |
| `42P10: there is no unique or exclusion constraint matching the ON CONFLICT specification` | Bảng được tạo trước khi thêm primary key | Sửa schema rồi tạo lại bảng (`docker compose down -v`) | 04 |
| Build sinh OpenAPI bị lỗi vì không kết nối được database | Build khởi động app thật, hosted service cũng chạy | Bỏ qua khi entry assembly là `GetDocument.Insider` | 04 |
| `Could not load file or assembly 'Microsoft.OpenApi'` lúc build | `Asp.Versioning.OpenApi` kéo bản `Microsoft.OpenApi` cũ hơn công cụ cần | Tham chiếu thẳng `Microsoft.AspNetCore.OpenApi` | 04 |
| `40P01: deadlock detected` khi instance thứ hai khởi động | `CREATE INDEX IF NOT EXISTS` khoá bảng dù index đã có | Kiểm tra bảng trước, hoặc chạy migration riêng | 04 |
| `HTTP/2 error code 'HTTP_1_1_REQUIRED'` khi gọi gRPC | Gọi gRPC vào cổng HTTP/1.1. Không có TLS thì một cổng không nói được cả hai giao thức | Mở cổng riêng `HttpProtocols.Http2` cho gRPC, hoặc dùng TLS | 05 |
| Lời gọi **đầu tiên** tới `localhost` mất khoảng 2 giây trên Windows, các lần sau nhanh | Client thử IPv6 (`::1`) trước, server chỉ nghe ở `127.0.0.1` | Dùng `127.0.0.1`, hoặc cho Kestrel nghe cả hai (`ListenLocalhost`) | 05 |
| `Unimplemented` khi gọi một method có thật | Package, service hoặc method trong `.proto` hai bên khác tên; hoặc quên `MapGrpcService` | So lại URL `/package.Service/Method` | 05 |
| `Unable to propagate server context values to the call` | Client có `EnableCallContextPropagation` nhưng được gọi ngoài một gRPC call (ví dụ từ endpoint REST) | Đặt `SuppressContextNotFoundErrors = true`, tự truyền deadline và token | 05 |
| Đã dùng resolver mà vẫn chỉ một replica nhận tải | Chưa đặt `ServiceConfig`: mặc định là `pick_first` | Thêm `RoundRobinConfig` | 05 |
| `Unable to determine the TLS configuration of the channel` khi dùng `static:///` hoặc `dns:///` | Địa chỉ không còn `http`/`https` | Đặt `Credentials` trong `GrpcChannelOptions` | 05 |
| Client bị từ chối nhận 503 thay vì 429 | `RejectionStatusCode` của ASP.NET Core mặc định là 503 | Đặt `StatusCodes.Status429TooManyRequests` | 06 |
| Một client bị 429 mãi dù đã ngừng gọi | Key đếm trong Redis không có hạn (`PTTL` trả -1) | Đặt hạn trong cùng script với `INCR`; xoá key cũ | 06 |
| Mọi request qua gateway chậm thêm 5 giây khi Redis treo | Chờ timeout mặc định của StackExchange.Redis | Đặt deadline riêng bằng `WaitAsync`, tạm nghỉ gọi Redis sau vài lần lỗi | 06 |
| Tất cả người dùng chung một hạn mức sau khi thêm load balancer | Gateway thấy IP của load balancer | Cấu hình `ForwardedHeaders` chỉ tin đúng proxy của mình | 06 |
| Log `Redis does not answer` khi Redis vẫn sống | Deadline quá sát, máy bận | Nới `RedisDeadlineMs`, xem độ trễ thật tới Redis | 06 |
| `ports in use: 516x` khi chạy `run.ps1` | Lần chạy trước còn mở ở cửa sổ khác | Ctrl+C ở cửa sổ đó | 06 |
| `The connection pool has been exhausted` trong khi database rảnh | Giữ connection hoặc transaction trong lúc gọi service khác | Lưu, trả connection, rồi mới gọi | 07 |
| Circuit breaker không bao giờ mở dù service rất chậm | Không có timeout nên không có lời gọi nào "lỗi" | Đặt attempt timeout bên trong breaker | 07 |
| Timeout tính ra bằng 0 mà lời gọi vẫn treo | Polly hiểu `TimeoutGenerator` trả về ≤ 0 là "không áp timeout" | Chặn dưới ở 1 ms | 07 |
| `TaskCanceledException` sau 100 giây dù pipeline có timeout riêng | `HttpClient.Timeout` mặc định 100 giây vẫn chạy bên ngoài pipeline | Đặt `Timeout.InfiniteTimeSpan` khi pipeline đã quản lý thời gian | 07 |
| Lỗi build `EXTEXP0001` | Overload `IsTransient(outcome, cancellationToken)` còn thử nghiệm | Dùng overload một tham số | 07 |
| Restart service xong vài giây lại chết | Retry đang chờ từ các tầng trên đổ xuống cùng lúc | Giảm tải hoặc tắt retry trước, restart sau | 07 |
| Request đứng khi RabbitMQ bị treo dù đã có outbox | Request `await FlushOutgoingMessagesAsync()`, hàm này chờ lần gửi đầu tiên | Không chờ bước gửi sau commit; event đã nằm trong outbox | 08 |
| Sau khi service bị kill, message lấy lại từ inbox có mọi field `null` rồi vào DLQ | Wolverine 6.68.4 và `content_type: application/cloudevents+json` | Giữ `application/json` cho message dùng `InteropWithCloudEvents()` | 08 |
| RabbitMQ thoát lúc bật: `Error when reading .erlang.cookie: eacces` | Healthcheck chạy bằng root trước broker và tạo cookie của root | Healthcheck chỉ chạy `rabbitmq-diagnostics` khi file cookie đã có | 08 |
| Checkout vẫn xanh nhưng khách không nhận được mail | Consumer không theo kịp hoặc message nằm trong DLQ | Cảnh báo theo độ dài queue, tuổi message cũ nhất và số message trong DLQ | 08 |
| Chống trùng chạy đúng trong test, chạy tay vẫn trùng | Bảng cũ được tạo trước khi thêm khoá chính (`CREATE TABLE IF NOT EXISTS`) | `docker compose down -v` ở lab; hệ thật thì viết migration | 08 |
| Tua lại bị từ chối: `Unknown member` / `still has running consumers` dù đã tắt consumer | Consumer bị kill nên broker còn chờ hết session (45 giây mặc định) | Đợi hết session, hoặc dừng consumer tử tế (`Close()`) | 09 |
| Container khác kết nối `sf09-kafka-1:9092`, rồi báo không tới được `localhost:20901` | Nhầm listener: sau lần kết nối đầu, broker trả về địa chỉ trong `advertised.listeners` và client dùng địa chỉ đó | Từ Windows dùng `localhost:2090x`, từ container dùng `sf09-kafka-N:19092` | 09 |
| Consumer mới không thấy event cũ | `auto.offset.reset` mặc định là `latest` | Đặt `Earliest` cho group cần đủ dữ liệu | 09 |
| Cùng một key nhưng producer .NET và Java ghi vào hai partition khác nhau | librdkafka mặc định băm CRC32, Java dùng murmur2 | `Partitioner = Partitioner.Murmur2Random` | 09 |
| Test hoặc hai service "giành" partition của nhau | Dùng chung `group.id` cho hai việc khác nhau | Mỗi việc một group riêng | 09 |
| `Coordinator load in progress` ngay sau khi Kafka vừa khởi động | Kafka đang tạo và nạp `__consumer_offsets` cho group đầu tiên | Thử lại sau vài trăm mili-giây | 09 |
| Gate CI xanh nhưng đăng ký schema bị 409 | Gate hỏi `.../versions/latest`, còn luật là `_TRANSITIVE` | Hỏi `.../versions` (so với mọi version) | 10 |
| Gate CI luôn xanh | Sai tên subject, hoặc mức tương thích là `NONE` (mặc định của Apicurio) | Kiểm subject tồn tại và mức khác `NONE` trước khi hỏi | 10 |
| Registry khởi động lại là mất hết schema | Apicurio mặc định lưu trong RAM | `APICURIO_STORAGE_KIND=kafkasql` hoặc `sql` | 10 |
| `The given schema does not match any schema under the subject` | Schema chưa đăng ký và `AutoRegisterSchemas = false` | Đăng ký trước khi deploy producer | 10 |
| Registry sập, cả topic chảy vào DLQ | Coi sự cố hạ tầng là poison message | Bắt riêng `HttpRequestException` và chờ; riêng `SchemaRegistryException` 404 mới là poison | 10 |
| Record Avro không có field mới dù schema có default | `AvroDeserializer<GenericRecord>` trả về hình dạng của người ghi | Đọc bằng `GenericReader(writer, reader)` hoặc class có schema riêng | 10 |
| Connector `RUNNING` nhưng không có event | Task đã `FAILED` | Xem `tasks[0].trace` ở `/connectors/<tên>/status` | 11 |
| `Field '…' is not of type INT64` từ Outbox Event Router | Cột thời gian là `timestamptz`, Debezium đổi thành chuỗi | Dùng cột `timestamp` lưu UTC | 11 |
| `Replication slot … has been invalidated by PostgreSQL` | Slot vượt `max_slot_wal_keep_size` | Dừng connector, xoá slot, chạy lại với `snapshot.mode=when_needed` | 11 |
| Ổ đĩa của PostgreSQL đầy, `pg_wal` rất lớn | Có slot không ai đọc, hoặc connector chạy nhưng bảng của nó im lặng | Xem `pg_replication_slots`; xoá slot thừa, thêm heartbeat | 11 |
| Event qua Debezium trễ khoảng nửa giây | `poll.interval.ms` mặc định 500 | Đặt 50, rồi đo lại | 11 |
| `no partition of relation "outbox" found for row` | Chưa tạo partition cho ngày hôm nay | Tạo trước ít nhất một tuần, cảnh báo khi sắp hết | 11 |
| Process .NET tắt ngang, không log lỗi, ngay sau khi dựng broker Kafka mới | Confluent.Kafka 2.16.0 crash (access violation) khi gọi `ListConsumerGroups` hoặc `ListConsumerGroupOffsets` lúc broker đang tạo group đầu tiên | Đọc offset đã commit bằng `consumer.Committed()`; lỗi "Not coordinator" thì thử lại | 12 |
| Consumer Kafka đứng mãi sau khi broker treo một lúc rồi chạy lại | Vòng lặp thử commit mãi mà không gọi `Consume()`; Kafka đã loại nó khỏi nhóm, và chỉ `Consume()` mới đưa nó vào lại | Commit một lần, hỏng thì ghi log rồi đọc tiếp; event đọc lại phải vô hại | 12 |
| Đơn đứng mãi ở "đã đặt", lag bằng 0 | Mất một event, các event sau đang chờ trong `Pending` | Xem `gaps` ở `/status`, nhờ Ordering gửi lại event đó | 12 |
| Lệnh `switch` báo `REFUSED` | Thế hệ mới còn lag, thiếu event cũ do retention, hoặc thế hệ kia đã dừng | `status`, rồi `compare` để xem đơn lệch | 12 |
| Tên có dấu gõ từ một số máy không tìm thấy | Chữ được gửi ở dạng ký tự rời (NFD), `asciifolding` không nhận ra | Chuẩn hoá NFC trước khi index và khi tìm | 12 |
| Bulk của Elasticsearch trả 200 mà thiếu document | Lỗi nằm trong từng item | Đọc `ItemsWithErrors`; 409 với external version là bình thường | 12 |
| Đổi giá xong, replica khác vẫn hiện giá cũ rất lâu dù TTL bộ nhớ ngắn | `RemoveByTagAsync` không xoá trang trong Redis; replica kia nhớ mốc thời gian cũ của tag nên tin lại trang đó | Báo cho mọi replica tự gọi `RemoveByTagAsync`, hoặc xoá theo key | 13 |
| Mỗi request mất đúng 5 giây khi Redis tắt | StackExchange.Redis xếp lệnh vào backlog, timeout mặc định 5.000 ms | `BacklogPolicy.FailFast`, timeout riêng và circuit breaker | 13 |
| `Only one usage of each socket address` khi chạy load test | Khách bỏ đi làm đóng connection HTTP/1.1, cổng cục bộ của Windows cạn (mặc định 16.384 cổng) | Dùng HTTP/2 cho công cụ tạo tải; đợi vài phút cho `TIME_WAIT` hết | 13 |
| Khách này thấy giá của khách khác | Dữ liệu riêng lưu dưới key chung | Chỉ cache phần công khai; phần riêng đọc trực tiếp hoặc đưa mã khách vào key | 13 |
| `HybridCache` chỉ chạy trong bộ nhớ, Redis trống | Đăng ký `AddDistributedMemoryCache`, hoặc quên đăng ký `IDistributedCache` | Đăng ký `AddStackExchangeRedisCache` hoặc `IDistributedCache` của Redis | 13 |
| Redis sống lại mà database vẫn quá tải một lúc | Redis khởi động lại là cache rỗng | Giữ giới hạn truy vấn, trả bản cũ, nạp lại dần | 13 |
| `The connection pool has been exhausted` trong lúc sale | Mọi connection đang xếp hàng trước một dòng bị khoá | Rút ngắn transaction, tách pool cho sale, thêm phòng chờ | 14 |
| `NOGROUP No such key … or consumer group` | Redis khởi động lại rỗng, consumer group mất theo | Tạo lại group từ `0-0` với `MKSTREAM`, rồi đối soát | 14 |
| Ai cũng nhận `Busy` sau khi Redis mất dữ liệu (bản khoá có fencing) | Bộ đếm token đếm lại từ 1, thấp hơn token PostgreSQL đã thấy | `reconcile`: đẩy bộ đếm lên bằng `fence` trong PostgreSQL | 14 |
| `CROSSSLOT Keys in request don't hash to the same slot` | Redis Cluster, các key của script nằm khác slot | Hash tag chung trong tên key: `sale:{iphone}:stock` | 14 |
| Tin nằm mãi trong pending | Worker chết trước `XACK`, không ai nhận lại | Gọi `XAUTOCLAIM` định kỳ; xem bằng `XPENDING` | 14 |
| Khoá không bao giờ mở | `SETNX` rồi mới `EXPIRE`, chết ở giữa | Một lệnh: `SET key owner NX PX ms` | 14 |
| `[TMPRL1100] Nondeterminism error` | Đổi thứ tự lệnh, hoặc dùng `DateTime.UtcNow` trong workflow | `Workflow.Patched`, `Workflow.UtcNow`; đơn tự chạy tiếp sau khi deploy bản đúng | 15 |
| Workflow đứng im ở `Running`, không ai báo lỗi | Workflow task lỗi và được thử lại mãi | Tìm `WorkflowTaskFailed` trong history; đặt cảnh báo riêng cho nó | 15 |
| Activity nào cũng `heartbeat timeout` | Đặt `HeartbeatTimeout` nhưng không gọi `Heartbeat()` | Gọi trong vòng lặp | 15 |
| Container `temporalio/server` thoát ngay, nhắc `dynamicconfig/docker.yaml` | Image không tự kèm file cấu hình động | Đặt `DYNAMIC_CONFIG_FILE_PATH` tới một file có thật | 15 |
| Keycloak: `Requested audience not available` | Có `audience` nhưng thiếu `scope` mang audience đó | Gửi thêm scope; `audience` chỉ lọc, không thêm | 16 |
| Mọi token 401 sau khi đặt `ValidTypes = ["at+jwt"]` | Client Keycloak mặc định ghi `typ: JWT` | Bật *Use at+jwt as access token header type* cho client | 16 |
| 401 `The issuer … is invalid` với token hợp lệ | Service khởi động khi Keycloak chưa trả lời, chưa có khoá nào | Đợi Keycloak rồi gọi lại | 16 |
| Token hợp lệ bị 401 vài phút sau khi xoay khoá | `RefreshInterval` 5 phút giới hạn việc tải lại khoá | Công bố khoá mới trước với priority thấp, dùng sau | 16 |
| Import realm xong thì token không có `sub` | File realm có `clientScopes` nên Keycloak không tạo scope `basic` | Khai báo `basic` trong file | 16 |
| OpenFGA: `cannot write a tuple which already exists` | Batch được gửi lần hai | `OnDuplicateWrites.Ignore`, `OnMissingDeletes.Ignore` | 17 |
| OpenFGA 409 `already exists with a different condition` | Đổi điều kiện khi tuple cũ còn đó; `Ignore` không giúp được | Xoá trước, ghi sau, trong hai request | 17 |
| OpenFGA 400 `missing context parameters '[now]'` | Quan hệ có điều kiện mà câu hỏi thiếu context | Gửi `now` ở mọi câu hỏi | 17 |
| Danh sách từ `ListObjects` thiếu mà không có lỗi | Bị cắt ở 1.000 | Hỏi về thứ ít hơn, và coi chạm trần là lỗi | 17 |
| Bật cache OpenFGA mà không nhanh hơn | `now` khác nhau ở mỗi câu hỏi | Làm tròn `now` | 17 |
| Pact: kiểm tra provider đứng im khoảng 2 phút rồi đỏ | Cửa provider state trả 5xx nên verifier thử lại nhiều lần | Trạng thái lạ thì trả 400 | 18 |
| Pact: `can-i-deploy` báo yes cho bản đã đỏ | Consumer trên production chưa được `record-deployment` | Ghi lại trong mọi lần deploy, kể cả rollback | 18 |
| Pact Broker: `Cannot change the content of the pact` | Publish contract khác với cùng một version | Version là commit | 18 |
| Pact: yêu cầu cũ vẫn nằm trong file | PactNet chỉ thêm vào file, không xoá | Xoá file trước khi chạy test của consumer | 18 |
| Pact: verifier không gọi được API trong test | `TestServer` không có cổng TCP | .NET 10: `WebApplicationFactory.UseKestrel(0)` | 18 |
| Test treo mãi sau khi thêm retry của Polly | Polly lấy `FakeTimeProvider` từ DI nên khoảng nghỉ không bao giờ hết | `pipeline.TimeProvider = TimeProvider.System` | 19 |
| Retry không chạy khi kết nối đứt giữa body | `HttpClient` đọc body sau khi các handler đã xong | Handler nằm trong cùng gọi `LoadIntoBufferAsync` | 19 |
| Thiếu field mà giá thành 0 | `System.Text.Json` điền giá trị mặc định | `[JsonRequired]` | 19 |
| `Process.Start` báo không thấy file dù file có thật | Windows không nhận đường dẫn tương đối dùng dấu `/` | `Path.GetFullPath` | 19 |
| Aspire: container vẫn sống mà service không nối vào được, sau khi container bị đóng băng (`docker pause`) lâu | Proxy cổng của Aspire (`dcp`) nhận kết nối mới nhưng không chuyển đi | So sánh cổng của Aspire với cổng trong `docker port`; đặt `isProxied: false` cho endpoint đó | `system/` |
| Kafka sống lại rồi mà event vẫn tới chậm cả phút | Backoff dài cộng jitter: event đang chờ tới lượt gửi lại | Giảm lần chờ dài nhất | `system/` |
| Collector: `validate` báo đúng mà email không được che | Các câu lệnh viết chung một nhóm bị suy ra chung một context (`spanevent`), span không có event thì bị bỏ qua | Tách nhóm `context: span` và `context: spanevent` | 20 |
| Tempo: vừa gửi trace xong mà tìm không thấy | Tìm kiếm bỏ qua 30 giây mới nhất, cộng thời gian đợi của tail sampling | Mở bằng trace id, hoặc giảm `query_frontend.query_end_cutoff` | 20 |
| Span gRPC đứng rời khỏi cây | `Grpc.Net.Client` tạo span riêng mà chưa ai đăng ký nghe | `AddSource("Grpc.Net.Client")` | 20 |
| Gauge còn hiện số cũ sau khi service tắt | Metric đẩy qua OTLP nên Prometheus không biết service đã tắt | `last_over_time(x[15s])` | 20 |
| Test tắt host mất 10 giây mỗi lần | OTLP exporter cố gửi nốt tới địa chỉ không có ai | `OTEL_EXPORTER_OTLP_TIMEOUT=200` | 20 |
| `Add(0)` mà Prometheus không có series nào | Counter ghi trước khi `MeterProvider` tồn tại thì mất, không báo lỗi | Gọi `MeterProvider` ra trước, rồi mới ghi số 0 | 21 |
| Prometheus: `duplicate sample for timestamp` khi chạy luật | Hai alert cùng tên, cùng nhãn cùng kêu; `promtool check` không thấy | Thêm nhãn phân biệt, ví dụ `window` | 21 |
| Alert đã kêu mà thông báo tới rất muộn | Nó nhập vào nhóm đã lên tiếng nên đợi `group_interval`, không phải `group_wait` | `group_by` có cả `alertname` | 21 |
| Thử cảnh báo lần hai thì không có thông báo | Alertmanager nhớ đã báo rồi (cả sau khi khởi động lại), và Prometheus gửi lại alert đã hết trong khoảng 15 phút nên nhóm cũ sống lại | Khởi động lại cả hai, Alertmanager để bộ nhớ trong `tmpfs`; hoặc đợi | 21 |
| Hai test host đếm lẫn metric của nhau | OpenTelemetry nghe mọi meter cùng tên trong process | Cho các test đó vào cùng một xUnit collection | 21 |
| Nạp dữ liệu cũ vào Prometheus xong mà không thấy | Ghi đè `command` làm mất `--storage.tsdb.path` mặc định của image | Ghi rõ `--storage.tsdb.path=/prometheus` | 21 |
| Khởi động lại Prometheus xong, truy vấn `ALERTS` vẫn thấy alert đã tắt | Mẫu cuối còn được tìm thấy thêm 5 phút (lookback) | Hỏi trạng thái sống ở `/api/v1/alerts` hoặc trang `/alerts` | 21 |
| Load test xanh mà production sập ở cùng con số | Test 100 **user**, thật là 100 khách **mỗi giây** | Dùng arrival-rate executor; tính số VU bằng định luật Little | 22 |
| k6 báo `dropped_iterations` | Hết VU, vì hệ thống chậm hoặc `preAllocatedVUs` quá ít | Đặt ngưỡng `count==0`; tính lại số VU | 22 |
| Nhiều kết nối `Lock`, một kết nối `idle in transaction` | Có code gọi ra ngoài trong lúc mở transaction | Đưa lời gọi ra ngoài transaction, lấy dòng dùng chung sau cùng | 22 |
| `sorry, too many clients already` khi thêm replica | Số replica × pool vượt `max_connections` (100) | Giảm pool, hoặc dùng PgBouncer | 22 |
| Số đo CPU mỗi request cao gấp đôi ngay sau khi bật | JIT còn đang biên dịch | Làm nóng vài nghìn request trước khi đo | 22 |
| Chậm dần sau vài giờ, restart thì hết | Có thứ tích luỹ: thread, kết nối, bộ nhớ | Lấy counters, stack và dump **trước khi** restart | 23 |
| CPU thấp, độ trễ tăng vọt, hàng loạt thread ở `Task.InternalWait` | `.Result` hoặc `.Wait()` | `await` suốt đường đi | 23 |
| Mọi request lỗi sau đúng 5 giây, `used` bằng `max` | Rò rỉ kết nối, hoặc ai đó giữ quá lâu | So với `pg_stat_activity`, rồi `await using` | 23 |
| `gen2` GC vài chục lần mỗi giây, LOH lớn | Chép mảng lớn trong mỗi request | Không chép; giữ dữ liệu có giới hạn | 23 |
| CSV của `dotnet-counters` báo `thread.count` chỉ bằng 4 | Đó là thay đổi mỗi giây, không phải tổng | Xem cột `/ 1 sec`, hoặc đếm thread bằng `dotnet-stack` | 23 |
| `Unable to find fallback package folder 'C:\...'` khi build image | `obj/` của Windows bị chép vào container | `.dockerignore` | 24 |
| `CultureNotFoundException` hoặc `TimeZoneNotFoundException`, chỉ trong container | Image không có ICU, tzdata | Tag có `-extra` | 24 |
| Bản AOT sai kết quả mà không báo lỗi | Trimming cắt class chỉ được gọi bằng tên | Bảng tên → hàm tạo; `IL2xxx` là lỗi build | 24 |
| Máy quét báo 0 lỗ hổng cho image AOT | Không có `*.deps.json` nên không thấy gói .NET nào | NuGet audit lúc build | 24 |
| `docker stop` mất 10 giây, exit 137 | `CMD` dạng shell | Exec form | 24 |
| `NU1900` với feed của công ty | NuGet hỏi danh sách lỗ hổng ở mọi feed | `<auditSources>` chỉ gồm nuget.org | 24 |
| Trivy quét chậm trên Windows | Đọc file `.tar` qua bind mount | `docker cp` file vào container rồi mới quét | 24 |
| Alert không bao giờ kêu, dù `promtool` nói hợp lệ và test của luật xanh | Luật nhắc tới một metric không tồn tại (thư viện đặt tên hơi khác, ví dụ `wolverine_dead_letter_queue_Messages_total`) | Test hỏi Prometheus thật: mọi metric trong luật có series nào không | `system/` |
| Đặt `MaxPoolSize` mặc định mà pool vẫn là 100 | `NpgsqlConnectionStringBuilder.ContainsKey` trả `true` cho mọi từ khoá hợp lệ, kể cả khi không ai ghi | `connection.Keys.Contains("Maximum Pool Size")` | `system/` |
| Hai pool của một service cộng chung làm một trong metric | Npgsql đặt tên pool theo connection string | Cho mỗi pool một `Application Name` | `system/` |
| Redis chết, vài request đầu ổn, sau đó lại lỗi 500 | Circuit breaker mở và ném `BrokenCircuitException`, không phải `RedisException` | Bắt cả `ExecutionRejectedException` của Polly | `system/` |
| Hai project cùng sinh một kiểu gRPC, test báo CS0433 | Cả hai build cùng một file `.proto` | `Aliases` trên `ProjectReference`, rồi `extern alias` | `system/` |
| Client Kafka chạy trên Windows báo `Connect to ipv6#[::1] failed` và chậm từng đợt 2 giây | `localhost` ra `::1` trước, mà Docker chỉ mở cổng ở IPv4 | Dùng `127.0.0.1` ở cả bootstrap server lẫn `ADVERTISED_LISTENERS` | `system/` |
| Mỗi lần deploy có `connection refused` vài giây | Endpoint được gỡ song song với SIGTERM | `preStop: { sleep: { seconds: 10 } }` | 25 |
| Mỗi lần deploy có `connection reset` hoặc 503 `connection termination` | Process thoát khi đơn đang làm dở | `ShutdownTimeout` dài hơn request chậm nhất, grace period lớn hơn tổng | 25 |
| Pod khởi động lại mãi, app không có lỗi gì | Liveness hỏi điều kiện sẵn sàng, app nạp chậm hơn probe | Liveness chỉ hỏi process; nạp chậm thì startup probe | 25 |
| Khách nhận lỗi từ pod chưa sẵn sàng dù có readiness probe | Envoy panic mode | PDB, đủ replica; xem `lb_healthy_panic` | 25 |
| Exit 137 mà không thấy `OOMKilled` | SIGKILL: hết RAM hoặc hết grace period | `dmesg` trên node, biểu đồ RAM | 25 |
| `kubectl` không nối được cluster kind sau khi khởi động lại máy | Windows giữ chỗ dải cổng động | Ghim `networking.apiServerPort` ở cổng thấp | 25 |
| `WebApplicationFactory.UseKestrel(0)` vẫn nghe cổng 5000 | Số 0 không được hiểu là cổng ngẫu nhiên | `UseKestrel(o => o.Listen(IPAddress.Loopback, 0))` | 25 |
| Script đo báo 0 lỗi dù đợt deploy không hề chạy | Script không kiểm mã thoát của `kubectl` | Kiểm mã thoát mọi lệnh, cluster không tới được thì dừng | 25 |
| Script PowerShell 5.1 dừng với `NativeCommandError` dù lệnh thành công | `2>$null` trên lệnh ngoài, cộng `ErrorActionPreference = Stop` | Bỏ chuyển hướng stderr, kiểm `$LASTEXITCODE` | 25 |
| `git revert` xong, pod xanh mà mọi đơn đều lỗi | Schema không lùi theo code | Expand/contract; mỗi release chạy được với schema của bản kế bên | 26 |
| `application references project … does not exist`, 3 phút sau mới có app | ApplicationSet tạo trước AppProject | `sync-wave: "-1"` cho AppProject | 26 |
| Sửa tay mà Argo CD vẫn `Synced` | Field không khai báo trong Git thì không được so | Thu quyền ghi; orphaned resources monitoring | 26 |
| Job migration báo `field is immutable` | Job không sửa được | Hook với `BeforeHookCreation` | 26 |
| Lần chạy migration thứ hai đứng 30 giây rồi timeout | Khoá advisory theo session, pool giữ session mở | `pg_advisory_unlock` trong `finally` | 26 |
| `git push` tới `git://` đứng mãi trên Windows | Git for Windows với sideband | `git config sendpack.sideband false` | 26 |
| Cluster kind mới lên mà kube-proxy báo `too many open files`, pod nào cũng kẹt | Hai cluster kind chạy cùng lúc, hết `fs.inotify.max_user_instances` (128) | Dừng cluster kia | 26 |
| Hàm PowerShell nhận script block chạy sai lệnh | Block thấy tham số của hàm trùng tên biến của mình | Đặt tên tham số khác hẳn | 26 |
| Image lạ vẫn chạy dù policy là `Deny` | `glob` chỉ khớp registry của mình, hoặc chỉ kiểm `containers` | `glob: "*"`, kiểm cả init và ephemeral container | 27 |
| Cluster nhận mọi image sau khi scale Kyverno về 0 | Tắt êm thì Kyverno tự gỡ webhook, `failurePolicy` hết tác dụng | 3 bản, alert khi webhook biến mất, giới hạn quyền ở namespace `kyverno` | 27 |
| Kyverno đã chạy lại mà Deployment vẫn `0/2` sau 10 phút | ReplicaSet chờ lùi dần giữa các lần thử | `kubectl rollout restart` | 27 |
| `cosign` đòi HTTPS với registry local | Tên không phải `localhost` | Đặt tên đuôi `.localhost` | 27 |
| Sửa thư viện chung, pipeline xanh mà không build gì | Chỉ nhìn thư mục của service, hoặc so với `HEAD~1` | Đi theo `ProjectReference`, so với commit đang chạy | 27 |
| Đổi password database, mọi thứ xanh, vài giờ sau lỗi `28P01` lúc có lúc không | Pool còn kết nối cũ, chỉ kết nối mới mới bị hỏi password | Hai tài khoản gối nhau, đổi cả pool; kiểm bằng kết nối mới | 28 |
| `57P01 terminating connection due to administrator command` hàng loạt | Tài khoản hết hạn trước khi có cái mới | TTL > 2 × refresh + thời gian lan truyền | 28 |
| Vừa cấp tài khoản mới xong thì chính nó bị thu hồi | `bao lease revoke -prefix` trúng cả lease mới | Ghi danh sách lease trước, thu hồi đúng danh sách | 28 |
| Kho secret chạy lại mà `ExternalSecret` vẫn lỗi | External Secrets thử lại thưa dần | Annotate `force-sync` | 28 |
| Secret đã đổi mà pod vẫn thấy giá trị cũ | Biến môi trường, hoặc mount `subPath` | Mount cả thư mục, app đọc lại file | 28 |
| `Ambiguous project name 'app'` khi publish | `-p:AssemblyName` áp lên cả project được tham chiếu | Đặt `AssemblyName` trong csproj của service | 28 |
| HPA báo `<unknown>/70%` và không làm gì | Container không có CPU request, hoặc metrics-server chưa có số liệu | Thêm request; `kubectl top pod` | 29 |
| KEDA báo `lookup kafka … no such host` dù bootstrap đúng | Kafka quảng bá tên chỉ dùng được trong namespace của nó | `advertised.listeners` dùng `kafka.<namespace>` | 29 |
| Có việc chờ mà không có pod nào | KEDA không đọc được nguồn, "không biết" bị hiểu là "không có việc" | `fallback`, và alert khi ScaledObject không `Ready` | 29 |
| Database hết chỗ, `psql` của admin cũng không vào được | Service đăng nhập bằng superuser nên ăn cả kết nối dự trữ | Mỗi service một tài khoản thường | 29 |
| Mọi cluster kind cũ tự bật lại sau khi mở Rancher Desktop | Container của kind có restart policy | `docker stop` các cluster `sf…` không dùng | 29 |
| Đợt sóng tới mà HPA không tăng pod, báo `did not receive metrics for targeted pods` | Pod quá tải trả lời probe chậm, thành "chưa sẵn sàng", HPA bỏ qua CPU của nó | Từ chối sớm phần vượt sức, probe kiên nhẫn hơn | 29 |
| Pod chết ngay, log `invalid port value … "tcp://10.96…"` | Service tên `flagd` làm Kubernetes đưa biến `FLAGD_PORT` vào mọi pod, trùng cấu hình của app | `enableServiceLinks: false` | 30 |
| Header tự thêm bị mất ở câu trả lời 500 | `UseExceptionHandler` xoá mọi header trước khi viết lỗi | Đặt header trong `Response.OnStarting` | 30 |
| Đang canary mà trọng số bị đổi | Có người (hoặc Argo CD) áp lại HTTPRoute | Ghi 100/0 trong file; Argo CD `ignoreDifferences` cho `backendRefs` | 30 |
| Phép chấm canary không phân biệt được bản cũ và mới | Prometheus nhận OTLP bỏ resource attribute vào `target_info` | `promote_resource_attributes` | 30 |
| Mỗi lần thay pod của một service gRPC, đúng một lời gọi lỗi `Internal: Incomplete message` | Kết nối HTTP/2 đóng đúng lúc gửi, `HttpClient` gửi lại trên kết nối mới nhưng nội dung gRPC đã bị đọc hết | Cho retry cả `Internal`, chỉ với lời gọi lặp lại được | `system/` |
| Pod mới lên thì vài khách đầu nhận 503/504 vì quá giờ | "Ready" trước khi process biên dịch xong, lấy khoá xong, mở kết nối xong | Tự làm nóng trước khi báo ready, có giới hạn thời gian | `system/` |
| `23505 duplicate key … pg_type_typname_nsp_index` khi nhiều pod cùng khởi động | `CREATE TABLE IF NOT EXISTS` không an toàn khi chạy song song | `pg_advisory_xact_lock` trong cùng transaction | `system/` |
| Từ Windows, mỗi lần mở kết nối tới cluster chậm thêm 2 giây | `localhost` thử `::1` trước, kind chỉ mở cổng IPv4 | Dùng `127.0.0.1`, kể cả trong issuer của token | `system/` |
| Biểu đồ của service có hai pod nhảy lên xuống liên tục | Hai pod gửi cùng `service.instance.id` nên ghi đè một chuỗi số liệu | Lấy tên pod làm `service.instance.id` | `system/` |
| Sau gateway, mọi khách chung một giới hạn số lần gọi | App chỉ thấy địa chỉ của proxy | `UseForwardedHeaders` với danh sách proxy tin được, chỉ lấy phần tử cuối | `system/` |
| `Too many open files (os error 24)`, `ztunnel` hoặc `istio-cni-node` khởi động lại liên tục | Máy Docker chỉ có 128 inotify instance cho mọi cluster | Dừng cluster của lab khác; cluster của lab ít node thôi | 31 |
| `sorry, too many clients already` ngay sau khi đưa service vào mesh | Kết nối cũ đứt mà PostgreSQL không được báo, nó giữ tới hai giờ | `tcp_keepalives_idle=30` ở server | 31 |
| Pod mới `Ready` mà không gọi được ai, lỗi DNS `Try again` | istiod chết hoặc ztunnel chưa nhận pod; health check đi vòng qua mesh nên không biết | `kubectl get pods -n istio-system`, bật lại istiod | 31 |
| Một luật "cấm đường dẫn X" làm mọi lời gọi bị từ chối | `selector` nên ztunnel thi hành, mà nó không đọc HTTP | `targetRefs` và waypoint; đọc `status` của AuthorizationPolicy | 31 |
| Số đo độ trễ nhảy gấp 5–20 lần giữa hai lần chạy | Laptop tự hạ xung nhịp | Xem `\Processor Information(_Total)\% Processor Performance`, đo lại khi về khoảng 100% | 31 |
| Chaos Mesh báo `AllInjected: True` mà không ai thấy gì | Luật mạng dùng IP của pod, còn traffic gửi tới IP của Service | Đếm gói tin (`lab.ps1 look`), dùng `direction: both` | 32 |
| `Failed to select targets: no pod is selected` | Nhãn sai, hoặc namespace thiếu `chaos-mesh.org/inject: enabled` | Xem Events của thí nghiệm, sửa nhãn hoặc annotation | 32 |
| `iptables` trong pod không thấy luật nào của Chaos Mesh | Nó ghi bằng `iptables-legacy`, lệnh mặc định đọc bảng nft | `iptables-legacy -nvxL` | 32 |
| `requested plugin is not available` ở backup đầu tiên của CloudNativePG | Vừa thêm plugin vào cluster đang chạy, pod chưa khởi động lại xong | Chạy backup lại; đừng chờ lịch đêm | 33 |
| Backup của CloudNativePG đứng ở `started` nhiều phút | Chờ checkpoint chạy chậm | `data.immediateCheckpoint: true` trong `ObjectStore` | 33 |
| `recovery ended before configured recovery target was reached` | Không có transaction nào sau giờ đã chọn trong kho lưu trữ | Chọn giờ sớm hơn, luôn ghi múi giờ | 33 |
| `Cluster in healthy state` mà WAL không được lưu | Trạng thái chung không tính việc lưu trữ | Alert theo điều kiện `ContinuousArchiving` và `pg_stat_archiver` | 33 |
| Khôi phục database xong, lag bằng 0 mà thiếu dữ liệu | Offset nằm trong Kafka, không quay về cùng database | Cất offset trong database, hoặc đặt lại offset của consumer group | 33 |
| PowerShell 5.1 báo lỗi ở `kubectl … 2>$null` dù lệnh chạy được | `$ErrorActionPreference = "Stop"` biến mọi dòng stderr thành lỗi | Bỏ `2>$null`, hoặc làm cho lệnh không in cảnh báo | 33 |
| `The maximum allowed field cost was exceeded`, `fieldCost: "Infinity"` | Một danh sách trong schema không ghi kích thước | `[ListSize]`, xuất và ghép lại schema. Không tắt giới hạn | 34 |
| `OnlyAllowPersistedDocuments = true` mà query lạ vẫn chạy | Pipeline của gateway không có bước đọc cấu hình đó | `UsePersistedOperationPipeline()`, và một test gửi query lạ | 34 |
| Gateway GraphQL ngốn CPU và RAM, service không có một câu SQL nào | Planner thử quá nhiều cách kết hợp | `ModifyPlannerOptions(o => o.MaxExpandedNodes = 1_000)` | 34 |
| `disableDefaultSecurity: true` ở subgraph làm hỏng schema | Nó bỏ luôn directive `@cost`, `@listSize` | Giữ mặc định, đặt `EnforceCostLimits = false` | 34 |
| Một node chết mà cả cửa hàng sập, dù mọi thứ đều có hai bản | Hai bản nằm cùng node. Một lần `drain` trước đó dồn chúng lại, và Kubernetes không dàn lại pod đang chạy | Xem cột NODE. `whenUnsatisfiable: DoNotSchedule` với `maxSurge: 0`, hoặc xoá một pod sau khi node trở lại | `system/` |
| Bật lại cluster kind, kube-proxy chết với `too many open files` dù chỉ có một cluster | 128 inotify instance là của *mọi* Linux trên máy, kể cả distro WSL khác (`wsl --list --running`) | `shop.ps1 up` tự nhường chỗ cho mạng; hoặc tắt distro không dùng | `system/` |
| Node kind tắt ngay khi bật, log có `have an old IPv4 address but no current IPv4 address` | Container đã rời khỏi network `kind` | `docker network connect --alias <node> kind <node>` rồi `docker start <node>` | `system/` |
| `invalid value for parameter "recovery_target_time"` với giờ kiểu `2027-01-02T08:19:16Z` | PostgreSQL coi `Z` là tên viết tắt của múi giờ, và tham số này không nhận tên viết tắt | Viết `2027-01-02 08:19:16+00` | `system/` |
