# ShopFlow: hệ thống hoàn chỉnh, lớn dần theo từng module

Mỗi lab là một lát cắt độc lập. Phần đã học được ghép vào đây ở cuối mỗi module.

Trạng thái hiện tại: **Module 1** (Lab 04–08).

```mermaid
flowchart LR
    web([Trình duyệt, đối tác]) -->|"X-Api-Key"| gw[Gateway]
    gw -.->|đếm request| redis[(Redis)]
    gw -->|/web| bff[Web.Bff]
    gw -->|/api/orders| ord[Ordering]
    gw -->|/api/products| cat[Catalog]
    bff --> ord & cat & inv
    ord ==>|"gRPC: giá"| cat
    ord ==>|giữ hàng| inv[Inventory]
    ord -.->|order.placed| pay[Payment]
    ord -.->|order.placed, order.cancelled| noti[Notification]
    ord -.->|order.cancelled| inv
    pay -.->|payment.settled| ord
```

Nét liền: gọi và chờ. Nét đậm: khách phải chờ khi đặt hàng. Nét đứt giữa các service: event qua RabbitMQ, không ai chờ ai.

| Service | Cổng | Database | Làm gì | Từ lab |
|---|---|---|---|---|
| Gateway | **5500** | — (Redis để đếm) | Cửa vào duy nhất: định tuyến, nhận diện client, giới hạn theo client | 06 |
| Web.Bff | 5501 | — | Trang đơn hàng, ghép từ 3 service; thiếu một phần vẫn trả lời | 06 |
| Catalog | 5131, gRPC 5504 | `catalog` | Sản phẩm (REST), giá theo lô (gRPC `GetPrices`) | 02, 05 |
| Inventory | 5132 | `inventory` | Tồn kho; giữ và trả hàng theo mã đơn | 02, 08 |
| Ordering | 5133 | `ordering` | Nhận đơn với `Idempotency-Key`, phát event qua outbox | 04, 08 |
| Payment | 5502 | `payment` | Nghe `order.placed`, thu tiền một lần, phát `payment.settled` | 07, 08 |
| Notification | 5503 | `notification` | Nghe event, báo khách một lần cho mỗi loại tin (giả lập) | 08 |

Dashboard ở cổng 5135. PostgreSQL, RabbitMQ, Redis nhận cổng ngẫu nhiên, xem trong dashboard.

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

**Thử thêm:** trong dashboard, dừng `payment` rồi đặt đơn (đơn chờ, bật lại thì được thu tiền); dừng `inventory` rồi mở trang đơn hàng
(trang vẫn có, `missing` ghi `stock`). Ngân hàng hỏng: sửa `FailureRate` thành `1` trong `src/Services/ShopFlow.Payment/appsettings.json` khi hệ
thống đang chạy, đặt vài đơn, rồi sửa lại `0`.

## Test

```powershell
dotnet run --project system/tests/ShopFlow.Platform.Tests
```

```powershell
dotnet run --project system/tests/ShopFlow.AppHost.Tests
```

`Platform.Tests` không cần Docker: chuẩn chung của mọi service, cách gọi hàng xóm, tắt êm, bản sao event so với hợp đồng.
`AppHost.Tests` chạy cả hệ thống thật (khoảng 2 phút): đơn được xác nhận, bị huỷ, gửi trùng, Payment tắt, Inventory tắt, event thật so với hợp đồng.

## Quy tắc

- Mỗi service có database riêng, chỉ nhận connection string của mình. Gọi nhau bằng tên (`http://catalog`), không bằng địa chỉ.
- `/health/live` không kiểm gì; `/health/ready` chỉ kiểm thứ service sở hữu. RabbitMQ hay Redis chết giữa chừng thì service vẫn "ready".
- **Hợp đồng nằm trong [`contracts/`](contracts/)**: [`catalog.proto`](contracts/catalog.proto) và [`shopflow.asyncapi.yaml`](contracts/shopflow.asyncapi.yaml).
  Mỗi service tự chép event nó cần; không có thư viện chung chứa nghiệp vụ. Sửa hợp đồng trước, code sau.
- **Gọi HTTP bằng `AddServiceClient`** ([`ServiceClients.cs`](src/ShopFlow.ServiceDefaults/ServiceClients.cs)): timeout, bulkhead, circuit breaker, ngân sách thời gian
  `X-Budget-Ms`. Mặc định **không retry**. Chỉ Ordering retry khi gọi đồng bộ; với Payment, chính hàng đợi là tầng retry.
- Không giữ connection database trong lúc chờ service khác. Ghi dữ liệu và phát event trong một transaction bằng `Outbox`.
- Consumer chống trùng bằng khoá nghiệp vụ (`orderId`).
- Cấu hình chỉ qua `appsettings` hoặc biến môi trường, ví dụ `Calls__inventory__AttemptTimeoutMs`, `CardProvider__DelayMs`, `RequestBudgetMs`.
- `ShopFlow.ServiceDefaults` và `ShopFlow.Messaging` chỉ chứa phần kỹ thuật.
- Service mới: `dotnet new shopflow-service` (xem [Lab 03](../labs/03-local-platform-aspire/README.md#bước-6-service-thứ-tư-trong-vài-phút)), rồi thêm vào solution, `AppHost.cs` và
  `ServiceHosts.cs`. Có event thì thêm `AddServiceMessaging` và hợp đồng.

## 📏 Số đo

Đo 2026-12-25 trên máy 32 luồng CPU, bản Debug, sau khoảng 300 đơn, có việc khác chạy cùng lúc. Một lần đo, dùng để ước lượng.

| Phần | RAM |
|---|---|
| 7 service | 1.377 MB. Ordering, Payment, Notification khoảng 300 MB mỗi cái; Catalog, Gateway, Bff khoảng 100 MB |
| 3 container | 589 MB (PostgreSQL 442, RabbitMQ 143, Redis 5) |
| Aspire (AppHost, dashboard, dcp) | 1.279 MB |

- Ba service nặng nhất là ba service đã biên dịch handler của Wolverine lúc chạy.
- Hai bản Ordering và hai bản Payment cùng chạy, 100 key gửi đồng thời tới cả hai bản Ordering: đúng 100 đơn, trừ đúng 100 hàng.
- Giết hẳn một trong hai bản Payment khi nó đang giữ 55 đơn: bản còn lại nhận việc và xong sau **77 giây**. Thời gian này là để Wolverine chắc chắn bản kia đã chết.
- Ngân hàng hỏng hoàn toàn 20 giây với 150 đơn chờ: 147 đơn xong sau 14 giây kể từ lúc ngân hàng chạy lại, đơn cuối sau 48 giây.

## Còn thiếu, có chủ đích

- Giữ hàng xong mà khách không gửi lại request bị lỗi thì hàng vẫn bị giữ và không có đơn: Lab 15.
- `customerId` đến từ body, ai cũng xem được đơn của người khác nếu biết mã: Lab 16, 17.
- Mọi service dùng chung user `postgres`: Lab 28.
- Handler của Wolverine được biên dịch lúc chạy (`TypeLoadMode.Dynamic`): đơn đầu tiên chậm và tốn RAM. Bản production nên sinh code lúc build (`Static`).
