# ShopFlow: hệ thống hoàn chỉnh, lớn dần theo từng module

Mỗi lab là một lát cắt độc lập. Phần đã học được ghép vào đây ở cuối mỗi module.

Trạng thái hiện tại: **Module 4** (Lab 04–23).

```mermaid
flowchart LR
    web([Khách, đối tác, nhân viên]) -->|"X-Api-Key + token"| gw[Gateway]
    web -.->|đăng nhập| kc{{Keycloak}}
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
    gw -->|"/api/instalments"| ful
    ful -->|thu tiền trả trước| pay
    ful -->|huỷ đơn| ord
    ord -.->|order-changed| log[["Kafka orders.v1"]] -.-> hist --- mongo[(MongoDB)]
```

Nét liền: gọi và chờ. Nét đậm: khách phải chờ khi đặt hàng. Nét đứt giữa các service: event qua RabbitMQ
(riêng `order-changed` qua Kafka), không ai chờ ai. Mọi service lấy khoá công khai từ Keycloak và tự kiểm tra token; Bff, Ordering, Fulfilment còn xin token để gọi hàng xóm.
Mọi service gửi log, metric, trace về một collector. Các đường này không vẽ.

| Service | Cổng | Database | Làm gì | Từ lab |
|---|---|---|---|---|
| Gateway | **5500** | — (Redis để đếm) | Cửa vào duy nhất: định tuyến, nhận diện client, giới hạn theo client, đếm lời hứa "đặt hàng tốt trong 1 giây". Không kiểm tra người dùng | 06, 21 |
| Web.Bff | 5501 | — | Trang đơn hàng, ghép từ 3 service, thiếu một phần vẫn trả lời; trang "đơn của tôi" | 06, 12 |
| Catalog | 5131, gRPC 5504 | `catalog` (Redis để cache) | Sản phẩm (REST, từ cache), giá theo lô (gRPC `GetPrices`, luôn từ database), đổi giá (nội bộ) | 02, 05, 13 |
| Inventory | 5132 | `inventory` | Tồn kho; giữ và trả hàng theo mã đơn, mỗi dòng hàng một `UPDATE` có điều kiện | 02, 08, 14 |
| Ordering | 5133 | `ordering` | Nhận đơn của người trong token với `Idempotency-Key`, phát event qua outbox, ghi mọi thay đổi vào Kafka | 04, 08, 09 |
| Payment | 5502 | `payment` | Nghe `order.placed`, thu tiền một lần, phát `payment.settled` | 07, 08 |
| Fulfilment | 5506 | — (trạng thái nằm trong Temporal) | Đơn trả góp: chờ người duyệt tối đa 3 ngày, rồi thu tiền trả trước hoặc huỷ đơn | 15 |
| Notification | 5503 | `notification` | Nghe event, báo khách một lần cho mỗi loại tin (giả lập) | 08 |
| OrderHistory | 5505 | MongoDB `order-history` | Read model "đơn của tôi", dựng từ Kafka, xoá đi dựng lại được | 09, 10, 12 |

Keycloak ở cổng **5507** (`admin`/`admin`), realm nằm trong [`keycloak/shopflow-realm.json`](keycloak/shopflow-realm.json). Dashboard của Aspire ở cổng 5135.
**Grafana 5508**, Prometheus 5509, Alertmanager 5510 (không cần đăng nhập, chỉ hợp với máy cá nhân). PostgreSQL, RabbitMQ, Redis, Kafka, MongoDB, Temporal (cùng giao diện web của nó, endpoint `ui`) nhận cổng ngẫu nhiên, xem trong dashboard.

## Chạy

Cần Docker. Link dashboard có token in ra console. Nhấn `Ctrl+C` để tắt hết.

```powershell
dotnet run --project system/src/ShopFlow.AppHost
```

Máy yếu thì tắt bộ quan sát (sáu container): đặt `$env:Observability = 'false'` trước khi chạy. Khi đó trace và metric hiện trong dashboard của Aspire.

Mở PowerShell khác và khai hàm đăng nhập. Người dùng demo đều có mật khẩu `demo`: `lan`, `minh` (khách), `nam` (duyệt trả góp, chăm sóc khách), `hoa` (đổi giá).
Khách dùng chương trình `shop-web`, nhân viên dùng `back-office` và xin **từng scope một**:

```powershell
function Get-Login($user, $program = 'shop-web', $scope = 'openid') {
    $form = @{ grant_type = 'password'; client_id = $program; client_secret = "$program-dev-secret"; username = $user; password = 'demo'; scope = $scope }
    @{ Authorization = 'Bearer ' + (Invoke-RestMethod http://localhost:5507/realms/shopflow/protocol/openid-connect/token -Method Post -Body $form).access_token }
}
function New-Order($body, $key = [guid]::NewGuid().ToString()) {
    Invoke-RestMethod http://localhost:5500/api/orders -Method Post -ContentType 'application/json' -Headers ((Get-Login lan) + @{ 'Idempotency-Key' = $key }) -Body $body
}
```

Token sống 5 phút, nên các lệnh dưới đăng nhập lại mỗi lần. Đăng nhập bằng mật khẩu thế này chỉ để thử trên máy: web thật dùng authorization code + PKCE.

Đặt một đơn. Trong body không có mã khách, vì khách là người trong token. Đơn đầu tiên chậm hơn vì mỗi service còn phải biên dịch handler:

```powershell
$body = '{"lines":[{"sku":"CASE","quantity":2},{"sku":"CHARGER","quantity":1}]}'
$key = [guid]::NewGuid().ToString()
$order = New-Order $body $key
$order | ConvertTo-Json
```

Đơn mới ở trạng thái `Pending`. Xem trang đơn hàng, sau một lát là `Confirmed` (đơn đầu tiên mất tới khoảng 10 giây):

```powershell
Invoke-RestMethod "http://localhost:5500/web/orders/$($order.id)" -Headers (Get-Login lan) | ConvertTo-Json -Depth 5
```

Minh biết mã đơn của Lan cũng không xem được: 404 chứ không phải 403, vì 403 đã là một câu trả lời "đơn này có thật". Không đăng nhập thì 401:

```powershell
try { Invoke-RestMethod "http://localhost:5500/web/orders/$($order.id)" -Headers (Get-Login minh) } catch { $_.Exception.Response.StatusCode }
try { Invoke-RestMethod "http://localhost:5500/web/orders/$($order.id)" } catch { $_.Exception.Response.StatusCode }
```

Gửi lại đúng request đó, cùng `$key`: vẫn là đơn cũ, hàng không bị trừ thêm.

```powershell
$again = New-Order $body $key
$again.id -eq $order.id
```

Thẻ bị từ chối (giới hạn 50 triệu): đơn thành `Cancelled`, hàng được trả lại, khách nhận hai tin.

```powershell
$big = New-Order '{"lines":[{"sku":"PHONE","quantity":3}]}'
$lan = Get-Login lan
do { Start-Sleep 1; $page = Invoke-RestMethod "http://localhost:5500/web/orders/$($big.id)" -Headers $lan } while ($page.status -eq 'Pending')
$page.status
(Invoke-RestMethod "http://localhost:5503/notifications/$($big.id)" -Headers (Get-Login nam back-office support.read)).text
```

**Đơn trả góp** (`installmentMonths` từ 1 đến 36): đơn nằm ở `Pending`, chưa thu đồng nào, cho tới khi có người duyệt.

```powershell
$slow = New-Order '{"lines":[{"sku":"PHONE","quantity":1}],"installmentMonths":12}'
$nam = Get-Login nam back-office instalments.decide
do { Start-Sleep 1; try { $wait = Invoke-RestMethod "http://localhost:5500/api/instalments/$($slow.id)" -Headers $nam } catch { $wait = $null } } until ($wait)
$wait
```

Duyệt đơn. Người duyệt là người trong token (`decidedBy`), không ai tự khai được. Lan dùng token của web nhận 401, Hoa là nhân viên nhưng làm việc khác nhận 403, trả lời
lần hai nhận 409. Khách chỉ bị thu 30%:

```powershell
$decide = @{ Uri = "http://localhost:5500/api/instalments/$($slow.id)/decision"; Method = 'Post'; ContentType = 'application/json'; Body = '{"approved":true}' }
$lan = Get-Login lan
foreach ($who in $lan, (Get-Login hoa back-office instalments.decide)) { try { Invoke-RestMethod @decide -Headers $who } catch { $_.Exception.Response.StatusCode } }
Invoke-RestMethod @decide -Headers $nam
try { Invoke-RestMethod @decide -Headers $nam } catch { $_.Exception.Response.StatusCode }
do { Start-Sleep 1; $page = Invoke-RestMethod "http://localhost:5500/web/orders/$($slow.id)" -Headers $lan } while ($page.status -eq 'Pending')
$page.status
(Invoke-RestMethod "http://localhost:5502/payments/$($slow.id)" -Headers (Get-Login nam back-office support.read)).amount
```

Gửi `"approved":false` thì đơn bị huỷ, hàng được trả lại, khách nhận tin. Muốn thấy lời nhắc và hết hạn mà không chờ 3 ngày: tắt hệ thống, đặt
`$env:Approval__RemindAfter = '00:00:20'` và `$env:Approval__Deadline = '00:01:00'`, rồi chạy lại AppHost trong cùng cửa sổ đó.

Mọi đơn của một khách, chỉ một lần đọc read model. `orderId` và `version` nghĩa là "tôi vừa đặt đơn này": trang chờ nó tối đa 0,5 giây,
chưa kịp thì trả `behind: true`.

```powershell
Invoke-RestMethod "http://localhost:5500/web/my/orders?orderId=$($order.id)&version=$($order.version)" -Headers (Get-Login lan) | ConvertTo-Json -Depth 5
```

Đổi giá: cần vai trò `price-manager`, và phải ở mạng trong (gateway không mở đường này). Trang thấy giá mới ngay. Khách gửi kèm `expectedTotal` cũ thì bị hỏi lại (409)
thay vì bị thu giá khác:

```powershell
Invoke-RestMethod http://localhost:5131/products/CASE/price -Method Put -ContentType 'application/json' -Headers (Get-Login hoa back-office prices.write) -Body '{"price":199000}'
(Invoke-RestMethod http://localhost:5500/api/products/CASE).price
try { New-Order '{"lines":[{"sku":"CASE","quantity":1}],"expectedTotal":250000}' } catch { $_.Exception.Response.StatusCode }
```

Read model đang ở đâu so với Kafka (`lag` = số event chưa xử lý, `unreadable` = số event không đọc được):

```powershell
Invoke-RestMethod http://localhost:5505/status -Headers (Get-Login nam back-office support.read) | ConvertTo-Json -Depth 4
```

## Nhìn vào bên trong

Mở <http://localhost:5508>: dashboard **ShopFlow** đi từ trên xuống theo đúng thứ tự nên hỏi. Khách có đang khổ không? Service nào chậm hoặc lỗi? Cái gì sắp hỏng?

**"Đơn này đang ở đâu?"** Lấy mã đơn, mở *Explore* → Tempo → TraceQL. Đợi khoảng 15 giây sau khi đặt, vì collector chờ trace xong mới gửi đi:

```
{ span.order.id = "mã-đơn" }
```

Một đơn là **một trace** qua Gateway, Ordering, Catalog, Inventory, RabbitMQ, Payment, Notification và ngược về Ordering. Đơn trả góp cũng vậy: người duyệt bấm sau hai ngày thì phần
thu tiền vẫn mọc tiếp trên cây cũ, vì Temporal giữ mã trace cùng workflow. Bấm vào một span để mở log của nó.

OrderHistory không nằm trong cây đó. Nó nhận đơn từ Kafka theo lô, mà một span chỉ có một cha. Lô là trace riêng, có *link* tới từng đơn:

```
{ link:traceID = "mã-trace" }
```

**Làm cho alert kêu.** Bắn một message mà Ordering không xử lý nổi thì sau khoảng nửa phút có ticket `DeadLetters` ở <http://localhost:5510>; test
`A_message_that_Ordering_gives_up_on_becomes_a_ticket` làm đúng việc đó. Muốn thấy `page`: dừng `inventory` trong dashboard rồi đặt hàng liên tục chừng một phút (mỗi lần nhận 503). Trang
`Alerts now` hiện `SloBurnsBudget`. Alert kêu thì làm gì: [`docs/runbook.md`](docs/runbook.md).

## Thử thêm

Trong dashboard, dừng `payment` rồi đặt đơn (đơn chờ, bật lại thì được thu tiền); dừng `inventory` rồi mở trang đơn hàng
(trang vẫn có, `missing` ghi `stock`). Ngân hàng hỏng: sửa `FailureRate` thành `1` trong `src/Services/ShopFlow.Payment/appsettings.json` khi hệ
thống đang chạy, đặt vài đơn, rồi sửa lại `0`. Dừng `order-history`: chỉ
trang "đơn của tôi" mất (503), đặt hàng và trang từng đơn vẫn chạy. Dừng `fulfilment` khi một đơn trả góp đang chờ, bật lại: đơn vẫn chờ, không mất gì.
Dừng `keycloak`: khách đã có token vẫn mua được, người mới thì nhận 503.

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

- `Platform.Tests` không cần Docker: chuẩn chung của mọi service, **mọi endpoint của mọi service đều đóng** trừ danh sách ghi rõ trong
  [`IdentityTests.cs`](tests/ShopFlow.Platform.Tests/IdentityTests.cs) (endpoint mới tự động bị kiểm tra), cách gọi hàng xóm, tắt êm, bản sao event so với hợp đồng, hợp đồng mới so với mọi bản
  đã công bố.
- `Component.Tests` (khoảng 2 phút): từng service với kho dữ liệu thật. Hai bản Catalog cùng thấy giá mới, Redis chết, database kẹt; 200 đơn giành 100
  điện thoại; event trùng, sai thứ tự, không đọc được; Kafka và MongoDB bị đóng băng. Đơn trả góp với Temporal thật: duyệt, từ chối, im lặng, restart giữa lúc
  chờ, Temporal đóng băng; và chạy lại hai lịch sử đã ghi. Realm được test
  như code: Keycloak thật đọc nó, test xin *mọi* scope cho từng service và so với danh sách được phép. Luật alert chạy trong Prometheus thật với thời gian giả
  ([`rules.test.yml`](observability/rules.test.yml)): cả ngày trôi qua trong vài mili giây.
- `AppHost.Tests` chạy cả hệ thống thật (khoảng 4 phút): đơn được xác nhận, bị huỷ, gửi trùng; đơn trả góp; Payment, Inventory, OrderHistory, Kafka, Temporal, Keycloak tắt; người
  này không xem được đơn của người kia; event thật so với hợp đồng; một đơn là một trace; mọi metric mà luật alert nhắc tới đều có thật; message chết thành ticket; collector đóng băng thì cửa hàng vẫn bán.

## Quy tắc

- Mỗi service có database riêng, chỉ nhận connection string của mình. Gọi nhau bằng tên (`http://catalog`), không bằng địa chỉ.
- **Mỗi service tự kiểm tra token, audience là tên của chính nó** (`AddServiceAuthentication`). Endpoint đóng theo mặc định; mỗi endpoint đòi một scope (chương trình nào
  gọi), thao tác của nhân viên đòi thêm vai trò (người nào gọi). Mở cho mọi người thì ghi `AllowAnonymous` **và** thêm vào danh sách trong `IdentityTests.cs`.
- **Người gọi là ai thì lấy từ token** (`user.Subject()`), không bao giờ từ body, đường dẫn hay header. Dữ liệu của người khác là 404.
- **Gọi hàng xóm phải chọn quyền của ai:** `CallAs.TheUser(scope)` đổi token của khách, `CallAs.Ourselves(scope)` dùng quyền của service, `CallAs.Nobody` khi ai cũng được
  biết câu trả lời. Service cần scope mới thì sửa realm, và test của realm sẽ đỏ cho tới khi danh sách được sửa theo.
- `/health/live` không kiểm gì; `/health/ready` chỉ kiểm thứ service sở hữu. RabbitMQ, Redis, Kafka, Temporal hay Keycloak chết giữa chừng thì service vẫn "ready".
- **Hợp đồng nằm trong [`contracts/`](contracts/)**: [`catalog.proto`](contracts/catalog.proto) và [`shopflow.asyncapi.yaml`](contracts/shopflow.asyncapi.yaml).
  Mỗi service tự chép event nó cần; không có thư viện chung chứa nghiệp vụ. Sửa hợp đồng trước, code sau.
- **Sửa hợp đồng event thì tăng `info.version` và chép file vào [`contracts/published/`](contracts/published/)**. Test so bản mới với *mọi* bản đã công bố: chỉ
  được thêm message mới hoặc field không bắt buộc. Đổi khác đi thì đặt tên event mới (`.v2`). File đã công bố không sửa nữa.
- **Cache để xem, database để tính tiền.** Trang sản phẩm đi qua `ProductPages`; giá của đơn hàng luôn đi qua `PriceService`. Đổi giá chỉ qua `PriceChanges`.
- **Redis là tuỳ chọn:** mọi lệnh có hạn 200 ms, hỏng thì bỏ qua. Không đặt dữ liệu không thể mất vào đó.
- **Topic `orders.v1` giữ mãi mãi**, nên không có tên, điện thoại, địa chỉ hay chữ tự do trong event. Mỗi event chứa cả đơn; người đọc giữ `version` cao nhất.
- Read model không có dữ liệu gốc. Sai thì dựng lại, không sửa tay.
- **Gọi HTTP bằng `AddServiceClient`** ([`ServiceClients.cs`](src/ShopFlow.ServiceDefaults/ServiceClients.cs)): token, timeout, bulkhead, circuit breaker, ngân sách thời gian
  `X-Budget-Ms`. Body được đọc hết *bên trong* retry và timeout; field mà thiếu sẽ thành 0 hoặc `false` thì đánh dấu `[JsonRequired]`. Mặc định **không retry**. Chỉ Ordering retry khi gọi đồng bộ; với Payment, chính hàng đợi là tầng retry.
- **Service không biết ai đang nhìn nó.** Nó gửi tất cả tới một địa chỉ (`OTEL_EXPORTER_OTLP_ENDPOINT`); collector chọn, che email và chia đi. Collector chết thì cửa hàng vẫn bán.
- **Làm việc với một đơn thì gọi `ServiceTelemetry.ThisIsAbout(orderId)`.** Mã đơn nằm trên span, không bao giờ trên metric. Metric của ta chỉ được mang các nhãn trong danh sách
  `MetricTags` ([`ServiceTelemetry.cs`](src/ShopFlow.ServiceDefaults/Telemetry/ServiceTelemetry.cs)); nhãn khác bị bỏ.
- **Chỉ lời hứa bị phá mới gọi người dậy** (`severity: page`, [`slo.yml`](observability/rules/slo.yml)). Nguyên nhân thì thành ticket ([`causes.yml`](observability/rules/causes.yml)). Alert mới
  phải có mục trong [`runbook.md`](docs/runbook.md); thiếu thì test đỏ.
- **Lời hứa mới:** một dòng budget trong `slo.yml`, một service gọi `AddSli` và `SliCounter.Count`.
- **Mỗi pool tối đa 25 connection.** Tổng của mọi pool, mọi bản, phải vừa `max_connections` của PostgreSQL ([Lab 22](../labs/22-load-capacity/README.md)). Tăng thì tính lại.
- **Không `.Result`, không `.Wait()`** trong code chạy trên thread pool. `OrderFeed` được phép vì nó có thread riêng ([Lab 23](../labs/23-production-diagnostics/README.md)).
- Không giữ connection database trong lúc chờ service khác. Ghi dữ liệu và phát event trong một transaction bằng `Outbox`.
- **Workflow chỉ quyết định, activity mới chạm ra ngoài.** Trong [`FulfilmentWorkflow.cs`](src/Services/ShopFlow.Fulfilment/FulfilmentWorkflow.cs) không có đồng hồ của
  máy, số ngẫu nhiên hay I/O. Activity có thể chạy hơn một lần nên luôn gửi kèm mã đơn. Input, kết quả và mã workflow không chứa dữ liệu cá nhân.
- **Sửa workflow thì test replay phải xanh.** Đơn đang chờ được bắt đầu bằng code cũ. Test đỏ thì dùng `Workflow.Patched()`, không ghi lại lịch sử cho xanh.
- Endpoint nội bộ của Ordering nằm dưới `/internal`, vì gateway chuyển *mọi thứ* dưới `/api/orders` cho Ordering.
- Consumer chống trùng bằng khoá nghiệp vụ (`orderId`, hoặc `orderId` + `version`).
- Cấu hình chỉ qua `appsettings` hoặc biến môi trường, ví dụ `Calls__inventory__AttemptTimeoutMs`, `CardProvider__DelayMs`, `RequestBudgetMs`.
- `ShopFlow.ServiceDefaults` và `ShopFlow.Messaging` chỉ chứa phần kỹ thuật.
- Service mới: `dotnet new shopflow-service` (xem [Lab 03](../labs/03-local-platform-aspire/README.md#bước-6-service-thứ-tư-trong-vài-phút)), rồi thêm vào solution, `AppHost.cs`,
  `ServiceHosts.cs`, gọi `AddServiceAuthentication` và khai client trong realm. Có event thì thêm `AddServiceMessaging` và hợp đồng.

## Vì sao làm như vậy

**Lời hứa "đặt hàng" đo ở Gateway, không ở Ordering như [Lab 21](../labs/21-slo-alerting/README.md).** Ordering chết thì không đếm được gì, và theo số liệu của chính nó thì giờ vừa rồi
rất đẹp. Gateway là chỗ cuối cùng còn thuộc về ta trên đường tới khách. Người bị giới hạn vì gọi quá nhiều (429 của chính Gateway) không được đếm, tốt cũng không mà xấu cũng không: nếu
không thì ai có một vòng lặp cũng đốt được error budget và gọi ta dậy. Gateway vẫn không biết đơn hàng là gì: route ghi `"Slo": "checkout"` trong `appsettings.json`.

**Lời hứa "xác nhận trong 2 phút" đo ở Ordering**, vì chỉ nó biết lúc nào đơn có câu trả lời. Đơn trả góp không tính: chúng chờ người. Đơn có từ trước khi có cột `judged` cũng không tính,
nếu không thì lần deploy đầu tiên sẽ tạo ra hàng nghìn đơn "trễ" trong một phút.

**Một bộ luật cho mọi lời hứa, viết tay, không sinh ra từ C# như Lab 21.** Ngưỡng nằm trong series `slo:error_budget:ratio`, luật so theo nhãn `slo`. Lab 21 sinh file để so nhiều chiến lược;
ở đây 60 dòng đọc được bằng mắt thì đủ.

**Lô đọc từ Kafka dùng link, không làm con của từng đơn.** Ngoài chuyện một span chỉ có một cha: dựng lại read model là đọc lại mọi đơn từ đầu, và khi đó mỗi trace cũ hàng tháng trời sẽ mọc
thêm một nhánh.

**Telemetry không tới dashboard của Aspire khi bộ quan sát bật.** Gửi cả hai nơi thì được, nhưng phải đưa khoá của dashboard cho collector và có hai chỗ để xem cùng một thứ. Log dạng chữ
của từng service vẫn ở đó.

**Load test của Lab 22 không chạy trên hệ thống này.** Gần chục service và 13 container tranh nhau một CPU thì con số không nói lên gì. Phần lấy từ Lab 22 là cách tính pool và luật "không gọi ra
ngoài trong lúc mở transaction"; đã rà lại cả hai.

**Gateway không kiểm tra token của người dùng.** Service phía sau dù sao cũng phải kiểm tra, vì không phải ai cũng đi qua gateway ([Lab 16](../labs/16-service-identity/README.md)).
Kiểm tra thêm ở gateway chỉ chặn rác sớm hơn, đổi lại nó phải biết trang nào mở, trang nào đóng: thêm một chỗ phải sửa cùng lúc. Đổi ý khi có tấn công bằng token rác, hoặc khi
trình duyệt chỉ giữ cookie và gateway là nơi đổi cookie lấy token.

**Chỉ hai lời gọi mang danh khách:** Bff hỏi Ordering và OrderHistory, vì ở đó câu trả lời phụ thuộc người hỏi. Giữ hàng và đọc tồn kho dùng quyền của service: Inventory không
quan tâm khách là ai, và một token của service dùng chung được cho mọi khách, còn token đổi thì mỗi khách một cái. Fulfilment luôn dùng quyền của mình, vì lúc thu tiền thì người
duyệt đã về từ lâu; ai duyệt nằm trong lịch sử của workflow.

**Không có OpenFGA** ([Lab 17](../labs/17-relationship-authz/README.md)). Quyền ở đây chỉ có hai loại: "đơn của chính tôi" (một phép so sánh với `customer_id`) và vai trò. Chưa có
kho, vùng hay đại lý để quyền *đi theo quan hệ*. Thêm OpenFGA là thêm một thứ phải sống để xem được đơn, và thêm một luồng đồng bộ. Đổi ý khi nhân viên chỉ được thấy đơn của kho
mình, hoặc khách chia sẻ đơn cho người khác.

**Không có Pact** ([Lab 18](../labs/18-contract-testing/README.md)). Mọi service nằm trong một repo, build và chạy test cùng nhau, và `AppHost.Tests` cho chúng nói chuyện thật. Pact đáng giá
khi hai bên deploy riêng: lúc đó câu hỏi "bản này có chạy được với bản đang ở production không" không test nào trong repo trả lời được.

**Service bật lên khi Keycloak đang chết trả 503, không phải 401.** Nó chưa có khoá nào nên token nào cũng trông như giả. 401 sẽ đẩy mọi khách tới trang đăng nhập của một Keycloak
đang chết.

**Event vào Kafka bằng outbox có sẵn của Wolverine, không dùng Debezium.** `OrderChanged` được ghi vào bảng của Wolverine trong cùng transaction với đơn hàng;
một handler ghi nó vào Kafka và thử lại mãi khi Kafka chết. [Lab 11](../labs/11-cdc-outbox/README.md) nói rõ khi nào không cần CDC, và ở đây đúng như vậy: một
service .NET, ít event, đã có outbox. Kafka Connect thêm khoảng 0,65 GB RAM và một replication slot có thể làm đầy đĩa của Ordering khi connector dừng. Cái giá:
sau khi thử lại, event có thể trùng hoặc sai thứ tự, vì vậy mỗi event mang `version` và *toàn bộ* đơn hàng. Đổi ý khi: có service không phải .NET, hoặc phải lấy
dữ liệu từ hệ thống không sửa được code.

**Kafka không đi qua proxy cổng của Aspire (`isProxied: false`).** Aspire đặt một proxy trước mỗi cổng. Sau khi Kafka đóng băng khoảng một phút, proxy đó có lúc nhận kết nối mới
mà không chuyển đi: 6 trong 18 lần, trong khi hỏi thẳng cổng của Docker thì Kafka trả lời ngay. Bỏ proxy: 0 trong 30 lần. Bài học khi tìm lỗi: hỏi *cùng một câu* ở hai điểm trên
đường đi, chỗ nào hết trả lời thì lỗi nằm ngay trước đó.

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

Đo 2026-12-27 trên máy 32 luồng CPU, bản Debug, sau khoảng 500 đơn trả ngay và 100 đơn trả góp đã duyệt, không có phép đo khác chạy cùng lúc. RAM của process là
working set, của container là `docker stats`. Một lần đo, dùng để ước lượng.

| Phần | RAM |
|---|---|
| 9 service | 2.245 MB. Ordering 383, Fulfilment 349, Payment 319, Notification 308, Inventory 307, OrderHistory 161, Catalog 144, Bff 138, Gateway 136 |
| 7 container | 1.840 MB (Keycloak 688, Kafka 366, PostgreSQL 281, MongoDB 211, Temporal 146, RabbitMQ 142, Redis 6) |
| Aspire (AppHost, dashboard, dcp) | 1.670 MB |
| 6 container quan sát (Module 4) | 820 MB (Grafana 321, Collector 186, Tempo 131, Loki 115, Prometheus 51, Alertmanager 17), sau khoảng 900 đơn |

- Năm service nặng nhất là năm service đã biên dịch handler của Wolverine lúc chạy. Keycloak là container nặng nhất.
- **Đặt đơn**, 8 đơn một lúc, 390 đơn: p50 29 ms, p95 53 ms.
- **Trang chi tiết đơn** (Bff gọi ba service): p50 7,5 ms, p95 32 ms khi token đã có trong cache. Trang đầu tiên sau mỗi lần đăng nhập phải đổi token: p50 14,7 ms, p95 39 ms
  (30 lần đăng nhập).
- **Lịch sử theo kịp đơn vừa đặt:** 100 lần đặt đơn rồi mở ngay "đơn của tôi": p50 68 ms, p95 85 ms, chậm nhất 99 ms, không lần nào `behind`. Mở trang bình thường:
  p50 5,7 ms, p95 31 ms.
- **100 đơn trả góp cùng chờ, rồi được duyệt gần như cùng lúc:** đơn cuối thành `Confirmed` sau 1,2 giây. Ngân hàng giả trả lời sau 100 ms và nhận 10 lượt thu một lúc, nên
  riêng phần đó đã cần khoảng 1 giây.

Đo 2026-12-27, Module 4, bản Debug, đặt đơn qua Gateway, 8 đơn một lúc, 200 đơn mỗi lượt, 3 lượt mỗi lần khởi động:

| | p50 | p95 |
|---|---|---|
| Module 3 (một lần khởi động) | 27–29 ms | 50–63 ms |
| Module 4, `Observability=false` (một lần) | 28–29 ms | 50–56 ms |
| Module 4, có quan sát (hai lần) | 30–36 ms | 48–59 ms |

- **Có một phiên chậm hẳn: p50 58–112 ms**, ngay sau khi chạy bộ test toàn hệ thống. Trace cho thấy *mọi* truy vấn PostgreSQL đều mất khoảng 9 ms, trong khi `pgbench` chạy bên trong container chỉ
  mất 0,2 ms, tức là nghi đường mạng từ Windows vào Docker. Những lần khởi động sau không lặp lại nữa. **Chưa rõ nguyên nhân.**
- **Diễn tập sự cố:** đang bán bình thường thì giết `inventory`. 23 giây sau có `page` cho lời hứa `checkout`; `confirmation` vẫn xanh, vì đơn đã nhận vẫn được xác nhận. Lịch sử lúc đó mới
  có vài phút, nên cửa sổ 1 giờ gần như trống và vượt ngưỡng ngay. Sau một ngày bình thường sẽ lâu hơn (Lab 21: thêm khoảng 52 giây).

Đo 2026-12-26, trước khi có Fulfilment và Keycloak (chưa đo lại):

- **Kafka đóng băng 60 giây**, 150 đơn đặt trong lúc đó: cả 150 được nhận (p50 24 ms, p95 31 ms). Topic có thêm 4 event trùng do gửi lại, lịch sử vẫn đúng.

Đo 2026-12-27, ba hệ thống chạy cùng lúc trên một máy, mỗi lần đặt 3 đơn trong lúc Kafka đóng băng:

- **Kafka sống lại thì bao lâu lịch sử mới đủ đơn?** 30 lần đóng băng, mỗi lần 48–98 giây: nhanh nhất 2,6 giây, trung vị 16 giây, chậm nhất 32,5 giây. Phần lớn là thời gian event
  *chờ tới lượt gửi lại*, không phải Kafka chậm. Trước đó lần chờ dài nhất là 30 giây (cộng jitter, gấp đôi), có đơn tới sau 68 giây; nay là 10 giây.

Đo 2026-12-25, ở Module 1 (chưa đo lại):

- Hai bản Ordering và hai bản Payment cùng chạy, 100 key gửi đồng thời tới cả hai bản Ordering: đúng 100 đơn, trừ đúng 100 hàng.
- Giết hẳn một trong hai bản Payment khi nó đang giữ 55 đơn: bản còn lại nhận việc và xong sau **77 giây**. Thời gian này là để Wolverine chắc chắn bản kia đã chết.
- Ngân hàng hỏng hoàn toàn 20 giây với 150 đơn chờ: 147 đơn xong sau 14 giây kể từ lúc ngân hàng chạy lại, đơn cuối sau 48 giây.

## Còn thiếu, có chủ đích

- **Alert chưa tới điện thoại của ai.** Alertmanager xếp đúng người nhận, nhưng chưa nối với PagerDuty, Slack hay Jira. Cũng chưa có dịch vụ bên ngoài nghe `Watchdog`.
- **Lời hứa tính trên 30 ngày, nhưng số liệu mất khi tắt hệ thống.** Prometheus, Tempo và Loki không có volume. Luật vẫn đúng, chỉ là chưa bao giờ có đủ 30 ngày.
- Token hỏng hàng loạt thì khách nhận 401, và lời hứa "đặt hàng" tính 401 là câu trả lời tốt. Chỉ thấy được khi biểu đồ số đơn tụt xuống; chưa có alert cho việc đó.
- Chưa có continuous profiling (Lab 23 chỉ giới thiệu) và chưa có `dotnet-monitor` chạy cạnh service: tới Kubernetes ở Module 5 mới có chỗ để đặt.
- **Hàng bị giữ mà không có đơn.** Ordering giữ hàng trước, lưu đơn sau. Lỗi ở giữa và khách không gửi lại request thì hàng bị giữ mãi. Workflow của Lab 15 *không* chữa
  được, vì nó chỉ bắt đầu khi đơn đã có. Thuốc đúng là lần giữ hàng tự hết hạn: Inventory đặt hạn cho mỗi lần giữ, đơn được lưu thì xác nhận, quá hạn thì trả hàng.
- **Nhân viên duyệt được đơn trả góp của chính mình.** Fulfilment không biết ai là khách của đơn. Muốn chặn thì đưa mã khách vào input của workflow.
- **Message không mang danh tính.** Ai ghi được vào RabbitMQ hay Kafka thì giả được event. Broker mới chỉ có một user chung.
- Token của khách không thu hồi được trước khi hết hạn: 5 phút, cộng 5 phút lệch đồng hồ mà .NET cho phép. Keycloak chỉ có một bản, dữ liệu mất cùng container; mã người dùng ghi cố định trong realm để đơn cũ vẫn
  tìm được chủ. Secret của từng service nằm trong file dev: Lab 28. Cổng 5507 mở cả trang quản trị.
- Lời nhắc sau 1 ngày mới chỉ là một dòng cảnh báo trong log: chưa có danh sách đơn chờ duyệt, chưa có kênh nào tới nhân viên.
- Trả góp mới có khoản trả trước (30%). Các kỳ sau chưa ai thu, và chưa có hoàn tiền.
- Temporal ở đây là bản cho máy dev, trạng thái nằm trong RAM: container đó chết thì mọi đơn đang chờ mất người theo dõi và nằm mãi ở `Pending`. Production dùng
  `temporalio/server` với PostgreSQL, như [`docker-compose.yml`](../labs/15-durable-workflow/docker-compose.yml) của Lab 15.
- Mọi service dùng chung user `postgres`: Lab 28.
- Handler của Wolverine được biên dịch lúc chạy (`TypeLoadMode.Dynamic`): đơn đầu tiên chậm và tốn RAM. Bản production nên sinh code lúc build (`Static`).
- `customerId` nằm mãi trong Kafka. Nó không phải tên, nhưng vẫn nối được với một người. Phải xoá theo yêu cầu thì cần mã hoá theo khách
  ([Lab 12](../labs/12-cqrs-read-models/README.md)).
- Một broker Kafka, `replication.factor` 1, không volume: máy hỏng là mất log. Production cần ba broker (Lab 09). Log mất thì read model không dựng lại từ đầu được
  nữa; khi đó Ordering phải phát lại mọi đơn, và chưa có lệnh làm việc này.
- Event không ghi được vào Kafka vì lỗi *không phải* của Kafka sẽ vào dead-letter của Wolverine (bảng trong database `ordering`). Có ticket `DeadLetters`, nhưng chưa có lệnh đưa message trở lại.
- Trang "đơn của tôi" chỉ có 20 đơn mới nhất, chưa có trang tiếp theo.
