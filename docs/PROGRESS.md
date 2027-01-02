# PROGRESS — đọc file này trước

> Cập nhật: **2027-01-02** · Đang ở: **Module 0–6 xong (Lab 00–33, `system/`, Confluence), Module 7 xong Lab 34. Kế tiếp: Lab 35**

## Việc còn mở

- [ ] Người học làm thử Module 0, góp ý độ khó và thời lượng (SPEC §7 là ước lượng).
- [x] Remote: `https://github.com/LyQuocCuong/BeginMicroservices` (riêng tư), đã push `develop` ngày 2026-12-24.
- [ ] Thời lượng ghi trong README của Lab 04, 07, 08, 10, 12, 13, 14 dài hơn bảng SPEC §7 (cộng lại khoảng 7,5 giờ). Chỉnh SPEC sau khi có người làm thử.
- Sub-agent: **không dùng nữa** theo yêu cầu của người học ngày 2026-12-26. Coordinator làm một mình.
- [ ] Soạn Lab 35–39. Người học duyệt làm một mạch, không dừng chờ từng module (2026-12-24).

## Trạng thái lab

"Xong" = nội dung đã soạn và kiểm chứng. Trạng thái **học** nằm ở Jira, do người học tự chuyển.

| Lab | Tên | Jira | Soạn |
|---|---|---|---|
| 00 | Vì sao (không) microservices | TECH-214 | ✅ xong |
| 01 | Ranh giới service | TECH-215 | ✅ xong |
| 02 | Database per service | TECH-216 | ✅ xong |
| 03 | Nền tảng local (Aspire) | TECH-217 | ✅ xong |
| 04 | API contract, idempotency | TECH-218 | ✅ xong |
| 05 | gRPC nội bộ | TECH-219 | ✅ xong |
| 06 | Gateway & BFF | TECH-220 | ✅ xong |
| 07 | Resilience | TECH-221 | ✅ xong |
| 08 | Từ gọi API sang event | TECH-222 | ✅ xong |
| 09 | Kafka | TECH-223 | ✅ xong |
| 10 | Schema evolution | TECH-224 | ✅ xong |
| 11 | CDC outbox | TECH-225 | ✅ xong |
| 12 | CQRS read model | TECH-226 | ✅ xong |
| 13 | Cache phân tán | TECH-227 | ✅ xong |
| 14 | Flash sale | TECH-228 | ✅ xong |
| 15 | Temporal | TECH-229 | ✅ xong |
| 16 | Danh tính service | TECH-230 | ✅ xong |
| 17 | OpenFGA | TECH-231 | ✅ xong |
| 18 | Contract testing | TECH-232 | ✅ xong |
| 19 | Chiến lược test | TECH-233 | ✅ xong |
| 20 | Observability | TECH-234 | ✅ xong |
| 21 | SLO | TECH-235 | ✅ xong |
| 22 | Load & capacity | TECH-236 | ✅ xong |
| 23 | Chẩn đoán production | TECH-237 | ✅ xong |
| 24 | Container image | TECH-238 | ✅ xong |
| 25 | Kubernetes không downtime | TECH-239 | ✅ xong |
| 26 | GitOps | TECH-240 | ✅ xong |
| 27 | Chuỗi cung ứng | TECH-241 | ✅ xong |
| 28 | Config & secret | TECH-242 | ✅ xong |
| 29 | KEDA | TECH-243 | ✅ xong |
| 30 | Progressive delivery | TECH-244 | ✅ xong |
| 31 | Service mesh | TECH-245 | ✅ xong |
| 32 | Chaos | TECH-246 | ✅ xong |
| 33 | Disaster recovery | TECH-247 | ✅ xong |
| 34 | GraphQL Federation | TECH-248 | ✅ xong |
| 35 | Dapr | TECH-249 | — |
| 36 | Multi-tenant cells | TECH-250 | — |
| 37 | Multi-region | TECH-251 | — |
| 38 | AI agent | TECH-252 | — |
| 39 | Capstone | TECH-253 | — |

### Kết quả test Module 0 (chạy lại 2026-12-24)

| | `solution/` | `start/` (cố ý đỏ) |
|---|---|---|
| Lab 00 | 12/12 xanh | 8 đỏ, 4 xanh |
| Lab 01 | 13/13 xanh | 11 đỏ, 2 xanh |
| Lab 02 (cần Docker) | 20/20 xanh | 14 đỏ, 6 xanh |
| Lab 03 (1 test cần Docker) | 16/16 xanh | 15 đỏ, 1 xanh |
| `system/` | 16/16 xanh | |

### Kết quả test Module 1–2 (chạy lại độc lập 2026-12-25)

| | `solution/` | `start/` (cố ý đỏ) |
|---|---|---|
| Lab 04 | 43/43 xanh | 26 đỏ, 17 xanh |
| Lab 05 | 26/26 xanh | 13 đỏ, 13 xanh |
| Lab 06 | 26/26 xanh | 20 đỏ, 6 xanh |
| Lab 07 | 34/34 xanh | 22 đỏ, 12 xanh |
| Lab 08 | 41/41 xanh | 32 đỏ, 9 xanh |
| Lab 09 | 19/19 xanh | 12 đỏ, 7 xanh |
| Lab 10 | 31/31 xanh | 23 đỏ, 8 xanh |
| Lab 12 | 37/37 xanh | 18 đỏ, 19 xanh |
| `system/` sau Module 1 | 62/62 xanh (54 Platform, 8 AppHost, cần Docker) | |
| `system/` sau Module 2 | 125/125 xanh (81 Platform, 25 Component, 19 AppHost, cần Docker, khoảng 4 phút) | |
| `system/` sau Module 3 | 162/162 xanh (106 Platform, 34 Component, 22 AppHost, cần Docker, khoảng 4 phút) | |
| `system/` sau Module 4 | 204/204 xanh (134 Platform, 44 Component, 26 AppHost, cần Docker, khoảng 6 phút) | |
| `system/` sau Module 5 | 264/264 xanh (191 Platform, 47 Component, 26 AppHost, cần Docker, khoảng 6 phút); trên cluster: 14.208 đơn trong lúc thay pod, dọn node, đổi tài khoản, 0 đơn bị từ chối | |
| `system/` sau Module 6 | 272/272 xanh (194 Platform, 52 Component, 26 AppHost, cần Docker, khoảng 7 phút); trên cluster: thay pod và dọn node 0 đơn bị từ chối, giết một node 1–2% | |
| Lab 11 | 37/37 xanh | 32 đỏ, 5 xanh |
| Lab 14 | 33/33 xanh | 29 đỏ, 4 xanh |
| Lab 13 | 38/38 xanh | 30 đỏ, 8 xanh |
| Lab 15 | 37/37 xanh | 25 đỏ, 12 xanh |
| Lab 16 | 38/38 xanh | 27 đỏ, 11 xanh |
| Lab 17 | 66/66 xanh | 32 đỏ, 34 xanh |
| Lab 18 | 37/37 xanh | 25 đỏ, 12 xanh |
| Lab 19 | 42/42 xanh | 26 đỏ, 16 xanh |
| Lab 20 | 23/23 xanh | 15 đỏ, 8 xanh |
| Lab 21 | 37/37 xanh | 26 đỏ, 11 xanh |
| Lab 22 | 33/33 xanh | 29 đỏ, 4 xanh |
| Lab 23 | 16/16 xanh | 8 đỏ, 8 xanh |
| Lab 24 | 20/20 xanh (cần Docker, 33 giây khi cache ấm) | 15 đỏ, 5 xanh |
| Lab 25 | 13/13 xanh (không cần cluster); `lab.ps1 rollout` và `drain` mất 0 đơn | 13 đỏ |
| Lab 26 (cần Docker, `helm`) | 20/20 xanh; 9 đợt release/rollback trên cluster, 0/20.259 khách lỗi | 6 đỏ, 12 xanh |
| Lab 27 (không cần Docker; `actionlint` cho workflow) | 28/28 xanh; năm cách đưa image lạ vào cluster đều bị chặn | 19 đỏ, 9 xanh |
| Lab 28 (cần Docker) | 28/28 xanh; tài khoản database đổi mỗi 30 giây, 0/9.002 request lỗi | 18 đỏ, 10 xanh |
| Lab 29 (cần Docker) | 13/13 xanh; 400.000 đơn xả trong 257 giây với 12 pod, 0 đơn làm hai lần | 13 đỏ |
| Lab 30 (cần Docker) | 14/14 xanh; bản lỗi nghiệp vụ tự dừng ở 5% khách, cờ tắt trong 0,3 giây | 8 đỏ, 6 xanh |
| Lab 31 (test không cần Docker) | 26/26 xanh; trên cluster: 0 gói tin đọc được, 6/6 lời gọi sai bị từ chối | 16 đỏ, 10 xanh |
| Lab 32 (test không cần Docker) | 42/42 xanh; trên cluster: 5/6 thí nghiệm giữ được, cái thứ sáu là rủi ro chấp nhận | 18 đỏ, 24 xanh; 1/6 thí nghiệm giữ được |
| Lab 33 (cần Docker) | 18/18 xanh; trên cluster: 0 đơn sót sau khi khôi phục, khôi phục 1 triệu dòng trong 37–117 giây | 12 đỏ, 6 xanh; sót 1.073 đơn |
| Lab 34 (cần Docker) | 28/28 xanh; danh sách đơn 1 câu SQL ở Catalog, hai kiểu tấn công bị chặn, khách 100% | 19 đỏ, 9 xanh; 30 câu SQL, một query làm Ordering hết bộ nhớ |

## Quyết định đã chốt

- 2026-12-23: duyệt SPEC với toàn bộ mặc định ở §10 (40 lab, lát cắt + `system/`, kind local, Keycloak, Jira/Confluence, git `develop`).
- 2026-12-24: người học yêu cầu làm xong tất cả lab còn lại, dùng sub-agent cho nhanh. Vẫn commit, push và tạo trang Confluence theo từng module.
- ADR nằm trong `solution/docs/` của từng lab (ADR-001 → 004), không gom về `docs/adr/`.
- Mã ticket: `SF-4<NN>1` với NN là số lab: Lab 00 = `SF-4001`, Lab 01 = `SF-4011`, Lab 39 = `SF-4391`. Ticket phụ dùng số cuối 2–9.
- WolverineFx giữ 6.68.4, Marten không dùng bản 10: các bản mới kéo Npgsql 11, lệch EF Core 10.

## Khác với SPEC khi làm

- Lab 01: lịch sử commit là **dữ liệu mô phỏng** (README ghi rõ); công cụ chạy được trên repo thật bằng `--git`.
- Lab 02: tải đặt hàng sinh bằng lệnh `rehearse` (C#), không dùng k6; khoá chuyển phase là advisory lock (lý do và số đo trong ADR-003).
- Lab 03: ba service trong `system/` dùng chung user `postgres`, mỗi service một database. Từ Module 5 mỗi service có tài khoản riêng.
- Lab 04: cổng chặn breaking change dùng `oasdiff` (container), chưa chạy trong CI thật.
- Lab 06: Ordering, Catalog, Shipping là một project chạy thành 3 process; database của Ordering là giả lập. Test đếm RAM 3 gateway từng đỏ một lần, chưa rõ nguyên nhân.
- Lab 07: tài nguyên cạn là pool PostgreSQL (30), không phải thread; tải sinh bằng công cụ C# open-loop, không dùng k6.
- Lab 08: Payment cũng chuyển sang event (đơn bắt đầu ở `Pending`). 33 lỗi listener RabbitMQ gặp một lần khi bị dừng giữa chừng, không tái hiện được trong 4 lần chạy đủ.
- Lab 09: `acks=1` không mất event trong 3 lần đo; README giải thích vì sao vẫn không an toàn.
- Cổng hạ tầng từ Lab 04: `20000 + NN*100`. Container và volume đặt tên `sfNN-…`.
- Lab 10: dùng Apicurio 3.4.1 (SPEC ghi 3.3). File `ci/schema-check.yml` chưa chạy trên GitHub; lệnh bên trong đã thử đủ mã thoát 0, 1, 2.
- Lab 12: năm service giả lập trong một host; topic giữ event vô thời hạn vì dựng lại read model cần đủ event. Client Elasticsearch 9.6.2 chạy với server 9.5.8, chưa được hỗ trợ chính thức.
- `system/` Module 1: Idempotency-Key là cột unique trên dòng đơn (Lab 04 dùng bảng riêng); có thêm event `order.cancelled`; Payment retry bằng hàng đợi. Phần hạ tầng event nằm ở `ShopFlow.Messaging`.
- `system/`: một lần khởi động AppHost không service nào sẵn sàng sau 81 giây, chưa rõ nguyên nhân; 4 lần chạy đủ sau đó bình thường. (Rate limit của Gateway đọc forwarded header từ Module 5.)
- Lab 11: dùng Debezium 3.8.0.Final. Đo được: database nóng do thiếu partial index, không phải do polling; README nói rõ khi nào không cần CDC. Failover slot và exactly-once của Connect chỉ dựa vào tài liệu, chưa thử.
- Lab 14: tải bằng công cụ C# open model thay cho k6; thêm bản thứ năm (một câu `UPDATE` có điều kiện), là lựa chọn mặc định trong ADR-015. Chưa thử mất điện thật với AOF `everysec`; Redlock và failover chỉ bàn, không chạy.
- Lab 13: thiết lập đo đã được chỉnh (PostgreSQL 1 CPU, gấp đôi dữ liệu) để thấy sự cố; lần đo đầu với 2 CPU cache-aside không sập. README, ADR đều ghi rõ. Chưa thử `dotnet-counters monitor` (chỉ chạy `collect`).
- Lab 15: Temporal server 1.33.0 thật trên PostgreSQL trong compose (dev server chỉ dùng cho test); không dùng server tua thời gian vì nó tải file .exe. So với bản viết tay thay cho saga Wolverine: Temporal 122 dòng, viết tay 111, tức là không tiết kiệm code. Server cần 2 GB RAM: với 1 GB lệnh duyệt bị hết giờ chờ.
- `system/` Module 2: event vào Kafka đi từ outbox của Wolverine qua một handler dùng producer Confluent (không Debezium, không `WolverineFx.Kafka` vì nó ghi tin "ping" vào topic); event mang cả đơn, version cao nhất thắng (Lab 12 dùng delta); kiểm tra tương thích hợp đồng bằng test, không có registry. Chưa đo lại số liệu hai replica của Module 1.
- `system/` Fulfilment (Lab 15): Temporal chỉ giữ phần chờ người duyệt và thu tiền trả trước (30 %, hằng số tự chọn), không ôm giữ hàng hay giao hàng. Không có database riêng. Endpoint huỷ đơn nằm dưới `/internal` vì gateway chuyển mọi thứ dưới `/api/orders`. Deploy Payment và Fulfilment **trước** khi Ordering nhận đơn trả góp.
- `system/` chưa kiểm tra: hai bản Fulfilment, `ALTER TABLE` trên database Ordering đã có đơn, Temporal mất dữ liệu khi đơn đang chờ (đơn đứng ở `Pending`), trace đi qua Temporal.
- Consumer Kafka chỉ thử commit offset **một lần** rồi đi tiếp. Thử lại mãi mà không gọi `Consume()` thì consumer đã bị loại khỏi nhóm không bao giờ vào lại. Gặp ở `system/`, Lab 12 đã sửa theo (2026-12-26, không tái hiện riêng ở Lab 12).
- Lag của Kafka tính bằng `consumer.Committed()`, không dùng `ListConsumerGroupOffsetsAsync`: hàm này có thể làm cả process crash (Confluent.Kafka 2.16.0, gặp ở Lab 12). Lab 09, 10 và `system/` đã đổi (2026-12-26).
- Lab 16: Keycloak 26.8.4 qua Docker Compose (cổng 21600), không phải Aspire như SPEC cũ. Đổi khoá ký hai lần liền thì service từ chối token hợp lệ 303 giây (đo một lần). Keycloak chết lúc service khởi động: 401 chứ không phải 503, lab chỉ mô tả, chưa sửa. Ghim thêm Microsoft.Bcl.Cryptography 10.0.16 vì bản đi kèm JwtBearer có lỗ hổng. start/ có 1 cảnh báo CS9113, hết khi xong TODO 5.
- Lab 17: OpenFGA 1.23.1, SDK .NET 0.10.5 (bản cũ hơn có lỗi lộ token GHSA-q6gq-jv82-w5xf). Đơn không lưu trong OpenFGA mà gửi kèm câu hỏi; danh sách lọc theo kho và đại lý. Danh tính trong lab là header, không kiểm tra.
- Lab 18: PactNet 5.1.0 (MIT), Pact Broker 2.125.0, CLI pact 1.0.1. Không có Kafka: message pact chỉ nói về nội dung. Đã tắt thống kê ẩn danh bằng PACT_DO_NOT_TRACK.
- Lab 19: đo thật: bộ E2E cũ xanh 5/20 lần, component test 20/20. `start/` có 26 hoặc 27 test đỏ tuỳ thứ tự chạy (một test cố ý flaky cho tới TODO 2). Bộ cũ nằm ở `old/`, cố ý không có trong file solution. Polly lấy `TimeProvider` từ DI, nên đồng hồ giả làm retry treo.
- Lab 20: lát cắt riêng 3 service (Ordering, Inventory, Payment) và Docker Compose, **không** phải manifest phủ lên `system/` như SPEC §6 dự định, vì lab sửa code (outbox, Kafka header, metric). Ghép vào `system/` cuối Module 4. Collector 0.167.0, Tempo 3.1.2, Loki 3.7.11, Prometheus 3.17.0, Grafana 13.4.1. `batch` processor bị khai tử nên gom lô ở exporter. Tempo 3 mặc định bỏ qua 30 giây mới nhất khi tìm kiếm (`query_end_cutoff`), lab đặt 5 giây.
- Lab 21: một service Ordering, đẩy metric thẳng vào Prometheus 3.17.0 qua OTLP, Alertmanager 0.35.1. Luật được đánh giá bằng **backtest** trên 30 ngày số liệu dựng sẵn (`promtool` backfill, rồi `query_range`), không đợi thời gian thật. File luật sinh từ C# (`RuleWriter`), không dùng Sloth. Lab 30 (canary) sẽ dùng lại hai SLO này. Khi ghép vào `system/`: xem lại việc đo SLI ở Gateway.
- Lab 22: lát cắt riêng (một shop chạy N replica nửa CPU, PostgreSQL 1 CPU, k6 2.4.0), **không** tìm nút thắt trên `system/` như SPEC dự định: gần chục service tranh nhau CPU của một laptop thì con số không nói lên gì. k6 gọi thẳng các replica qua DNS, không có load balancer. Chi phí trang là việc giả (PBKDF2), ngân hàng là chờ 0,3 giây. Chưa có job dọn đơn `pending`. Khi ghép vào `system/`: kiểm tra xem Ordering và Payment có gọi ra ngoài trong lúc mở transaction không.
- Lab 23: bốn bản phát hành của **một** shop, chọn bằng biến `RELEASE`, chạy như process trên máy (không container) để công cụ `dotnet-*` gắn vào dễ dàng; giới hạn 2 CPU và heap 200 MB đặt bằng biến `DOTNET_*`. Đáp án nằm trong `<details>`, tên test không lộ nguyên nhân. Continuous profiling (Pyroscope) **chỉ giới thiệu, chưa chạy thử**: agent .NET phải tải file native riêng; thay vào đó lab chạy thật `dotnet-monitor` với collection rules. Khi ghép vào `system/`: thêm meter `System.Runtime` và `Npgsql` vào OpenTelemetry, cùng alert cho thread pool và connection pool.
- `system/` Module 3: Keycloak trong AppHost (cổng 5507), audience = tên service, endpoint đóng theo mặc định, mã khách và người duyệt lấy từ token. Hai lời gọi dùng token exchange (Bff → Ordering, OrderHistory), còn lại client credentials. Gateway không kiểm tra token. **Không** đưa OpenFGA và Pact vào, lý do trong `system/README.md`. Khác Lab 16: service bật lên khi Keycloak chết trả 503, không phải 401.
- `system/` đổi API: bỏ `customerId` trong body đặt đơn, `/web/customers/{id}/orders` thành `/web/my/orders`, bỏ `by` khi duyệt trả góp, duyệt qua `/api/instalments/{id}/decision` ở gateway.
- `system/` lỗi có sẵn, tìm ra và sửa ở Module 3: body không đọc được trả 500 thay vì 400 (chỉ ở môi trường Development); body đứt giữa chừng không được retry và không có giới hạn thời gian.
- `system/` test Kafka đỏ một lần (đơn không vào lịch sử sau 120 giây, 2026-12-27). Tái hiện bằng cách đóng băng Kafka khoảng một phút nhiều lần, thấy hai nguyên nhân và đã sửa: proxy cổng của Aspire treo (nay `isProxied: false`), và lần chờ gửi lại dài nhất là 30 giây cộng jitter (nay 10 giây). Lần đỏ đầu tiên không có log chi tiết, nên việc nó do proxy là **suy ra**, chưa chứng minh.
- `system/` Module 4: sáu container quan sát trong AppHost, tắt được bằng `Observability=false`. Lời hứa checkout đo ở **Gateway** (Lab 21 đo ở Ordering), lời hứa xác nhận đo ở Ordering. Luật viết tay, chung cho mọi SLO theo nhãn `slo`, không sinh từ C#. Từ Lab 22 chỉ lấy cách tính pool (25 mỗi pool) và luật "không gọi ra ngoài trong transaction"; từ Lab 23 lấy các ticket nguyên nhân và runbook. Không đưa k6, `dotnet-monitor`, Pyroscope vào.
- Lab 24: `src/` là "repo riêng của team Catalog" với `Directory.*.props` riêng, để build context không phải là cả repo. Test gọi thẳng `docker` CLI (Testcontainers không truyền được build secret) và kiểm **image thật**. Không có test đếm CVE.
- Lab 24, chuẩn cho `system/` cuối Module 5: publish bằng SDK (`-t:PublishContainer`, `ContainerFamily=noble-chiseled-extra`). Đã thử cả 9 service: publish được, 219 MB cho cả chín trên một node. Đã chạy thật ở Module 5, kể cả client Kafka và Temporal.
- Lab 25: chạy **một** service Ordering, không phải cả `system/` như SPEC cũ; đưa `system/` lên cluster để cuối Module 5. Cluster kind riêng tên `sf25`, kubeconfig riêng `labs/25-…/.kubeconfig` (git bỏ qua), `kind` nằm ở `.tools/` (tải bằng `scripts/get-kind.ps1`, có kiểm checksum). Lab 26 trở đi có thể dùng lại cluster và `lab.ps1` này.
- Lab 25: cổng API của kind phải ghim ở cổng thấp (22501). Cổng ngẫu nhiên hỏng sau khi khởi động lại vì Windows giữ chỗ dải cổng động. Đã xoá và tạo lại cluster từ đầu với cổng này (2026-12-27, 76 giây khi image có sẵn), rồi dừng và bật lại: dùng tiếp được.
- Script PowerShell 5.1: `2>$null` trên lệnh ngoài cộng `ErrorActionPreference = Stop` làm script chết khi lệnh in ra stderr, dù lệnh thành công. `lab.ps1 up` từng hỏng vì vậy trên máy chưa có cluster nào. Script mới phải thử từ trạng thái trống.
- Lab 25: Envoy vào panic mode khi dưới 50% pod khoẻ và gửi khách tới pod chưa sẵn sàng. `minReadySeconds` không được ngắn hơn `preStop`. Pod hết RAM hiện lý do `Error`/137 chứ không phải `OOMKilled` trên kind, nguyên nhân chưa kiểm chứng.
- Lab 26: cluster kind riêng `sf26` (1 node, API ở 22600), Argo CD 3.6.7 cài từ `install.yaml` ghim phiên bản, Git server là `git daemon` trong cluster (dùng luôn image Argo CD). Repo deploy là bản clone `labs/26-gitops/.deploy-repo/` (git bỏ qua). Không cần `argocd` CLI.
- Lab 26: đổi cột `phone` → `contact` đi theo expand (2.0), migrate (3.0), contract (4.0). Không viết migration "down". Mật khẩu database do `lab.ps1` tạo, chờ Lab 28.
- Lab 26: self-heal không thấy biến môi trường, label hay ConfigMap thêm bằng tay; và chờ lâu dần giữa các lần kéo về (2 giây, nhân 3, tối đa 300).
- Lab 27: cluster kind riêng `sf27` (API 22700), registry `sf27-registry` (22701), Kyverno 1.20.0 (chart 3.10.0), Cosign 3.1.7 và Trivy 0.77.0 chạy bằng image ghim digest. `lab.ps1` đóng vai pipeline trên máy; `.github/workflows/release.yaml` làm cùng các bước nhưng **chưa chạy thật trên GitHub**, chỉ kiểm bằng `actionlint` và test. Monorepo, khoá ký và kết quả nằm trong `.lab/` (git bỏ qua).
- Lab 27: ký bằng khoá, không ghi log công khai, vì keyless đưa tên repo riêng tư lên Rekor (ADR-028). Mức SLSA thật là Build L1.
- Lab 27: tắt êm Kyverno (scale 0) thì nó tự gỡ webhook và cluster nhận mọi image, dù `failurePolicy: Fail`. Mất liên lạc thì ngược lại: chặn hết.
- Lab 28: cluster kind riêng `sf28` (API 22800), OpenBao 2.7.4 (chart 0.30.9, một bản, không TLS), External Secrets 3.0.0, PostgreSQL 18.6. Khoá mở OpenBao nằm trong `.lab/` (git bỏ qua). Kubelet chỉnh `syncFrequency: 10s` cho lab nhanh hơn.
- Lab 28: tài khoản database động, TTL 2 phút, làm mới 30 giây; app đổi cả connection pool khi đang chạy (`RotatingDatabase`). Chuẩn cho `system/` cuối Module 5, nơi các service còn dùng chung user `postgres` (Lab 03).
- Lab 28: `VALID UNTIL` chỉ được PostgreSQL hỏi lúc mở kết nối, nên OpenBao hỏng thì lỗi bị giấu tới khi pool cần kết nối mới. OpenBao mở lại thì External Secrets thử lại thưa dần (139 giây mới xong), phải thúc bằng annotation `force-sync`.
- Lab 29: cluster kind riêng `sf29` (API 22900), KEDA 2.21.2, metrics-server 0.9.0 (chart 3.14.0), Kafka 4.4.0 một broker, PostgreSQL giới hạn 2 CPU và 100 kết nối. `lab.ps1 crowd` tạm đổi sang 60 partition và 50 pod rồi trả lại.
- Lab 29: consumer co giãn theo lag trong một ngân sách kết nối (số pod × pool ≤ nửa `max_connections`), ADR-030. Đo thật: 50 pod **không nhanh hơn** 12 pod (258 và 257 giây) mà làm service khác mất kết nối; chỉ với consumer cũ thì mới chậm hơn hẳn.
- Lab 29: HPA bỏ qua CPU của pod chưa `Ready`, nên pod quá tải làm HPA mù. API phải từ chối sớm (rate limiter) và probe phải kiên nhẫn.
- Lab 30: cluster kind riêng `sf30` (API 23000, shop 5400, Prometheus 5401, dashboard Argo Rollouts 5402). Argo Rollouts 1.11.0 (chart 2.44.2), plugin Gateway API 0.18.0 nạp bằng init container, Envoy Gateway 1.10.1, flagd 0.20.0, OpenFeature 2.14.2, `OpenFeature.Providers.Flagd` 0.8.3.
- Lab 30: "bản phát hành" là cấu hình (`Release__*`), không phải image mới, nên không phải build. Phép chấm so bản mới với bản cũ cùng phút, đủ 300 lượt mới trả lời, không thì `Inconclusive` (ADR-031).
- Lab 30: cờ đọc bằng CRD `FeatureFlag` rút gọn (tự viết trong `flagd.yaml`) và resolver IN_PROCESS: đổi cờ tới mọi pod trong 0,3 giây, flagd chết thì pod đang chạy vẫn giữ luật cũ.
- Lab 31: lát cắt riêng (Ordering, Payment, PostgreSQL, Reports bằng Python, một pod ngoài mesh) trên cluster kind `sf31` (API 23100, shop 5410), **không** phủ lên `system/` như SPEC dự định. Istio 1.32.2 ambient, Gateway API 1.6.1.
- Lab 31: cluster chỉ **một node**. Istio tốn inotify hơn các lab khác; hai hoặc ba node cùng `rancher-desktop` thì chạm trần 128 và ztunnel khởi động lại liên tục.
- Lab 31: mã hoá, danh tính, ai gọi ai do mesh lo; retry và timeout ở lại trong code (ADR-032). Tìm ra khi làm: vào mesh làm đứt kết nối database mà PostgreSQL không biết (bật keepalive); phát hành lúc istiod chết thì pod mới vẫn `Ready` mà không có mạng, cửa hàng sập hẳn. Chưa rõ: một lần 1.517 đơn hỏng hết ngay sau khi rút khỏi mesh, không tái hiện được.
- Lab 31: luật DENY chỉ có `paths` đặt ở ztunnel chặn **mọi** lời gọi (1.32.2, đo thật), ngược với trang tài liệu "Layer 4 security policy" nói là bị bỏ qua.
- Laptop của người học có lúc tự hạ xung nhịp còn 23% (2027-01-01, đang cắm điện, máy rảnh, Windows không báo giới hạn nào). Số đo lúc đó không dùng được; `lab.ps1 measure` của Lab 31 tự đánh dấu.
- Lab 32: lát cắt riêng (Checkout, Payment, Redis, hai PostgreSQL) trên cluster kind một node `sf32` (API 23200, shop 5420). Chaos Mesh 2.8.11, chỉ được chạm vào namespace có annotation. Trình chạy thí nghiệm là console C# `ShopFlow.GameDay`, không dùng Workflow của Chaos Mesh.
- Lab 32: ghi đơn `pending` trước, trừ tiền sau; đĩa của `orders-db` đầy là rủi ro chấp nhận (ADR-033).
- Lab 32: luật mất gói `direction: to` nhắm một Service thì không trúng gói nào mà Chaos Mesh vẫn báo `AllInjected` (2.8.11, đo bằng bộ đếm của kernel). Dùng `both`, và kiểm bằng `lab.ps1 look`.
- Lab 33: cluster kind một node `sf33` (API 23300, Ordering 5440, Inventory 5441, Payment 5442). CloudNativePG 1.31.0 (chart 0.30.0), plugin Barman Cloud 0.16.0 (chart 0.9.0), cert-manager 1.22.0. Backup có sẵn trong CloudNativePG bị gỡ từ 1.32, nên dùng plugin.
- Lab 33: kho S3 là Versity S3 Gateway 1.12.0 (Apache 2.0, mỗi bucket là một thư mục). MinIO đã archive trên GitHub, không dùng.
- Lab 33: vị trí đọc Kafka nằm trong database của Inventory, thiếu event thì dừng (ADR-034). Diễn tập và đối soát là lệnh gõ tay, chưa có lịch chạy.
- Lab 33: bật backup cho database đang chạy thì bản backup `immediate` đầu tiên hỏng (`requested plugin is not available`), vì plugin chưa vào pod; `lab.ps1` tự làm lại.
- Lab 34: HotChocolate và Fusion 16.8.3 (MIT). IDE Nitro đi kèm là phần mềm đóng, miễn phí; lab tắt nó đi. Ghép schema bằng CLI `chillicream.nitro.commandline`, không dùng dịch vụ Nitro trên cloud.
- Lab 34: client của ta chỉ chạy query đã đăng ký, đối tác có khoá được viết query trong giới hạn (ADR-035). Graph chỉ đọc; chưa ghép vào `system/`, quyết định lúc đóng Module 7.
- Lab 34: gateway cần `UsePersistedOperationPipeline()`, ngược với trang "First-Party API" của Fusion (đo thật, kho query tự viết). `MaxExpandedNodes` của planner mặc định không giới hạn: 14 field rẻ làm khách chờ 3,4 giây ở p95. Lab đặt 1.000.
- Lab 34: mỗi process bị giới hạn 512 MB heap và 2 CPU (`lab.ps1 up`), để laptop 23 GB không che mất vấn đề.
- Cluster kind của các lab tự bật lại khi Docker khởi động. Dừng chúng trước khi `up` lab khác (guard trong `lab.ps1` có báo).
- Mã ticket của Lab 23, 24 là `SF-4230`, `SF-4240`, lệch quy ước số cuối 1. Từ Lab 25 theo lại quy ước.
- Trivy: từng bị cài mã độc (0.69.4–0.69.6, 03/2026). Lab ghim 0.77.0 theo digest, quét không mạng, không Docker socket.
- `system/` lỗi có sẵn, tìm ra và sửa ở Module 4: đổi giá trả 500 khi circuit breaker của Redis đang mở (Lab 13 không bị); tổng các pool vượt `max_connections`; client Kafka mất 2 giây mỗi lần nối vì `localhost` ra `::1` trước (nay dùng `127.0.0.1`).
- `system/` một phiên chạy bị chậm gấp ba (p50 khoảng 100 ms, mọi truy vấn PostgreSQL 9 ms, 2026-12-27), không lặp lại sau đó, chưa rõ nguyên nhân. Xem Số đo trong `system/README.md`.
- `system/` Module 5: cluster kind riêng `sf55` (3 node, `system/shop.ps1`, kubeconfig `system/.kubeconfig`), chart Helm một template cho chín service, phần nền là manifest thường. Aspire vẫn là cách chạy khi viết code. **Không** đưa Argo CD, ký image, OpenBao, KEDA vào; lý do và lúc nào đổi ý trong `system/README.md`.
- `system/` Module 5: mỗi service hai tài khoản database `_a`/`_b` thay vì tài khoản động của Lab 28, vì Wolverine giữ một data source suốt đời process. `shop.ps1 rotate` đổi qua lại bằng một lần thay pod.
- `system/` lỗi có sẵn, tìm ra và sửa ở Module 5: nhiều pod cùng tạo bảng thì đụng nhau (23505); pod mới báo ready khi chưa kịp làm nóng nên vài khách đầu nhận 503/504; mỗi lần thay pod Catalog có một lời gọi gRPC lỗi `Incomplete message` (dựng lại riêng được: 5 trong 119 lần tắt êm).
- Từ Windows gọi vào cluster bằng `127.0.0.1`, không dùng `localhost` (chậm thêm 2 giây mỗi kết nối).
- `system/` Module 6: lấy ba thứ vào: dọn đơn bỏ dở (`checkouts` trong Ordering), backup + PITR + đối soát cho PostgreSQL bằng công cụ có sẵn, thí nghiệm giết node (`shop.ps1 crash`). **Không** lấy mesh, canary, feature flag, Chaos Mesh, CloudNativePG; lý do và lúc nào đổi ý trong `system/README.md`.
- `system/` Module 6, lỗi có sẵn tìm ra và sửa: hai Envoy nằm cùng node sau một lần `drain`, nên giết node đó là mất 2.161 trên 2.264 đơn. Nay cấm nằm chung, và `drain`/`crash` tự dàn lại pod.
- Máy này: distro WSL `Ubuntu` của người học chạy thì cluster 3 node thiếu inotify lúc khởi động. `shop.ps1` tự vòng qua (`Restore-Network`); không tắt `Ubuntu`, không đổi sysctl.
- `system/` chưa kiểm tra: mất node của phần nền (một bản mỗi thứ), backup trên ổ đĩa khác, cluster có CNI thi hành NetworkPolicy.
- `system/` Module 6, chưa rõ nguyên nhân: p95 lúc thay pod và dọn node cao hơn Module 5 (64–349 ms so với 20–50 ms), dù không mất đơn nào; lúc yên thì như cũ.
- `system/` Module 4 chưa kiểm tra: deploy cuốn chiếu bản cũ và mới của Ordering cạnh nhau (đơn do bản cũ chốt không có `settled_at`), alert đi tới điện thoại thật, chạy đủ 30 ngày.
- YamlDotNet ghim 18.1.2 trong `Directory.Packages.props` vì Aspire 17.0.2 kéo bản có lỗ hổng GHSA-r5w3-c3gf-w53h. Bỏ ghim khi Aspire nâng.

## Chưa kiểm chứng

- Chưa mở Aspire dashboard để xem tận mắt các bước 🔭 của Lab 03 (test toàn hệ thống đã phủ việc đặt đơn và dừng Inventory).
- Chưa có người học làm thử: số giờ mỗi lab là ước lượng.

## Phiên bản đã pin

Nguồn đúng là `Directory.Packages.props` và `global.json`. Chính: .NET SDK 10.0.100 (rollForward latestFeature), Aspire 17.0.2, Npgsql 10.0.3,
xUnit v3 4.0.4, Testcontainers 4.17.0, OpenTelemetry 1.22.0, image `postgres:17-alpine`, `grafana/k6:2.4.0`.

## Cổng đang dùng

| Lab | Cổng |
|---|---|
| 00 | 5100–5103 |
| 01 | 5110 |
| 02 | 5120–5129, PostgreSQL 5434 |
| 03 | 5130–5139 |
| `system/` | dashboard 5135; Gateway 5500, BFF 5501, Payment 5502, Notification 5503, Catalog gRPC 5504, OrderHistory 5505, Fulfilment 5506, Keycloak 5507, Grafana 5508, Prometheus 5509, Alertmanager 5510 |
| `system/` trên cluster `sf55` | cửa hàng 5520, đăng nhập 5521, Grafana 5522, Prometheus 5523, Alertmanager 5524, API của cluster 5529 |
| NN ≥ 04 | service `5100+NN*10` … `+9`, hạ tầng `20000+NN*100` … `+99` |

## Atlassian

- cloudId `92c1001b-bcfa-49c1-ba09-80f0d1ce60ac`, project `TECH`, space `TECH` (id `6750210`).
- Epic **TECH-213**; story Lab NN = **TECH-(214 + NN)**, từ TECH-214 đến TECH-253.
- Confluence, trang cha **Microservices Labs**: id `224493574`. Trang con:

| Module | Trang | ID |
|---|---|---|
| 0 | Microservices Module 0 – Foundations & Decomposition | `224493594` |
| 1 | Microservices Module 1 – Communication | `224428037` |
| 2 | Microservices Module 2 – Distributed Data | `224493640` |
| 3 | Microservices Module 3 – Security & Testing | `224428145` |
| 4 | Microservices Module 4 – Observability & Performance | `224591897` |
| 5 | Microservices Module 5 – Kubernetes & Delivery | `224854019` |
| 6 | Microservices Module 6 – Advanced Operations | `224886906` |
