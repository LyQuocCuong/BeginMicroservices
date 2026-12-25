# Lab 08 — Từ gọi API sang event: "Thêm Notification mà phải sửa Ordering"

> Module 1 – Giao tiếp · ~3,5 giờ · Yêu cầu: Docker, Lab 02; nên ôn BeginRabbitMQ Lab 07, 17 và BeginDDD Lab 28, 29 · Jira: [`TECH-222`](https://henryit.atlassian.net/browse/TECH-222)

## 🎫 Ticket

**SF-4081** · Người yêu cầu: **Linh (PO)** và **Tuấn (Tech Lead)** · Ưu tiên: **High**

> **Linh:** tối qua service tích điểm hỏng 40 phút, và **40 phút đó không ai mua được hàng**. Điểm thưởng thì liên quan gì tới việc bán hàng?
> **Tuấn:** vì checkout gọi lần lượt Catalog, Inventory, Payment, Notification, Loyalty. Tuần sau team Analytics cũng muốn biết có đơn
> mới, lại phải sửa Ordering lần nữa. **Tách ra: checkout chỉ chờ thứ thật sự cần chờ, và team mới tự gắn vào mà không phải nhờ Ordering.**

**Nhiệm vụ:** chọn bước phải đồng bộ, chuyển phần còn lại sang event mà không mất event nào, và viết hợp đồng cho event đó.

## 🔍 Vì sao vấn đề này xảy ra

Gọi nối tiếp tạo ra hai loại dính nhau:

- **Temporal coupling** (dính về thời gian): mọi service phải sống **cùng lúc** thì khách mới mua được hàng.
- **Dính về code**: Ordering phải biết tên, địa chỉ, API của mọi team quan tâm tới đơn hàng.

Độ sẵn sàng của chuỗi gọi là **tích** của từng mắt xích (Lab 00). Mỗi service đạt 99,9% trong 30 ngày:

```text
1 lời gọi    0,999¹  = 99,90%  →  43 phút khách không đặt được hàng
5 lời gọi    0,999⁵  = 99,50%  → 216 phút
10 lời gọi   0,999¹⁰ = 99,00%  → 430 phút
```

Từ "event" lại được dùng cho ba việc khác nhau:

| Kiểu | Event chứa gì | Ở ShopFlow |
|---|---|---|
| **Event notification** (event mỏng) | "Đơn 42 vừa được đặt", cần gì thì gọi lại mà hỏi | Break 1 của lab |
| **Event-carried state transfer** (event dày) | Đủ dữ liệu để bên nhận làm việc mà không gọi lại | `order-placed`, `price-changed` |
| **Event sourcing** | Event là nơi lưu **gốc** của dữ liệu, trạng thái tính ra từ đó | Không dùng ở đây (BeginDDD Lab 32) |

```mermaid
flowchart LR
  C((Khách)) -->|POST /checkout| O[Ordering]
  O ==>|chờ: giữ hàng| I[Inventory]
  O -.->|order-placed| X{{shopflow.orders}}
  X -.-> P[Payment] & N[Notification] & L[Loyalty] & F[Fraud] & A[Analytics<br/>team mới]
  P -.->|payment-settled| O
  K[Catalog] -.->|price-changed<br/>heartbeat| O
```

Nét đậm là chờ, nét đứt là event.

## 🛠️ Giải quyết

Vào `start/`, chạy test (test tự bật PostgreSQL và RabbitMQ bằng Testcontainers, khoảng 3 phút). Lúc đầu 32/41 test đỏ:

```powershell
cd labs/08-sync-to-events/start
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `ShopFlow.Ordering/Checkout.cs` | Chỉ chờ Inventory; lưu đơn và phát event trong một commit |
| 2 | `ShopFlow.Messaging/Outbox.cs` | Gắn message vào transaction, gửi sau commit |
| 3 | `ShopFlow.Ordering/Prices.cs` | Luật cho giá cũ |
| 4 | `ShopFlow.Ordering/Prices.cs` | Event giá đến muộn không ghi đè giá mới |
| 5 | `contracts/ordering.asyncapi.yaml` | Mô tả `OrderPlaced` |
| 6 | `ShopFlow.Services/OrderWork.cs` | Nhận trùng mà không làm hai lần |
| 7 | `ShopFlow.Services/Subscribers.cs` | Thêm team Analytics |

Nên làm 3 → 4 → 2 → 1 → 6 → 5 → 7. TODO 3 không cần Docker.

### 1. Bước nào phải chờ?

Với từng bước, hỏi: **"câu trả lời của nó có làm thay đổi điều tôi nói với khách ngay lúc này không?"**

| Bước | Có phải chờ? | Vì sao |
|---|---|---|
| Lấy giá | Không | Ordering có bản sao giá (bước 3) |
| **Giữ hàng** | **Có** | "Hết hàng" phải nói ngay; nhận đơn rồi huỷ thì mất khách |
| Trừ tiền | Không, ở ShopFlow | Đơn ở `Pending` vài giây. Bị từ chối thì huỷ đơn và trả hàng |
| Gửi mail, cộng điểm | Không | Chỉ là hệ quả của đơn |

Trừ tiền là câu hỏi **kinh doanh**: vé máy bay giữ chỗ 10 phút thì có thể phải chờ; đơn hàng giao ngày mai thì không.

### 2. Đơn và event: cùng một transaction

Lưu đơn xong mới gửi event thì process chết ở giữa là mất event. Gửi trước thì transaction lỗi là có event **ma**. Bạn đã tự viết outbox ở
BeginRabbitMQ Lab 17 và BeginDDD Lab 28; ở đây Wolverine lo bảng, vòng gửi lại và dọn dẹp. Phần mình viết chỉ còn
[`Outbox.cs`](solution/src/ShopFlow.Messaging/Outbox.cs):

```csharp
bus.EnlistInOutbox(new DatabaseEnvelopeTransaction((IMessageDatabase)runtime.Storage, tx));
await work(tx, bus);          // INSERT đơn + PublishAsync: event cũng là một INSERT qua tx
await tx.CommitAsync(ct);
_ = SendAsync(bus);           // cố ý KHÔNG await
```

Dòng cuối quan trọng: `FlushOutgoingMessagesAsync` **chờ lần gửi đầu tiên**. RabbitMQ tắt hẳn thì lỗi về nhanh, nhưng RabbitMQ bị **treo** thì khách
đứng chờ cùng (bản có `await` chạy hết timeout 30 giây của test). Event đã nằm an toàn trong database, không cần bắt khách chờ broker.

### 3. Bản sao giá và luật cho giá cũ

Ordering giữ đúng ba cột của Catalog: `sku`, `amount`, `version`. Lần đầu lấy nguyên bảng giá qua HTTP, sau đó nghe event `price-changed`.

Bẫy: một sản phẩm ba tuần không đổi giá thì ba tuần không có event. Làm sao phân biệt "giá không đổi" với "đường event bị đứt"? Cả hai đều im
lặng. Vì vậy Catalog gửi **heartbeat** mỗi 30 giây: "tới 9:30 tôi đã kể hết". Tuổi bản sao là tuổi của **đường event**. Luật thống nhất với Linh:

| Tuổi bản sao | Làm gì |
|---|---|
| ≤ 5 phút | Dùng luôn, không gọi ai |
| > 5 phút | Hỏi Catalog |
| > 5 phút, Catalog không trả lời | Bán theo giá bản sao tới 60 phút, ghi `prices_as_of` vào đơn |
| > 60 phút, Catalog không trả lời | Từ chối (503) |

Con số 5 và 60 do kinh doanh chọn. Điều quan trọng là **có luật viết ra** và có test.

### 4. Message đến sai thứ tự

Event giá 20 USD được retry nên đến sau event 30 USD. Ai đến sau thắng là giá bị lùi. Event mang `version`, bản cao hơn thắng, giống bảng tồn
kho ở Lab 02.

### 5. Hợp đồng: AsyncAPI, CloudEvents, không dùng chung DLL

- **AsyncAPI** với event giống như OpenAPI với REST: kênh nào, message gì, field nào bắt buộc. File
  [`ordering.asyncapi.yaml`](solution/contracts/ordering.asyncapi.yaml) dùng bản 3.1.0.
- **CloudEvents** là bộ metadata chung cho mọi event: `id`, `source`, `type`, `time`… Wolverine bật bằng `InteropWithCloudEvents()`.
- `type` là `com.shopflow.ordering.order-placed.v1`, không phải tên class C#. Mỗi service **tự khai báo record của mình** với đúng `type` đó và
  chỉ lấy field nó cần. Không có thư viện chung nào phải nâng cấp cùng lúc.

`WireContractTests` lấy exchange và routing key **từ file YAML**, nghe message thật rồi so với schema: gửi field chưa ghi trong tài liệu là đỏ.

### 6. Nhận hai lần vẫn đúng

RabbitMQ và outbox đều chỉ hứa **at least once**. Có hai kiểu trùng:

| Trùng kiểu | Ai chặn |
|---|---|
| Cùng message gửi lại (cùng `id`) | Inbox của Wolverine, nhớ `id` trong 5 phút |
| Cùng **đơn** trong một message mới (phát lại, replay sau vài giờ) | Khoá nghiệp vụ: `PRIMARY KEY (order_id)` + `ON CONFLICT DO NOTHING` |

Kiểm tra "có chưa?" rồi mới ghi là chưa đủ: mười bản đến cùng lúc đều thấy "chưa có". Khoá chính mới là trọng tài. Với cổng thẻ thật, phải gửi
kèm `orderId` làm idempotency key, vì lời gọi ra ngoài xảy ra trước khi khoá chính kịp lên tiếng.

### 7. Team mới tự gắn vào

Mỗi service có **queue riêng**, tự gắn vào exchange `shopflow.orders`. Ordering chỉ biết exchange, không biết ai đang nghe. Thêm Analytics là một
dòng trong code của họ; test `A_new_team_joins_while_Ordering_keeps_running` chứng minh Ordering không hề khởi động lại.

Queue chỉ nhận event **từ lúc được tạo**. Cần cả đơn của tháng trước thì phải lấy bằng cách khác, hoặc dùng Kafka (Lab 09).

### 8. Tự tay chạy

Từ thư mục lab, bật PostgreSQL và RabbitMQ (cổng 20832, 20872, 20873), rồi vào `solution/` (hoặc `start/` khi đã xong) bật 8 service.
Ctrl+C để tắt hết:

```powershell
docker compose up -d --wait
cd solution
dotnet run --project src/ShopFlow.Load -c Release -- up
```

Ở cửa sổ khác, đặt một đơn, xem lại nó (`Pending`, vài giây sau là `Paid`), rồi đổi một giá:

```powershell
$id = [guid]::NewGuid()
Invoke-RestMethod http://localhost:5180/checkout -Method Post -ContentType application/json -Body (@{ orderId = $id; customerId = 'C-1'; lines = @(@{ sku = 'SKU-001'; quantity = 2 }) } | ConvertTo-Json -Depth 3)
Invoke-RestMethod http://localhost:5180/orders/$id
Invoke-RestMethod http://localhost:5181/prices/SKU-001 -Method Put -ContentType application/json -Body '{ "amount": 15 }'
```

### 📏 Số đo

Đo ngày 25/12/2026: Windows 11, 32 luồng CPU, PostgreSQL và RabbitMQ trong Docker, bản Release, 16 khách đặt liên tục, mỗi kịch bản 3 lần. Độ trễ
Payment 120 ms, Notification 60 ms, Loyalty 20 ms là **giả lập**. Máy lúc đo **đang bận việc khác**, nên hãy so hai cột với nhau, đừng coi là con số
tuyệt đối. Tự chạy: `dotnet run --project src/ShopFlow.Load -c Release -- latency` (hoặc `outage`, `availability`, `thin`; tắt `up` trước).

| | Gọi nối tiếp | Event |
|---|---|---|
| Khách chờ, p50 | 266–270 ms | **40–55 ms** |
| Khách chờ, p99 | 302–418 ms | 68–108 ms |
| Đơn mỗi giây | 60 | 283–385 |
| Loyalty chết 5 giây: đơn nhận được | **0** (48 khách gặp lỗi) | **1.760–1.912**, 0 lỗi |
| … thẻ bị trừ mà không có đơn | **48** | 0 |
| … khi Loyalty sống lại | – | đuổi kịp sau 6,4–7,7 s, thiếu 0, trùng 0 |
| Mỗi service lỗi 1%, 10.000 đơn: tính ra | 0,99⁵ = 95,10% | 0,99¹ = 99,00% |
| … đo được | 94,82–95,47% | 98,90–99,07% |

**Đọc cả mặt trái:** việc không biến mất, nó chỉ dời ra sau lưng khách. Khi ngừng đặt hàng, Payment còn làm thêm **4,0–7,4 giây** mới hết. Lúc máy rảnh hơn
(chạy thử, không phải số chính thức), checkout nhận 643–953 đơn/s thì Payment tụt lại tới 15,6–25,7 giây: **checkout càng nhanh, hàng đợi càng dài.**
Cần tăng số bản chạy của consumer (Lab 29) chứ không phải tối ưu checkout.

## ⚖️ So sánh phương án

**Báo cho team khác bằng cách nào?**

| | Gọi đồng bộ | Event mỏng | **Event dày** (lab này) |
|---|---|---|---|
| Bên nhận hỏng | Checkout hỏng theo | Không sao | Không sao |
| Bên gửi hỏng | — | Bên nhận **cũng dừng**, vì không hỏi lại được | Bên nhận vẫn làm tiếp |
| Tải lên Ordering | 1 lời gọi mỗi bên nhận | N lượt đọc ngược cho mỗi đơn | 0 |
| Dữ liệu bên nhận thấy | Mới nhất | Mới nhất, có thể **đã khác** lúc event xảy ra | Đúng lúc event xảy ra |
| Đổi cấu trúc dữ liệu | Theo version API | Dễ | **Khó**: mọi field đều có thể đang được dùng |
| Dữ liệu nhạy cảm | Kiểm soát ở API | Kiểm soát ở API | Nằm trong queue, inbox, log, backup của mọi bên |

**Cái giá của event dày** nằm ở hai dòng cuối. Giữ cho nó không phình ra: chỉ đưa **sự thật về đơn hàng** tại thời điểm đó; không đưa dữ liệu
cá nhân (ở đây chỉ có `customerId`, Notification tự giữ email); dữ liệu lớn hoặc chỉ một bên cần thì để link, khi đó event mỏng lại đúng.

**Choreography tới mức nào thì mất kiểm soát?** Choreography là các service tự phản ứng với event của nhau, không ai chỉ huy. Với
`order-placed → payment-settled → order-cancelled → trả hàng`, luồng còn vẽ được trên một dòng. Nên chuyển sang orchestration (một nơi
điều khiển, Lab 15) khi gặp một trong các dấu hiệu:

- Không ai trả lời được "đơn này đang ở bước nào?" nếu không mở log của bốn service.
- Bước sau phải chờ **nhiều** bước trước, hoặc có hẹn giờ, chờ người duyệt.
- Event bắt đầu mang nghĩa ra lệnh ("OrderPlaced để Payment trừ tiền") và bên gửi trông chờ một kết quả cụ thể. Khi đó nó là command.

**Khi nào không cần:** hai service, một team, cùng nhịp release thì một lời gọi có timeout (Lab 07) dễ hiểu và dễ debug hơn nhiều. Người dùng cần
kết quả ngay thì cũng đừng đẩy qua event rồi bắt giao diện hỏi vòng. Dữ liệu sai vài giây là không chấp nhận được (số dư, chỗ ngồi cuối cùng)
thì gọi thẳng nơi giữ dữ liệu gốc.

Quyết định đầy đủ: [ADR-009](solution/docs/ADR-009-one-synchronous-step-one-fat-event.md).

## 💥 Break & Fix

### Break 1: event chỉ có `orderId`

"Gửi mỗi mã đơn cho gọn, ai cần gì thì hỏi." Lệnh dưới tắt 5 consumer, đặt 3.000 đơn rồi bật lại, lần lượt với event mỏng và dày:

```powershell
dotnet run --project src/ShopFlow.Load -c Release -- thin
```

| 3.000 đơn, 5 consumer (3 lần đo) | Event mỏng | Event dày |
|---|---|---|
| Lượt gọi ngược về Ordering | **15.000** (5 mỗi đơn) | **0** |
| CPU Ordering dùng trong lúc đó | 14,2–16,5 s | 6,1–8,1 s |
| Queue cạn sau | 19,6–26,9 s | 17,5–22,9 s |

Ordering tốn gấp đôi CPU trở lên, mà thời gian cạn queue chỉ chậm hơn 2–4 giây: trên một máy, nút thắt là chỗ khác.

Hậu quả nặng hơn: **Ordering tắt thì consumer cũng dừng**. Test `A_thin_event_ends_in_the_dead_letter_queue_while_Ordering_is_down` cho thấy
message hết lượt retry rồi vào dead-letter queue. Temporal coupling vừa bỏ ở checkout đã quay lại theo chiều ngược.
**Fix:** đưa vào event thứ mà đa số bên nhận cần.

### Break 2: tin inbox của framework là đủ

Trong `solution/`, bỏ `PRIMARY KEY` ở `Journal.Tables`, bỏ `ON CONFLICT (order_id) DO NOTHING` và dòng `KnowsAsync` rồi chạy test. Test
`The_same_message_delivered_twice_counts_once` **vẫn xanh**, vì inbox chặn được. Hai test còn lại của `DuplicateTests` đỏ: khách được cộng điểm
nhiều lần. Đây là lỗi hay gặp vì demo nào cũng chỉ thử kiểu trùng thứ nhất.

### Break 3: checkout cũ trừ tiền rồi báo lỗi

Chạy `outage`: cả 48 khách nhận lỗi đều **đã bị trừ tiền**, vì Loyalty đứng sau Payment và người viết chuỗi gọi quên hoàn tiền. Với event, đơn đã lưu
thì mọi hệ quả rồi sẽ xảy ra.

## 🔭 Quan sát

- RabbitMQ UI: `http://localhost:20873` (`shopflow` / `shopflow_dev`), tab *Queues*. **Độ dài queue** là số việc đang nợ: tăng mãi nghĩa là consumer
  không theo kịp, dù checkout vẫn xanh. Đây là chỉ số phải có cảnh báo.
- `wolverine-dead-letter-queue`: phải bằng 0. Khác 0 là có đơn chưa được cộng điểm hay gửi mail, và **không khách nào nhận lỗi** để báo cho bạn.
- `SELECT count(*) FROM wolverine.wolverine_outgoing_envelopes` trong database `ordering`: event đã commit mà chưa gửi. Bình thường gần 0.
- `SELECT now() - as_of FROM price_feed`: tuổi của bản sao giá. Quá 5 phút là checkout bắt đầu gọi Catalog trở lại.
- `done_at - placed_at` trong bảng `journal`: khách chờ email bao lâu, tức là "latency" thật của phần chạy nền.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 41/41 xanh.
- [ ] `outage`: 0 khách gặp lỗi khi Loyalty chết, sau đó `missing 0, counted twice 0`.
- [ ] `thin`: 15.000 lượt gọi ngược với event mỏng, 0 với event dày.
- [ ] Giải thích được vì sao không `await` bước gửi sau commit, và vì sao bản sao giá cần heartbeat.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (xoá container **và** dữ liệu của lab):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Bước nào của checkout bắt buộc đồng bộ?</summary>

Bước mà câu trả lời làm thay đổi điều nói với khách ngay lúc đó. Ở ShopFlow là giữ hàng. Trừ tiền tuỳ nghiệp vụ: nếu chấp nhận trạng thái "đang xử
lý" thì chuyển sang event, kèm bước huỷ và trả hàng khi bị từ chối. Mail, điểm thưởng, thống kê luôn là bất đồng bộ.
</details>

<details><summary>2. Năm service nối tiếp, mỗi cái 99,9%. Độ sẵn sàng là bao nhiêu?</summary>

0,999⁵ ≈ 99,5%, khoảng 216 phút lỗi trong 30 ngày thay vì 43. Phép nhân giả định lỗi độc lập; thực tế chúng chung mạng, chung database nên chỉ là
ước lượng. Cách tăng hiệu quả nhất là bớt mắt xích phải chờ, rồi mới tới retry và nâng từng service.
</details>

<details><summary>3. Event mỏng hay event dày?</summary>

Mặc định dày vừa đủ: sự thật về đơn hàng tại thời điểm đó, để bên nhận không phải gọi lại. Mỏng khi dữ liệu lớn, nhạy cảm, hoặc bên nhận buộc phải có
bản mới nhất. Cái giá của dày là khó bỏ field và dữ liệu bị nhân bản; cái giá của mỏng là tải ngược và phụ thuộc vào việc bên gửi còn sống.
</details>

<details><summary>4. Làm sao để không bao giờ có đơn mà thiếu event?</summary>

Outbox: ghi đơn và event trong cùng transaction, một tiến trình khác gửi và gửi lại tới khi được. Vì là at least once, bên nhận phải idempotent.
</details>

<details><summary>5. Framework đã có inbox, sao consumer vẫn phải tự chống trùng?</summary>

Inbox nhận ra **message**, nhớ theo id và chỉ trong một khoảng thời gian. Cùng một đơn có thể đến trong message khác: producer phát lại, ai đó replay
dead-letter. Chỉ khoá nghiệp vụ như `orderId` mới bắt được.
</details>

<details><summary>6. Chuyển hết sang event thì khó hơn ở đâu?</summary>

Không còn nhìn thấy cả luồng trong một đoạn code; debug cần trace xuyên service (Lab 20). Lỗi không hiện ra với khách mà nằm im trong queue, nên phải theo
dõi độ dài queue và DLQ. Giao diện phải hiển thị được trạng thái "đang xử lý".
</details>

**STAR mẫu:** *S* — checkout gọi nối tiếp 5 service, service tích điểm hỏng là ngừng bán hàng, có khách bị trừ tiền mà không có đơn. *T* — bỏ phụ thuộc đó
và để team mới tự tích hợp. *A* — giữ đồng bộ đúng một bước là giữ hàng; phần còn lại nghe event dày qua outbox; bản sao giá có luật hết hạn; hợp đồng
AsyncAPI có test; consumer chống trùng theo mã đơn. *R* — p50 từ khoảng 270 xuống 50 ms, tắt service tích điểm mà không mất đơn nào, team Analytics tự vào mà Ordering không deploy. *(Khi kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [What do you mean by "Event-Driven"?](https://martinfowler.com/articles/201701-event-driven.html) — bốn kiểu hay bị gọi chung là "event-driven" và cái bẫy của mỗi kiểu.
- ⭐ [AsyncAPI document structure](https://www.asyncapi.com/docs/concepts/asyncapi-document/structure) — `channels`, `operations`, `components`, `bindings` dùng để làm gì. Trang chính: [AsyncAPI Docs](https://www.asyncapi.com/docs).
- [CloudEvents specification](https://github.com/cloudevents/spec/blob/main/cloudevents/spec.md) — đọc *Context Attributes* và phần *Message* (structured / binary).
- [Idempotent Message Delivery](https://wolverinefx.net/guide/durability/idempotency.html) — inbox của Wolverine nhớ gì, trong bao lâu. Trang viết cho bản 7, lab dùng 6.68.
- [Interoperability with Non Wolverine Systems](https://wolverinefx.net/tutorials/interop.html) — CloudEvents và chống trùng cho message từ hệ khác.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| Làm TODO 6 rồi mà chạy tay vẫn trùng | Bảng `journal` tạo từ trước, `CREATE TABLE IF NOT EXISTS` không thêm khoá chính | `docker compose down -v` rồi bật lại (test dùng database mới nên không bị) |
| Checkout đứng khi RabbitMQ treo | `await FlushOutgoingMessagesAsync()` trong request | Không chờ bước gửi; event đã nằm trong outbox |
| Queue dài mà cột *Consumers* có lúc về 0 | Hơn 1.000 message trong bộ nhớ, Wolverine tạm ngừng nhận (back pressure) | Tự nhận lại, không mất gì (`BacklogTests`); xảy ra liên tục thì thêm bản chạy |
| Đơn đầu tiên sau khi bật mất vài giây mới được xử lý | Wolverine sinh code cho handler lúc chạy (`TypeLoadMode.Dynamic`) | Production: sinh sẵn lúc build, `TypeLoadMode.Static` |
| Sau khi service bị kill, message vào DLQ với các field `null` | Đặt `content_type` là `application/cloudevents+json`: Wolverine 6.68.4 đọc sai message lấy lại từ inbox (đo: 5/5 message) | Giữ `application/json` như lab, ghi đúng vậy trong AsyncAPI |
| RabbitMQ thoát ngay khi bật: `.erlang.cookie: eacces` | Healthcheck chạy bằng root trước khi broker tạo cookie | Xem healthcheck trong `docker-compose.yml` |
| `… stopped at start. Is the port free` | Cổng 5180–5187 đang bận, hoặc chưa `docker compose up` | Tắt lần chạy cũ; bật compose |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
