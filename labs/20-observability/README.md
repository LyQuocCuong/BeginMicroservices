# Lab 20 — Observability: "Đơn bị kẹt, mà 6 team đều nói service em bình thường"

> Module 4 – Vận hành · ~4 giờ · Yêu cầu: Lab 05 (gRPC), Lab 08 (outbox), Lab 09 (Kafka), Docker (~2 GB RAM trống) · Jira: [`TECH-234`](https://henryit.atlassian.net/browse/TECH-234)

## 🎫 Ticket

**SF-4201** · Người yêu cầu: **chị Hà (CSKH)**, **Khoa (SRE)** · Ưu tiên: **Critical**

> **Chị Hà:** khách gọi hỏi đơn đặt từ sáng, vẫn "đang xử lý". Em hỏi 6 team, team nào cũng gửi lại một biểu đồ màu xanh.
> **Khoa:** hôm qua mình mất **4 giờ** ngồi ghép log của 3 service theo giờ phút giây cho **một** đơn. Đồng hồ mỗi máy lệch một chút, nên mình đoán là chính.
> **Khoa:** mà lỗi này có từ thứ sáu. Không ai báo, vì không có gì đỏ cả.

**Nhiệm vụ:** từ **một mã đơn**, tìm ra service gây lỗi trong **5 phút**. Và lần sau phải tự biết trước khi khách gọi.

## 🔍 Vì sao vấn đề này xảy ra

Không team nào nói dối. Mỗi team nhìn service của mình: CPU thấp, không có HTTP 500. Nhưng đơn hàng không sống trong một service. Nó đi qua ba service, một database và hai topic Kafka, và **không ai nhìn cả quãng đường**.

Lỗi lần này còn tệ hơn: nó **không làm gì cả**. Một service nhận message, thấy lạ, bỏ qua. Không exception, không request lỗi. Không ai ghi log về việc *đã không xảy ra*.

Ba loại tín hiệu, mỗi loại trả lời một câu hỏi:

| Tín hiệu | Trả lời | Trong lab | Yếu ở chỗ |
|---|---|---|---|
| **Metric** | Có chuyện gì không? Từ khi nào? Bao nhiêu? | Prometheus | Chỉ là con số, không biết đơn nào |
| **Trace** | Chuyện xảy ra **ở đâu** trên đường đi? | Tempo | Đắt nếu giữ hết |
| **Log** | Chính xác là **chuyện gì**? | Loki | Biển chữ, nếu không biết lọc theo cái gì |

Riêng từng loại thì cả ba đều đã có từ lâu. Thứ còn thiếu là **đường nối**: từ biểu đồ sang trace, từ trace sang log. Cầu nối là một chuỗi tên `traceparent`:

```text
00-25202b4149f510e35a33d8e7bd958efb-41c254d5128128ea-01
   └ trace id: cả câu chuyện      └ span id: ai gọi  └ có ghi lại không
```

`HttpClient` và ASP.NET Core tự chuyền chuỗi này. **Kafka client thì không, bảng outbox thì không.** Đứt ở đâu, câu chuyện gãy ở đó.

```mermaid
flowchart LR
  C([Khách]) -->|HTTP| O[Ordering]
  O -->|gRPC| I[Inventory]
  O -->|"SQL: đơn + outbox<br/>(cột trace_parent)"| DB[(PostgreSQL)]
  DB -.->|relay đọc lại| K{{Kafka}}
  K -->|header traceparent| P[Payment]
  P -->|HTTP| B[Ngân hàng]
  P -->|Kafka| O
  O & I & P ==>|OTLP| COL[Collector<br/>che dữ liệu · chọn trace]
  COL --> T[Tempo]
  COL --> L[Loki]
  COL --> M[Prometheus]
  T & L & M --> G[Grafana]
```

## 🛠️ Giải quyết

Đứng ở `start/`. Bật PostgreSQL, Kafka và năm thứ để quan sát. Lần đầu tải các image, tổng khoảng 3,4 GB sau khi giải nén:

```powershell
docker compose up -d
```

Grafana ở <http://localhost:22000> (không cần đăng nhập, chỉ dùng cho máy cá nhân). `start/` và `solution/` dùng chung container, nên đổi thư mục thì chạy lại lệnh trên.

**Bước 0 — nếm cảnh hiện tại.** `Drill` tự bật ba service, đặt 100 đơn, rồi đóng vai khách gọi điện:

```powershell
dotnet run --project src/ShopFlow.Drill -- incident
```

Nó hỏi các kho dữ liệu về một mã đơn, tìm thêm khoảng nửa phút, và nhận về: 0 trace, 0 dòng log. Bạn đang ở chỗ của Khoa hôm qua.

Chạy test. Lúc đầu **15/23** test đỏ, mất khoảng 90 giây vì chúng đợi những thứ không bao giờ tới (khi xanh hết thì khoảng 30 giây):

```powershell
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `Telemetry/Telemetry.cs` | Đăng ký nghe trace, metric; gửi tới Collector |
| 2 | `Telemetry/MessageTrace.cs` | Chuyền trace qua header của Kafka |
| 3 | `Ordering/OrderBook.cs` | Giữ trace trong bảng outbox |
| 4 | `Ordering/OrderMetrics.cs`, `Telemetry/MetricTags.cs` | Metric nghiệp vụ, và danh sách nhãn được phép |
| 5 | `Telemetry/OrderScope.cs` | Mã đơn trên mọi span và dòng log |
| 6 | `Ordering/Program.cs`, `observability/collector.yaml` | Dữ liệu cá nhân: không ghi, và che ở Collector |
| 7 | `observability/collector.yaml` | Tail sampling |
| 8 | `Payment/Payments.cs` | Sửa đúng cái lỗi bạn vừa tìm ra |

### Bước 1: một địa chỉ để gửi

[`Telemetry.cs`](solution/src/ShopFlow.Telemetry/Telemetry.cs). Service chỉ biết **một** địa chỉ: Collector. Đổi Tempo sang sản phẩm khác, che thêm một trường, giữ ít trace hơn: sửa một file cấu hình, không build lại service nào.

Ba tín hiệu mang cùng tên `service.name`. Đó là thứ nối chúng lại với nhau trong Grafana.

**Bẫy: nguồn không ai nghe thì im lặng.** `ActivitySource` chưa được `AddSource` không báo lỗi gì, nó chỉ không tạo span. Lab gặp đúng cảnh này: gRPC client chèn một span của riêng nó (`Grpc.Net.Client`) vào giữa. Chưa đăng ký nguồn đó thì lời gọi tới Inventory đứng rời khỏi cây, vì span cha của nó không bao giờ được gửi. Test `No_span_hangs_loose` bắt lỗi này.

**Câu hỏi không của ai.** Relay hỏi database "có gì mới không?" 10 lần một giây. Mỗi câu thành một trace một span thì Tempo đầy rác. `ConfigureCommandFilter(_ => Activity.Current is not null)`: truy vấn không thuộc request nào thì không kể.

### Bước 2: qua Kafka

[`MessageTrace.cs`](solution/src/ShopFlow.Telemetry/MessageTrace.cs). Bên gửi ghi header `traceparent`, bên nhận đọc và bắt đầu span của mình làm **con** của span gửi. Header thiếu hoặc hỏng thì bắt đầu trace mới, không được văng lỗi: quan sát không được phép làm hỏng nghiệp vụ.

**Con hay link?** Lab xử lý từng message nên dùng quan hệ cha con, xem được cả câu chuyện trong một trace. Nhận **một lô** 100 message thì không được: một span chỉ có một cha. Khi đó dùng **span link**, tức là "có liên quan tới 100 trace kia".

### Bước 3: qua outbox

Đây là chỗ hầu hết hệ thống bị đứt. Request ghi message vào bảng rồi kết thúc. Lúc relay gửi đi thì `Activity.Current` là của relay, hoặc không có gì. Trace phải **nằm chờ trong bảng** cùng với message: thêm một cột `trace_parent`, ghi trong cùng transaction.

### Bước 4: metric nghiệp vụ

[`OrderMetrics.cs`](solution/src/ShopFlow.Ordering/OrderMetrics.cs). CPU và HTTP 500 cho biết **máy** khoẻ không. Bốn số này cho biết **công việc** có chạy không:

| Metric | Câu hỏi |
|---|---|
| `shopflow.orders.placed` theo `payment_method` | Khách còn đặt được hàng không? |
| `shopflow.orders.finished` theo `result` | Đơn có đi tới cuối không? |
| `shopflow.order.duration` | Khách chờ bao lâu? |
| `shopflow.orders.waiting` | Bao nhiêu đơn đang bị bỏ quên? |

Số cuối cùng là câu trả lời cho ticket. Lỗi im lặng thì không đếm được lỗi, chỉ đếm được **thứ đáng ra phải xong mà chưa xong**.

**Exemplar** là cầu nối từ metric sang trace. Khi ghi thời gian của một đơn, SDK nhớ kèm trace id của đúng đơn đó. Trên biểu đồ nó là một chấm, bấm vào là ra trace. Muốn có nó thì phải ghi metric **bên trong** span.

**Nhãn thì phải đếm trước.** Mỗi tổ hợp giá trị nhãn là một time series riêng, nằm trong RAM của Prometheus. `payment_method` có 3 giá trị. `customer_id` có hai triệu. Vì vậy [`MetricTags.cs`](solution/src/ShopFlow.Telemetry/MetricTags.cs) là **danh sách cho phép**: nhãn lạ bị bỏ trước khi rời service. Và `payment_method` được kiểm tra với danh sách có sẵn trước khi thành nhãn. Không thì người lạ trên internet tạo time series cho bạn.

### Bước 5: một cái tên cho mã đơn

[`OrderScope.cs`](solution/src/ShopFlow.Telemetry/OrderScope.cs). Chị Hà không có trace id, chị có **mã đơn**. Nên mọi span chính và mọi dòng log đều mang `order.id`, **một tên duy nhất** ở mọi service. Mã đơn nằm trong trace và log thì tốt. Nằm trong nhãn metric hay label của Loki thì là thảm hoạ.

### Bước 6: dữ liệu cá nhân

Log nằm 30 ngày, và cả công ty đọc được. Hai lớp:

1. **Đừng ghi.** Ghi `CustomerId`, không ghi email. Ai cần thì tra, và phải có quyền tra.
2. **Lưới an toàn ở Collector.** Ngân hàng trả lỗi `no gift card for an@example.com`. Câu đó chui vào exception, rồi vào log và vào trạng thái của span. Bạn không cấm được ngân hàng, nên [`collector.yaml`](solution/observability/collector.yaml) che mọi chuỗi trông như email.

**Bẫy: `validate` nói VALID mà không che gì.** Viết liền ba câu lệnh `span.attributes`, `span.status.message`, `spanevent.attributes` thành một danh sách thì Collector suy ra **một** context chung cho cả nhóm, là `spanevent`. Cả nhóm chạy một lần cho mỗi *event*, và span không có event nào thì không được che chút nào. Không có cảnh báo. Lab phát hiện ra vì nhìn vào dữ liệu trong Tempo. Tách thành hai nhóm là xong, và `CollectorTests` chạy Collector thật với đúng file cấu hình này.

### Bước 7: giữ trace nào?

1.000 đơn tạo khoảng 11.000 span, và 98% trong đó là đơn bình thường. Không ai xem.

- **Head sampling** quyết định ngay từ đầu, rất rẻ. Nhưng lúc đó chưa biết request này sẽ lỗi.
- **Tail sampling** đợi trace xong mới quyết định: lỗi thì giữ, chậm hơn 3 giây thì giữ, còn lại giữ một phần.

Cái giá của tail sampling: Collector giữ mọi span trong RAM suốt 10 giây, và **mọi span của một trace phải về cùng một Collector**. Chạy nhiều Collector thì cần thêm một lớp phía trước chia theo trace id (`load_balancing` exporter).

Metric thì **không bao giờ** được lấy mẫu. Nhờ đếm ở service trước khi bỏ bớt trace, "đơn/phút" vẫn đúng dù chỉ giữ 10% trace.

Thứ tự trong pipeline: `memory_limiter` đứng đầu, `tail_sampling` đứng sau khi che dữ liệu. Gom lô làm ở exporter: `batch` processor đã bị khai tử năm 2026.

### Bước 8: giờ thì sửa lỗi

Chạy lại `incident` và tự tìm trong Grafana trước khi đọc tiếp.

<details><summary>Lỗi nằm ở đâu?</summary>

Trace dừng ở `payment`: có `process orders.v1`, có `POST` tới ngân hàng thành công, nhưng **không có** `send payments.v1`. Log của span đó: `The bank answered requires_review, which we do not know`. Từ thứ sáu ngân hàng có thêm một trạng thái cho ví điện tử. Payment gặp giá trị lạ, ghi một dòng warning rồi `return`.

Sửa: gặp thứ không hiểu thì **phải có người biết**. Đơn chuyển sang `InReview`, khách nhìn thấy, và nhân viên có việc để làm.
</details>

### 📏 Số đo

Đo ngày **2026-12-27**, Windows 11, Docker qua Rancher Desktop (23 GB RAM), Release, mọi thứ trên cùng một máy.

**Từ một mã đơn tới service gây lỗi** (`Drill incident`):

| | Trước | Sau |
|---|---|---|
| Trace tìm được theo mã đơn | 0 | 1, đi qua 3 service |
| Dòng log tìm được theo mã đơn | 0 | 3, dòng cuối chỉ đúng nguyên nhân |
| Thời gian hỏi cả ba kho (máy hỏi) | – | 174 ms |
| Biểu đồ HTTP 5xx của 3 service | 0 lỗi | 0 lỗi: **vẫn xanh**, vì đúng là không có lỗi HTTP |

Bốn giờ của Khoa là lời kể trong ticket, không phải số đo. 174 ms là thời gian máy trả lời, người còn phải đọc và bấm.

**Giữ bao nhiêu trace** (`Drill load 1000 40`: 1.000 đơn, 40 đơn/giây, trong đó 20 đơn lỗi):

| Giữ phần bình thường | Span tới Collector | Span vào Tempo | Đơn lỗi còn trace | Đơn bình thường còn trace (xem 100 đơn) |
|---|---|---|---|---|
| 100% | 10.980 | 10.980 | 20/20 | 100/100 |
| 10% | 10.980 | 1.322 (**12%**) | **20/20** | 8/100 |

**Một nhãn `customer_id`** (`Drill cardinality 5000`: 5.000 khách, mỗi khách một đơn, một histogram 10 ngưỡng):

| Nhãn | Time series mới | Heap của Prometheus |
|---|---|---|
| `result` | 14 | +0,6 MB |
| `result`, `customer_id` (SDK giới hạn 2.000) | 26.014 | +60 MB |
| `result`, `customer_id` (nâng giới hạn) | 65.001 | +113 MB |

Mỗi khách tốn **13** series: 11 bucket, tổng, và số đếm. Hai triệu khách là 26 triệu series, cho **một** metric của **một** instance. Heap đọc ngay sau khi ghi nên chỉ cho biết cỡ, không phải số chính xác.

**Telemetry tốn bao nhiêu** (`Drill overhead 2`: 60 đơn/giây, CPU của chính process cho mỗi đơn):

| | Ordering | Inventory | Payment |
|---|---|---|---|
| Tắt | 5,21 / 5,23 ms | 0,73 / 0,36 ms | 4,66 / 3,85 ms |
| Bật | 5,83 / 5,70 ms | 0,55 / 0,99 ms | 4,48 / 4,64 ms |

Ordering tốn thêm khoảng **10%** CPU. Ở hai service kia, dao động giữa hai lần đo còn lớn hơn khác biệt, nên không kết luận được. Khi dồn tải tối đa trên máy này, thông lượng giảm khoảng một nửa (1.413 và 1.022 đơn/giây khi tắt, 668 và 509 khi bật). Con số đó gồm cả CPU mà Collector, Tempo, Loki, Prometheus giành mất. Trên production chúng chạy ở máy khác.

**RAM** của phần quan sát sau các lần đo: Tempo 381 MB, Grafana 276 MB, Loki 168 MB, Prometheus 131 MB, Collector 81 MB. Tổng khoảng **1 GB**.

## ⚖️ So sánh phương án

| | **Grafana stack** (Tempo, Loki, Prometheus) | Elastic | Application Insights |
|---|---|---|---|
| Mạnh nhất ở | Rẻ khi dữ liệu lớn: Loki chỉ đánh index label, không đánh index nội dung | Tìm toàn văn trong log | Không phải vận hành gì, hợp với Azure và .NET |
| Yếu ở | Phải tự chạy và học ba ngôn ngữ truy vấn | Index mọi thứ nên tốn đĩa và RAM | Trả tiền theo GB, dữ liệu nằm ở Azure |
| Gửi dữ liệu vào | OTLP | OTLP | Azure Monitor OpenTelemetry Distro |
| Hợp khi | Đã có Kubernetes và người trực | Đã có Elastic cho tìm kiếm, log là chính | Hệ thống chạy trên Azure, team nhỏ |

Lựa chọn này **đổi lại được**, vì code chỉ biết OpenTelemetry. Phần khó đổi là dashboard và alert.

| Gửi thẳng hay qua Collector? | Gửi thẳng | Qua Collector |
|---|---|---|
| Số thứ phải chạy | Ít hơn một | Thêm một, và nó phải sống |
| Che dữ liệu, đổi nơi lưu | Sửa và deploy mọi service | Sửa một file |
| Tail sampling | Không làm được | Được |

**Khi nào không cần:**

- **Một ứng dụng, một database:** log có cấu trúc và Application Insights là đủ. Trace xuyên service chỉ đáng tiền khi có nhiều service.
- **Tail sampling:** mỗi giây chỉ vài chục trace nhỏ thì cứ giữ hết. Bỏ bớt chỉ thêm việc và thêm lúc "tìm không ra".
- **Tự tạo span cho từng method:** đừng. HTTP, gRPC, SQL, message là đủ kể chuyện. Quá nhiều span thì trace vừa đắt vừa khó đọc.
- **Máy cá nhân:** Aspire Dashboard (như ở `system/`) đủ dùng, không cần bảy container.

## 💥 Break & Fix

### Break 1: `customerId` làm nhãn metric

Marketing hỏi "khách nào chờ lâu nhất?". Thêm một nhãn là xong, đúng không? Bộ đo có sẵn ba phiên bản của cùng một metric:

```powershell
dotnet run --project src/ShopFlow.Drill -- cardinality 5000
```

Kết quả ở bảng trên: từ 14 lên 65.001 series. Và phiên bản ở giữa nguy hiểm theo kiểu khác: SDK .NET giới hạn **2.000** tổ hợp mỗi metric. Khách thứ 2.001 trở đi bị gộp hết vào một series `otel_metric_overflow="true"`. Prometheus sống, nhưng biểu đồ theo khách **sai** mà trông vẫn bình thường.

Giờ gỡ lớp bảo vệ: trong `MetricTags.cs`, xoá `TagKeys = [...]`, rồi chạy `dotnet test`. Test `A_customer_id_never_becomes_a_time_series` đỏ.
**Fix:** trả lại danh sách. Câu hỏi của Marketing là câu hỏi cho **database**: `select customer_id … order by`. Hoặc cho trace: `{ span.order.id != nil && duration > 3s }`. Metric trả lời "bao nhiêu", không trả lời "ai".

### Break 2: mất trace ở outbox

Trong `OrderBook.AddAsync`, thay `P((object?)Activity.Current?.Id ?? DBNull.Value)` bằng `P(DBNull.Value)`. Nghiệp vụ vẫn chạy đúng, không ai thấy gì. Chạy `incident`:

```text
Order SF-ESM6RXRC: 2 trace(s), 3 log lines

  Trace 1ae11c09…: 3 spans, 2 services
        0 ms     53 ms  ordering   send orders.v1
       53 ms     38 ms  payment      process orders.v1
       53 ms     35 ms  payment        POST

  Trace 3e435d4a…: 5 spans, 2 services
        0 ms      4 ms  ordering   POST /orders
```

Ai bắt đầu từ request của khách sẽ thấy một trace ngắn, xanh, kết thúc ở Ordering. Đúng là "service em bình thường". Payment nằm ở một trace khác mà không ai biết để mở. Lab vẫn tìm ra cả hai nhờ `order.id`: đó là lý do mã nghiệp vụ phải có mặt trên span, chứ không chỉ dựa vào trace id.
**Fix:** trả lại dòng cũ. Test `The_trace_survives_the_outbox` canh chỗ này.

### Break 3: tắt Collector

Khi `Drill run` đang chạy, ở cửa sổ khác:

```powershell
docker compose stop collector
```

Đơn hàng **vẫn chạy bình thường**: SDK gửi ở nền, thất bại thì bỏ. Nhưng biểu đồ thì trống. Biểu đồ trống không có nghĩa là không có đơn, nên alert phải có cả điều kiện "không có dữ liệu" (`absent(...)`). Bật lại bằng `docker compose start collector`. Trace và log của khoảng giữa thì mất, còn counter thì tự đúng lại vì nó gửi **tổng cộng dồn**.

## 🔭 Quan sát

Cho cửa hàng chạy, 5 đơn mỗi giây (dừng bằng Ctrl+C):

```powershell
dotnet run --project src/ShopFlow.Drill -- run 5
```

Mở <http://localhost:22000> và đi đúng đường này. Đây là bài tập chính của lab, làm tới khi quen tay:

1. **Biểu đồ → trace.** Ở *From placed to finished*, rê chuột vào một chấm xanh, bấm **Query with Tempo**.
2. **Trace → log.** Bấm vào `payment process orders.v1`, rồi nút **Related logs**. Loki mở bên cạnh, đã lọc theo trace id.
3. **Log → trace.** Ở bảng *Warnings and errors*, mở một dòng `requires_review`, bấm **Open the trace**.
4. **Từ mã đơn.** *Explore → Tempo → TraceQL*: `{ span.order.id = "SF-…" }`. Hoặc Loki: `{service_name=~".+"} | order_id="SF-…"`.

Muốn xem cùng thứ đó ở dạng chữ:

```powershell
dotnet run --project src/ShopFlow.Drill -- find SF-XXXXXXXX
```

Ai canh người canh? Collector có số liệu của chính nó ở <http://localhost:22088/metrics>. Đáng đặt alert: `otelcol_exporter_send_failed_spans` và `otelcol_processor_tail_sampling_sampling_trace_dropped_too_early`.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `solution/`: 23/23 xanh.
- [ ] `Drill incident`: đơn kẹt có **một** trace qua 3 service, và dòng cuối cùng chỉ đúng nguyên nhân.
- [ ] Bấm được từ biểu đồ sang trace sang log mà không gõ chữ nào.
- [ ] Tìm `an.nguyen@example.com` trong Loki không ra gì: `{service_name=~".+"} |= "@example.com"`.
- [ ] Bạn giải thích được vì sao cả ba biểu đồ HTTP 5xx đều xanh khi đơn đang kẹt.

Giữ 10% trace bình thường rồi đo lại (đóng cửa sổ là biến môi trường mất theo):

```powershell
$env:SAMPLE_PERCENT = "10"; docker compose up -d collector
```

```powershell
dotnet run --project src/ShopFlow.Drill -- load 1000 40
```

Dọn dẹp, xoá luôn dữ liệu của lab:

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Khách đưa một mã đơn đang kẹt. Bạn tìm service lỗi trong 5 phút thế nào?</summary>

Tôi tìm trace theo mã đơn, vì mọi span chính đều mang `order.id`. Nhìn xem câu chuyện **dừng ở đâu**: span nào đáng ra phải có mà không có. Từ span cuối cùng tôi mở log của trace đó để biết lý do. Sau đó tôi quay lại metric để biết bao nhiêu đơn khác cũng bị, và từ khi nào. Không có trace thì tìm log theo mã đơn, và ghi lại việc phải vá chỗ đứt.
</details>

<details><summary>2. Trace đi qua Kafka bằng cách nào? Còn qua outbox?</summary>

Bên gửi ghi `traceparent` vào header của message, bên nhận đọc ra làm span cha. Outbox thì thêm một cột, ghi trong cùng transaction với đơn hàng, vì khi relay gửi thì request đã kết thúc. Xử lý theo lô thì dùng span link, vì một span chỉ có một cha.
</details>

<details><summary>3. Head sampling hay tail sampling?</summary>

Head sampling rẻ, không giữ trạng thái, nhưng quyết định trước khi biết request có lỗi. Tail sampling giữ được mọi lỗi và mọi request chậm. Cái giá là Collector phải giữ span trong RAM tới khi quyết định, và mọi span của một trace phải về cùng một Collector. Lưu lượng rất lớn thì kết hợp: head trước để đỡ tải, tail sau để chọn.
</details>

<details><summary>4. Cardinality là gì, và vì sao nó làm sập Prometheus?</summary>

Là số tổ hợp giá trị nhãn. Mỗi tổ hợp là một time series, và series đang hoạt động nằm trong RAM. Histogram còn nhân thêm số bucket. Tôi đo được: thêm `customer_id` cho 5.000 khách, 14 series thành 65.001. Nên nhãn chỉ dùng cho tập giá trị nhỏ và biết trước, còn id thì để trong trace và log.
</details>

<details><summary>5. Mọi biểu đồ đều xanh mà khách vẫn phàn nàn. Thiếu cái gì?</summary>

Thiếu metric nghiệp vụ. CPU và HTTP 500 không thấy được công việc bị bỏ quên. Tôi thêm số đơn đặt, số đơn xong, thời gian từ đặt tới xong, và quan trọng nhất là số đơn chờ quá lâu. Alert đặt trên số cuối cùng.
</details>

<details><summary>6. Làm sao để dữ liệu cá nhân không lọt vào log?</summary>

Trước hết là không ghi: dùng id thay cho email. Sau đó có lưới an toàn ở Collector che theo mẫu, vì thư viện và đối tác vẫn có thể làm lọt. Và phải có test chạy dữ liệu thật qua cấu hình thật. Tôi từng thấy cấu hình được báo hợp lệ mà không che gì. Hash không phải là ẩn danh khi tập giá trị nhỏ, như số điện thoại: thử hết là ra.
</details>

<details><summary>7. Collector chết thì sao?</summary>

Nghiệp vụ không bị ảnh hưởng, vì SDK gửi ở nền và bỏ khi hàng đợi đầy. Tôi mất tầm nhìn trong lúc đó, nên cần alert "không có dữ liệu". Production thì chạy nhiều bản, và nếu có tail sampling thì cần một lớp chia theo trace id ở phía trước.
</details>

<details><summary>8. Metric, log, trace: chỉ được chọn một thì chọn gì?</summary>

Tuỳ hệ thống. Một ứng dụng thì log có cấu trúc. Nhiều service gọi nhau thì trace, vì câu hỏi khó nhất là "ở đâu". Nhưng muốn **được đánh thức** lúc 3 giờ sáng cho đúng việc thì cần metric. Tôi sẽ nói rõ là ba thứ này trả lời ba câu hỏi khác nhau.
</details>

**STAR mẫu:** *S* — đơn ví điện tử bị kẹt nhiều ngày, mọi dashboard đều xanh, ghép log bằng tay mất 4 giờ cho một đơn. *T* — từ một mã đơn tìm ra service lỗi trong 5 phút, và tự phát hiện lần sau. *A* — đưa OpenTelemetry vào ba service, chuyền trace qua Kafka và outbox, gắn mã đơn vào mọi span và log, thêm metric "đơn chờ quá lâu", che email ở Collector, tail sampling để giữ mọi trace lỗi. *R* — một truy vấn chỉ ra Payment bỏ qua một trạng thái mới của ngân hàng; chỉ phải lưu 12% số span mà 20/20 đơn lỗi vẫn còn trace; service chính tốn thêm khoảng 10% CPU.

## 📚 Đọc thêm

- ⭐ [OpenTelemetry .NET](https://opentelemetry.io/docs/languages/dotnet/) — bắt đầu từ đây; ba tín hiệu đều đã ổn định.
- ⭐ [Traces: best practices](https://opentelemetry.io/docs/languages/dotnet/traces/best-practices/) và [Metrics: best practices](https://opentelemetry.io/docs/languages/dotnet/metrics/best-practices/) — bản .NET; giới hạn 2.000, exemplar.
- ⭐ [Collector](https://opentelemetry.io/docs/collector/) và [Scaling the Collector](https://opentelemetry.io/docs/collector/scaling/) — vì sao tail sampling khó nhân bản.
- ⭐ [Sampling](https://opentelemetry.io/docs/concepts/sampling/) — head, tail, và khi nào đừng lấy mẫu.
- [Tail sampling processor](https://github.com/open-telemetry/opentelemetry-collector-contrib/tree/main/processor/tailsamplingprocessor) — mọi loại policy, `decision_wait`, decision cache.
- [Batching migration](https://opentelemetry.io/blog/2026/collector-batching-migration/) — `batch` processor bị khai tử, thay bằng gì.
- [Context propagation](https://opentelemetry.io/docs/concepts/context-propagation/) và [Messaging spans](https://opentelemetry.io/docs/specs/semconv/messaging/messaging-spans/) — cha con hay link.
- [Handling sensitive data](https://opentelemetry.io/docs/security/handling-sensitive-data/) — trách nhiệm là của bạn, không phải của OpenTelemetry.
- [Metric and label naming – Prometheus](https://prometheus.io/docs/practices/naming/) và [Instrumentation](https://prometheus.io/docs/practices/instrumentation/) — đơn vị, nhãn, cardinality.
- [Cardinality – Loki](https://grafana.com/docs/loki/latest/get-started/labels/cardinality/) — label và structured metadata.
- [Trace to logs – Grafana](https://grafana.com/docs/grafana/latest/datasources/tempo/configure-tempo-data-source/) — cấu hình các đường nối.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| Vừa đặt đơn, tìm trong Tempo chưa thấy | SDK gửi mỗi 5 giây, tail sampling đợi 10 giây, và tìm kiếm của Tempo bỏ qua các span mới nhất (mặc định 30 giây, lab đặt 5) | Đợi khoảng 20 giây. Mở bằng trace id thì thấy sớm hơn |
| Span đứng rời, không có cha | Nguồn của span cha chưa được `AddSource` | Đăng ký nguồn đó; với gRPC client là `Grpc.Net.Client` |
| Tự tạo span mà không thấy đâu | `StartActivity` trả `null` vì không ai nghe | `AddSource` đúng tên |
| Biểu đồ đọng số cũ vài phút sau khi service tắt | Metric được đẩy vào nên Prometheus không biết service đã tắt; giá trị cuối còn hiện 5 phút | `last_over_time(x[15s])` cho gauge |
| `rate()` bằng 0 dù vừa có một đơn | Series mới xuất hiện với giá trị 1, `rate` cần ít nhất hai điểm | Đợi đơn kế tiếp, hoặc khởi tạo counter bằng `Add(0)` |
| Đặt `traceparent` rồi mà bên nhận vẫn là trace mới | Chuỗi hỏng, `TryParse` trả `false` | Dùng nguyên `Activity.Id`, đừng tự ghép |
| `port 5300 is taken` khi chạy Drill | Bạn đang tự chạy Ordering | Tắt nó, Drill tự bật ba service |
| Test tắt host rất chậm (10 giây mỗi lần) | OTLP exporter cố gửi nốt tới nơi không có ai | `OTEL_EXPORTER_OTLP_TIMEOUT` ngắn trong test |
| Payment im lặng gần một phút sau khi bị kill | Kafka giữ partition cho consumer cũ tới hết session timeout (45 giây) | Tắt êm (Ctrl+C), hoặc giảm timeout như trong compose của lab |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
