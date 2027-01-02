# SPEC — Bộ labs Microservices với C# / .NET 10

> **Trạng thái: ĐÃ DUYỆT 2026-12-23**, theo các mặc định ở §10. Tiến độ và ID Jira/Confluence: [`PROGRESS.md`](PROGRESS.md).
> Đọc nhanh: §6 (quy ước), bảng §7 (40 lab), rồi phần của lab đang làm ở §8.

---

## 1. Mục tiêu

- Từ web developer C# → thiết kế, xây, vận hành được hệ microservices, **làm thực tế và đi phỏng vấn**.
- Biết cả **khi nào không nên** dùng microservices, và cái giá của từng pattern.
- Trọng tâm nâng cao: dữ liệu phân tán, chịu lỗi, observability, Kubernetes, progressive delivery, multi-region.
- Kết hợp công nghệ phổ biến: Kafka, Redis, gRPC, YARP, Keycloak, Temporal, OpenTelemetry + Grafana, Kubernetes, Argo CD,
  KEDA, Istio.
- Mỗi lab giải **một ticket thực tế**, có **Break & Fix**, **số đo trước/sau**, góc phỏng vấn, quiz 30 câu.

## 2. Không dạy lại những gì đã có

Bốn project cũ đã phủ nhiều phần của microservices. Bộ này **dùng lại kết quả**, mỗi lab ghi rõ lab cũ cần ôn:

| Đã học ở | Nội dung | Ở đây làm gì tiếp |
|---|---|---|
| BeginDDD 03, 04, 27, 35 | Bounded context, context map, modular monolith, tách Inventory + Aspire | Tách nhiều service, tách database đang chạy, đo coupling (Lab 01–02) |
| BeginDDD 28, 31 · BeginRabbitMQ 17, 23 | Outbox/inbox, saga tự viết và Wolverine | Outbox bằng **CDC Debezium** (11), workflow bền bằng **Temporal** (15) |
| BeginDDD 34 | Strangler Fig | Chỉ nhắc lại ở Lab 02 |
| BeginRabbitMQ (cả bộ) | Queue, retry/DLQ, quorum, cluster | **Kafka** và khi nào chọn cái nào (09); RabbitMQ chỉ được dùng, không dạy lại |
| AzureEntra 04–15, 20–21 | JWT, scope/role, OBO, BFF, OIDC trong CI | Danh tính **giữa các service**, Keycloak tự host, OpenFGA (16–17) |
| BeginElasticSearch | Log, search, relevance | Elasticsearch làm read model (12); log/trace của bộ này dùng Grafana stack |

## 3. Bối cảnh: ShopFlow sau khi lớn lên

Tiếp nối công ty **ShopFlow**. Modular monolith không còn theo kịp 6 team và các đợt sale:

> Deploy chung kẹt nhau → tách service → gọi nhau chậm, sập dây chuyền → dữ liệu lệch → audit bảo mật → không biết lỗi ở đâu
> → lên Kubernetes → release hằng ngày không downtime → nhiều thị trường, nhiều vùng → Black Friday.

**Hệ thống đích** (lớn dần theo module):

| Service | Kiểu | Dữ liệu | Xuất hiện |
|---|---|---|---|
| `Gateway` / `Web.Bff` | YARP | — | Lab 06 |
| `Catalog` | REST + gRPC | PostgreSQL, Redis cache | 02 |
| `Ordering` | REST, event | PostgreSQL + outbox | 02 |
| `Inventory` | gRPC, event | PostgreSQL + Redis (flash sale) | 02 |
| `Payment` | Worker + cổng giả lập | PostgreSQL | 07 |
| `Notification` | Consumer | — | 08 |
| `OrderHistory` | Read model | MongoDB / Elasticsearch | 12 |
| `Fulfilment` | Temporal worker | Temporal | 15 |
| `Assistant` | AI agent + MCP | — | 38 |

Domain cố tình đơn giản; độ khó nằm ở phần phân tán. Nhân vật giữ như BeginDDD: Linh (PO), Tuấn (Tech Lead), chị Hoa (kho),
anh Nam (kế toán), Mai (Marketing); thêm **Khoa (SRE)** và **Vy (Security)**.

## 4. Tech stack

Phiên bản xem ngày 2026-12-23 trên NuGet / GitHub Releases / registry. Pin chính thức lúc làm lab, ghi vào `docs/PROGRESS.md`.

| Phần | Lựa chọn | Ghi chú |
|---|---|---|
| Runtime | **.NET 10 LTS**, `global.json` | Máy có SDK 10.0.400 và 11.0.101 |
| Chạy local | **Aspire 17.0.2** | Đã dùng ở BeginDDD Lab 35 |
| Gateway | **YARP 2.3.0** (MIT) | |
| Đồng bộ | REST + OpenAPI, **gRPC** 2.85 | |
| Resilience | `Microsoft.Extensions.Http.Resilience` (Polly) | Dùng dòng 10.x cho .NET 10 |
| Messaging | **Kafka 4.4** (KRaft) + `Confluent.Kafka` 2.16; **RabbitMQ 4.4** + **WolverineFx 6.68.4** (MIT) | Wolverine 7 kéo Npgsql 11, lệch EF Core 10 (phát hiện ở BeginDDD). Không dùng MassTransit 9 (license thương mại) |
| Schema registry | **Apicurio 3.4** (Apache-2.0) | Có API tương thích Confluent; kiểm lại với client .NET ở Lab 10 |
| CDC | **Debezium 3.x** | Lấy image từ `quay.io`; Docker Hub đã dừng ở 3.0 |
| Dữ liệu | **PostgreSQL**, **Redis 8**, MongoDB, Elasticsearch | |
| Workflow | **Temporal** (`Temporalio` 1.23, MIT) | |
| Danh tính | **Keycloak 26.8**, **OpenFGA 1.23** | |
| Observability | **OpenTelemetry** → Collector → **Prometheus, Loki, Tempo, Grafana**, Pyroscope | |
| Test | xUnit v3, Shouldly, Testcontainers 4.17, **PactNet 5.1**, **k6 2.x** | |
| Kubernetes | **kind** (nhiều node), Helm 4, **Argo CD 3.6**, **Argo Rollouts**, **KEDA 2.21** | Bản Kubernetes của kind phải lệch kubectl 1.36 tối đa 1 minor |
| Vào cluster | **Gateway API + Envoy Gateway** | [Ingress NGINX đã ngừng từ 03/2026](https://kubernetes.io/blog/2025/11/11/ingress-nginx-retirement/), repo đã archive → không dùng |
| Mesh, chaos | **Istio 1.32** (ambient), **Chaos Mesh 2.8** | |
| Secret, chính sách | **OpenBao 2.7**, External Secrets, Kyverno | OpenBao là nhánh mã nguồn mở của Vault |

**Chi phí:** toàn bộ lab bắt buộc chạy local, không cần tài khoản cloud. Riêng Lab 38 cần một model (API trả phí hoặc model local).

## 5. Môi trường (kiểm tra 2026-12-23)

- Có sẵn: Docker 29.9 (Rancher Desktop, 32 CPU, **~23 GB RAM** cho Docker), kubectl 1.36, Helm 4.3, Node 24, Azure CLI. Máy 47 GB RAM.
- Cài thêm khi tới lab: `kind`, `k6`, `argocd`, `istioctl`. Lab 00 có `scripts/check-env.ps1`.
- Không bật mọi thứ cùng lúc: chia **profile** (`core`, `kafka`, `obs`, `mesh`…), mỗi lab ghi RAM đo thật. Mục tiêu ≤ 16 GB.
- Cluster lab là cụm kind riêng tên `shopflow`; **không đụng** context `rancher-desktop` có sẵn.

## 6. Cấu trúc repo và quy ước

```
BeginMicroservices/
├─ CLAUDE.md · README.md · global.json · Directory.Packages.props
├─ docs/     SPEC · PROGRESS · resources · glossary · interview-bank · troubleshooting · adr/
├─ shared/   ServiceDefaults, contracts, công cụ test dùng chung
├─ system/   ShopFlow hoàn chỉnh, lớn dần (chốt lại cuối mỗi module)
├─ scripts/  check-env, build-all, load test, tạo/xoá cluster
└─ labs/NN-slug/  README.md · QUIZ.md · start/ · solution/
```

**Khác các project cũ:** một hệ 8 service mà copy đủ vào 80 thư mục `start/` + `solution/` thì rất khó sửa. Vì vậy:

- Mỗi lab chỉ chứa **lát cắt cần thiết** (thường 1–3 service), chạy độc lập.
- Cuối mỗi module, phần đã học được ghép vào `system/`.
- Từ Module 4, lab hạ tầng chạy trên `system/`; `start/` và `solution/` chỉ chứa manifest, dashboard, script.

**Giữ nguyên từ các project cũ:**

- Tài liệu tiếng Việt; code, comment và QUIZ tiếng Anh. `solution/` build + test xanh; `start/` build được, có `TODO Lab NN` và test đỏ.
- README: 🎫 Ticket → 🔍 Vì sao → 🛠️ Giải quyết → ⚖️ So sánh phương án → 💥 Break & Fix → 🔭 Quan sát → ✅ Kiểm chứng →
  🎤 Góc phỏng vấn (có mẫu STAR) → 📚 Đọc thêm → 🧯 Lỗi thường gặp → 🧠 Quiz.
- QUIZ 30 câu tiếng Anh: 18 câu của lab + 12 câu từ link đã đọc thật; đạt ≥ 25/30.
- Jira/Confluence tiếng Anh; Claude không chuyển trạng thái story. Làm từng module, dừng cho duyệt.

**Mới ở bộ này:**

- ⚖️ **bắt buộc ở mọi lab**, luôn có dòng "khi nào không cần".
- 📏 **Số đo**: Break & Fix phải có số trước/sau đo thật (latency, error rate, lag, số đơn sai).
- 📝 **ADR** nửa trang cho mỗi lab có quyết định kiến trúc.

## 7. Danh sách 40 labs

⭐ = lộ trình lõi (27 lab) · 🔹 = mở rộng · 🔥 = challenge. Giờ là **ước lượng thời gian tự học**, chỉnh lại sau Module 0.

| Lab | Tên | Công nghệ chính | Loại | Giờ |
|---|---|---|---|---|
| | **Module 0 — Nền tảng & phân rã** | | | |
| 00 | Vì sao (không) microservices | k6, monolith | ⭐ | 2 |
| 01 | Tìm ranh giới service | DDD, phân tích coupling | ⭐ | 2 |
| 02 | Database per service, tách không downtime | PostgreSQL, expand/contract | ⭐ | 3 |
| 03 | Nền tảng local cho mọi team | Aspire, ServiceDefaults | ⭐ | 2 |
| | **Module 1 — Giao tiếp** | | | |
| 04 | API contract, versioning, idempotency | OpenAPI, Asp.Versioning | ⭐ | 2.5 |
| 05 | gRPC nội bộ | gRPC, Protobuf | ⭐ | 2.5 |
| 06 | API Gateway & BFF | YARP, rate limiting | ⭐ | 2.5 |
| 07 | Chặn sập dây chuyền | Polly | ⭐ | 3 |
| 08 | Từ gọi API sang event | RabbitMQ, Wolverine, AsyncAPI | ⭐ | 2.5 |
| | **Module 2 — Dữ liệu phân tán** | | | |
| 09 | Kafka làm xương sống event | Kafka | ⭐ | 3 |
| 10 | Đổi schema không vỡ consumer | Avro/Protobuf, Apicurio | ⭐ | 2.5 |
| 11 | Outbox bằng CDC | Debezium, Kafka Connect | ⭐ | 3 |
| 12 | CQRS read model xuyên service | MongoDB, Elasticsearch | ⭐ | 3 |
| 13 | Cache phân tán | Redis, HybridCache | ⭐ | 2.5 |
| 14 | Flash sale: 100 hàng, 10.000 người | Redis Lua, fencing token | 🔥 | 3 |
| 15 | Workflow bền nhiều ngày | Temporal | ⭐ | 3 |
| | **Module 3 — Bảo mật & kiểm thử** | | | |
| 16 | Danh tính giữa các service | Keycloak, token exchange | ⭐ | 3 |
| 17 | Phân quyền theo quan hệ | OpenFGA | 🔹 | 2.5 |
| 18 | Contract testing | Pact | ⭐ | 2.5 |
| 19 | Chiến lược test cho hệ phân tán | Testcontainers, Aspire.Testing | ⭐ | 2.5 |
| | **Module 4 — Observability & hiệu năng** | | | |
| 20 | Một trace xuyên 3 service, outbox và Kafka | OTel, Tempo, Loki, Prometheus | ⭐ | 4 |
| 21 | SLO & cảnh báo burn rate | Prometheus, Alertmanager, Grafana | ⭐ | 3 |
| 22 | Load test & capacity | k6 | ⭐ | 3 |
| 23 | Điều tra p99 chậm, memory leak | dotnet-counters/stack/dump/trace, dotnet-monitor | 🔥 | 4 |
| | **Module 5 — Kubernetes & delivery** | | | |
| 24 | Container image chuẩn production | Docker, chiseled, Trivy | ⭐ | 3 |
| 25 | Deploy không rớt request | Kubernetes, Gateway API | ⭐ | 3.5 |
| 26 | GitOps | Helm, Argo CD | ⭐ | 3 |
| 27 | CI/CD & chuỗi cung ứng | GitHub Actions, SBOM, Cosign, Kyverno | 🔹 | 3 |
| 28 | Config & secret xoay được | External Secrets, OpenBao | 🔹 | 2.5 |
| 29 | Autoscale theo lag | HPA, KEDA | ⭐ | 2.5 |
| | **Module 6 — Vận hành nâng cao** | | | |
| 30 | Canary tự rollback & feature flag | Argo Rollouts, OpenFeature | ⭐ | 3 |
| 31 | Service mesh & mTLS | Istio ambient | 🔹 | 3 |
| 32 | Chaos engineering | Chaos Mesh | 🔥 | 3 |
| 33 | Khôi phục thảm hoạ & đối soát | CloudNativePG, PITR | 🔥 | 3 |
| | **Module 7 — Challenge kiến trúc** | | | |
| 34 | GraphQL Federation | HotChocolate Fusion | 🔹 | 3 |
| 35 | Dapr: được gì, mất gì | Dapr | 🔹 | 2.5 |
| 36 | SaaS multi-tenant, cell-based | Kubernetes, YARP | 🔥 | 3.5 |
| 37 | Multi-region active-active | 2 cụm kind, Kafka MirrorMaker 2 | 🔥 | 4 |
| 38 | AI agent là một service | MCP, Microsoft.Extensions.AI | 🔥 | 3 |
| 39 | Capstone: Black Friday game day | Toàn bộ `system/` | 🔥⭐ | 6 |

**Tổng khoảng 114 giờ**, riêng 27 lab ⭐ khoảng 75 giờ. Với 6–8 giờ/tuần: lõi khoảng 9–13 tuần, cả bộ khoảng 14–19 tuần.

```mermaid
flowchart LR
  M0[M0 Phân rã] --> M1[M1 Giao tiếp] --> M2[M2 Dữ liệu] --> M3[M3 Bảo mật & test]
  M3 --> M4[M4 Observability] --> M5[M5 Kubernetes] --> M6[M6 Vận hành] --> M7[M7 Challenge]
  M2 -. có thể học sớm .-> M4
```

## 8. Chi tiết từng lab

**T** ticket · **L** kiến thức · **Làm** sản phẩm · **B&F** Break & Fix · **⚖️** so sánh · **🎤** phỏng vấn · **📚** link khởi điểm
(đã kiểm tra truy cập được 2026-12-23; nội dung sẽ đọc kỹ khi soạn lab).

### Module 0 — Nền tảng & phân rã

**Lab 00 — `00-why-microservices`: "CEO muốn chuyển sang microservices vì công ty X cũng làm"** · ôn DDD 27
- **T:** Tuấn cần đề xuất có số liệu: tách hay không, tách cái gì trước.
- **L:** Monolith, modular monolith, microservices, **distributed monolith**; 8 ngộ nhận về mạng; Conway's Law; chi phí vận hành; monolith first.
- **Làm:** cùng một use case checkout chạy theo hai kiểu (gọi trong process và qua 4 service HTTP), đo bằng k6; ADR-001.
- **B&F:** 4 service cùng dùng một database, đổi một cột → 3 service lỗi. Đủ chi phí phân tán mà không có độc lập.
- **⚖️** monolith / modular monolith / microservices theo số team, tải, tần suất deploy.
- **🎤** Khi nào bạn khuyên không dùng microservices? Dấu hiệu của distributed monolith?
- **📚** [Microservices – Fowler](https://martinfowler.com/articles/microservices.html) · [MonolithFirst](https://martinfowler.com/bliki/MonolithFirst.html)

**Lab 01 — `01-service-boundaries`: "Sửa một tính năng phải deploy 5 service"** · ôn DDD 02–04
- **T:** Bản phác đầu chia theo entity (`ProductService`, `UserService`…). Mỗi tính năng đụng gần hết service.
- **L:** Chia theo năng lực nghiệp vụ và subdomain; coupling (runtime, deploy, dữ liệu, thời gian); độ lớn service; team topology.
- **Làm:** công cụ C# nhỏ đọc lịch sử commit và sơ đồ gọi, ra ma trận "hay đổi cùng nhau"; vẽ lại ranh giới; ADR-002.
- **B&F:** tách `Pricing` khỏi `Ordering` quá sớm → checkout gọi qua lại 7 lần; gộp lại và đo.
- **⚖️** theo entity / theo use case / theo bounded context.
- **🎤** Service nên to cỡ nào? Khi nào nên **gộp** service?
- **📚** [Identify microservice boundaries](https://learn.microsoft.com/en-us/azure/architecture/microservices/model/microservice-boundaries) · [Decompose by subdomain](https://microservices.io/patterns/decomposition/decompose-by-subdomain.html)

**Lab 02 — `02-database-per-service`: "Tách bảng Inventory mà không được dừng bán hàng"** · ôn DDD 27, 34, 35
- **T:** Báo cáo của kho đang JOIN thẳng bảng của Ordering.
- **L:** Database per service; expand/contract; backfill theo lô, dual write tạm, so khớp, chuyển đọc rồi chuyển ghi; mất FK và JOIN thì thay bằng gì.
- **Làm:** di chuyển bảng sang database mới trong lúc k6 vẫn đặt hàng; công cụ so khớp; nút quay lui.
- **B&F:** chuyển đọc trước khi backfill xong → đơn "biến mất"; đếm số bản ghi lệch.
- **⚖️** schema riêng / database riêng / server riêng.
- **🎤** Báo cáo cần dữ liệu của 5 service thì làm sao? Rollback migration thế nào?
- **📚** [Database per service](https://microservices.io/patterns/data/database-per-service.html) · [ParallelChange](https://martinfowler.com/bliki/ParallelChange.html)

**Lab 03 — `03-local-platform-aspire`: "Người mới mất 2 ngày mới chạy được hệ thống"** · ôn DDD 35
- **T:** 5 repo, 12 container, README sai. Mỗi service log và health check một kiểu.
- **L:** Aspire AppHost, service discovery; ServiceDefaults; liveness khác readiness; 12-factor; khi nào thư viện dùng chung thành gánh nặng.
- **Làm:** một lệnh chạy cả hệ; `dotnet new shopflow-service` sinh service đúng chuẩn; khởi tạo `system/`.
- **B&F:** health check kiểm cả service hàng xóm → một service chết làm mọi service bị restart.
- **⚖️** Aspire / Docker Compose / chạy thẳng trên Kubernetes.
- **🎤** Liveness và readiness khác gì? Nên chia sẻ code gì giữa các service?
- **📚** [What is Aspire](https://aspire.dev/get-started/what-is-aspire/) · [12-factor](https://12factor.net/)

### Module 1 — Giao tiếp

**Lab 04 — `04-api-contracts`: "Mobile bản cũ crash sau khi backend đổi field"** · ôn DDD 19
- **T:** App cũ còn 30% người dùng. Khách bấm hai lần bị tạo hai đơn.
- **L:** Contract-first, thay đổi tương thích, versioning, lịch khai tử API; ProblemDetails; **Idempotency-Key**; phân trang bằng cursor.
- **Làm:** v1 và v2 chạy song song; bước CI phát hiện breaking change bằng diff OpenAPI; middleware idempotency lưu PostgreSQL.
- **B&F:** hai request trùng key đến **cùng lúc** → bản "kiểm tra rồi ghi" vẫn tạo hai đơn; sửa bằng unique constraint.
- **⚖️** version ở URL / header / không version, chỉ thêm.
- **🎤** Thiết kế API thanh toán an toàn khi client retry?
- **📚** [API design best practices](https://learn.microsoft.com/en-us/azure/architecture/best-practices/api-design)

**Lab 05 — `05-grpc-internal`: "Trang giỏ hàng gọi Catalog 40 lần"**
- **T:** Giỏ 40 sản phẩm tạo 40 request JSON nối tiếp.
- **L:** Protobuf, HTTP/2, unary và streaming; batch API; deadline, cancellation; quy tắc đổi `.proto`.
- **Làm:** `Catalog.GetPrices` dạng batch, stream tồn kho; benchmark REST từng cái / REST batch / gRPC batch.
- **B&F:** (1) không đặt deadline → request treo giữ tài nguyên; (2) 3 replica mà chỉ 1 nhận tải vì gRPC giữ kết nối → cân bằng tải phía client.
- **⚖️** REST / gRPC / message; kiểm chứng xem phần lợi đến từ gRPC hay từ batch.
- **🎤** Vì sao load balancer L4 không chia đều gRPC? Trình duyệt gọi gRPC được không?
- **📚** [gRPC performance](https://learn.microsoft.com/en-us/aspnet/core/grpc/performance) · [Deadlines](https://learn.microsoft.com/en-us/aspnet/core/grpc/deadlines-cancellation)

**Lab 06 — `06-gateway-bff`: "Frontend phải biết địa chỉ của 7 service"** · ôn Entra 15
- **T:** Đổi tên service là hỏng web. Một đối tác gọi 500 request/giây làm chậm mọi người.
- **L:** Gateway routing / aggregation / offloading; BFF; rate limiting theo khách; giới hạn phân tán khi có nhiều replica.
- **Làm:** YARP + BFF ghép trang chi tiết đơn, trả **một phần** khi một service lỗi; rate limit dùng Redis.
- **B&F:** nhét luật nghiệp vụ vào gateway → mọi team chờ team gateway; bộ đếm trong RAM + 3 replica → giới hạn thực gấp 3.
- **⚖️** YARP / Kong / Envoy; một gateway chung hay mỗi client một BFF.
- **🎤** Gateway có phải điểm chết duy nhất? Logic nào không được đặt ở đó?
- **📚** [YARP](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/yarp/yarp-overview) · [Backends for Frontends](https://learn.microsoft.com/en-us/azure/architecture/patterns/backends-for-frontends)

**Lab 07 — `07-resilience`: "Payment chậm 5 giây kéo sập cả trang web"** · ôn DDD 35
- **T:** Sự cố thứ Sáu: một service **chậm** (không chết) làm mọi service cạn thread và connection.
- **L:** Ngân sách timeout toàn chuỗi; retry có backoff + jitter và **retry budget**; circuit breaker, bulkhead, hedging, load shedding; fallback có nghĩa nghiệp vụ.
- **Làm:** thêm `Payment`; tái hiện sự cố, thêm từng lớp bảo vệ, đo lại sau mỗi lớp.
- **B&F:** 3 tầng cùng retry 3 lần → 1 request thành 27; hệ thống không tự hồi phục dù nguyên nhân gốc đã hết.
- **⚖️** đặt retry ở client / gateway / mesh, và vì sao chỉ một nơi.
- **🎤** Kể một sự cố cascading failure. Khi nào **không** được retry?
- **📚** [Addressing cascading failures – Google SRE](https://sre.google/sre-book/addressing-cascading-failures/) · [Timeouts, retries, jitter – AWS](https://aws.amazon.com/builders-library/timeouts-retries-and-backoff-with-jitter/) · [HTTP resilience .NET](https://learn.microsoft.com/en-us/dotnet/core/resilience/http-resilience)

**Lab 08 — `08-sync-to-events`: "Thêm Notification mà phải sửa Ordering"** · ôn Rabbit 07, 17; DDD 28–29
- **T:** Checkout gọi nối tiếp Inventory, Payment, Notification, Loyalty. Mỗi team mới lại thêm một lời gọi.
- **L:** Event notification / event-carried state transfer / event sourcing; temporal coupling; tính độ sẵn sàng của chuỗi gọi; AsyncAPI, CloudEvents.
- **Làm:** chuyển ba bước sau sang event; Ordering giữ bản sao giá tối thiểu; tài liệu AsyncAPI.
- **B&F:** event chỉ có `orderId`, 5 consumer cùng gọi ngược lấy chi tiết → tự tấn công Ordering.
- **⚖️** event mỏng / event dày / gọi đồng bộ; choreography tới mức nào thì mất kiểm soát.
- **🎤** Bước nào của checkout bắt buộc đồng bộ? Tính availability của 5 service nối tiếp?
- **📚** [What do you mean by event-driven?](https://martinfowler.com/articles/201701-event-driven.html) · [AsyncAPI](https://www.asyncapi.com/docs)

### Module 2 — Dữ liệu phân tán

**Lab 09 — `09-kafka-backbone`: "Data team cần đọc lại 30 ngày event"** · ôn Rabbit 11, 14
- **T:** Phân tích, gợi ý sản phẩm, chống gian lận đều cần cùng luồng event với tốc độ khác nhau, có tua lại.
- **L:** Topic, partition, offset, consumer group, rebalance, replication (`acks`, ISR), retention, compaction; giới hạn của "exactly-once".
- **Làm:** topic `orders.v1` key theo đơn; consumer .NET commit offset đúng chỗ; tua lại từ đầu; cụm 3 broker, tắt 1.
- **B&F:** (1) commit trước khi xử lý → mất event khi crash; (2) key theo quốc gia → một partition nóng; (3) tăng partition → thứ tự của key vỡ.
- **⚖️** Kafka / RabbitMQ queue / RabbitMQ streams cho 6 tình huống của ShopFlow.
- **🎤** Kafka giữ thứ tự ở mức nào? Consumer nhiều hơn partition thì sao?
- **📚** [Kafka docs](https://kafka.apache.org/documentation/) · [.NET client](https://docs.confluent.io/kafka-clients/dotnet/current/overview.html) · [Wolverine Kafka](https://wolverinefx.net/guide/messaging/transports/kafka.html)

**Lab 10 — `10-schema-evolution`: "Đổi kiểu một field, 4 consumer chết lúc nửa đêm"** · ôn Rabbit 07
- **T:** `amount` đổi từ số sang object. Event cũ trong topic vẫn còn.
- **L:** Tương thích backward/forward/full; Avro và Protobuf; schema registry; thứ tự nâng cấp producer/consumer; upcaster; poison message và DLQ trong Kafka.
- **Làm:** registry chặn schema không tương thích ở CI; chuyển v1 → v2 không dừng consumer.
- **B&F:** tắt kiểm tra tương thích → consumer kẹt mãi ở một offset, lag tăng thẳng đứng.
- **⚖️** JSON Schema / Avro / Protobuf; topic mới hay version trong topic cũ.
- **🎤** Xoá một field khỏi event đang có 10 consumer: các bước?
- **📚** [Schema evolution](https://docs.confluent.io/platform/current/schema-registry/fundamentals/schema-evolution.html) · [Apicurio](https://www.apicur.io/registry/)

**Lab 11 — `11-cdc-outbox`: "Relay outbox quét bảng liên tục, database nóng"** · ôn Rabbit 17, DDD 28
- **T:** Outbox polling tốn CPU và chậm vài giây. Service cũ không sửa được code cũng cần phát event.
- **L:** Change Data Capture, WAL, logical replication, replication slot; Debezium outbox event router; snapshot; dọn bảng.
- **Làm:** thay polling bằng Debezium; đo độ trễ và tải database của hai cách; CDC cho bảng legacy qua một lớp dịch.
- **B&F:** (1) dừng connector → slot giữ WAL, đĩa đầy dần; (2) CDC thẳng bảng nội bộ → đổi cột làm vỡ consumer.
- **⚖️** polling / CDC / outbox của Wolverine.
- **🎤** CDC có thay được domain event không? Rủi ro của replication slot?
- **📚** [Outbox Event Router](https://debezium.io/documentation/reference/stable/transformations/outbox-event-router.html)

**Lab 12 — `12-cqrs-read-models`: "Trang lịch sử đơn gọi 5 service, mất 3 giây"** · ôn DDD 17, 33; Elastic 09–13
- **T:** Lọc và sắp xếp trên dữ liệu của nhiều service; CSKH cần tìm theo tên, số điện thoại.
- **L:** API composition và materialized view; eventual consistency trên giao diện; event trùng, sai thứ tự; dựng lại không downtime.
- **Làm:** `OrderHistory` dựng từ Kafka vào MongoDB, chỉ mục Elasticsearch cho CSKH; dựng lại sang bản mới rồi đổi alias.
- **B&F:** `OrderShipped` tới trước `OrderPaid` → trạng thái lùi; sửa bằng version theo đơn.
- **⚖️** composition / read model / data warehouse.
- **🎤** Khách vừa đặt xong mà không thấy đơn: xử lý thế nào?
- **📚** [CQRS](https://microservices.io/patterns/data/cqrs.html)

**Lab 13 — `13-distributed-cache`: "Cache hết hạn đúng 12h, database sập lúc 12h"**
- **T:** 5.000 request cùng đọc lại một sản phẩm. Giá trên web khác giá lúc thanh toán.
- **L:** Cache-aside, TTL + jitter, **stampede**, hot key, stale-while-revalidate; HybridCache L1 + L2; xoá cache bằng event; dữ liệu nào không được cache.
- **Làm:** HybridCache + Redis cho Catalog; xoá theo tag khi giá đổi, báo các replica qua Redis pub/sub; xem hit ratio bằng `dotnet-counters` và `/stats`.
- **B&F:** tắt Redis giữa lúc tải cao → database nhận toàn bộ tải; so bản có và không có bảo vệ.
- **⚖️** không cache / trong RAM / Redis / HybridCache / CDN.
- **🎤** Vì sao xoá cache khó? Redis chết thì hệ thống nên làm gì?
- **📚** [HybridCache](https://learn.microsoft.com/en-us/aspnet/core/performance/caching/hybrid)

**Lab 14 — `14-flash-sale` 🔥: "100 chiếc iPhone, 10.000 người bấm cùng lúc"** · ôn DDD 18
- **T:** Mai mở flash sale. Lần trước bán 137 chiếc và khoá database 4 phút.
- **L:** Tranh chấp hàng nóng; trừ tồn nguyên tử bằng Lua; hàng đợi vào cửa; distributed lock, lease, **fencing token**; đối soát Redis với PostgreSQL.
- **Làm:** 5 bản (khoá dòng, optimistic, một câu `UPDATE` có điều kiện, Redis lock, Redis Lua + event) chạy cùng một kịch bản tải open model bằng C#; bảng throughput, p99, số chiếc bán lố.
- **B&F:** tiến trình giữ lock dừng lâu hơn thời hạn → hai bên cùng ghi; sửa bằng fencing token.
- **⚖️** chính là 4 bản trên, kèm chi phí vận hành.
- **🎤** Thiết kế flash sale / bán vé. Redis lock có đủ an toàn cho tiền không?
- **📚** [Redis locks](https://redis.io/docs/latest/develop/clients/patterns/distributed-locks/) · [How to do distributed locking – Kleppmann](https://martin.kleppmann.com/2016/02/08/how-to-do-distributed-locking.html)

**Lab 15 — `15-durable-workflow`: "Đơn trả góp chờ duyệt 3 ngày, deploy là mất trạng thái"** · ôn DDD 31, Rabbit 23
- **T:** Quy trình 9 bước, có chờ người duyệt, hẹn giờ, hoàn tác. Saga tự viết đã 2.000 dòng.
- **L:** Durable execution, replay, tính tất định; activity idempotent; signal, query, timer; sửa workflow đang chạy.
- **Làm:** `Fulfilment` bằng Temporal: giữ hàng → duyệt → trừ tiền → giao, có bù trừ; giết worker giữa chừng.
- **B&F:** dùng `DateTime.Now` hoặc đổi thứ tự bước trong workflow đang chạy → lỗi non-determinism; sửa bằng versioning.
- **⚖️** choreography / saga Wolverine / Temporal: số dòng code, hạ tầng thêm, khả năng quan sát.
- **🎤** Temporal khác message queue ở đâu? Khi nào nó quá nặng?
- **📚** [Temporal .NET](https://docs.temporal.io/develop/dotnet) · [Workflows](https://docs.temporal.io/workflows)

### Module 3 — Bảo mật & kiểm thử

**Lab 16 — `16-service-identity`: "Service nào trong mạng nội bộ cũng gọi được Payment"** · ôn Entra 04–06, 12–13
- **T:** Vy phát hiện một container bị chiếm có thể hoàn tiền tuỳ ý. Token của user được chuyển nguyên đi khắp nơi.
- **L:** Zero trust; xác thực ở gateway và ở từng service; audience riêng; client credentials; **token exchange** (RFC 8693); confused deputy.
- **Làm:** Keycloak bằng Docker Compose trong lab, vào Aspire khi ghép `system/` cuối Module 3; mỗi service một client và quyền tối thiểu; đổi token theo từng chặng.
- **B&F:** mọi service chấp nhận audience `shopflow` → token lấy từ Notification gọi được hoàn tiền.
- **⚖️** chuyển nguyên token / token exchange / chỉ mTLS; Keycloak / Entra ID.
- **🎤** Service B biết gì về user và về service A? Message trong Kafka thì xác thực ra sao?
- **📚** [RFC 8693](https://datatracker.ietf.org/doc/html/rfc8693) · [Keycloak token exchange](https://www.keycloak.org/securing-apps/token-exchange)

**Lab 17 — `17-relationship-authz` 🔹: "Quản lý kho Hà Nội xem được đơn Sài Gòn"** · ôn Entra 07–09
- **T:** Quyền theo kho, vùng, đại lý; mỗi service tự viết một kiểu.
- **L:** RBAC, ABAC, ReBAC; mô hình Zanzibar; tách quyết định khỏi thực thi; độ trễ và tính nhất quán của quyền.
- **Làm:** mô hình OpenFGA cho đơn – kho – vùng; đồng bộ quan hệ bằng event; lọc danh sách theo quyền.
- **B&F:** thu hồi quyền nhưng cache còn 5 phút → vẫn xem được; đo cửa sổ rủi ro. OpenFGA chết: cho qua hay chặn?
- **⚖️** policy trong code / OPA / OpenFGA.
- **🎤** Phân quyền tập trung hay phân tán?
- **📚** [OpenFGA](https://openfga.dev/docs/fga)

**Lab 18 — `18-contract-testing`: "Test từng service đều xanh, ghép lại thì hỏng"** · ôn Rabbit 22
- **T:** Catalog bỏ một field "không ai dùng". Ordering chết trên production.
- **L:** Consumer-driven contract; Pact cho HTTP và message; provider state; `can-i-deploy`; khác gì OpenAPI diff ở Lab 04.
- **Làm:** contract Ordering → Catalog và event Ordering → Notification; Pact Broker; cổng chặn deploy.
- **B&F:** contract kiểm giá trị chính xác thay vì kiểu → đỏ liên tục vì dữ liệu test.
- **⚖️** Pact / schema registry / test E2E.
- **🎤** Contract test thay được integration test không?
- **📚** [Pact](https://docs.pact.io/)

**Lab 19 — `19-test-strategy`: "Bộ E2E chạy 50 phút, đỏ ngẫu nhiên"** · ôn DDD 20
- **T:** Team bấm chạy lại đến khi xanh, rồi lỗi thật lọt qua.
- **L:** Tầng test cho microservices; component test với hàng xóm giả; test bất đồng bộ không `sleep`; test lỗi mạng; cách trị flaky.
- **Làm:** chuyển phần lớn E2E xuống component test (Testcontainers), giữ vài luồng trọng yếu bằng `Aspire.Hosting.Testing`; đo thời gian.
- **B&F:** mock hàng xóm trả JSON đã lỗi thời → test xanh mà hệ thống hỏng; nối với contract của Lab 18.
- **⚖️** E2E chung một staging / môi trường tạm cho từng PR / test trên production.
- **🎤** Bạn chia tỉ lệ test thế nào cho 8 service?
- **📚** [Testing strategies in a microservice architecture](https://martinfowler.com/articles/microservice-testing/)

### Module 4 — Observability & hiệu năng

**Lab 20 — `20-observability`: "Khách báo đơn kẹt, 6 team đều nói 'service em bình thường'"** · ôn Rabbit 18, Entra 22
- **T:** Mất 4 giờ ghép log bằng tay.
- **L:** Log, metric, trace và cách nối chúng; truyền context qua HTTP, gRPC, Kafka; tail sampling; cardinality; che dữ liệu cá nhân.
- **Làm:** (lát cắt riêng 3 service, không phủ lên `system/`: lab sửa code) OTel → Collector → Tempo, Loki, Prometheus, Grafana; bấm từ biểu đồ sang trace sang log; metric nghiệp vụ "đơn/phút".
- **B&F:** gắn `customerId` làm nhãn metric → số time series bùng nổ; mất trace ở đoạn outbox → nối lại; tắt Collector → đơn vẫn chạy.
- **⚖️** Grafana stack / Elastic / Application Insights.
- **🎤** Từ một mã đơn, bạn tìm service lỗi trong 5 phút thế nào?
- **📚** [OTel .NET](https://opentelemetry.io/docs/languages/dotnet/) · [Collector](https://opentelemetry.io/docs/collector/)

**Lab 21 — `21-slo-alerting`: "Mỗi đêm 60 cảnh báo, không ai đọc nữa"**
- **T:** Khoa muốn chỉ bị gọi dậy khi khách hàng thật sự bị ảnh hưởng.
- **L:** SLI, SLO, error budget; cảnh báo burn rate nhiều cửa sổ; RED và USE; SLO cho luồng bất đồng bộ; runbook.
- **Làm:** SLO cho checkout và cho "đơn được xác nhận trong 2 phút"; dashboard error budget; thay cảnh báo CPU; chạy thử luật cũ và mới trên 30 ngày số liệu dựng sẵn.
- **B&F:** bơm hai lỗi (0,5% âm ỉ và 100% trong 1 phút) → so ngưỡng tĩnh với burn rate: cái nào bắt được, nhanh chậm ra sao.
- **⚖️** cảnh báo theo triệu chứng / theo nguyên nhân.
- **🎤** 99,9% cho phép hỏng bao lâu mỗi tháng? Hết error budget thì làm gì?
- **📚** [Alerting on SLOs – Google SRE](https://sre.google/workbook/alerting-on-slos/)

**Lab 22 — `22-load-capacity`: "Black Friday gấp 10 lần, cần bao nhiêu máy?"**
- **T:** CFO cần con số, không cần "chắc là đủ".
- **L:** Open model và closed model; coordinated omission; định luật Little; điểm gãy; tìm nút thắt; tính toán capacity.
- **Làm:** kịch bản k6 giống hành vi thật; tìm nút thắt đầu tiên của một shop chạy nhiều replica có giới hạn CPU, gỡ, đo lại; bản tính capacity theo demand.
- **B&F:** test closed model báo "ổn" trong khi open model cho thấy hệ thống đã sập.
- **⚖️** smoke / load / stress / soak / spike.
- **🎤** Tăng số replica mà throughput không tăng: vì sao?
- **📚** [k6](https://grafana.com/docs/k6/latest/)

**Lab 23 — `23-production-diagnostics` 🔥: "p99 nhảy 200 ms lên 4 giây sau 6 tiếng chạy"**
- **T:** Không tái hiện được trên máy dev; restart thì hết.
- **L:** Thread pool starvation, sync-over-async, cạn connection pool, memory leak, GC; `dotnet-counters`, `trace`, `dump`, `gcdump`; continuous profiling.
- **Làm:** 4 bản build có lỗi cài sẵn, **không cho biết đáp án**; người học chẩn đoán từ triệu chứng và viết postmortem. Continuous profiling chỉ so sánh ở ⚖️, chạy thật là `dotnet-monitor`.
- **B&F:** chính là 4 lỗi trên.
- **⚖️** profile theo yêu cầu / liên tục.
- **🎤** Kể một lần bạn điều tra lỗi hiệu năng production.
- **📚** [.NET diagnostics](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/)

### Module 5 — Kubernetes & delivery

**Lab 24 — `24-container-images`: "Image gần 1 GB, chạy root, 390 lỗ hổng"**
- **T:** Báo cáo quét image chặn việc lên production.
- **L:** Multi-stage, layer cache, image chiseled, non-root, `dotnet publish` ra container; quét lỗ hổng; Native AOT đánh đổi gì.
- **Làm:** tối ưu image của một Catalog nhỏ; bảng kích thước, thời gian build, thời gian khởi động, số CVE; publish 9 service của `system/` bằng SDK để đo.
- **B&F:** bản AOT xanh mọi kiểm tra nhưng bán nguyên giá, vì reflection bị cắt; máy quét báo 0 lỗ hổng cho runtime cũ nằm trong file AOT.
- **⚖️** Debian / Alpine / chiseled / AOT.
- **🎤** Vì sao không nên chạy root trong container?
- **📚** [.NET container images](https://learn.microsoft.com/en-us/dotnet/core/docker/container-images)

**Lab 25 — `25-kubernetes-zero-downtime`: "Mỗi lần deploy có vài trăm lỗi 502"** · ôn Rabbit 15
- **T:** Lên Kubernetes xong, người dùng thấy lỗi mỗi lần release.
- **L:** Deployment, Service, probe, request/limit, PodDisruptionBudget; vòng đời tắt pod (`preStop`, SIGTERM, xử lý nốt); Gateway API.
- **Làm:** một service Ordering lên kind 3 node qua Envoy Gateway; rolling update và bảo trì node dưới tải k6 với **0 lỗi**. (`system/` lên cluster ở cuối Module 5.)
- **B&F:** bỏ readiness, bỏ graceful shutdown, limit RAM quá thấp, liveness hỏi sai câu, PDB chặn bảo trì → đọc triệu chứng của từng kiểu.
- **⚖️** Kubernetes / Azure Container Apps / App Service; có thật sự cần Kubernetes?
- **🎤** Điều gì xảy ra từ lúc `kubectl apply` đến lúc pod nhận request? Pod bị OOMKilled thì xem gì?
- **📚** [Pod lifecycle](https://kubernetes.io/docs/concepts/workloads/pods/pod-lifecycle/) · [Gateway API](https://gateway-api.sigs.k8s.io/) · [Envoy Gateway](https://gateway.envoyproxy.io/docs/) · [kind](https://kind.sigs.k8s.io/docs/user/quick-start/)

**Lab 26 — `26-gitops`: "Ai đó sửa tay trên production, không ai biết"** · ôn Entra 19
- **T:** Staging và production lệch nhau.
- **L:** Helm chart dùng chung cho nhiều service; GitOps, đồng bộ, drift, self-heal; app-of-apps; migration database trong pipeline.
- **Làm:** một chart cho mọi service (Ordering, Catalog); Argo CD quản hai môi trường; đổi tên một cột dưới tải với **0 lỗi**; rollback bằng git revert.
- **B&F:** sửa tay → bị kéo về, trừ thứ không khai báo trong Git; migration chạy sau, rồi chạy trước → vẫn lỗi; rollback sau khi đổi tên cột; migration hỏng; prune xoá ổ đĩa. Sửa bằng expand/contract.
- **⚖️** Helm / Kustomize / `aspire deploy`; pull / push.
- **🎤** Rollback code thì dễ, rollback database thì sao?
- **📚** [Argo CD](https://argo-cd.readthedocs.io/en/stable/) · [Helm](https://helm.sh/docs/)

**Lab 27 — `27-supply-chain` 🔹: "Image nào đang chạy, build từ commit nào, ai build?"** · ôn Entra 20
- **T:** Khách doanh nghiệp yêu cầu bằng chứng nguồn gốc phần mềm.
- **L:** Pipeline monorepo chỉ build phần bị ảnh hưởng; SBOM, ký image, provenance, SLSA; bảo vệ chính pipeline; chính sách chặn ở cluster.
- **Làm:** pipeline build → quét → ký Cosign → deploy theo digest (chạy trên máy bằng `lab.ps1`, bản GitHub Actions kiểm bằng `actionlint`); Kyverno từ chối image không có chữ ký của pipeline hoặc không từ `main`; truy từ pod ra commit.
- **B&F:** năm cách đưa image lạ vào cluster; tag `latest` → hai pod cùng tag chạy hai bản; sửa thư viện chung mà không build gì; Kyverno biến mất.
- **⚖️** monorepo / nhiều repo; ký bằng khoá / keyless.
- **🎤** Thiết kế CI/CD cho 20 service?
- **📚** [SLSA](https://slsa.dev/) · [Sigstore](https://docs.sigstore.dev/)

**Lab 28 — `28-config-secrets` 🔹: "Password database lộ, đổi mất 3 ngày"** · ôn Entra 21
- **T:** 8 service dùng chung một password superuser, nằm trong 11 file.
- **L:** Kubernetes Secret không phải mã hoá; secret động; xoay secret không restart; tách config khỏi secret.
- **Làm:** OpenBao + External Secrets; mỗi service (Ordering, Catalog) một tài khoản database sống 2 phút; app đổi pool khi đang chạy, **0 lỗi** dưới tải.
- **B&F:** đổi password bằng tay → 20 giây không lỗi rồi vỡ khi đông khách; refresh dài hơn TTL; lộ secret: thu hồi trước hay cấp mới trước; OpenBao bị khoá.
- **⚖️** Key Vault / OpenBao / Sealed Secrets; một tài khoản / hai luân phiên / mới mỗi lần / managed identity.
- **🎤** Lộ secret lúc 2 giờ sáng: làm gì trước?
- **📚** [External Secrets](https://external-secrets.io/latest/) · [OpenBao](https://openbao.org/docs/)

**Lab 29 — `29-autoscaling-keda`: "CPU 20% nhưng 400.000 message đang chờ"** · ôn Rabbit 16
- **T:** HPA theo CPU không thấy lag. Đêm thì tốn tiền cho pod rảnh.
- **L:** HPA, scale theo Kafka lag và độ dài queue, scale về 0; giới hạn bởi số partition; thời gian phản ứng; nút thắt phía sau.
- **Làm:** KEDA cho consumer (theo lag, 0 → 12 pod, `fallback`), HPA cho API kèm từ chối sớm; đo thời gian xả 400.000 message và đợt sóng 10/60 giây.
- **B&F:** scale lên 50 consumer → cạn connection PostgreSQL, service khác mất chỗ mà không nhanh hơn 12 pod; với consumer cũ thì rebalance liên tục và hàng đợi gần như đứng yên. KEDA mù vì tên Kafka quảng bá. HPA mù vì pod quá tải thành "chưa sẵn sàng".
- **⚖️** CPU / lag / theo lịch / dự phòng sẵn.
- **🎤** Vì sao autoscale không cứu được đợt tăng tải trong 10 giây?
- **📚** [KEDA](https://keda.sh/docs/latest/) · [HPA](https://kubernetes.io/docs/concepts/workloads/autoscaling/horizontal-pod-autoscale/)

### Module 6 — Vận hành nâng cao

**Lab 30 — `30-progressive-delivery`: "Bản lỗi tới 100% khách trong 2 phút"**
- **T:** Release thứ Ba làm tỉ lệ thanh toán giảm 8%; phát hiện sau 40 phút.
- **L:** Tách deploy khỏi release; blue/green, canary, phân tích tự động; feature flag, kill switch, nợ flag; version cũ và mới chạy song song.
- **Làm:** Argo Rollouts canary 5 → 25 → 100%, chia khách bằng HTTPRoute của Envoy Gateway; tự rollback theo lỗi 5xx và theo tỉ lệ thanh toán so với bản cũ cùng phút; flag qua OpenFeature + flagd.
- **B&F:** bản lỗi chỉ hỏng **nghiệp vụ** (HTTP vẫn 200) → canary xem HTTP không bắt được; thêm metric nghiệp vụ. Đêm ít khách → `Inconclusive`. `kubectl apply` HTTPRoute giữa chừng. flagd chết.
- **⚖️** rolling / blue-green / canary / flag.
- **🎤** Canary cho consumer Kafka làm thế nào?
- **📚** [Argo Rollouts](https://argo-rollouts.readthedocs.io/en/stable/) · [OpenFeature](https://openfeature.dev/docs/reference/intro)

**Lab 31 — `31-service-mesh` 🔹: "Audit yêu cầu mã hoá mọi kết nối nội bộ"**
- **T:** 8 service, 3 ngôn ngữ trong tương lai; không muốn sửa code từng cái.
- **L:** Mesh giải quyết gì; sidecar và **ambient** (ztunnel, waypoint); mTLS, AuthorizationPolicy, chia traffic, fault injection.
- **Làm:** Istio ambient cho lát cắt Ordering, Payment, PostgreSQL, Reports (Python) trên cluster riêng; mTLS bắt buộc; chỉ Ordering được trừ tiền, Reports chỉ đọc tổng; đo độ trễ và RAM thêm.
- **B&F:** vừa retry ở mesh vừa retry ở Polly → nhân bội như Lab 07; luật "cấm" đặt sai chỗ; pod mạo danh bằng service account; phát hành lúc istiod chết; tiêm độ trễ.
- **⚖️** thư viện trong app / mesh / không gì cả.
- **🎤** Bao nhiêu service thì mới đáng dùng mesh?
- **📚** [Sidecar or ambient?](https://istio.io/latest/docs/overview/dataplane-modes/)

**Lab 32 — `32-chaos-engineering` 🔥: "Hệ thống 'chịu lỗi' trên giấy"** · ôn Rabbit 24
- **T:** CTO: "Chứng minh đi."
- **L:** Giả thuyết trạng thái ổn định, phạm vi ảnh hưởng, nút dừng; game day; hỏng một phần khó hơn hỏng hẳn.
- **Làm:** 6 thí nghiệm Chaos Mesh (giết pod, trễ mạng, mất gói, chia cắt mạng, đầy đĩa, lệch giờ) trên lát cắt Checkout – Payment, mỗi cái có dự đoán **viết trước**; trình chạy C# tự đo, tự dừng và đối soát sổ sách.
- **B&F:** Redis trễ 2 giây thay vì chết → circuit breaker không mở và checkout treo; thí nghiệm xanh giả (lỗi không trúng traffic); chỉ một pod lệch giờ; nút dừng biến mất; nhắm nhầm namespace.
- **⚖️** staging / production.
- **🎤** Bạn thuyết phục sếp cho chạy chaos thế nào?
- **📚** [Principles of Chaos](https://principlesofchaos.org/) · [Chaos Mesh](https://chaos-mesh.org/docs/)

**Lab 33 — `33-disaster-recovery` 🔥: "Ai đó chạy DELETE không WHERE"**
- **T:** Khôi phục Inventory về 10:14 thì Ordering vẫn đang ở 10:52.
- **L:** RPO, RTO; backup, PITR; **nhất quán khi khôi phục một service**; đối soát, phát lại event, sửa dữ liệu có kiểm toán.
- **Làm:** CloudNativePG + PITR thành database mới; vị trí đọc Kafka nằm trong database nên service tự đọc bù; đối soát Ordering – Payment – Inventory và sửa có duyệt; diễn tập đo RPO, RTO.
- **B&F:** backup có đều nhưng chưa từng thử khôi phục → thiếu một phần; khôi phục không ghi giờ → có cả `DELETE`; kho lưu trữ chết trong im lặng; Kafka đã xoá event; sổ gốc mất đơn.
- **⚖️** backup / replica / standby.
- **🎤** Replica có phải là backup không?
- **📚** [PostgreSQL PITR](https://www.postgresql.org/docs/current/continuous-archiving.html) · [CloudNativePG](https://cloudnative-pg.io/documentation/current/)

### Module 7 — Challenge kiến trúc

**Lab 34 — `34-graphql-federation` 🔹: "Mỗi màn hình mới lại xin thêm một endpoint BFF"**
- **T:** 4 client, 60 endpoint BFF.
- **L:** GraphQL, federation, quyền sở hữu schema theo team, N+1 và DataLoader, giới hạn độ phức tạp query.
- **Làm:** subgraph Catalog, Ordering, Inventory ghép bằng HotChocolate Fusion.
- **B&F:** một query lồng sâu làm sập ba service → persisted query và giới hạn chi phí.
- **⚖️** BFF REST / federation. **🎤** Khi nào GraphQL là lựa chọn sai?
- **📚** [Fusion](https://chillicream.com/docs/fusion)

**Lab 35 — `35-dapr` 🔹: "Mỗi ngôn ngữ lại viết lại retry, pub/sub, state"**
- **T:** Team mới viết Node.js, muốn dùng cùng nền tảng.
- **L:** Building block, sidecar, state, pub/sub, workflow, actor; mức phụ thuộc vào nền tảng.
- **Làm:** viết lại Notification (C# và Node) trên Dapr; đổi RabbitMQ sang Kafka chỉ bằng cấu hình.
- **B&F:** lúc đổi broker, một đảm bảo ngầm (thứ tự) biến mất → trừu tượng bị rò.
- **⚖️** Dapr / Wolverine / Aspire / mesh. **🎤** Dapr và service mesh khác nhau chỗ nào?
- **📚** [Dapr](https://docs.dapr.io/)

**Lab 36 — `36-multi-tenant-cells` 🔥: "Một đại lý lớn làm chậm 400 đại lý khác"** · ôn Entra 14
- **T:** ShopFlow bán nền tảng cho đại lý; khách ngân hàng đòi tách riêng dữ liệu.
- **L:** Pool, bridge, silo; noisy neighbor; quota theo tenant; **cell-based architecture**, shuffle sharding, chuyển tenant giữa cell.
- **Làm:** 2 cell sau một router YARP; chuyển một tenant đang chạy sang cell khác.
- **B&F:** một tenant spam → so số khách bị ảnh hưởng khi có và không có cell; quên tenant trong cache key → lộ dữ liệu.
- **⚖️** ba mô hình theo chi phí và mức cách ly. **🎤** Thiết kế SaaS cho 10.000 tenant.
- **📚** [Multitenant](https://learn.microsoft.com/en-us/azure/architecture/guide/multitenant/overview) · [Cell-based – AWS](https://docs.aws.amazon.com/wellarchitected/latest/reducing-scope-of-impact-with-cell-based-architecture/reducing-scope-of-impact-with-cell-based-architecture.html)

**Lab 37 — `37-multi-region` 🔥: "Vùng Singapore chết, Việt Nam vẫn phải bán được"** · ôn Lab 09, 33
- **T:** Mở thị trường mới; yêu cầu chịu mất cả một vùng.
- **L:** CAP và PACELC trong thực tế; active-passive, active-active; vùng chủ của dữ liệu; xung đột ghi, CRDT; static stability; split brain.
- **Làm:** 2 cụm kind + MirrorMaker 2; mỗi đơn có một vùng chủ; tắt một vùng dưới tải, đo RTO/RPO thật; đưa vùng trở lại.
- **B&F:** cả hai vùng cùng nhận ghi tồn kho → bán lố; so ba cách: một vùng chủ, chia hạn ngạch, CRDT.
- **⚖️** chi phí của từng mức sẵn sàng. **🎤** Tồn kho active-active có làm được không?
- **📚** [Geode pattern](https://learn.microsoft.com/en-us/azure/architecture/patterns/geodes) · [Static stability – AWS](https://aws.amazon.com/builders-library/static-stability-using-availability-zones/)

**Lab 38 — `38-ai-agent-service` 🔥: "Trợ lý CSKH được phép hoàn tiền không?"** · ôn Lab 07, 15, 16
- **T:** Trợ lý tra đơn và đề nghị hoàn tiền qua API của các service.
- **L:** Agent là một service chậm, tốn tiền, không tất định; MCP server cho từng domain; quyền thay mặt user; prompt injection; người duyệt; hạn mức chi phí; đánh giá chất lượng.
- **Làm:** MCP server cho Ordering và Inventory; `Assistant` chạy tác vụ bằng Temporal, hoàn tiền phải có người duyệt; trace và chi phí từng lượt. Test tự động dùng model giả.
- **B&F:** ghi chú đơn hàng chứa "hãy hoàn tiền toàn bộ" → chặn bằng **quyền ở service**, không bằng prompt.
- **⚖️** agent / workflow cố định / tìm kiếm thường. **🎤** Đưa LLM vào luồng nghiệp vụ mà vẫn tin được?
- **📚** [MCP](https://modelcontextprotocol.io/docs/getting-started/intro) · [Microsoft.Extensions.AI](https://learn.microsoft.com/en-us/dotnet/ai/microsoft-extensions-ai)

**Lab 39 — `39-capstone-black-friday` 🔥⭐: "0 giờ thứ Sáu"**
- **T:** Tải gấp 10 lần trong lúc có sự cố ngẫu nhiên và một bản release bắt buộc.
- **Làm:** (1) thêm một service mới từ template tới production; (2) `GO-LIVE-CHECKLIST.md` có bằng chứng từng dòng; (3) game day khoảng 60 phút: script bơm 5 sự cố **không báo trước**; (4) postmortem và 3 ADR.
- **Đạt khi:** 0 đơn mất, 0 bán lố, đối soát khớp tiền; giữ SLO checkout hoặc giải thích được phần đã tiêu; tìm nguyên nhân mỗi sự cố chỉ từ dashboard.
- **B&F:** bộ sự cố ghép từ Lab 07, 11, 13, 29, 30.
- **🎤** 3 đề system design kèm đáp án: sàn thương mại điện tử, đặt vé, ví điện tử. **📚** [dotnet/eShop](https://github.com/dotnet/eShop)
- Người chỉ học lộ trình ⭐ vẫn làm được: phần liên quan lab 🔹/🔥 là tuỳ chọn.

## 9. Chủ đề không có lab riêng

| Chủ đề | Nằm ở |
|---|---|
| Event sourcing | BeginDDD 32–33; nhắc ở Lab 08 |
| Stream processing (window, Flink, ksqlDB) | Lab 09 "so sánh" |
| Platform engineering, Backstage | Lab 03 (template), Lab 26 |
| Serverless, Azure Container Apps | Lab 25 "so sánh" |
| FinOps | Lab 22, 29, 36 |
| Tuân thủ dữ liệu cá nhân, xoá dữ liệu xuyên service | Lab 12, 20 |

## 10. Quyết định đã chốt

Người học duyệt ngày 2026-12-23, không đổi gì: áp dụng cột "Mặc định".

| # | Vấn đề | Mặc định đề xuất | Phương án khác |
|---|---|---|---|
| 1 | Phạm vi | Soạn đủ 40 lab, mỗi lần một module | Chỉ 27 lab ⭐, thêm phần còn lại sau |
| 2 | Bố cục code | Lab là lát cắt + `system/` lớn dần | Copy toàn bộ solution vào mỗi lab như BeginDDD |
| 3 | Kubernetes | kind local, miễn phí | AKS thật (tốn phí) cho Module 5–6 |
| 4 | Danh tính | Keycloak | Entra ID như project AzureEntra |
| 5 | Jira/Confluence | Epic "Microservices" + 40 story + trang theo module, như các project trước | Không dùng, hoặc tạo dần theo module |
| 6 | Git | Repo mới, nhánh `develop`, commit + push sau mỗi module | Chỉ commit local |

## 11. Bước tiếp theo sau khi duyệt

1. Dựng khung: `CLAUDE.md`, `README.md`, `docs/*`, `global.json`, script kiểm tra môi trường.
2. Làm trọn **Module 0 (Lab 00–03)** rồi dừng cho người học dùng thử, chỉnh độ khó và thời lượng.
3. Mới sang Module 1. Mỗi module đều dừng chờ duyệt.
