# Lab 10 — Schema evolution: "Đổi kiểu một field, 4 consumer chết lúc nửa đêm"

> Module 2 – Dữ liệu phân tán · ~3 giờ · Yêu cầu: Lab 09, Docker (~700 MB RAM); nên ôn BeginRabbitMQ Lab 07 · Jira: [`TECH-224`](https://henryit.atlassian.net/browse/TECH-224)

## 🎫 Ticket

**SF-4101** · Người yêu cầu: **anh Nam (kế toán)** và **Khoa (SRE)** · Ưu tiên: **Critical**

> **Khoa:** 23:50 team Ordering deploy để bán sang Singapore. `amount` đổi từ `150000` thành `{"value": 1250, "currency": "SGD"}`. Deploy xanh.
> 0 giờ, bốn consumer cùng chết, khởi động lại lại chết. Không ai của Ordering biết là có bốn bên đọc field đó.
> **Anh Nam:** sáng ra sổ thiếu nguyên một đêm. Lần sau phải biết trước khi deploy, không phải sau khi mất ngủ.

**Nhiệm vụ:** chuyển `amount` sang dạng có loại tiền mà không dừng consumer nào, để CI chặn thay đổi làm vỡ, và một event hỏng không được chặn cả hàng.

## 🔍 Vì sao vấn đề này xảy ra

Broker chỉ lưu **byte**, không nhìn vào trong. Kiểu của `amount` là một **thoả thuận miệng** giữa người ghi và người đọc. Với API, bạn đổi version rồi cho hai bản chạy cạnh nhau (Lab 04). Với event thì khó hơn ở ba chỗ:

- **Event cũ còn nằm trong topic 30 ngày.** Code mới phải đọc được cả event ghi tháng trước, nhất là khi tua lại.
- **Producer không biết ai đang đọc.** Thêm một group là xong, không phải xin phép (Lab 09).
- **Kafka không cho bỏ qua một event.** Consumer không làm xong event 41 thì không bao giờ tới 42.

| Từ | Nghĩa |
|---|---|
| **Schema** | Bản mô tả các field và kiểu của event |
| **Schema registry** | Nơi giữ mọi version của schema, và từ chối version làm vỡ người đọc |
| **Subject** | Tên một dòng version trong registry. Mặc định là `<topic>-value`: `orders.v1-value` |
| **Writer / reader schema** | Schema lúc **ghi** event / schema mà consumer **được build cùng** |
| **Upcaster** | Đoạn code đổi event kiểu cũ thành kiểu hôm nay |
| **Poison message** | Event thử bao nhiêu lần cũng lỗi |
| **Dead-letter topic (DLQ)** | Topic riêng chứa event đã chịu thua, chờ người sửa |

```mermaid
flowchart LR
  CI[CI: schema gate] -- hỏi trước khi merge --> R[(Schema registry)]
  O[Ordering] -- "0 | id schema | dữ liệu Avro" --> T[orders.v1]
  O -. id của schema .-> R
  T --> B[Billing<br/>reader + upcaster]
  B -. "schema số 2 là gì?" .-> R
  B --> L[(Sổ cái)]
  B -- event hỏng --> D[orders.v1.billing.v1.dlq]
```

## 🛠️ Giải quyết

Bật một broker và Apicurio Registry (cổng 21001 và 21080), đứng ở thư mục lab:

```powershell
docker compose up -d --wait
```

Vào `start/`, chạy test (test tự bật broker và registry riêng). Lúc đầu 23/31 test đỏ:

```powershell
dotnet test
```

| TODO | File (`src/ShopFlow.Streaming/`) | Việc |
|---|---|---|
| 1 | `Schemas/order-event.v2.avsc` | Viết version 2 mà registry chịu nhận |
| 2 | `SchemaGate.cs` | Hỏi registry trước khi merge |
| 3 | `OrderReader.cs` | Đọc event bằng schema lúc ghi |
| 4 | `OrderReader.cs` | Upcaster: số cũ thành tiền Việt |
| 5 | `DeadLetters.cs` | Gói một event hỏng để mai còn sửa được |
| 6 | `OrderConsumer.cs` | Phân loại lỗi: chờ, thử lại, hay bỏ sang DLQ |
| 7 | `OrderConsumer.cs` | Giữ thứ tự của đơn có event hỏng |

### 1. Hỏi registry trước khi merge

Đăng ký version 1, rồi hỏi về bản của đêm hôm đó (đứng trong `solution/`, hoặc `start/` khi đã xong TODO):

```powershell
dotnet run --project src/ShopFlow.SchemaCheck -- register --file src/ShopFlow.Streaming/Schemas/order-event.v1.avsc
dotnet run --project src/ShopFlow.SchemaCheck -- check --file src/ShopFlow.Streaming/Schemas/order-event.v2-swap.avsc
echo $LASTEXITCODE
# REFUSED  orders.v1-value (BACKWARD_TRANSITIVE): reader type: RECORD not compatible with writer type: LONG at /fields/5/type
# 1
```

Exit code 1 là CI đỏ, không merge được. Mẫu cho GitHub Actions: [`solution/ci/schema-check.yml`](solution/ci/schema-check.yml). Bốn cái bẫy khi viết bước này, đều đã gặp thật với Apicurio 3.4.1:

| Bẫy | Hậu quả | Cách tránh |
|---|---|---|
| Container mới có mức **`NONE`** (registry của Confluent mặc định `BACKWARD`) | Nhận mọi schema | Đặt luật trong cấu hình; gate từ chối khi thấy `NONE` |
| Gõ sai tên subject | `.../versions/latest` đáp **"tương thích"**, vì không có gì để so | Hỏi subject có tồn tại không trước |
| `.../versions/latest` chỉ so với **bản cuối**, kể cả khi luật là `_TRANSITIVE` | Gate xanh, đăng ký lại bị từ chối (409) | Gọi `.../versions`: Apicurio luôn so với **mọi** bản (registry của Confluent thì theo luật của subject) |
| Không gọi được registry | Tuỳ code: có khi thành xanh | Exit code 2, cũng chặn |

`ISchemaRegistryClient.IsCompatibleAsync` của Confluent gọi đúng `.../latest`, nên lab gọi HTTP thẳng. Còn producer thì đặt `AutoRegisterSchemas = false`. Mặc định là `true`: service nào chạy trước thì tự quyết định hợp đồng, bỏ qua review.

### 2. Backward, forward, full: ai phải nâng cấp trước?

| Luật | Hứa gì | Thứ tự nâng cấp |
|---|---|---|
| **BACKWARD** | Người đọc **mới** hiểu event **cũ** | **Consumer trước**, producer sau |
| **FORWARD** | Người đọc **cũ** hiểu event **mới** | **Producer trước**, consumer sau, khi event cũ không còn được đọc nữa |
| **FULL** | Cả hai | Bên nào trước cũng được |

Thêm đuôi `_TRANSITIVE` là so với mọi version, không chỉ bản cuối. Lab dùng **`BACKWARD_TRANSITIVE`** vì topic còn giữ event của mọi version trong 30 ngày. Ví dụ: v1 không có `channel`, v2 thêm `channel` có default, v3 bỏ default đi. v3 đọc được event của v2 nên `BACKWARD` cho qua. Nhưng tua lại từ đầu là gặp event v1, không có `channel`, và chết.

Vậy `amount` đổi thế nào? Trong Avro, kiểu của field có thể là một **union** (danh sách kiểu):

```json
{ "name": "amount", "type": ["long", { "type": "record", "name": "Money", "fields": [ … ] }] }
```

Người đọc mới nhận cả số lẫn object. Người đọc cũ gặp object thì chết. Đúng nghĩa BACKWARD, nên phải nâng consumer trước.

### 3. Đọc event: hai schema và một upcaster

Dữ liệu Avro **không chứa tên field**. Nó gọn, nhưng thiếu schema lúc ghi thì không ai đọc được. Vì vậy mỗi event mang 5 byte ở đầu: một byte `0` và 4 byte **id của schema**. Consumer hỏi registry một lần cho mỗi id rồi nhớ luôn.

`GenericReader(writer, mine)` ghép hai schema: field thiếu thì lấy default, field lạ thì bỏ qua, `long` vào được `["long", Money]`. Sau đó upcaster đưa mọi hình dạng về một kiểu:

```csharp
long dong           => new Money(dong, "VND"),     // before v2 the shop sold only in Vietnam
GenericRecord money => new Money((long)money["value"], (string)money["currency"]),
```

- "Số cũ là tiền Việt" là **kiến thức nghiệp vụ**. Registry không biết điều này và không bao giờ kiểm giúp bạn.
- Phần còn lại của Billing chỉ thấy `OrderEvent` của hôm nay, không có `if (version == 1)` nào.
- Dùng `AvroDeserializer<GenericRecord>` có sẵn thì record trả về theo hình dạng của **người ghi**, không có default của bạn. Lab tự gọi `GenericReader` để dùng schema của consumer. Class sinh bằng `avrogen` thì deserializer đó dùng schema của class.
- Client `Confluent.SchemaRegistry.Serdes.Avro` 2.16 **chạy được** với Apicurio 3.4.1 qua `/apis/ccompat/v7`: đăng ký, tìm schema, ghi và đọc đều có test.

### 4. Đi từ version 1 sang version 2, bằng tay

Tạo topic, ghi event version 1, bật Billing (terminal thứ hai, cổng 5200):

```powershell
dotnet run --project src/ShopFlow.Drill -- topic
dotnet run --project src/ShopFlow.Drill -- produce --version 1 --orders 1000
```

```powershell
dotnet run --project src/ShopFlow.Billing
```

Billing này đã biết version 2 nhưng đang đọc event version 1: đó là bước "consumer trước". Giờ tới lượt producer:

```powershell
dotnet run --project src/ShopFlow.SchemaCheck -- check --file src/ShopFlow.Streaming/Schemas/order-event.v2.avsc
dotnet run --project src/ShopFlow.SchemaCheck -- register --file src/ShopFlow.Streaming/Schemas/order-event.v2.avsc
dotnet run --project src/ShopFlow.Drill -- produce --version 2 --orders 1000 --abroad 10 --garbage 2
Invoke-RestMethod http://localhost:5200/ledger
dotnet run --project src/ShopFlow.Drill -- dead-letters
```

Sổ có 6.000 event, tiền VND và SGD riêng. Hai mẩu rác nằm trong DLQ, không chặn ai.

### 5. Event hỏng: mỗi event phải kết thúc ở đâu đó

| Lỗi | Ví dụ | Làm gì |
|---|---|---|
| **Sự cố xung quanh** | Registry hoặc database không trả lời | **Chờ và thử lại mãi.** Event kế tiếp cũng sẽ lỗi như vậy |
| **Poison** | Không phải Avro, schema lạ | Sang DLQ ngay, thử lại vô ích |
| **Không rõ** | "Billing chưa có tài khoản THB" | Thử 3 lần, rồi sang DLQ |

Phân nhầm dòng đầu thành poison thì registry sập 10 phút là cả topic chảy hết vào DLQ. Để ý: `SchemaRegistryException` **kế thừa** `HttpRequestException`, nên lỗi 404 "không có schema này" phải bắt riêng. Thứ tự khi chịu thua: gửi sang DLQ, **đợi broker xác nhận**, rồi mới dời offset. Bản sao giữ nguyên từng byte, cùng key, thêm header cho biết từ partition nào, offset nào, vì sao. Trong lúc chờ thử lại, consumer `Pause` partition và vẫn gọi `Consume()`, vì im lặng quá 5 phút (`max.poll.interval.ms`) là mất partition.

### 📏 Số đo

Đo ngày 25/12/2026: 1 broker Kafka 4.4.0 và Apicurio 3.4.1 trong Docker (Rancher Desktop), Windows 11, bản Release. Kafka dùng khoảng 340 MiB, registry 270 MiB. Máy còn chạy việc khác.

**Registry trả lời thật** cho từng thay đổi của version 1 (`dotnet run --project src/ShopFlow.Drill -- matrix`):

| Thay đổi | BACKWARD | FORWARD | FULL |
|---|---|---|---|
| Thêm field **có** default | ✅ | ✅ | ✅ |
| Thêm field **không** default | ❌ | ✅ | ❌ |
| Bỏ field không default | ✅ | ❌ | ❌ |
| Đổi tên field | ❌ | ❌ | ❌ |
| Đổi tên, giữ tên cũ trong `aliases` | ✅ | ❌ | ❌ |
| Thêm một giá trị vào enum | ✅ | ❌ | ❌ |
| `amount`: `long` → `Money` (đêm hôm đó) | ❌ | ❌ | ❌ |
| **`amount`: `long` → `["long", Money]`** | ✅ | ❌ | ❌ |
| Giữ `amount`, thêm `total` là `null` hoặc `Money` | ✅ | ✅ | ✅ |

**Chuyển v1 → v2 khi đang chạy:** 500 event mỗi giây, 2 consumer, 3 lần mỗi kiểu (`-- migrate --first consumers` và `--first producer`), ghi khoảng thấp nhất – cao nhất.

| | Consumer trước | Producer trước (sai thứ tự) |
|---|---|---|
| Consumer crash | **0** | 14, cả 3 lần |
| Đứng im lâu nhất | dưới 0,2 giây | 8,1 – 9,1 giây (đợi tới khi consumer mới lên) |
| Lag cao nhất | 273 – 486 | 4.249 – 4.805 |
| Ghi sổ / đã gửi | đủ, 3/3 lần | đủ, 3/3 lần, nhưng trễ |

Lag vài trăm ở cột trái là bình thường: client chỉ commit mỗi nửa giây. Một group mới đọc lại từ đầu topic cũng ra đủ mọi event của cả hai version.

**Phát hiện ngoài dự tính:** ở loạt đo đầu, 1 trong 3 lần có một event vượt lên trước event liền trước của cùng đơn. Lỗi ở **producer**: instance cũ còn event trong bộ đệm mà instance mới đã gửi. Thử riêng việc đổi qua lại hai instance: 184 lần đổi làm 70 event sai thứ tự; gọi `Flush()` ở instance cũ trước khi đổi thì 131 lần đổi, 0 event sai. Số trong bảng là loạt đo lại, sau khi sửa.

**Cùng 20.000 event, ba định dạng** (`-- sizes`). Kích thước trên đĩa tính cả key và phần bọc của Kafka:

| Định dạng | Byte mỗi value | Trên đĩa | Trên đĩa, nén lz4 |
|---|---|---|---|
| JSON, không registry | 213,8 | 233,8 | 51,7 |
| JSON Schema (thêm 5 byte id) | 218,8 | 238,8 | 51,8 |
| Protobuf (6 byte: id và số thứ tự message) | 87,9 – 88,9 | 108,0 – 109,0 | 40,7 – 40,8 |
| Avro (5 byte id) | **72,4** | 92,6 | 40,7 – 40,8 |

Avro nhỏ bằng một phần ba JSON, nhưng nén theo lô rồi thì khoảng cách co lại nhiều, vì tên field lặp lại là thứ dễ nén nhất. **Đừng chọn Avro chỉ vì kích thước**; lý do chính là luật tương thích rõ ràng. Phần lớn chỗ còn lại là `eventId` viết thành 36 ký tự.

## ⚖️ So sánh phương án

| | JSON Schema | Avro | Protobuf |
|---|---|---|---|
| Đọc bằng mắt | Được | Không | Không |
| Người đọc cần schema lúc ghi? | Không | **Có**, luôn cần registry | Không, field nhận ra bằng số |
| Thêm field tuỳ chọn, FORWARD và BACKWARD | Apicurio: chỉ một chiều; chiều nào tuỳ `additionalProperties` | Cả hai chiều, nếu có default | Luật của Protobuf: cả hai chiều. Apicurio từ chối FORWARD khi thêm cả message mới |
| `amount` số → object | `oneOf`: BACKWARD ✅ | Union: BACKWARD ✅ | Đổi kiểu cùng số: ❌. Thêm field số mới, `reserved` số cũ |
| Code C# | `System.Text.Json` | `GenericRecord` hoặc `avrogen` | Sinh code, giống gRPC (Lab 05) |
| Hợp khi | Team mới bắt đầu, nhiều bên ngoài đọc | Kafka và data lake, nhiều version sống lâu | Đã dùng gRPC, muốn một bộ `.proto` |

Các dòng ✅ ❌ là câu trả lời của Apicurio 3.4.1. Registry của Confluent có luật hơi khác, xem bảng trong link 📚 đầu tiên.

**Đổi `amount` bằng cách nào?**

| Cách | Được | Cái giá |
|---|---|---|
| **Union trong cùng field** (lab này) | Event cũ và mới một chỗ; consumer cũ gặp tiền lạ thì **gãy to tiếng** | Phải nâng mọi consumer trước; giữ union cho tới khi event cũ hết hạn |
| Giữ `amount`, thêm `total` | FULL, thứ tự nào cũng được | Hai field nói về một thứ. Đơn SGD ghi gì vào `amount`? Ghi `1250` là consumer cũ hiểu thành 1.250 đồng, **sai im lặng** |
| **Topic mới** `orders.v2` | Sạch, đổi gì cũng được | Ghi cả hai topic hoặc chạy cầu nối; mọi team phải chuyển; thứ tự giữa hai topic không còn |

Ở lại **topic cũ** khi upcaster nối được cũ với mới. Tạo **topic mới** khi đổi nghĩa của event, đổi key, hoặc đổi số partition.

**Khi nào không cần:** một producer, một consumer, cùng một team, deploy cùng lúc thì JSON với một class dùng chung và vài test đọc event cũ là đủ. Queue RabbitMQ xử lý xong là xoá thì không có event cũ, chỉ cần tương thích trong lúc deploy. Registry là thêm một service **phải sống**: nó sập thì consumer nào chưa nhớ schema là đứng lại. Quyết định đầy đủ: [ADR-011](solution/docs/ADR-011-avro-with-a-schema-registry.md).

## 💥 Break & Fix

### Break 1: tắt kiểm tra, consumer kẹt một chỗ

"Registry chặn vô lý, đặt `NONE` cho nhanh." Công cụ làm lại đúng đêm đó trên topic tạm: giây thứ 5 thì `amount` thành object.

```powershell
dotnet run --project src/ShopFlow.Drill -- stuck
```

| 25/12/2026, 3 lần, 500 event/giây, 2 consumer | Giây 5 | Giây 10 | Giây 20 | Giây 30 |
|---|---|---|---|---|
| Lag | 0 – 253 | 2.391 – 2.437 | 7.387 – 7.439 | **12.378 – 12.442** |
| Tổng số lần crash | 0 | 7 – 10 | 25 – 26 | 41 – 42 |

Lag tăng đúng bằng tốc độ ghi, offset đứng im ở cả 6 partition, và khởi động lại không giúp gì vì event đó vẫn còn. Trên hệ thật đây là `CrashLoopBackOff`.

**Fix:** đưa ra consumer biết cả hai hình dạng. Nó đọc tiếp đúng từ offset bị kẹt. Đo được: 12.475 – 12.551 event tồn đọng, đuổi kịp sau 4,1 – 5,6 giây, không mất event nào. Sau đó bật lại `BACKWARD_TRANSITIVE`. **Đừng** sửa bằng cách dời offset qua đoạn lỗi: lag về 0 ngay, nhưng sổ thiếu nguyên một đêm.

Chỉ **một** event hỏng thì sao? (`-- stuck --bad one`) Không "nhẹ" hơn bao nhiêu: giây 30 lag là 10.304 – 10.349, và **5 trên 6 partition** đứng im ở cả 3 lần đo (một lần chạy thử thì 2). Consumer giữ event đó crash, Kafka trao partition cho consumer kia, rồi nó cũng crash. Một event hỏng lây sang mọi partition cùng nhà. **Fix:** dead-letter topic. Event hỏng sang một bên, mọi thứ khác chạy tiếp: đuổi kịp sau 3,1 – 4,1 giây, ghi sổ đủ, trừ đúng một event hỏng.

### Break 2: bỏ qua một event, hỏng thứ tự của đơn

3.000 đơn, 30 đơn có event "đã trả tiền" bằng THB mà Billing chưa hỗ trợ:

```powershell
dotnet run --project src/ShopFlow.Drill -- poison
```

| 3 lần chạy, kết quả giống hệt | Ghi sổ | Trong DLQ | "Đã giao" ghi khi thiếu "đã trả tiền" | Sau khi sửa và chạy lại DLQ |
|---|---|---|---|---|
| `DeadLetter`: chỉ bỏ event hỏng | 8.970 / 9.000 | 30 | **30 đơn** | Đủ 9.000, nhưng 30 đơn đã sai thứ tự |
| `ParkOrder`: giữ cả đơn lại | 8.940 / 9.000 | 60 | **0** | Đủ 9.000, đúng thứ tự |

`DeadLetter` để lại 30 đơn "đã giao mà chưa trả tiền", và sửa xong thì sự thật đó vẫn đã xảy ra: báo cáo, email, hoàn tiền tự động có thể đã chạy dựa trên nó. `ParkOrder` **đỗ** cả đơn: event đến sau của đơn đó cũng vào DLQ, các đơn khác đi tiếp.

**Fix:** sửa Billing (thêm tài khoản THB), dừng consumer, rồi chạy lại DLQ theo đúng thứ tự (`Redriver`). Key giống nhau nên event của một đơn vẫn nằm cùng partition trong DLQ. Đơn nào không cần thứ tự thì `DeadLetter` đơn giản hơn.

## 🔭 Quan sát

```powershell
Invoke-RestMethod http://localhost:21080/apis/ccompat/v7/subjects/orders.v1-value/versions
Invoke-RestMethod http://localhost:21080/apis/ccompat/v7/config/orders.v1-value
dotnet run --project src/ShopFlow.Drill -- lag
```

- **Offset đứng im mà lag tăng** = kẹt. Offset vẫn chạy mà lag tăng = chậm, thiếu consumer. Hai bệnh khác nhau, đặt hai cảnh báo khác nhau.
- **Số event trong DLQ** phải có cảnh báo từ event đầu tiên. DLQ không ai xem là nơi mất dữ liệu có tổ chức.
- **Registry vừa khởi động lại** (lưu trong Kafka) đáp `200 []` cho danh sách subject trong khoảng một, hai giây, lúc nó còn đang đọc lại topic của mình. `/health/ready` ở cổng 9000 báo 503 trong lúc đó, nên healthcheck phải dùng địa chỉ này.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 31/31 xanh.
- [ ] `check` với bản swap trả exit code 1; với version 2 trả 0.
- [ ] `migrate --first consumers`: 0 crash, ghi sổ đủ mọi event.
- [ ] `poison`: `ParkOrder` có 0 đơn "giao trước khi trả tiền".
- [ ] Giải thích được vì sao BACKWARD thì consumer phải nâng trước, và vì sao registry sập không được đẩy event sang DLQ.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (xoá 2 container **và** dữ liệu của lab; sổ cái nằm trong thư mục `out/`):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Xoá một field khỏi event đang có 10 consumer: các bước?</summary>

Tìm xem ai thật sự dùng field đó: danh sách group, contract test (Lab 18), hỏi từng team. Nếu field không có default, thêm default trước; bản này FULL nên ai nâng trước cũng được. Đợi cả 10 consumer lên bản có default hoặc thôi dùng field. Lúc đó producer mới bỏ field. Xoá thẳng thì BACKWARD vẫn cho qua, nhưng consumer cũ chết, vì nó không có gì để điền.
</details>
<details><summary>2. Backward và forward khác nhau thế nào? Nâng ai trước?</summary>

Backward: người đọc mới hiểu dữ liệu cũ, nên nâng consumer trước. Forward: người đọc cũ hiểu dữ liệu mới, nên nâng producer trước. Kafka thường chọn backward, vì event cũ còn trong topic và phải tua lại được.
</details>
<details><summary>3. Schema registry có bảo đảm không bao giờ vỡ consumer không?</summary>

Không. Nó so hình dạng, không so ý nghĩa. Đổi đơn vị từ đồng sang cent thì schema y nguyên mà số sai trăm lần. Nó cũng không ép ai nâng cấp đúng thứ tự, và không chặn người gửi byte bất kỳ bằng producer thường.
</details>
<details><summary>4. Consumer gặp một event không đọc được thì làm gì?</summary>

Trước hết hỏi: lỗi của event hay lỗi xung quanh? Registry, database sập thì chờ và thử lại. Lỗi của event thì chép sang dead-letter topic kèm lý do, đợi xác nhận, rồi mới dời offset. Có cảnh báo và có cách chạy lại sau khi sửa.
</details>
<details><summary>5. Dead letter ảnh hưởng thứ tự ra sao?</summary>

Bỏ qua event 2 rồi làm event 3 là vỡ thứ tự của key đó. Nếu nghiệp vụ cần thứ tự thì phải giữ luôn các event sau của cùng key, tới khi event đầu được sửa. Các key khác không bị ảnh hưởng. Retry topic cũng có vấn đề y hệt.
</details>

**STAR mẫu:** *S* — đổi kiểu `amount` lúc nửa đêm làm bốn consumer kẹt, sổ kế toán thiếu một đêm. *T* — đổi được hợp đồng event mà không dừng ai, và không để lặp lại. *A* — đưa schema vào registry với luật `BACKWARD_TRANSITIVE`, thêm bước CI trả exit code 1 khi vỡ, viết version 2 bằng union kèm upcaster, nâng consumer trước producer, và thêm dead-letter topic giữ thứ tự theo đơn. *R* — chuyển xong dưới tải 500 event mỗi giây với 0 lần crash, không mất event nào; làm sai thứ tự thì 14 lần crash trong khoảng 10 giây. *(Khi kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [Schema evolution and compatibility](https://docs.confluent.io/platform/current/schema-registry/fundamentals/schema-evolution.html) — bảng thay đổi nào được phép theo từng định dạng, và thứ tự nâng cấp.
- ⭐ [Avro specification: Schema Resolution](https://avro.apache.org/docs/1.12.0/specification/#schema-resolution) — hai schema được ghép với nhau thế nào. Chỉ cần đọc mục này.
- [Apicurio Registry](https://www.apicur.io/registry/) — loại lưu trữ, luật nội dung, API tương thích Confluent.
- [Wire format](https://docs.confluent.io/platform/current/schema-registry/fundamentals/serdes-develop/index.html#wire-format) — 5 byte ở đầu, và kiểu mới đặt GUID trong header.
- [Kafka Connect: error handling and dead letter queues](https://www.confluent.io/blog/kafka-connect-deep-dive-error-handling-dead-letter-queues/) — dừng ngay, bỏ qua im lặng, hay DLQ có header.
- [Proto Best Practices](https://protobuf.dev/best-practices/dos-donts/) — vì sao không dùng lại số của field.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `NotImplementedException: TODO Lab 10 (n)` | Chưa làm TODO | Theo bảng ở 🛠️ |
| `The given schema does not match any schema under the subject` khi gửi | Schema chưa đăng ký, vì `AutoRegisterSchemas = false` | `SchemaCheck register` trước |
| `REFUSED … Subject … does not exist` | Gõ sai tên, hoặc chưa đăng ký version 1 | Đăng ký version 1 của subject đó |
| `No schema id at the start of the value` trong DLQ | Có người gửi JSON thường vào topic | Tìm producer đó; header `dlq.offset` chỉ ra event gốc |
| Registry khởi động lại là mất hết schema | Mặc định lưu trong RAM | `APICURIO_STORAGE_KIND` là `kafkasql` hoặc `sql` |
| Sai thứ tự một đơn đúng lúc deploy producer | Bản cũ còn event trong bộ đệm | `Flush()` khi tắt, rồi mới cho bản mới gửi |
| `port is already allocated` (21001, 21080) | Cổng đang bị dùng | Đổi trong `docker-compose.yml` (Kafka: cả `KAFKA_ADVERTISED_LISTENERS`), đặt `LAB10_KAFKA`, `LAB10_REGISTRY` (Drill, SchemaCheck) và `Consumer__BootstrapServers`, `Consumer__Registry` (Billing) |
| Code của bạn gọi `ListConsumerGroupOffsetsAsync`, process .NET tắt ngang, không có exception | Lỗi của Confluent.Kafka 2.16.0: lệnh này có thể gây access violation đúng lúc broker mới tạo group đầu tiên | Vì vậy lab không dùng nó: `LagAsync` (trong `OrdersTopic.cs`) đọc offset bằng `consumer.Committed()`, từ một consumer không tham gia group. Làm giống vậy trong code của bạn |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
