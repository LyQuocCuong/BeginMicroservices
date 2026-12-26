# Lab 09 — Kafka làm xương sống event: "Data team cần đọc lại 30 ngày event"

> Module 2 – Dữ liệu phân tán · ~3 giờ · Yêu cầu: Lab 08, Docker (~1,5 GB RAM cho 3 broker); nên ôn BeginRabbitMQ Lab 11, 14 · Jira: [`TECH-223`](https://henryit.atlassian.net/browse/TECH-223)

## 🎫 Ticket

**SF-4091** · Người yêu cầu: **team dữ liệu** và **Tuấn (Tech Lead)** · Ưu tiên: **High**

> **Team dữ liệu:** báo cáo doanh thu tính sai từ đầu tháng. Sửa xong code rồi, nhưng event cũ đã bị queue xoá, không tính lại được.
> **Tuấn:** gợi ý sản phẩm và chống gian lận cũng cần đúng luồng event đó, mỗi bên một tốc độ. Tôi không muốn Ordering phải gửi ba lần.
> **Khoa (SRE):** một máy chủ chết thì không được mất đơn nào.

**Nhiệm vụ:** đưa event đơn hàng vào topic Kafka `orders.v1`, viết consumer không mất event khi crash, và cho mỗi team tua lại được.

## 🔍 Vì sao vấn đề này xảy ra

**Queue** (RabbitMQ, Lab 08) giao việc: message xong thì bị xoá. **Log** (Kafka) ghi sổ: event nằm lại theo thời hạn, đọc không làm mất. Người đọc chỉ giữ **một con số** cho biết mình đọc tới đâu.

| Từ | Nghĩa |
|---|---|
| **Topic** | Cuốn sổ, ở đây là `orders.v1`. Chỉ ghi thêm vào cuối |
| **Partition** | Topic chia thành nhiều cuốn nhỏ để ghi và đọc song song. **Thứ tự chỉ đúng trong một partition** |
| **Offset** | Số thứ tự của event trong partition |
| **Key** | Quyết định event vào partition nào: `hash(key) % số partition` |
| **Consumer group** | Một team. Các consumer của team chia nhau partition. Mỗi group có offset riêng |
| **Lag** | Số event đã ghi mà group chưa làm xong |

```mermaid
flowchart LR
  O[Ordering] -- key = mã đơn --> T
  subgraph T["topic orders.v1 (giữ 30 ngày)"]
    P0[partition 0] ~~~ P1[partition 1] ~~~ P2[partition ...]
  end
  T --> A["group analytics.v1<br/>đọc tới cuối"]
  T --> F["group fraud.v1<br/>chậm hơn, lag 5.000"]
  T --> R["group analytics.v2<br/>tua lại từ đầu"]
```

## 🛠️ Giải quyết

Bật cụm 3 broker (chế độ KRaft: Kafka tự quản lý cụm, không còn ZooKeeper). Đứng ở thư mục lab:

```powershell
docker compose up -d --wait
```

Vào `start/`, chạy test (test tự bật một broker riêng bằng Testcontainers). Lúc đầu 12/19 test đỏ:

```powershell
dotnet test
```

| TODO | File (`src/ShopFlow.Streaming/`) | Việc |
|---|---|---|
| 1 | `OrderPublisher.cs` | Cấu hình producer không mất, không ghi trùng |
| 2 | `OrderPublisher.cs` | Chọn key |
| 3 | `GroupOffsets.cs` | Tính lag |
| 4 | `OrderFeed.cs` | Commit offset đúng lúc |
| 5 | `OrderFeed.cs` | Làm nốt việc trước khi trả partition |
| 6 | `GroupOffsets.cs` | Tua lại từ đầu hoặc từ một thời điểm |

### 1. Producer: khi nào thì coi là "đã ghi"?

Mỗi partition có 3 bản sao trên 3 broker: một **leader** nhận ghi, hai **follower** chép theo. Các bản đang theo kịp gọi là **ISR** (in-sync replicas).

- `acks=all`: leader chỉ trả lời khi mọi bản trong ISR đã có event.
- `min.insync.replicas=2` (đặt ở topic): ISR còn dưới 2 thì **từ chối ghi**. Thiếu dòng này, `acks=all` có thể chỉ là "một mình leader".
- `EnableIdempotence`: gửi lại vì mất câu trả lời thì broker nhận ra và không ghi lần hai. Nó **không** biết code của bạn gọi gửi hai lần.
- `Murmur2Random`: client .NET mặc định băm key bằng CRC32, client Java dùng murmur2. Lab 11 có producer Java, nên phải thống nhất từ đầu.

### 2. Key = thứ cần giữ thứ tự

"Đã trả tiền" phải đến sau "đã đặt" **của cùng một đơn**. Giữa hai đơn khác nhau thì không cần. Vậy key là mã đơn: vừa đủ thứ tự, vừa chia đều. Key quá rộng (quốc gia) thì lệch tải, xem Break 2.

### 3. Lag: con số quan trọng nhất

`lag = cuối log − offset đã commit`, tính **theo từng partition**. Group mới chưa commit gì thì lag là cả topic. Lab 29 dùng con số này để tự thêm consumer.

### 4. Lưu trước, commit sau

Offset đã commit nghĩa là "event **kế tiếp** cần đọc", nên commit `offset + 1`. Thứ tự hai việc quyết định chuyện gì xảy ra khi crash:

| Thứ tự | Crash ở giữa | Tên gọi |
|---|---|---|
| Commit → lưu | **Mất** event, lag vẫn về 0 | at-most-once |
| Lưu → commit | Event đến **lần nữa** | at-least-once |

Chọn dòng dưới, rồi làm cho lần đến thứ hai vô hại: `eventId` là khoá chính của bảng kết quả.

**"Exactly once" của Kafka** chỉ bao trùm chuỗi *đọc Kafka → xử lý → ghi Kafka*, bằng transaction. Kết quả ra database, email hay API ngoài thì Kafka không với tới. Khi đó hoặc lưu offset **cùng
transaction** với kết quả, hoặc khử trùng theo mã event như lab này.

Consumer gom 200 event thành một lô: một transaction SQLite, một lần commit. Cách khác hay gặp: đặt `EnableAutoOffsetStore=false`, gọi `StoreOffset` sau khi xử lý, để client commit ngầm. **Đừng** giữ cấu
hình mặc định: client đánh dấu offset ngay *trước* khi đưa event cho bạn.

### 5. Rebalance: trả partition thì phải trả sạch

Có consumer vào, ra hoặc chết thì Kafka chia lại partition (**rebalance**). Người nhận bắt đầu từ lần commit cuối. Nếu bạn đang giữ 150 event chưa lưu, chúng sẽ bị xử lý hai lần.
`SetPartitionsRevokedHandler` chạy **trước** khi partition rời đi: lưu và commit ở đó.

| | Classic | Mới (KIP-848) |
|---|---|---|
| Ai chia | Một consumer trong group | Broker |
| Ai phải dừng? | Kiểu eager: cả group. `cooperative-sticky`: chỉ phần bị chuyển | Chỉ phần bị chuyển |
| Trạng thái | Vẫn là **mặc định** | Broker: GA từ Kafka 4.0. Client .NET: GA từ 2.12, phải tự bật `GroupProtocol.Consumer` |
| Session timeout | Client đặt | **Broker đặt**; client đặt là báo lỗi |

Lab dùng giao thức mới. Kiểu nào thì consumer nhiều hơn partition cũng có phần dư **ngồi chờ**.

### 6. Tua lại 30 ngày

Tạo topic và 60.000 event rải trong 29 ngày qua (đứng trong `start/` khi đã xong TODO, hoặc `solution/`):

```powershell
dotnet run --project src/ShopFlow.Drill -- topic
dotnet run --project src/ShopFlow.Drill -- produce --orders 20000
```

Mở terminal thứ hai cho team phân tích (cổng 5190), terminal thứ ba cho team chống gian lận, chậm hơn 5 ms mỗi event:

```powershell
dotnet run --project src/ShopFlow.Analytics
```

```powershell
dotnet run --project src/ShopFlow.Analytics -- --Feed:GroupId=fraud.v1 --Feed:WorkPerEvent=00:00:00.0050000 --urls http://localhost:5191
```

Xem báo cáo và lag. Hai team không cản nhau:

```powershell
Invoke-RestMethod http://localhost:5190/sales
dotnet run --project src/ShopFlow.Drill -- lag --group fraud.v1
```

Cách tua lại an toàn: **group mới, kho mới**, chạy song song với bản cũ. Đúng rồi mới chuyển báo cáo sang.

```powershell
dotnet run --project src/ShopFlow.Drill -- replay --group analytics.v2 --from 7d
dotnet run --project src/ShopFlow.Analytics -- --Feed:GroupId=analytics.v2 --urls http://localhost:5192
```

- Đang có consumer chạy thì Kafka **từ chối** đổi offset của group đó.
- "Từ 7 ngày trước" chỉ dùng để tìm **điểm bắt đầu**. Từ đó trở đi event nào ghi sau cũng đọc, kể cả event ghi muộn mang ngày cũ. Đo thử: chạy `produce` một lần, tua 7 ngày được 14.483 event. Chạy
  `produce` lần nữa, cũng lệnh tua đó ra **74.483**, vì cả 60.000 event ghi sau đều bị đọc.
- Tua lại là chạy lại **tác dụng phụ**. Consumer gửi email mà tua lại là khách nhận email lần hai.

### 7. Event nằm lại bao lâu?

- **Retention** (`retention.ms`, 30 ngày): xoá theo **file segment**, không theo từng event. Mặc định của Kafka là 7 ngày: quên đặt là mất quyền tua lại.
- **Compaction** (`cleanup.policy=compact`): giữ ít nhất **giá trị cuối của mỗi key**. Hợp với "trạng thái hiện tại" (giá, hồ sơ khách), không hợp với lịch sử. Muốn xoá một key thì gửi key đó với value `null` (**tombstone**).

### 📏 Số đo

Đo ngày 25/12/2026: 3 broker Kafka 4.4.0 trong Docker (Rancher Desktop) trên **một** máy Windows 11, mỗi broker dùng 365 – 523 MiB RAM, bản Release. **3 lần chạy, ghi khoảng thấp nhất – cao nhất.** Máy còn chạy việc khác.

**Tắt 1 trong 3 broker** khi đang ghi 500 event mỗi giây, 17 giây sau bật lại. Sau đó đọc cả topic, so với 19.998 event producer đã được xác nhận:

```powershell
dotnet run --project src/ShopFlow.Drill -- broker --how kill
```

| | `kill`, `acks=all` | `stop`, `acks=all` | `kill`, `acks=1` |
|---|---|---|---|
| Lỗi producer nhìn thấy | 0 | 0 | 0 |
| Đã xác nhận mà **mất** / ghi trùng | **0 / 0** | 0 / 0 | 0 / 0 |
| Chờ xác nhận lâu nhất | **8,8 – 10,0 giây** | 0,20 – 0,64 giây | 9,0 – 11,1 giây |
| Số event phải chờ hơn 1 giây | 3.744 – 4.384 | 0 | 1.299 – 1.652 |
| Đủ 3 bản sao trở lại sau khi bật | 4,2 – 6,4 giây | 2,9 – 4,1 giây | 3,3 – 5,4 giây |

- `kill`: cụm chỉ biết khi hết hạn nhịp tim (`broker.session.timeout.ms`, mặc định 9 giây). `stop`: broker bàn giao leader rồi mới tắt.
- Producer không báo lỗi vì nó giữ event và thử lại, tối đa 5 phút (`MessageTimeoutMs`). API nào **chờ** xác nhận thì khách chờ cùng (Lab 11).
- Với `acks=all`, **mọi** partition dừng, vì broker chết nằm trong ISR của tất cả. Với `acks=1` chỉ khoảng một phần ba bị dừng.
- `acks=1` **không** mất event nào trong 3 lần đo này. Đừng coi là an toàn: event đã xác nhận mà chưa kịp chép sang follower thì mất cùng leader. Ở 500 event mỗi giây trên một máy, khoảng hở đó chỉ vài mili-giây nên khó trúng.

**Rebalance:** 3 consumer đang đọc 1.200 event mỗi giây, consumer thứ 4 vào. Thời gian đứng yên lâu nhất của từng partition:

```powershell
dotnet run --project src/ShopFlow.Drill -- rebalance --protocol consumer
```

| Giao thức | Partition bị chuyển | Các partition còn lại |
|---|---|---|
| Classic, `range` (eager) | Cả group dừng: 58 – 120 ms | (như bên trái) |
| Classic, `cooperative` | 3,1 giây | 47 – 194 ms, một lần 974 ms |
| KIP-848, `consumer` | 1,9 – 2,0 giây | 45 – 84 ms |

Kết quả **ngược** với điều hay được kể: eager nhanh nhất ở đây. Ba consumer đều rảnh, và có lẽ nhịp tim của chúng gần như cùng lúc, nên cả group gặp lại nhau rất nhanh. Eager bắt **cả group** đợi người
chậm nhất, nên một consumer bận xử lý lô dài là mọi người đứng. KIP-848 bỏ điểm hẹn chung đó; cái giá là partition bị chuyển chờ nhịp tim kế (lab đặt 2 giây, mặc định 5 giây).

## ⚖️ So sánh phương án

| Tình huống | Kafka | RabbitMQ queue | RabbitMQ stream | Chọn |
|---|---|---|---|---|
| Phân tích, gợi ý, gian lận cùng đọc event đơn | Mỗi bên một group | Mỗi bên một queue, một bản copy | Mỗi bên một vị trí đọc | **Kafka** |
| Tính lại báo cáo 30 ngày | Đổi offset | Không được, đã xoá | Được, theo offset hoặc thời gian ghi | **Kafka**; đã có RabbitMQ và ít bên đọc thì stream |
| Gửi email xác nhận, lỗi thì thử lại từng cái | Một event lỗi chặn cả partition, phải tự viết retry | Ack, retry, dead letter từng message | Không có dead letter | **Queue** |
| Huỷ đơn chưa trả tiền sau 15 phút | Không có hẹn giờ | TTL + dead letter | Không có TTL từng message | **Queue** (quy trình dài: Lab 15) |
| Giữ thứ tự từng đơn, 6 consumer song song | Key + partition | Một consumer mỗi queue, hoặc tự chia queue | Super stream | **Kafka** |
| Chép thay đổi từ database sang nơi khác (Lab 11) | Kafka Connect, Debezium | Tự viết | Tự viết | **Kafka** |

**Share group** (KIP-932) cho Kafka cách làm giống queue: ack từng event, consumer nhiều hơn partition. Broker GA từ Kafka 4.2, nhưng client .NET 2.16 chưa có API cho nó, nên lab chưa dùng.

**Xử lý luồng:** cần tính "doanh thu mỗi 5 phút" hay ghép hai luồng theo thời gian thì tự viết phần cửa sổ, state và khôi phục rất tốn công. Dùng **Apache Flink** (cụm riêng, có SQL), **Kafka Streams**
(thư viện, chỉ cho JVM) hoặc **ksqlDB** (SQL trên Kafka Streams, Confluent Community License). Chưa cần cửa sổ thì cộng dồn vào database như lab này là đủ.

**Khi nào không cần Kafka:** một bên gửi một bên nhận, không cần tua lại, vài trăm message mỗi giây thì RabbitMQ hoặc outbox trong PostgreSQL đủ dùng và nhẹ hơn nhiều. Kafka là thêm ít nhất 3 broker phải nâng cấp, giám sát và sao lưu.

**Wolverine** (`opts.UseKafka(...)`) lo giúp vòng lặp, commit và dead letter; lab dùng client thô vì offset chính là bài học. Quyết định đầy đủ: [ADR-010](solution/docs/ADR-010-kafka-event-backbone.md).

## 💥 Break & Fix

### Break 1: commit trước khi lưu

Công cụ bật consumer thật trên 9.000 event, `kill` nó ba lần giữa lúc đang làm, rồi cho chạy tới khi lag bằng 0:

```powershell
dotnet run --project src/ShopFlow.Drill -- crash --commit before
```

| 25/12/2026, 3 lần mỗi kiểu | Lưu được | Mất | Lag cuối cùng |
|---|---|---|---|
| Commit → lưu | 8.400 / 9.000, cả 3 lần | **600** = 3 lần crash × 200 event một lô | **0** |
| Lưu → commit | 9.000 / 9.000, cả 3 lần | 0 | 0 |

Lag bằng 0 ở cả hai dòng: nhìn dashboard thì không phân biệt được. Lần đo này không có event nào đến hai lần vì khoảng hở giữa lưu và commit rất ngắn, nhưng vẫn phải khử trùng.

Sau khi bị `kill`, consumer mới chờ **8,6 – 12,4 giây** mới có event đầu tiên: broker giữ partition cho người cũ tới khi hết session (lab 10 giây, mặc định 45). Tắt bằng `Close()` thì không chờ.

**Fix:** lưu rồi mới commit, và khử trùng theo `eventId`. Chạy lại với `--commit after`.

### Break 2: key theo quốc gia

"Team Thái Lan muốn đọc riêng đơn của họ, key theo quốc gia đi." Cùng 30.000 event, sáu consumer, mỗi event tốn 1 ms:

```powershell
dotnet run --project src/ShopFlow.Drill -- hot-key
```

| Key (3 lần, sai khác < 0,1 giây) | Partition lớn nhất | Partition rỗng | Lag về 0 sau |
|---|---|---|---|
| Mã đơn | 17,0% | 0 | **5,1 giây** |
| Quốc gia | **70,0%** (Việt Nam) | 2 trên 6 | **21,0 giây** |

Năm consumer kia xong việc sau tối đa 4 giây rồi ngồi chơi. Thêm consumer không giúp gì: một partition chỉ có một người đọc. **Fix:** key theo mã đơn. Cần lọc theo quốc gia thì đọc hết rồi lọc, hoặc tạo topic riêng.

### Break 3: thêm partition khi đang chạy

Đơn đã đặt và trả tiền trên 6 partition, rồi có người tăng lên 9, rồi đơn được giao:

```powershell
dotnet run --project src/ShopFlow.Drill -- grow --to 9
```

Đo 4 lần: **2.001 / 3.000 đơn (66,7%)** có event nằm ở hai partition, và một consumer đọc hết topic thấy **1.495 – 1.529 đơn** sai thứ tự, ví dụ "đã giao" đến trước "đã đặt". Tăng gấp đôi lên 12 thì 50,1%
đơn bị tách. Event cũ không di chuyển; chỉ `hash(key) % số partition` cho kết quả khác.

**Fix:** tạo `orders.v2` với số partition mới, cho mọi group đọc hết `orders.v1` rồi mới chuyển. Hoặc chọn dư partition ngay từ đầu. Consumer cũng nên chịu được event đến muộn: `SalesStore` chỉ cho trạng thái đơn đi tới theo `Sequence` (Lab 12 dùng lại ý này).

## 🔭 Quan sát

```powershell
docker exec sf09-kafka-1 /opt/kafka/bin/kafka-consumer-groups.sh --bootstrap-server localhost:19092 --describe --group analytics.v1
docker exec sf09-kafka-1 /opt/kafka/bin/kafka-topics.sh --bootstrap-server localhost:19092 --describe --under-replicated-partitions
```

- Lệnh đầu: lag **từng partition**. Tăng đều là thiếu consumer; chỉ **một** partition tăng là hot key, hoặc một event lỗi đang chặn hàng.
- Lệnh sau: partition đang thiếu bản sao. Không in gì là khoẻ.
- **Lag bằng 0 không có nghĩa là đúng.** Break 1 mất event mà lag vẫn đẹp. Cần đối soát số lượng với nguồn.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 19/19 xanh.
- [ ] `crash --commit after`: `LOST 0`.
- [ ] `broker --how kill`: 0 event đã xác nhận bị mất.
- [ ] Hai group đọc cùng topic với lag khác nhau; tua lại bị từ chối khi consumer còn chạy.
- [ ] Giải thích được vì sao thêm consumer không cứu được hot partition.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (xoá 3 container **và** dữ liệu của lab):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Kafka giữ thứ tự ở mức nào?</summary>

Trong một partition. Cùng key thì cùng partition, nên thứ tự đúng theo key, với điều kiện số partition không đổi và mọi producer băm key giống nhau. Cần thứ tự toàn cục thì chỉ có một partition, tức là chỉ một consumer làm việc.
</details>
<details><summary>2. Consumer nhiều hơn partition thì sao?</summary>

Phần dư ngồi chờ, chỉ có ích làm dự phòng. Số partition là mức song song tối đa của một group. Vì vậy nên chọn dư một chút từ đầu, vì tăng sau này làm vỡ thứ tự của key.
</details>
<details><summary>3. Bạn commit offset lúc nào?</summary>

Sau khi kết quả đã lưu. Crash ở giữa thì event đến lần nữa, nên chỗ lưu phải idempotent. Commit trước thì crash là mất, và nguy hiểm ở chỗ lag vẫn về 0. Mình tắt auto commit, hoặc dùng `StoreOffset` sau khi xử lý.
</details>
<details><summary>4. <code>acks=all</code> đã đủ an toàn chưa?</summary>

Chưa. `acks=all` chờ mọi bản trong ISR, mà ISR có thể chỉ còn leader. Cần 3 bản sao và `min.insync.replicas=2`: mất một broker vẫn ghi được, mất hai thì từ chối ghi thay vì nhận rồi làm mất.
</details>
<details><summary>5. Exactly-once của Kafka có thật không?</summary>

Có, cho chuỗi Kafka → xử lý → Kafka, nhờ ghi kết quả và offset trong một transaction. Ra database hay gọi API thì không. Thực tế mình làm at-least-once cộng xử lý idempotent.
</details>
<details><summary>6. Khi nào chọn RabbitMQ thay vì Kafka?</summary>

Khi đó là **việc cần làm**, không phải **chuyện đã xảy ra**: gửi email, retry từng message, hẹn giờ, ưu tiên. Khi nhiều team đọc cùng luồng, cần tua lại hoặc thứ tự theo key thì Kafka. Nhiều công ty dùng cả hai.
</details>

**STAR mẫu:** *S* — báo cáo doanh thu sai cả tháng mà event cũ đã bị queue xoá; ba team cùng cần một luồng event. *T* — luồng event nhiều bên đọc, tua lại được, chịu được một máy chủ chết. *A* — chuyển
sang Kafka 3 broker với `acks=all` và `min.insync.replicas=2`, key theo mã đơn, consumer lưu rồi mới commit và khử trùng, rồi diễn tập `kill` broker lẫn consumer. *R* — 0 event đã xác nhận bị mất trong 3
lần tắt broker (ghi dừng dưới 11 giây), 0 trên 9.000 event mất khi consumer crash ba lần, so với 600 khi commit sai chỗ. *(Khi kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [Kafka: Design](https://kafka.apache.org/44/design/design/) — đọc các mục *The Consumer*, *Message Delivery Semantics*, *Replication*, *Log Compaction*.
- ⭐ [.NET client](https://docs.confluent.io/kafka-clients/dotnet/current/overview.html) — ba cách commit offset, và commit trong lúc rebalance.
- [Consumer Rebalance Protocol](https://kafka.apache.org/44/operations/consumer-rebalance-protocol/) — giao thức mới, cách nâng cấp, lộ trình bỏ classic. Trang ngắn.
- [Wolverine: Kafka](https://wolverinefx.net/guide/messaging/transports/kafka.html) — chiến lược commit, partitioner (tài liệu của bản 7).
- [RabbitMQ Streams](https://www.rabbitmq.com/docs/streams) — khi đã có RabbitMQ và chỉ cần tua lại.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `NotImplementedException: TODO Lab 09 (n)` | Chưa làm TODO | Theo bảng ở 🛠️ |
| `REFUSED … still has running consumers` dù đã tắt | Consumer bị kill, broker chờ hết session (lab: 10 giây, mặc định 45) | Đợi, hoặc tắt bằng Ctrl+C |
| `port is already allocated` (20901–20903) | Cổng đang bị dùng | Đổi cổng ở **cả** `ports` và `KAFKA_ADVERTISED_LISTENERS`, đặt biến `LAB09_KAFKA` (Drill) và `Feed__BootstrapServers` (Analytics) |
| Container khác vào được `sf09-kafka-1:9092` rồi báo không tới được `localhost:20901` | Broker trả về địa chỉ trong `advertised.listeners`, client dùng địa chỉ đó | Từ container dùng `sf09-kafka-N:19092` |
| `Unknown topic or partition` | Chưa tạo topic; lab tắt tự tạo topic | `-- topic` |
| Hai service giành partition của nhau | Dùng chung `group.id` | Mỗi việc một group |
| Code của bạn gọi `ListConsumerGroupOffsetsAsync`, process .NET tắt ngang, không có exception | Lỗi của Confluent.Kafka 2.16.0: lệnh này có thể gây access violation đúng lúc broker mới tạo group đầu tiên | Vì vậy lab không dùng nó: `GroupOffsets.LagAsync` đọc offset bằng `consumer.Committed()`, từ một consumer không tham gia group. Làm giống vậy trong code của bạn |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
