# Runbook: alert kêu thì làm gì

Mỗi alert một mục, tên mục là tên alert. Luật nằm ở [`observability/rules/`](../observability/rules/). `page` gọi người dậy, `ticket` chờ tới sáng.
Grafana: <http://localhost:5508>, Prometheus: <http://localhost:5509/alerts>, Alertmanager: <http://localhost:5510>.
Trên cluster: <http://127.0.0.1:5522>, <http://127.0.0.1:5523/alerts>, <http://127.0.0.1:5524>.

**Trước khi restart bất cứ thứ gì: giữ lại bằng chứng.** Restart làm hết triệu chứng và xoá luôn nguyên nhân ([Lab 23](../../labs/23-production-diagnostics/README.md)).

### Trên máy (Aspire)

Service chạy như process, tìm mã process bằng `dotnet-stack ps`:

```powershell
dotnet-stack report -p <pid> > stack.txt
```

```powershell
dotnet-gcdump collect -p <pid>
```

### Trên Kubernetes

Image không có shell, không có công cụ nào. Gắn tạm một container `dotnet-monitor` vào pod **đang chạy**: service không restart, khách không thấy gì. Chạy ở gốc repo, sau khi trỏ `kubectl` đúng cluster:

```powershell
$env:KUBECONFIG = "$PWD\system\.kubeconfig"
```

```powershell
$pod = kubectl get pods -n shop -l app=ordering -o jsonpath='{.items[0].metadata.name}'
```

```powershell
kubectl debug -n shop $pod --image=mcr.microsoft.com/dotnet/monitor:10 --target=ordering --container=monitor --profile=restricted --custom=system\deploy\monitor.json -- dotnet-monitor collect --no-auth --urls http://localhost:52323
```

Mở đường vào trong một cửa sổ PowerShell khác (đặt lại `KUBECONFIG` và `$pod` ở đó):

```powershell
kubectl port-forward -n shop $pod 52323:52323
```

Rồi lấy heap, và 30 giây trace (mở bằng PerfView hoặc Visual Studio):

```powershell
Invoke-WebRequest http://127.0.0.1:52323/gcdump -OutFile ordering.gcdump
```

```powershell
Invoke-WebRequest 'http://127.0.0.1:52323/trace?durationSeconds=30' -OutFile ordering.nettrace
```

- Hai container thấy nhau nhờ chung volume `/tmp` (nơi .NET mở cổng chẩn đoán) và chung không gian process (`--target`). [`monitor.json`](../deploy/monitor.json) làm việc đó, và giữ đúng luật `restricted`.
- `--no-auth` chấp nhận được vì nó chỉ nghe trong pod: muốn tới phải có quyền `port-forward`. **Dump chứa dữ liệu của khách**, giữ như giữ database.
- Container tạm không gỡ được. Nó mất khi pod được thay, nên lấy xong thì xoá pod đó.
- Muốn giữ cả pod để xem tiếp mà không cho khách vào: `kubectl label pod -n shop $pod app-`. Deployment tạo ngay pod khác thay chỗ.

## SloBurnsBudget

Nhãn `slo` nói lời hứa nào đang bị phá.

**`checkout`: 99,9% lần đặt hàng nhận câu trả lời tốt trong 1 giây.** Đo ở Gateway. Khách đang thấy: bấm "Đặt hàng" thì lỗi, hoặc phải đợi.

1. **Còn đang xảy ra không?** Xem *Burn rate* trên dashboard. Đường 5 phút đã xuống dưới 1 thì lỗi đã hết: đừng làm gì vội, sang bước 4.
2. **Vừa có gì thay đổi?** Có deploy hay đổi cấu hình trong 1 giờ qua thì **rollback trước, tìm nguyên nhân sau**.
3. **Lấy một lần đặt hàng hỏng và xem nó dừng ở đâu.** Trong Grafana, *Explore* → Tempo, câu tìm: `{ resource.service.name = "gateway" && name =~ "POST /api/orders.*" && (status = error || duration > 1s) }`.
   Ordering cần Catalog (giá) và Inventory (giữ hàng) để trả lời. Payment, RabbitMQ, Kafka, Temporal chết thì đơn vẫn được nhận.
4. **Xong rồi:** ghi lúc bắt đầu, lúc hết, phần budget đã mất.

**`confirmation`: 99% đơn trả ngay được xác nhận hoặc từ chối trong 2 phút.** Đo ở Ordering. Khách đang thấy: đặt được, rồi đơn cứ "đang xử lý". Biểu đồ HTTP lúc
này thường xanh hết.

1. **Payment còn sống không, ngân hàng còn trả lời không?** Log của `payment` có `BrokenCircuitException` là ngân hàng. Đơn tự xong khi ngân hàng chạy lại.
2. **Có message chết không?** Xem [DeadLetters](#deadletters).
3. Hết sự cố rồi, alert còn kêu tối đa khoảng 30 phút. Đơn đã trễ vẫn là trễ.

## SloNoData

Năm phút không ai đếm gì cho lời hứa này. **Coi như nó đã chết** cho tới khi chứng minh được điều ngược lại: tự đặt một đơn.

- `checkout` im lặng: Gateway đã tắt. `confirmation` im lặng: Ordering đã tắt.
- **Cả hai cùng im:** nhiều khả năng đứt ở đường gửi số liệu. Xem log của container `collector`, rồi `prometheus`. Cửa hàng vẫn bán bình thường khi collector chết.

## ThreadPoolQueue

Việc đang xếp hàng chờ thread. CPU thấp mà hàng đợi dài: có code chặn thread (`.Result`, `.Wait()`, `lock` quanh I/O).

1. Chạy `dotnet-stack report` hai lần, cách nhau vài giây. Nhiều thread đứng cùng một chỗ thì đó là thủ phạm.
2. Chỉ sau đó mới restart. CPU đang 100% thì đây là quá tải, không phải thread bị chặn: xem [Lab 22](../../labs/22-load-capacity/README.md).

## ConnectionPoolFull

Hơn 80% connection của một pool đang bận suốt 2 phút. Nhãn tên pool có `Application Name`: `requests` là của request, `messaging` là của Wolverine.

1. Hỏi PostgreSQL xem chúng đang làm gì:
   `select application_name, state, count(*), max(now() - state_change) from pg_stat_activity where datname = '<service>' group by 1, 2;`
2. `active` nhiều: truy vấn chậm hoặc chờ khoá. `idle in transaction` nhiều: có code gọi ra ngoài trong lúc mở transaction. `idle` nhiều mà service nói đang bận: connection bị rò rỉ,
   ai đó mở mà không trả lại.
3. Đừng tăng cỡ pool trước khi biết câu trả lời: tổng các pool phải vừa `max_connections` ([Lab 22](../../labs/22-load-capacity/README.md)).

## DeadLetters

Service đã bỏ cuộc với một message sau vài lần thử. Không mất, nhưng cũng không ai xử lý nữa: một đơn có thể đang kẹt.

1. Nhãn `service_name` nói ai bỏ cuộc. Mở RabbitMQ (trong dashboard của Aspire), hàng đợi `wolverine-dead-letter-queue`; với event vào Kafka thì xem bảng `wolverine.wolverine_dead_letters`
   trong database `ordering`. Lý do nằm trong header `exception-message` hoặc cột cùng tên.
2. Sửa nguyên nhân trước, rồi mới đưa message trở lại hàng đợi. Consumer chống trùng, nên gửi lại là an toàn.
3. Alert đếm từ lúc service khởi động. **Restart làm alert im, message vẫn còn nằm đó.**

## HistoryBehind

"Đơn của tôi" đang thiếu đơn mới, dù trang vẫn trả lời nhanh và xanh. Đặt hàng không bị ảnh hưởng.

1. Log của `order-history` có `are not saved, trying again`: MongoDB. Có `Consume:`: Kafka.
2. Đang dựng lại một generation mới (`Build` là `v1,v2`)? Khi đó `v2` chậm là bình thường.
3. Read model không có dữ liệu gốc: không chắc thì dựng lại, đừng sửa tay (xem [README](../README.md)).

## Dữ liệu bị xoá nhầm

Không có alert nào cho việc này: dashboard vẫn xanh, khách vẫn mua ([Lab 33](../../labs/33-disaster-recovery/README.md)). Chỉ dành cho cluster, và chỉ PostgreSQL.

1. **Đừng tắt gì, đừng xoá gì.** Database hỏng vẫn đang nhận đơn mới. `shop.ps1 reconcile` cho biết hỏng tới đâu.
2. **Tìm giờ xảy ra**, đổi ra UTC, lấy sớm hơn một chút. Lấy muộn quá thì bảng trong bản khôi phục cũng trống: không hại gì, chỉ cần thử lại.
3. `shop.ps1 restore "<giờ>"`, rồi **nhìn vào bản khôi phục** trước khi làm gì tiếp.
4. `shop.ps1 undelete <service> <bảng>` chép các dòng thiếu về. Nó in luôn kết quả đối soát.
5. Còn lệch vài đơn là các đơn rơi giữa mốc đã chọn và lúc xoá. Lặp lại bước 3 và 4 với mốc muộn hơn; dòng đã có không bị đè.
6. Dòng bị **sửa** sai (`UPDATE`) thì `undelete` không giúp: nó chỉ thêm dòng thiếu. So bằng mắt trong `postgres-restored` rồi sửa có người duyệt.
7. Lệch về tiền (`charged, but no such order`, `charged another amount`) thì dừng lại, gọi người phụ trách. Máy không biết nên hoàn tiền hay dựng lại đơn.
8. Khớp rồi: `kubectl delete pod postgres-restored -n platform`.

## Watchdog

Alert này **luôn** kêu, và phải luôn kêu. Một dịch vụ ở ngoài hệ thống chờ nó vài phút một lần và gọi người khi nó *ngừng*: khi đó Prometheus hoặc Alertmanager đã chết,
và sự im lặng của mọi alert khác không còn nghĩa gì. Trên máy dev chưa có dịch vụ đó.
