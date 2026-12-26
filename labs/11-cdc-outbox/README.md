# Lab 11 — CDC đọc outbox: "Relay quét bảng liên tục, database nóng"

> Module 2 – Dữ liệu phân tán · ~3 giờ · Yêu cầu: Lab 08, Lab 09, Docker (~2,5 GB RAM); nên ôn BeginDDD Lab 28, BeginRabbitMQ Lab 17 · Jira: [`TECH-225`](https://henryit.atlassian.net/browse/TECH-225)

## 🎫 Ticket

**SF-4111** · Người yêu cầu: **Khoa (SRE)** và **chị Hoa (trưởng kho)** · Ưu tiên: **High**

> **Khoa:** relay của Ordering hỏi bảng outbox suốt ngày đêm, kể cả lúc 3 giờ sáng không có đơn. Giãn nhịp ra thì event trễ vài giây, siết lại thì database nóng.
> **Chị Hoa:** khách hỏi "hàng đi chưa", chỉ chương trình kho năm 2009 biết. Người viết đã nghỉ, không ai còn source code.

**Nhiệm vụ:** thay relay tự viết bằng Debezium, đo xem được gì và mất gì, và cho chương trình kho phát event mà **không sửa một dòng code nào của nó**.

## 🔍 Vì sao vấn đề này xảy ra

**Outbox** (Lab 08): ghi đơn và ghi event trong cùng một transaction, một tiến trình khác gửi event đi. Tiến trình đó gọi là **relay**. Relay kiểu **polling** cứ hỏi "có gì mới không?" và phải chọn một trong hai cái khổ: hỏi dày thì tốn, hỏi thưa thì trễ.

PostgreSQL thật ra đã ghi sẵn mọi thay đổi ra một cuốn sổ: **WAL**. WAL được ghi xuống đĩa *trước* file dữ liệu của bảng, để mất điện thì dựng lại được. **CDC** (change data capture) là đọc luôn cuốn sổ đó, thay vì hỏi bảng.

| Từ | Nghĩa |
|---|---|
| **WAL** | Write-ahead log: nhật ký mọi thay đổi, **chung cho cả server**, không chia theo database |
| **LSN** | Vị trí trong WAL, giống offset của Kafka |
| **Logical replication** | Dịch WAL từ "byte thứ mấy của trang nào" thành "INSERT dòng này vào bảng kia". Cần `wal_level=logical` |
| **Publication** | Danh sách bảng và loại thao tác được phép gửi ra ngoài |
| **Replication slot** | Dấu trang của người đọc. PostgreSQL **không được xoá** WAL từ dấu trang trở đi |
| **Snapshot** | Lần đầu chạy: đọc các dòng đã có bằng `SELECT`, rồi mới đọc tiếp WAL |
| **Kafka Connect** | Tiến trình chạy các connector, cấu hình qua REST. **Debezium** là connector đọc WAL |
| **SMT** | Single message transform: bước sửa từng message trước khi ghi vào Kafka |

```mermaid
flowchart LR
  O[Ordering] -- "1 transaction:<br/>orders + outbox" --> PG[(PostgreSQL)]
  PG -- WAL --> S[/slot ordering_outbox/]
  K[Chương trình kho 2009] --> W[(warehouse.shp_dlv)]
  W -- WAL --> S2[/slot legacy_warehouse/]
  S --> D[Debezium<br/>+ Outbox Event Router] --> T1[orders.v1]
  S2 --> D2[Debezium] --> R[topic thô] --> A[WarehouseAdapter<br/>lớp dịch] --> T2[shipments.v1]
```

## 🛠️ Giải quyết

Bật PostgreSQL 17, một broker Kafka và một Kafka Connect (image Debezium khoảng 2,5 GB, lần đầu tải hơi lâu). Đứng ở thư mục lab:

```powershell
docker compose up -d --wait
```

Vào `start/`, chạy test (test tự bật bộ container riêng, mất khoảng 1 phút). Lúc đầu 32/37 test đỏ:

```powershell
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `ShopFlow.Ordering/OrderStore.cs` | Ghi event vào outbox trong cùng transaction |
| 2 | `connectors/outbox.json` | Outbox Event Router: dòng → topic, key, header |
| 3 | `connectors/outbox.json` | Chịu được hai tai nạn: mất slot, outbox im lặng |
| 4 | `ShopFlow.Cdc/SlotMonitor.cs` | Đọc và đánh giá replication slot |
| 5 | `ShopFlow.Analytics/SalesStore.cs` | Consumer khử trùng bằng bảng inbox |
| 6 | `ShopFlow.WarehouseAdapter/ShipmentTranslator.cs` | Lớp dịch cho bảng của kho |
| 7 | `ShopFlow.Ordering/OutboxPartitions.cs` | Dọn outbox theo ngày |

### 1. Outbox vẫn cần, chỉ người gửi thay đổi

CDC **không** thay outbox. Nó chỉ thay relay. Event vẫn do Ordering viết ra, bằng ngôn ngữ của nghiệp vụ, trong cùng transaction với đơn. Đọc CDC thẳng từ bảng `orders` là chuyện khác hẳn, xem Break 2.

### 2. Outbox Event Router: một dòng thành một event

| Cột | Thành | Ví dụ |
|---|---|---|
| `aggregatetype` | Tên topic, ở đây `<giá trị>.v1` | `orders` → `orders.v1` |
| `aggregateid` | **Key** của Kafka, nên event của một đơn nằm cùng partition, đúng thứ tự | `SO-1a2b…` |
| `payload` | Nội dung message, gửi nguyên văn nhờ `StringConverter` | JSON của `OrderEvent` |
| `id`, `type` | Header | để khử trùng, để lọc |
| `occurred_at` | Thời gian của message, để tua lại theo giờ (Lab 09) | cột phải là `timestamp`, xem 🧯 |

Debezium là producer Java, băm key bằng murmur2. Producer .NET của Lab 09 đã đặt `Murmur2Random` nên hai bên chọn **cùng partition**. Có test chứng minh.

Mật khẩu trong file connector là `${env:CDC_PASSWORD}`: `GET /connectors/<tên>/config` trả về nguyên cấu hình, viết mật khẩu vào đó là ai gọi được API cũng đọc được.

### 3. Người quản trị database chuẩn bị gì

Xem [`OrderingDatabase.cs`](solution/src/ShopFlow.Ordering/OrderingDatabase.cs):

- `wal_level=logical`: **phải khởi động lại** PostgreSQL. Trên hệ thật đây là bước duy nhất cần giờ bảo trì.
- Login `cdc` có quyền `REPLICATION` và chỉ `SELECT` được bảng outbox.
- Publication chỉ gửi `insert`. Đánh dấu hay xoá dòng outbox là dọn dẹp, không phải event.

### 4. Chuyển từ polling sang CDC

Làm khi đã xong TODO (đứng trong `start/`), hoặc chạy thử ngay trong `solution/`:

```powershell
dotnet run --project src/ShopFlow.Drill -- setup
```

Terminal thứ hai: Ordering với relay cũ, hỏi mỗi giây một lần (cổng 5210):

```powershell
dotnet run --project src/ShopFlow.Ordering -- --Relay=00:00:01
```

Đặt một đơn, rồi xem event:

```powershell
$order = '{ "customer": "an", "country": "VN", "amount": 150000 }'
Invoke-RestMethod http://localhost:5210/orders -Method Post -ContentType application/json -Body $order
docker exec sf11-kafka /opt/kafka/bin/kafka-console-consumer.sh --bootstrap-server localhost:19092 --topic orders.v1 --from-beginning --timeout-ms 5000 --formatter-property print.key=true --formatter-property print.headers=true
```

(`TimeoutException` ở cuối là bình thường: hết 5 giây không có gì mới. Lệnh này in cả topic, nên làm bước này trước các drill ở 📏 và 💥.) Giờ chuyển: **tắt relay trước, bật connector sau**. Tắt Ordering bằng Ctrl+C, chạy lại nó *không có* `--Relay`, đặt thêm hai đơn. Đơn vẫn được nhận, event nằm chờ trong bảng. Rồi bật connector:

```powershell
Invoke-RestMethod http://localhost:21102/connectors/outbox/config -Method Put -ContentType application/json -InFile connectors/outbox.json
```

Chạy lại lệnh xem topic: hai event chờ sẵn đã tới, mỗi event **một** lần. Snapshot chỉ lấy dòng `published_at IS NULL`, tức là đúng phần relay chưa gửi. Bật ngược thứ tự (connector trước, relay sau) thì không mất nhưng có event đến hai lần.

### 5. Debezium cũng chỉ hứa at-least-once

Connect ghi "đã đọc tới LSN này" theo nhịp (`offset.flush.interval.ms`, mặc định 60 giây, lab đặt 5). Worker chết giữa hai nhịp, hoặc phải snapshot lại, thì event được gửi **lần nữa**. Vì vậy `SalesStore` ghi `eventId` vào bảng `inbox` trong cùng transaction với phép cộng doanh thu. Đến lần hai thì bỏ qua.

### 6. Chương trình kho: CDC qua một lớp dịch

Bảng của kho có cột tên `stat_cd`, mã `S`, `R`, và giờ Việt Nam mà không ghi múi giờ. Đẩy thẳng ra ngoài thì sáu team phải học thuộc nó. `WarehouseAdapter` là **anti-corruption layer**: nơi *duy nhất* biết bảng đó, đọc topic thô và phát `ShipmentDispatched` ra `shipments.v1`.

- Dòng nào không phải tin cho bên ngoài (đang đóng gói, đã huỷ) thì bỏ.
- `EventId` tính từ *số phiếu + trạng thái*. Đọc lại cùng một dòng ra cùng một mã, nên consumer khử trùng được.
- Gặp mã lạ hoặc mất cột thì **dừng**, không commit offset. Sửa xong chạy lại là đọc tiếp đúng dòng đó. Đoán bừa sẽ phát tin sai cho khách.

```powershell
dotnet run --project src/ShopFlow.Drill -- connect --file warehouse
dotnet run --project src/ShopFlow.WarehouseAdapter
```

Terminal khác, đóng vai nhân viên kho bấm "đã giao cho hãng vận chuyển", rồi xem `shipments.v1`:

```powershell
dotnet run --project src/ShopFlow.Drill -- legacy --delivery 1 --order SO-1 --status S
docker exec sf11-kafka /opt/kafka/bin/kafka-console-consumer.sh --bootstrap-server localhost:19092 --topic shipments.v1 --from-beginning --timeout-ms 5000
```

### 7. Dọn bảng outbox

| Cách | Được | Mất |
|---|---|---|
| `INSERT` rồi `DELETE` ngay trong cùng transaction | Bảng luôn rỗng. Debezium vẫn thấy event vì nó đọc WAL | **Mất slot là mất event**, xem Break 1 |
| `DELETE` theo giờ | Đơn giản | Dòng chết, thêm WAL, thêm việc cho VACUUM |
| **Partition theo ngày, `DROP`** (lab này) | Xoá cả ngày gần như miễn phí | Phải tạo partition **trước**: thiếu partition thì `INSERT` lỗi và **đơn hàng cũng lỗi theo** |

`DropBeforeAsync` không xoá gì khi connector đang tắt: nếu slot sắp mất thì các dòng đó là bản sao cuối cùng.

### 📏 Số đo

Đo ngày 25/12/2026: PostgreSQL 17, một broker Kafka 4.4.0, Debezium 3.8.0 trong Docker (Rancher Desktop) trên một máy Windows 11, bản Release. 200 đơn mỗi giây trong 15 giây, trong bảng có sẵn **500.000 event cũ đã gửi**. **3 lần chạy, ghi khoảng thấp nhất – cao nhất.** Máy còn chạy việc khác. Độ trễ tính từ lúc gửi `COMMIT` tới lúc consumer nhận.

```powershell
dotnet run -c Release --project src/ShopFlow.Drill -- measure --relay cdc --seconds 15
dotnet run -c Release --project src/ShopFlow.Drill -- measure --relay poll --interval 1000 --index no --seconds 15
```

| Người gửi | Trễ p50 | Trễ p95 | Thời gian query của relay | CPU PostgreSQL | WAL |
|---|---|---|---|---|---|
| Không có (chỉ ghi đơn) | – | – | – | 32 – 38% | 2,2 – 2,5 MB |
| Polling 5 giây | 2.470 – 2.486 ms | 4.811 – 4.896 ms | 60 – 80 ms | 35 – 40% | 3,8 MB |
| Polling 1 giây | 605 – 606 ms | 1.103 – 1.105 ms | 79 – 96 ms | 36 – 37% | 3,9 – 4,1 MB |
| Polling 0,1 giây | 157 – 160 ms | 235 – 242 ms | 95 – 144 ms | 33 – 40% | 3,7 – 4,0 MB |
| Polling 1 giây, **không index** | 699 – 724 ms | 1.218 – 1.245 ms | 1.463 – 1.691 ms | 44 – 47% | 3,6 – 3,9 MB |
| Polling 0,1 giây, **không index** | 237 – 288 ms | 360 – 548 ms | **6.545 – 7.754 ms** | **81 – 90%** | 3,3 – 3,5 MB |
| CDC mặc định (`poll.interval.ms` = 500) | 487 – 521 ms | 859 – 869 ms | 0 ms | 37 – 43% | 2,2 MB |
| **CDC, 50 ms** (file của lab) | **59 – 61 ms** | **96 – 97 ms** | 0 ms | 38 – 43% | 2,2 – 2,5 MB |

CPU: 100% là trọn một lõi. **Lúc không có đơn nào** (3 giờ sáng của Khoa): polling 0,1 giây không index dùng **51 – 58%** một lõi, có index 7 – 10%, CDC 5%, không có relay 5 – 6%.

Ba điều **khác** với lời quảng cáo thường gặp:

- **Thủ phạm của "database nóng" là thiếu index**, không phải polling. Không có index thì mỗi lần hỏi là đọc lại nửa triệu dòng cũ. Một dòng `CREATE INDEX … WHERE published_at IS NULL` cứu được gần hết.
- **CDC không miễn phí với database.** Không còn câu query nào, nhưng tiến trình walsender phải giải mã WAL. CPU ngang, có lần nhỉnh hơn polling có index. `pg_stat_statements` không thấy phần này, nên chỉ nhìn nó là kết luận sai.
- **CDC để mặc định chậm gần bằng polling mỗi giây**: Debezium ngó hàng đợi nội bộ của nó mỗi 500 ms. Đặt 50 thì p50 còn khoảng 60 ms. Đo lại sau mỗi lần chỉnh, đừng tin chữ "real-time".

Cái được rõ ràng: độ trễ thấp và ổn định, không tốn thêm WAL để đánh dấu "đã gửi" (polling thêm khoảng 1,2 – 1,9 MB cho 3.000 đơn). Cái giá: Kafka Connect dùng 12 – 17% một lõi (4 – 5% khi không có connector) và khoảng 0,65 GB RAM.

## ⚖️ So sánh phương án

| | Polling (tự viết) | Outbox của Wolverine (Lab 08) | CDC (Debezium) |
|---|---|---|---|
| Ai gửi event | Service hỏi bảng theo nhịp | Service gửi ngay sau commit; tiến trình nền quét phần sót | Debezium đọc WAL |
| Độ trễ | Theo nhịp hỏi | Thấp, không chờ nhịp | khoảng 60 ms (đã chỉnh `poll.interval.ms`) |
| Hạ tầng thêm | Không | Không | Kafka Connect: một JVM khoảng 0,65 GB RAM, thêm REST API, thêm slot phải trông |
| Code trong service | Relay, retry, đánh dấu | Vài dòng cấu hình | Một câu `INSERT` |
| Ngôn ngữ | Mỗi ngôn ngữ viết lại một lần | .NET | Bất kỳ, kể cả chương trình không sửa được |
| Hỏng thì sao | Event dồn trong bảng, đĩa tăng chậm | Event dồn trong bảng | **WAL dồn lại, có thể làm đầy đĩa của cả database** |

| Nguồn là | Chọn |
|---|---|
| Một service .NET, cần gửi event | Outbox của Wolverine |
| Vài service, trễ một giây là được, không muốn thêm hạ tầng | Polling + partial index |
| Nhiều service, nhiều ngôn ngữ, đã có Kafka Connect | **CDC trên outbox** |
| Hệ cũ không sửa được code | **CDC trên bảng + lớp dịch** |
| Chép nguyên bảng sang kho dữ liệu | CDC trên bảng, không cần outbox; vẫn phải báo trước khi đổi cột |

**Khi nào không cần CDC:** một service, vài chục event mỗi giây. Số đo ở trên cho thấy polling có index tốn database **ngang** CDC. Thêm Kafka Connect chỉ để thay một vòng lặp 60 dòng là đổi một việc nhỏ lấy một việc trực đêm. Quyết định đầy đủ: [ADR-012](solution/docs/ADR-012-outbox-relay-by-cdc.md).

## 💥 Break & Fix

Mỗi lệnh dưới đây tự dọn connector và dữ liệu của lần trước. Tắt Ordering và adapter trước, và chỉ chạy **một** lệnh mỗi lúc.

### Break 1 — Connector chết, slot giữ WAL

```powershell
dotnet run --project src/ShopFlow.Drill -- wal --orders 10000
```

Dừng connector rồi đặt 3 lần 10.000 đơn. WAL bị giữ (3 lần đo): **7,3 MB**, rồi 14,5 – 14,6 MB, rồi 21,9 – 22,1 MB, tức là khoảng 7,3 MB cho mỗi 10.000 đơn. Bật lại thì đủ 30.000 event trong 2,3 – 5,0 giây, không mất, không trùng.

Nghe ít, nhưng slot không chỉ giữ WAL của outbox mà giữ WAL của **cả server**. Kiểm kê kho ghi 50.000 dòng vào một database khác là thêm khoảng 23 MB nữa. Mặc định không có giới hạn: đĩa đầy thì PostgreSQL dừng, và **shop ngừng bán** chỉ vì một connector chết.

**Bẫy thứ hai: connector vẫn sống.** Outbox im lặng, bảng khác ghi nhiều:

```powershell
dotnet run --project src/ShopFlow.Drill -- quiet --heartbeat no
dotnet run --project src/ShopFlow.Drill -- quiet --heartbeat yes
```

Mỗi vòng ghi 100.000 dòng kiểm kê, 6 vòng, 3 lần đo. **Không** heartbeat: WAL bị giữ tăng đều khoảng 45 MB mỗi vòng, tới **271 – 272 MB**, trong khi connector vẫn báo `RUNNING`. **Có** heartbeat: lên xuống, không quá 92,3 MB. Slot chỉ tiến khi người đọc xác nhận được thứ gì đó, nên cứ 5 giây connector ghi một message nhỏ vào WAL (`pg_logical_emit_message`) để có cái mà xác nhận. Chỉ đặt `heartbeat.interval.ms` mà không có câu query thì **không** đủ.

**Fix 1, giới hạn:** `max_slot_wal_keep_size`. Nhưng nó có giá:

```powershell
dotnet run --project src/ShopFlow.Drill -- lost-slot --rows keep
dotnet run --project src/ShopFlow.Drill -- lost-slot --rows delete
```

Giới hạn 64 MB. Ở checkpoint sau khi vượt, slot thành `lost`, đĩa an toàn, connector không chạy lại được. Drill bỏ slot và để connector snapshot lại. Kết quả giống nhau cả 3 lần, trên 3.000 đơn:

| | Event tới sau khi khôi phục | Đã thấy rồi (bỏ qua) | **Mất** |
|---|---|---|---|
| Giữ dòng trong outbox | 3.000 | 1.000 | **0** |
| Xoá dòng ngay sau khi ghi | 1.000 | 0 | **1.000** |

Vì vậy lab giữ outbox 7 ngày. Cái giá: CDC không đánh dấu `published_at`, nên snapshot gửi lại **mọi** dòng còn trong bảng, tới 7 ngày event. Consumer không idempotent thì đây là ngày rất dài. **Fix 2, cảnh báo:** `SlotMonitor` (TODO 4) báo khi WAL bị giữ quá 1 GB hoặc slot vắng người đọc quá 5 phút. Giới hạn là túi khí, cảnh báo mới là phanh.

### Break 2 — Đọc CDC thẳng từ bảng nội bộ

Team Analytics không chờ outbox mà đọc luôn bảng `ordering.orders`. Rồi Ordering đổi tên cột `total_amount` thành `amount`, một việc hoàn toàn riêng tư:

```powershell
dotnet run --project src/ShopFlow.Drill -- rename
```

| Doanh thu của 1.000 đơn | Trước | Sau khi đổi tên cột |
|---|---|---|
| CDC thô, thiếu cột thì báo lỗi | 345.000.000 | 0, **1.000 lỗi** |
| CDC thô, thiếu cột thì tính là 0 | 345.000.000 | 0, **không có lỗi nào** |
| Event từ outbox | 345.000.000 | 345.000.000 |

Connector vẫn `RUNNING`, vì với nó mọi thứ đều đúng. Dòng giữa là tệ nhất: báo cáo về 0 mà không ai được gọi dậy.

**Fix:** đọc event từ outbox. `OrderEvent` là hợp đồng, bảng là chuyện riêng. Khi buộc phải đọc bảng (chương trình kho), đặt lớp dịch ở giữa và cho nó **dừng** khi gặp thứ lạ.

## 🔭 Quan sát

```powershell
dotnet run --project src/ShopFlow.Drill -- status
(Invoke-RestMethod http://localhost:21102/connectors/outbox/status).tasks
docker exec sf11-postgres psql -U postgres -c "SELECT slot_name, active, wal_status, pg_size_pretty(pg_wal_lsn_diff(pg_current_wal_lsn(), restart_lsn)) AS retained, safe_wal_size FROM pg_replication_slots"
```

- **Nhìn `tasks`, đừng nhìn `connector`.** Task chết thì `connector.state` vẫn là `RUNNING`.
- `retained` là số cần cảnh báo. `wal_status` đi từ `reserved`, `extended`, `unreserved` tới `lost`. Có giới hạn thì `safe_wal_size` cho biết còn bao nhiêu byte nữa là mất slot.
- Slot không ai đọc hơn 5 phút: cảnh báo. Slot của connector đã bỏ: xoá ngay, vì **xoá connector không xoá slot**.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 37/37 xanh.
- [ ] Chuyển từ relay sang connector: event chờ sẵn đến đúng một lần.
- [ ] `lost-slot --rows keep`: `LOST 0`. Giải thích được vì sao `--rows delete` lại mất.
- [ ] Đổi trạng thái phiếu kho thì `shipments.v1` có event, không sửa code của kho.
- [ ] Giải thích được vì sao connector `RUNNING` mà WAL vẫn phình.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (xoá 3 container **và** dữ liệu của lab):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. CDC có thay được domain event không?</summary>

Không. CDC trên bảng nghiệp vụ chỉ nói "cột này đổi từ A sang B", không nói **vì sao**, và biến cấu trúc bảng thành hợp đồng công khai. Mình dùng CDC làm **người vận chuyển** cho event đã viết sẵn trong outbox. Chỉ đọc thẳng bảng khi không sửa được code, và khi đó đặt một lớp dịch ở giữa.
</details>
<details><summary>2. Replication slot có rủi ro gì?</summary>

Nó cấm PostgreSQL xoá WAL. Connector chết mà không ai biết thì đĩa đầy và **cả database dừng**, không riêng phần event. Mình đặt `max_slot_wal_keep_size`, cảnh báo theo WAL bị giữ và thời gian slot không có người đọc, và xoá slot không dùng nữa.
</details>
<details><summary>3. Mất slot thì khôi phục thế nào?</summary>

Slot mới chỉ thấy thay đổi từ lúc nó được tạo, nên khoảng giữa phải lấy từ bảng. Dừng connector, bỏ slot cũ, chạy lại với `snapshot.mode=when_needed`. Event cũ đến lần nữa nên consumer phải idempotent. Nếu dòng outbox đã xoá thì khoảng đó mất hẳn, phải đối soát với bảng đơn hàng.
</details>
<details><summary>4. Polling hay CDC?</summary>

Polling có index, một service, trễ một giây chấp nhận được: giữ polling, rẻ và ai cũng hiểu. CDC đáng tiền khi đã có Kafka Connect, nhiều service cùng cần, hoặc nguồn không sửa được code. Mình đo trước: phần lớn cái "nóng" có thể là do thiếu index.
</details>
<details><summary>5. Debezium có gửi exactly-once không?</summary>

Bình thường mỗi event một lần, nhưng khi khôi phục sau lỗi thì at-least-once. Kể cả bật exactly-once của Connect thì nó chỉ bao tới Kafka; consumer ghi ra database vẫn phải tự khử trùng theo mã event.
</details>
<details><summary>6. Thứ tự event có được giữ không?</summary>

Có, theo key. WAL xếp theo thứ tự commit, connector chỉ có một task, và key là mã đơn nên các event của đơn vào cùng partition. Snapshot lại thì event cũ đến sau event mới, nên consumer cần so `sequence` nếu nó giữ trạng thái đơn (Lab 12).
</details>

**STAR mẫu:** *S* — relay quét outbox bị coi là thủ phạm làm nóng database, và một chương trình kho không ai sửa được code cũng cần phát event. *T* — event tới nhanh hơn, database không nóng, không sửa hệ cũ. *A* — đo trước: phần lớn tải là do thiếu partial index, sửa ngay trong ngày; sau đó đưa Debezium vào cho cả outbox lẫn bảng kho (qua một lớp dịch), đặt `max_slot_wal_keep_size`, heartbeat, cảnh báo slot, và diễn tập mất slot. *R* — p50 từ 605 ms xuống khoảng 60 ms; diễn tập mất slot 3 lần, mỗi lần 3.000 đơn, không mất đơn nào vì outbox giữ 7 ngày và consumer khử trùng. *(Khi kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [Outbox Event Router](https://debezium.io/documentation/reference/stable/transformations/outbox-event-router.html) — cấu trúc bảng mong đợi và mọi tuỳ chọn của SMT.
- ⭐ [Mastering Postgres Replication Slots](https://www.morling.dev/blog/mastering-postgres-replication-slots/) — cách giữ slot không làm đầy đĩa, của người từng dẫn dắt Debezium.
- [Debezium connector for PostgreSQL](https://debezium.io/documentation/reference/stable/connectors/postgresql.html) — đọc *WAL disk space consumption*, *Behavior when things go wrong*, và bảng `snapshot.mode`.
- [Reliable Microservices Data Exchange With the Outbox Pattern](https://debezium.io/blog/2019/02/19/reliable-microservices-data-exchange-with-the-outbox-pattern/) — bài gốc, có mẹo xoá dòng ngay sau khi ghi.
- PostgreSQL 17: [Logical Decoding Concepts](https://www.postgresql.org/docs/17/logicaldecoding-explanation.html), [Replication settings](https://www.postgresql.org/docs/17/runtime-config-replication.html) và [Publication](https://www.postgresql.org/docs/17/logical-replication-publication.html).

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `NotImplementedException: TODO Lab 11 (n)` | Chưa làm TODO | Theo bảng ở 🛠️ |
| `Field 'occurred_at' is not of type INT64`, task `FAILED` | Cột là `timestamptz`; Debezium biến nó thành chuỗi, router cần số | Dùng `timestamp` (UTC) cho cột thời gian của outbox |
| `Replication slot … has been invalidated` | Slot đã `lost` vì vượt `max_slot_wal_keep_size` | Dừng connector, xoá slot, chạy lại; dòng còn trong outbox sẽ được gửi lại |
| Có heartbeat mà slot vẫn đứng yên | `pg_logical_emit_message(false, …)`: đo trên Debezium 3.8, sau khi connector khởi động lại, message ngoài transaction không đẩy slot đi | Dùng `true` |
| `no partition of relation "outbox" found for row` | Quên tạo partition cho hôm nay | Chạy `drill setup`; trên hệ thật tạo trước một tuần và cảnh báo khi còn dưới 3 ngày |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
