# ShopFlow: hệ thống hoàn chỉnh, lớn dần theo từng module

Mỗi lab là một lát cắt độc lập. Phần đã học được ghép vào đây ở cuối mỗi module.

Trạng thái hiện tại: **Module 2** (Lab 04–15).

```mermaid
flowchart LR
    web([Trình duyệt, đối tác]) -->|"X-Api-Key"| gw[Gateway]
    gw & cat -.->|"đếm request, cache trang"| redis[(Redis)]
    gw -->|/web| bff[Web.Bff]
    gw -->|/api/orders| ord[Ordering]
    gw -->|/api/products| cat[Catalog]
    bff --> ord & cat & inv
    bff -->|đơn của tôi| hist[OrderHistory]
    ord ==>|"gRPC: giá"| cat
    ord ==>|giữ hàng| inv[Inventory]
    ord -.->|order.placed| pay[Payment]
    ord -.->|order.placed, order.cancelled| noti[Notification]
    ord -.->|order.cancelled| inv
    pay -.->|payment.settled| ord
    ord -.->|order.placed, trả góp| ful[Fulfilment] --- tmp[(Temporal)]
    staff([Nhân viên duyệt]) --> ful
    ful -->|thu tiền trả trước| pay
    ful -->|huỷ đơn| ord
    ord -.->|order-changed| log[["Kafka orders.v1"]] -.-> hist --- mongo[(MongoDB)]
```

Nét liền: gọi và chờ. Nét đậm: khách phải chờ khi đặt hàng. Nét đứt giữa các service: event qua RabbitMQ
(riêng `order-changed` qua Kafka), không ai chờ ai.

| Service | Cổng | Database | Làm gì | Từ lab |
|---|---|---|---|---|
| Gateway | **5500** | — (Redis để đếm) | Cửa vào duy nhất: định tuyến, nhận diện client, giới hạn theo client | 06 |
| Web.Bff | 5501 | — | Trang đơn hàng, ghép từ 3 service, thiếu một phần vẫn trả lời; trang "đơn của tôi" | 06, 12 |
| Catalog | 5131, gRPC 5504 | `catalog` (Redis để cache) | Sản phẩm (REST, từ cache), giá theo lô (gRPC `GetPrices`, luôn từ database), đổi giá (nội bộ) | 02, 05, 13 |
| Inventory | 5132 | `inventory` | Tồn kho; giữ và trả hàng theo mã đơn, mỗi dòng hàng một `UPDATE` có điều kiện | 02, 08, 14 |
| Ordering | 5133 | `ordering` | Nhận đơn với `Idempotency-Key`, phát event qua outbox, ghi mọi thay đổi vào Kafka | 04, 08, 09 |
| Payment | 5502 | `payment` | Nghe `order.placed`, thu tiền một lần, phát `payment.settled` | 07, 08 |
| Fulfilment | 5506 | — (trạng thái nằm trong Temporal) | Đơn trả góp: chờ người duyệt tối đa 3 ngày, rồi thu tiền trả trước hoặc huỷ đơn | 15 |
| Notification | 5503 | `notification` | Nghe event, báo khách một lần cho mỗi loại tin (giả lập) | 08 |
| OrderHistory | 5505 | MongoDB `order-history` | Read model "đơn của tôi", dựng từ Kafka, xoá đi dựng lại được | 09, 10, 12 |

Dashboard ở cổng 5135. PostgreSQL, RabbitMQ, Redis, Kafka, MongoDB, Temporal (cùng giao diện web của nó, endpoint `ui`) nhận cổng ngẫu nhiên, xem trong dashboard.

## Chạy

Cần Docker. Link dashboard có token in ra console. Nhấn `Ctrl+C` để tắt hết.

```powershell
dotnet run --project system/src/ShopFlow.AppHost
```

Đặt một đơn (mở PowerShell khác). Đơn đầu tiên chậm hơn vì mỗi service còn phải biên dịch handler:

```powershell
$body = '{"customerId":"C-1042","lines":[{"sku":"CASE","quantity":2},{"sku":"CHARGER","quantity":1}]}'
$key = [guid]::NewGuid().ToString()
$order = Invoke-RestMethod http://localhost:5500/api/orders -Method Post -ContentType 'application/json' -Headers @{ 'Idempotency-Key' = $key } -Body $body
$order | ConvertTo-Json
```

Đơn mới ở trạng thái `Pending`. Xem trang đơn hàng, sau một lát là `Confirmed` (đơn đầu tiên mất tới khoảng 10 giây):

```powershell
Invoke-RestMethod "http://localhost:5500/web/orders/$($order.id)" | ConvertTo-Json -Depth 5
```

Gửi lại đúng request đó, cùng `$key`: vẫn là đơn cũ, hàng không bị trừ thêm.

```powershell
$again = Invoke-RestMethod http://localhost:5500/api/orders -Method Post -ContentType 'application/json' -Headers @{ 'Idempotency-Key' = $key } -Body $body
$again.id -eq $order.id
```

Thẻ bị từ chối (giới hạn 50 triệu): đơn thành `Cancelled`, hàng được trả lại, khách nhận hai tin.

```powershell
$big = Invoke-RestMethod http://localhost:5500/api/orders -Method Post -ContentType 'application/json' -Headers @{ 'Idempotency-Key' = [guid]::NewGuid().ToString() } -Body '{"customerId":"C-1042","lines":[{"sku":"PHONE","quantity":3}]}'
do { Start-Sleep 1; $page = Invoke-RestMethod "http://localhost:5500/web/orders/$($big.id)" } while ($page.status -eq 'Pending')
$page.status
(Invoke-RestMethod "http://localhost:5503/notifications/$($big.id)").text
```

**Đơn trả góp** (`installmentMonths` từ 1 đến 36): đơn nằm ở `Pending`, chưa thu đồng nào, cho tới khi có người duyệt.

```powershell
$slow = Invoke-RestMethod http://localhost:5500/api/orders -Method Post -ContentType 'application/json' -Headers @{ 'Idempotency-Key' = [guid]::NewGuid().ToString() } -Body '{"customerId":"C-1042","lines":[{"sku":"PHONE","quantity":1}],"installmentMonths":12}'
do { Start-Sleep 1; try { $wait = Invoke-RestMethod "http://localhost:5506/orders/$($slow.id)" } catch { $wait = $null } } until ($wait)
$wait
```

Duyệt đơn. `by` là mã nhân viên, không phải tên: nó nằm lại trong lịch sử của Temporal. Người thứ hai nhận 409. Khách chỉ bị thu 30%:

```powershell
$yes = '{"approved":true,"by":"NV-07"}'
Invoke-RestMethod "http://localhost:5506/orders/$($slow.id)/decision" -Method Post -ContentType 'application/json' -Body $yes
try { Invoke-RestMethod "http://localhost:5506/orders/$($slow.id)/decision" -Method Post -ContentType 'application/json' -Body $yes } catch { $_.Exception.Response.StatusCode }
do { Start-Sleep 1; $page = Invoke-RestMethod "http://localhost:5500/web/orders/$($slow.id)" } while ($page.status -eq 'Pending')
$page.status
(Invoke-RestMethod "http://localhost:5502/payments/$($slow.id)").amount
```

Gửi `"approved":false` thì đơn bị huỷ, hàng được trả lại, khách nhận tin. Muốn thấy lời nhắc và hết hạn mà không chờ 3 ngày: tắt hệ thống, đặt
`$env:Approval__RemindAfter = '00:00:20'` và `$env:Approval__Deadline = '00:01:00'`, rồi chạy lại AppHost trong cùng cửa sổ đó.

Mọi đơn của một khách, chỉ một lần đọc read model. `orderId` và `version` nghĩa là "tôi vừa đặt đơn này": trang chờ nó tối đa 0,5 giây,
chưa kịp thì trả `behind: true`.

```powershell
Invoke-RestMethod "http://localhost:5500/web/customers/C-1042/orders?orderId=$($order.id)&version=$($order.version)" | ConvertTo-Json -Depth 5
```

Đổi giá (cổng nội bộ của Catalog, gateway không mở đường này). Trang thấy giá mới ngay. Khách gửi kèm `expectedTotal` cũ thì bị hỏi lại (409)
thay vì bị thu giá khác:

```powershell
Invoke-RestMethod http://localhost:5131/products/CASE/price -Method Put -ContentType 'application/json' -Body '{"price":199000}'
(Invoke-RestMethod http://localhost:5500/api/products/CASE).price
try { Invoke-RestMethod http://localhost:5500/api/orders -Method Post -ContentType 'application/json' -Headers @{ 'Idempotency-Key' = [guid]::NewGuid().ToString() } -Body '{"customerId":"C-1042","lines":[{"sku":"CASE","quantity":1}],"expectedTotal":250000}' } catch { $_.Exception.Response.StatusCode }
```

Read model đang ở đâu so với Kafka (`lag` = số event chưa xử lý, `unreadable` = số event không đọc được):

```powershell
Invoke-RestMethod http://localhost:5505/status | ConvertTo-Json -Depth 4
```

**Thử thêm:** trong dashboard, dừng `payment` rồi đặt đơn (đơn chờ, bật lại thì được thu tiền); dừng `inventory` rồi mở trang đơn hàng
(trang vẫn có, `missing` ghi `stock`). Ngân hàng hỏng: sửa `FailureRate` thành `1` trong `src/Services/ShopFlow.Payment/appsettings.json` khi hệ
thống đang chạy, đặt vài đơn, rồi sửa lại `0`. Dừng `order-history`: chỉ
trang "đơn của tôi" mất (503), đặt hàng và trang từng đơn vẫn chạy. Dừng `fulfilment` khi một đơn trả góp đang chờ, bật lại: đơn vẫn chờ, không mất gì.

**Dựng lại read model** (khi sửa code của projection): đặt `Build` thành `v1,v2` trong `src/Services/ShopFlow.OrderHistory/appsettings.json`, restart
`order-history` trong dashboard, chờ `/status` báo `v2` có `lag` 0 và đủ số đơn, đổi `Show` thành `v2`, restart. Khách không thấy gì.

## Test

```powershell
dotnet run --project system/tests/ShopFlow.Platform.Tests
```

```powershell
dotnet run --project system/tests/ShopFlow.Component.Tests
```

```powershell
dotnet run --project system/tests/ShopFlow.AppHost.Tests
```

- `Platform.Tests` không cần Docker: chuẩn chung của mọi service, cách gọi hàng xóm, tắt êm, bản sao event so với hợp đồng, hợp đồng mới so với mọi bản
  đã công bố.
- `Component.Tests` (khoảng 1 phút): từng service với kho dữ liệu thật. Hai bản Catalog cùng thấy giá mới, Redis chết, database kẹt; 200 đơn giành 100
  điện thoại; event trùng, sai thứ tự, không đọc được; Kafka và MongoDB bị đóng băng. Đơn trả góp với Temporal thật: duyệt, từ chối, im lặng, restart giữa lúc
  chờ, Temporal đóng băng; và chạy lại hai lịch sử đã ghi.
- `AppHost.Tests` chạy cả hệ thống thật (khoảng 4 phút): đơn được xác nhận, bị huỷ, gửi trùng; đơn trả góp; Payment, Inventory, OrderHistory, Kafka, Temporal tắt; event thật so
  với hợp đồng.

## Quy tắc

- Mỗi service có database riêng, chỉ nhận connection string của mình. Gọi nhau bằng tên (`http://catalog`), không bằng địa chỉ.
- `/health/live` không kiểm gì; `/health/ready` chỉ kiểm thứ service sở hữu. RabbitMQ, Redis, Kafka hay Temporal chết giữa chừng thì service vẫn "ready".
- **Hợp đồng nằm trong [`contracts/`](contracts/)**: [`catalog.proto`](contracts/catalog.proto) và [`shopflow.asyncapi.yaml`](contracts/shopflow.asyncapi.yaml).
  Mỗi service tự chép event nó cần; không có thư viện chung chứa nghiệp vụ. Sửa hợp đồng trước, code sau.
- **Sửa hợp đồng event thì tăng `info.version` và chép file vào [`contracts/published/`](contracts/published/)**. Test so bản mới với *mọi* bản đã công bố: chỉ
  được thêm message mới hoặc field không bắt buộc. Đổi khác đi thì đặt tên event mới (`.v2`). File đã công bố không sửa nữa.
- **Cache để xem, database để tính tiền.** Trang sản phẩm đi qua `ProductPages`; giá của đơn hàng luôn đi qua `PriceService`. Đổi giá chỉ qua `PriceChanges`.
- **Redis là tuỳ chọn:** mọi lệnh có hạn 200 ms, hỏng thì bỏ qua. Không đặt dữ liệu không thể mất vào đó.
- **Topic `orders.v1` giữ mãi mãi**, nên không có tên, điện thoại, địa chỉ hay chữ tự do trong event. Mỗi event chứa cả đơn; người đọc giữ `version` cao nhất.
- Read model không có dữ liệu gốc. Sai thì dựng lại, không sửa tay.
- **Gọi HTTP bằng `AddServiceClient`** ([`ServiceClients.cs`](src/ShopFlow.ServiceDefaults/ServiceClients.cs)): timeout, bulkhead, circuit breaker, ngân sách thời gian
  `X-Budget-Ms`. Mặc định **không retry**. Chỉ Ordering retry khi gọi đồng bộ; với Payment, chính hàng đợi là tầng retry.
- Không giữ connection database trong lúc chờ service khác. Ghi dữ liệu và phát event trong một transaction bằng `Outbox`.
- **Workflow chỉ quyết định, activity mới chạm ra ngoài.** Trong [`FulfilmentWorkflow.cs`](src/Services/ShopFlow.Fulfilment/FulfilmentWorkflow.cs) không có đồng hồ của
  máy, số ngẫu nhiên hay I/O. Activity có thể chạy hơn một lần nên luôn gửi kèm mã đơn. Input, kết quả và mã workflow không chứa dữ liệu cá nhân.
- **Sửa workflow thì test replay phải xanh.** Đơn đang chờ được bắt đầu bằng code cũ. Test đỏ thì dùng `Workflow.Patched()`, không ghi lại lịch sử cho xanh.
- Endpoint nội bộ của Ordering nằm dưới `/internal`, vì gateway chuyển *mọi thứ* dưới `/api/orders` cho Ordering.
- Consumer chống trùng bằng khoá nghiệp vụ (`orderId`, hoặc `orderId` + `version`).
- Cấu hình chỉ qua `appsettings` hoặc biến môi trường, ví dụ `Calls__inventory__AttemptTimeoutMs`, `CardProvider__DelayMs`, `RequestBudgetMs`.
- `ShopFlow.ServiceDefaults` và `ShopFlow.Messaging` chỉ chứa phần kỹ thuật.
- Service mới: `dotnet new shopflow-service` (xem [Lab 03](../labs/03-local-platform-aspire/README.md#bước-6-service-thứ-tư-trong-vài-phút)), rồi thêm vào solution, `AppHost.cs` và
  `ServiceHosts.cs`. Có event thì thêm `AddServiceMessaging` và hợp đồng.

## Vì sao làm như vậy

**Event vào Kafka bằng outbox có sẵn của Wolverine, không dùng Debezium.** `OrderChanged` được ghi vào bảng của Wolverine trong cùng transaction với đơn hàng;
một handler ghi nó vào Kafka và thử lại mãi khi Kafka chết. [Lab 11](../labs/11-cdc-outbox/README.md) nói rõ khi nào không cần CDC, và ở đây đúng như vậy: một
service .NET, ít event, đã có outbox. Kafka Connect thêm khoảng 0,65 GB RAM và một replication slot có thể làm đầy đĩa của Ordering khi connector dừng. Cái giá:
sau khi thử lại, event có thể trùng hoặc sai thứ tự, vì vậy mỗi event mang `version` và *toàn bộ* đơn hàng. Đổi ý khi: có service không phải .NET, hoặc phải lấy
dữ liệu từ hệ thống không sửa được code.

**Không dùng transport Kafka của Wolverine (`WolverineFx.Kafka`).** Khi gửi hỏng, nó thăm dò lại bằng cách ghi message "ping" vào chính topic. Topic này giữ mãi mãi
và có hợp đồng, nên rác nằm lại mãi mãi. Producer thường của Confluent trong một handler ngắn hơn và dễ hiểu hơn.

**Temporal chỉ giữ phần phải chờ người, không giữ cả quy trình** ([Lab 15](../labs/15-durable-workflow/README.md)). Workflow trong lab đi từ giữ hàng tới giao hàng. Ở đây
hàng đã được giữ trước khi khách nhận câu trả lời, và ShopFlow chưa có service giao hàng, nên cả hai không nằm trong workflow. Đơn trả tiền ngay cũng không: event
và hàng đợi đã đủ cho nó, thêm Temporal chỉ thêm một thứ có thể hỏng. Payment và Ordering không biết Temporal tồn tại.

**Sau khi duyệt thì không dừng được nữa.** Người vận hành có thể huỷ workflow trong lúc chờ duyệt (`Cancel`, đừng dùng `Terminate`: khi đó không ai huỷ đơn). Bước thu
tiền thì luôn chạy tới cùng, nên không bao giờ có câu hỏi "đã thu chưa, có phải trả lại không", và chưa cần lệnh hoàn tiền.

**Fulfilment không có database**, kể cả cho inbox. Message ở lại RabbitMQ tới khi workflow đã được tạo; mã workflow là `fulfilment-{mã đơn}` nên message trùng không
tạo thêm gì. Temporal chết thì message quay lại hàng đợi sau mỗi 2 giây.

**`installmentMonths` là thay đổi "tương thích", nhưng thứ tự deploy vẫn quan trọng.** Schema cho phép người đọc cũ bỏ qua field lạ. Bản Payment cũ làm đúng như vậy và
sẽ thu *toàn bộ* tiền của đơn trả góp. Phải deploy Payment và Fulfilment trước, rồi mới cho Ordering nhận đơn trả góp. Không test hợp đồng nào thấy được điều này.

**Không có schema registry.** Một bên ghi, một bên đọc, JSON, cùng một repo: luật `FULL_TRANSITIVE` của [Lab 10](../labs/10-schema-evolution/README.md) chạy trong
test ([`ContractCompatibility.cs`](tests/ShopFlow.Platform.Tests/ContractCompatibility.cs)) và chặn trước khi merge, không tốn container nào. Cần registry khi có
team khác repo, hoặc dùng Avro/Protobuf trên topic.

**RabbitMQ vẫn còn.** Việc cần làm (thu tiền, báo khách) hợp với hàng đợi: retry từng message, dead-letter. Lịch sử cần đọc lại từ đầu thì hợp với log.

**Chỉ MongoDB, không có Elasticsearch:** trang duy nhất là "đơn của một khách, mới nhất trước", một index là đủ. **Không có đường flash sale bằng Redis:** `UPDATE` có
điều kiện đã không bán lố, và chưa có đợt bán nào cần hơn ([Lab 14](../labs/14-flash-sale/README.md)).

## 📏 Số đo

Đo 2026-12-26 trên máy 32 luồng CPU, bản Debug, sau 400 đơn trả ngay và 100 đơn trả góp đã duyệt, không có phép đo khác chạy cùng lúc. RAM của process là
working set, của container là `docker stats`. Một lần đo, dùng để ước lượng.

| Phần | RAM |
|---|---|
| 9 service | 2.066 MB. Ordering 358, Fulfilment 338, Payment 304, Notification 297, Inventory 291, OrderHistory 134, Catalog 128, Gateway 120, Bff 96 |
| 6 container | 1.143 MB (Kafka 366, PostgreSQL 267, MongoDB 207, Temporal 156, RabbitMQ 143, Redis 5) |
| Aspire (AppHost, dashboard, dcp) | 1.606 MB |

- Năm service nặng nhất là năm service đã biên dịch handler của Wolverine lúc chạy.
- **100 đơn trả góp cùng chờ, rồi được duyệt gần như cùng lúc:** đơn cuối thành `Confirmed` sau 1,9 giây. Ngân hàng giả trả lời sau 100 ms và nhận 10 lượt thu một lúc, nên
  riêng phần đó đã cần khoảng 1 giây.

Đo 2026-12-26, trước khi có Fulfilment (chưa đo lại):

- **Lịch sử theo kịp đơn vừa đặt:** 100 lần đặt đơn rồi mở ngay "đơn của tôi": p50 61 ms, p95 81 ms, chậm nhất 355 ms, không lần nào `behind`. Mở trang bình thường:
  p50 15 ms.
- **Kafka đóng băng 60 giây**, 150 đơn đặt trong lúc đó: cả 150 được nhận (p50 24 ms, p95 31 ms). Kafka chạy lại: 147 đơn vào lịch sử sau 1,3 giây, đủ 150 sau 6,4 giây.
  Topic có thêm 4 event trùng do gửi lại, lịch sử vẫn đúng.

Đo 2026-12-25, ở Module 1 (chưa đo lại):

- Hai bản Ordering và hai bản Payment cùng chạy, 100 key gửi đồng thời tới cả hai bản Ordering: đúng 100 đơn, trừ đúng 100 hàng.
- Giết hẳn một trong hai bản Payment khi nó đang giữ 55 đơn: bản còn lại nhận việc và xong sau **77 giây**. Thời gian này là để Wolverine chắc chắn bản kia đã chết.
- Ngân hàng hỏng hoàn toàn 20 giây với 150 đơn chờ: 147 đơn xong sau 14 giây kể từ lúc ngân hàng chạy lại, đơn cuối sau 48 giây.

## Còn thiếu, có chủ đích

- **Hàng bị giữ mà không có đơn.** Ordering giữ hàng trước, lưu đơn sau. Lỗi ở giữa và khách không gửi lại request thì hàng bị giữ mãi. Workflow của Lab 15 *không* chữa
  được, vì nó chỉ bắt đầu khi đơn đã có. Thuốc đúng là lần giữ hàng tự hết hạn: Inventory đặt hạn cho mỗi lần giữ, đơn được lưu thì xác nhận, quá hạn thì trả hàng.
- **Ai gọi được tới cổng 5506 cũng duyệt được đơn** và tự khai mã nhân viên. Vì vậy gateway không mở đường tới Fulfilment, cho tới Lab 16. `/internal/...` của Ordering và
  `PUT /payments/{id}` cũng chỉ dựa vào việc không ai ngoài mạng nội bộ gọi được.
- Lời nhắc sau 1 ngày mới chỉ là một dòng cảnh báo trong log: chưa có danh sách đơn chờ duyệt, chưa có kênh nào tới nhân viên.
- Trả góp mới có khoản trả trước (30%). Các kỳ sau chưa ai thu, và chưa có hoàn tiền.
- Temporal ở đây là bản cho máy dev, trạng thái nằm trong RAM: container đó chết thì mọi đơn đang chờ mất người theo dõi và nằm mãi ở `Pending`. Production dùng
  `temporalio/server` với PostgreSQL, như [`docker-compose.yml`](../labs/15-durable-workflow/docker-compose.yml) của Lab 15.
- Trace dừng ở cửa Temporal: từ `order.placed` tới lúc thu tiền là hai trace rời nhau.
- `customerId` đến từ body, ai cũng xem được đơn của người khác nếu biết mã. Trang "đơn của tôi" làm việc này
  dễ hơn nữa, vì mã khách dễ đoán: Lab 16, 17. `PUT /products/{sku}/price` cũng chưa hỏi ai đang gọi.
- Mọi service dùng chung user `postgres`: Lab 28.
- Handler của Wolverine được biên dịch lúc chạy (`TypeLoadMode.Dynamic`): đơn đầu tiên chậm và tốn RAM. Bản production nên sinh code lúc build (`Static`).
- `customerId` nằm mãi trong Kafka. Nó không phải tên, nhưng vẫn nối được với một người. Phải xoá theo yêu cầu thì cần mã hoá theo khách
  ([Lab 12](../labs/12-cqrs-read-models/README.md)).
- Một broker Kafka, `replication.factor` 1, không volume: máy hỏng là mất log. Production cần ba broker (Lab 09). Log mất thì read model không dựng lại từ đầu được
  nữa; khi đó Ordering phải phát lại mọi đơn, và chưa có lệnh làm việc này.
- Event không ghi được vào Kafka vì lỗi *không phải* của Kafka sẽ vào dead-letter của Wolverine (bảng trong database `ordering`), chưa có cảnh báo: Lab 21.
- Trang "đơn của tôi" chỉ có 20 đơn mới nhất, chưa có trang tiếp theo.
