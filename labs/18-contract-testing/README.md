# Lab 18 — Contract testing: "Test từng service đều xanh, ghép lại thì hỏng"

> Module 3 – Bảo mật & kiểm thử · ~2,5 giờ · Yêu cầu: Lab 04 (contract của API), Lab 08 (event), Docker; nên ôn BeginRabbitMQ Lab 22 · Jira: [`TECH-232`](https://henryit.atlassian.net/browse/TECH-232)

## 🎫 Ticket

**SF-4181** · Người yêu cầu: **Khoa (SRE)**, **Linh (Catalog)**, **Minh (Ordering)** · Ưu tiên: **High**

> **Khoa:** 14:05 Catalog lên bản mới, 14:06 mọi đơn hàng trả 500. Test của hai bên đều xanh.
> **Linh:** tụi mình bỏ field `unitsPerBox` (số gói trong một thùng). Đã hỏi trong kênh chat, không ai nhận là đang dùng.
> **Minh:** Ordering dùng nó để tính tiền thùng. Test của tụi mình vẫn có field đó, vì JSON mẫu là tụi mình tự gõ năm ngoái.

**Nhiệm vụ:** trước khi deploy, mỗi team biết được bản của mình có làm hỏng ai **đang chạy trên production** không. Không hỏi trong kênh chat, không dựng cả hệ thống lên để thử.

## 🔍 Vì sao vấn đề này xảy ra

```mermaid
flowchart LR
  subgraph O[Repo của Ordering]
    ot[Test Ordering] --> stub["JSON tự gõ năm ngoái<br/>có unitsPerBox"]
  end
  subgraph C[Repo của Catalog]
    ct[Test Catalog] --> api["API thật<br/>không còn unitsPerBox"]
  end
  stub -. "không ai so hai bên" .- api
```

Test của Ordering kiểm tra "nếu Catalog trả lời thế này thì tôi làm đúng". Test của Catalog kiểm tra "tôi trả lời đúng như tôi nghĩ". Không test nào kiểm tra hai câu đó **khớp nhau**.

**Consumer-driven contract** nối hai nửa lại. Bên dùng (**consumer**) viết ra mình cần gì. Bên cung cấp (**provider**) kiểm tra mình có đáp ứng không:

```mermaid
sequenceDiagram
  participant O as Test của Ordering
  participant B as Pact Broker
  participant C as Test của Catalog
  O->>O: CatalogClient thật gọi Catalog giả do Pact dựng
  O->>B: gửi pact (điều Ordering cần), kèm version
  C->>B: lấy các pact cần kiểm tra
  C->>C: gọi Catalog thật theo từng yêu cầu trong pact
  C->>B: gửi kết quả, kèm version
  Note over O,C: trước khi deploy, bên nào cũng hỏi broker: can-i-deploy?
```

Hai service **không bao giờ chạy cùng lúc**. File JSON ở giữa (pact) làm cầu nối. Với HTTP, consumer là bên gửi request. Với event, consumer là bên **đọc** message.

## 🛠️ Giải quyết

Bật Pact Broker và công cụ dòng lệnh (khoảng 15 giây khi đã có image):

```powershell
docker compose up -d --wait
```

Vào `start/`, chạy test. Lúc đầu 25/37 test đỏ:

```powershell
dotnet test
```

| TODO | File trong `tests/ShopFlow.Lab18.Tests` | Việc |
|---|---|---|
| 1 | `Ordering/CatalogContract.cs` | Ordering viết ra mình cần gì từ Catalog |
| 2 | `Catalog/CatalogHost.cs` | Catalog chuẩn bị dữ liệu cho từng tình huống |
| 3 | `Notification/OrderingContract.cs` | Notification viết ra mình cần gì từ event |
| 4 | `Ordering/OrderingVerification.cs` | Kiểm tra event **thật** của Ordering |
| 5 | `src/ShopFlow.Pipeline/Gate.cs` | Cổng chặn deploy |
| 6 | `BrokerRules.cs` | Kiểm tra pact nào, pact nào được phép đỏ |

Ba team nằm chung một project test cho gọn. Ngoài đời, mỗi thư mục nằm ở repo của team đó.

### 1. Consumer: viết ra điều mình cần

```csharp
pact.UponReceiving("a request for a product")
    .Given("TEA-01 is for sale")
    .WithRequest(HttpMethod.Get, "/products/TEA-01")
    .WillRespond()
    .WithStatus(HttpStatusCode.OK)
    .WithJsonBody(new
    {
        sku = "TEA-01",
        price = Match.Number(185_000),       // any number: Catalog may change its prices
        unitsPerBox = Match.Integer(12),
        status = "ForSale"                   // Ordering compares with this word
    });
```

- Chạy **`CatalogClient` thật** với mock server. Gọi mock bằng `HttpClient` tự viết trong test thì chẳng chứng minh được gì.
- Không nhắc tới `name`, `barcode`: Ordering không dùng, nên Catalog được tự do đổi.
- `Match.Number` là "một số nào đó". Viết thẳng `"ForSale"` là "đúng chữ này", vì code so sánh với chữ này.
- Ca "ngừng bán" chỉ cần `status`. Mỗi ca chỉ nêu thứ ca đó dùng.

Test xanh thì sinh ra `pacts/Ordering-Catalog.json`. File nằm trong Git nên pull request cho thấy contract đổi thế nào.

> **Bẫy:** PactNet **thêm vào** file có sẵn chứ không xoá yêu cầu cũ. Đã thử: một yêu cầu không còn ai gửi vẫn nằm lại trong pact. Vì vậy test xoá file trước khi chạy.

### 2. Provider: chuẩn bị tình huống, rồi để Pact gọi

`Given("TEA-01 is for sale")` là **provider state**: điều phải đúng ở Catalog trước khi gọi. Test của Catalog mở thêm cửa `/provider-states`, chỉ có trong test, và đặt thẳng dữ liệu lên kệ:

```csharp
case "TEA-01 is for sale": shelf.Put(Tea); return true;
case "TEA-01 does not exist": shelf.Remove("TEA-01"); return true;
```

Phần kiểm tra của Pact là code native nên cần **cổng TCP thật**, `TestServer` trong bộ nhớ không dùng được. README của PactNet khuyên bỏ `WebApplicationFactory`. Từ .NET 10 thì không cần bỏ, chỉ gọi thêm `UseKestrel(0)` rồi `StartServer()`.

### 3. Event cũng có contract

Consumer là Notification, vì nó đọc event `OrderPlaced`. Contract nói về **nội dung** message. Kafka, topic, partition không nằm trong đó, nên lab không cần Kafka:

```csharp
.Verify<OrderPlaced>(e => OrderPlacedHandler.Handle(e)
    .ShouldBe(new Mail("lan", "Order 0197a1b2", "Thank you. You pay 385,000 VND.")));
```

### 4. Provider của event: đừng gõ tay message

Đây là chỗ hay sai nhất. Bản `start/` có sẵn một test **xanh mà vô nghĩa**:

```csharp
messages.Add("an order was placed", () => new { orderId = Guid.CreateVersion7(), customerId = "lan", total = 385_000, currency = "VND" })
```

Ordering bỏ field `total` thì test này vẫn xanh. Phải đi qua đúng mapping và đúng cấu hình JSON của production: `OrderEvents.Placed(...)` và `events.Json`.

### 5. Cổng chặn: `can-i-deploy`

Pact xanh ở máy tôi chưa đủ. Câu cần hỏi là: *bản này có hợp với những bản **đang chạy trên production** không?* Broker trả lời được, vì nó biết version nào đã kiểm tra với version nào, và version nào đang ở đâu:

1. `can-i-deploy`: exit code khác 0 thì dừng.
2. Deploy.
3. `record-deployment`, **chỉ khi deploy thành công**.

Chạy cả câu chuyện. Sau mỗi lần sửa code nhớ `dotnet build`, vì pipeline kiểm tra bản đã build:

```powershell
dotnet build
```
```powershell
dotnet run --project src/ShopFlow.Pipeline -- publish ordering ordering-1
```
```powershell
dotnet run --project src/ShopFlow.Pipeline -- verify catalog catalog-1
```
```powershell
dotnet run --project src/ShopFlow.Pipeline -- deploy catalog catalog-1
```
```powershell
dotnet run --project src/ShopFlow.Pipeline -- deploy ordering ordering-1
```

Giờ là cái ngày trong ticket. `drop-unitsPerBox` đóng vai commit của Linh:

```powershell
dotnet run --project src/ShopFlow.Pipeline -- verify catalog catalog-2 drop-unitsPerBox
```
```powershell
dotnet run --project src/ShopFlow.Pipeline -- deploy catalog catalog-2
```

```text
│ CONSUMER ┆ C.VERSION  ┆ PROVIDER ┆ P.VERSION ┆ SUCCESS? ┆ RESULT │
│ Ordering ┆ ordering-1 ┆ Catalog  ┆ catalog-2 ┆ false    ┆ 1      │
The verification for the pact between the version of Ordering currently in production (ordering-1) and version catalog-2 of Catalog failed
BLOCKED: Catalog catalog-2 does not go to production (0.2 s).
```

Bỏ `barcode` thì sao? Không ai dùng nên được đi. Lần này là **biết**, không phải đoán:

```powershell
dotnet run --project src/ShopFlow.Pipeline -- verify catalog catalog-3 drop-barcode
```
```powershell
dotnet run --project src/ShopFlow.Pipeline -- deploy catalog catalog-3
```

Phía event làm tương tự. Lệnh cuối bị chặn vì mail sẽ ghi "You pay 0":

```powershell
dotnet run --project src/ShopFlow.Pipeline -- publish notification notification-1
```
```powershell
dotnet run --project src/ShopFlow.Pipeline -- verify ordering ordering-1
```
```powershell
dotnet run --project src/ShopFlow.Pipeline -- deploy notification notification-1
```
```powershell
dotnet run --project src/ShopFlow.Pipeline -- verify ordering ordering-2 drop-total
```
```powershell
dotnet run --project src/ShopFlow.Pipeline -- deploy ordering ordering-2
```

Ordering đóng cả hai vai: consumer của Catalog và provider của Notification. `can-i-deploy` kiểm tra cả hai phía.

### 6. Kiểm tra pact nào?

| Chọn | Để |
|---|---|
| `DeployedOrReleased` | Không làm hỏng thứ **đang chạy**, kể cả khi bản mới nhất của consumer đã thôi dùng field đó |
| `MainBranch` | Biết sớm consumer sắp cần gì |
| `EnablePending()` | Yêu cầu mà provider **chưa từng đáp ứng** thì báo đỏ nhưng không làm hỏng build của provider |

Không có pending thì team Ordering viết một yêu cầu mới là build của team Catalog đỏ, dù Catalog chẳng làm gì sai. Đó là lý do phổ biến khiến các team bỏ Pact.

### 📏 Số đo

Đo ngày 2026-12-26, bản Release, mọi thứ trên một PC, PactNet 5.1.0, broker 2.125.0, công cụ `pact` 1.0.1. Cùng năm thay đổi ở Catalog, bốn cách phát hiện. Tự chạy lại (khoảng 30 giây):

```powershell
dotnet run -c Release --project src/ShopFlow.Pipeline -- compare
```

| Thay đổi | Đơn hàng có hỏng không? | Test riêng của hai bên | So OpenAPI (Lab 04) | Pact |
|---|---|---|---|---|
| Bỏ `unitsPerBox` | **Hỏng**: 500 | xanh | **đỏ** | **đỏ** |
| `ForSale` đổi thành `Active` | **Hỏng**: 422 cho mọi đơn | xanh | xanh | **đỏ** |
| Giá đổi sang nghìn đồng | **Hỏng**: thu 50.550 thay vì 5.595.000 | xanh | xanh | xanh |
| Giá gửi dạng chữ `"185000"` | Không | xanh | xanh | **đỏ** (báo nhầm) |
| Bỏ `barcode` | Không | xanh | **đỏ** (báo nhầm) | xanh |

- **Test riêng** không thấy gì cả. Chúng không biết tới bên kia.
- **OpenAPI** thấy hình dạng, không thấy ai dùng. Nó cấm bỏ `barcode` dù không ai cần. Nó cũng không thấy giá thành chữ, vì ASP.NET Core khai báo `price` là `["number", "string"]` ngay từ đầu.
- **Pact** thấy đúng thứ consumer khai. Nó báo nhầm ở giá dạng chữ, vì `System.Text.Json` kiểu web đọc được số trong chuỗi mà contract lại đòi số. Contract chỉ chính xác bằng người viết nó.
- **Không cách nào** thấy giá đổi đơn vị, trừ khi chạy thật và kiểm tra số tiền. Đó là đổi **nghĩa**: đặt tên mới (`priceInThousands`), đừng đổi nghĩa tên cũ.

Thời gian: một lần kiểm tra Pact mất khoảng 1,7 giây, gần hết là khởi động `dotnet test`. `can-i-deploy` mất 0,2 giây. Chạy thật hai service chỉ mất 0,6 giây, vì chúng nhỏ và không có database, nên ở lab này Pact **không** thắng về tốc độ. Nó thắng ở chỗ không cần bên kia có mặt, và biết bản nào đang ở production.

## ⚖️ So sánh phương án

| | Pact | So OpenAPI / schema registry (Lab 10) | Test E2E trên staging |
|---|---|---|---|
| Trả lời câu hỏi | "Có làm hỏng ai đang dùng không?" | "Hình dạng có tương thích không?" | "Luồng này có chạy không?" |
| Biết ai dùng field nào | **Có** | Không | Không |
| Thấy lỗi nghiệp vụ | Không | Không | Có, nếu test có kiểm tra |
| Cần service bên kia chạy | Không | Không | Tất cả, kèm dữ liệu |
| Biết bản nào đang ở production | Có, nếu ghi `record-deployment` | Không | Không: staging không phải production |
| Công sức | **Cả hai team** phải viết và giữ | Ít, tự sinh | Nhiều, hay đỏ vô cớ |

**Chọn thế nào:** event có nhiều bên đọc thì schema registry là lớp rẻ nhất, bật trước. Vài service nội bộ gọi nhau và đổi thường xuyên thì thêm Pact. Giữ vài test E2E cho luồng ra tiền (Lab 19).

**Khi nào không cần Pact:**

- Một team giữ cả hai service và luôn deploy cùng nhau.
- API công khai, không biết ai dùng: dùng version và so OpenAPI.
- Bên kia không chịu chạy kiểm tra. Contract một phía chỉ là mock có thêm thủ tục.
- Monolith hoặc hai service dùng chung DTO trong một repo: trình biên dịch đã kiểm tra phần lớn.

## 💥 Break & Fix

**1. Contract kiểm giá trị thay vì kiểu.** Trong `CatalogContract.cs`, đổi `price = Match.Number(185_000)` thành `price = 185_000`, chạy lại test. Phía Catalog đỏ dù code không đổi, vì dữ liệu của Catalog có giá 199.000:

```text
$.price -> Expected 199000 (Integer) to be equal to 185000 (Integer)
```

Đỏ kiểu này lặp vài lần là mọi người thôi đọc kết quả. **Sửa:** kiểm giá trị chính xác ở **request** (mình kiểm soát), kiểm kiểu ở **response**. Chỉ giữ giá trị chính xác khi code rẽ nhánh theo nó, như `ForSale`.

**2. Quên `record-deployment`.** Làm lại từ broker trống (`docker compose down -v` rồi `up -d --wait`): publish và verify rồi chỉ deploy Catalog, bỏ qua bước deploy Ordering. Sau đó cho `catalog-2` hỏng đi qua cổng:

```text
There are no missing dependencies
✅ Computer says yes \o/
```

Kết quả kiểm tra là **đỏ**, nhưng cổng **mở**. Broker tưởng không có Ordering nào trên production nên không có gì để hỏng. Test `Break_When_nobody_noted_the_deployment_of_Ordering_the_gate_is_open` giữ lại bài học này. **Sửa:** `record-deployment` là một phần của deploy, thất bại thì pipeline phải đỏ. Rollback cũng là một lần deploy, cũng phải ghi.

**3. Xin một field chưa có.** Thêm `weightGrams = Match.Integer(500)` vào ca "for sale", `dotnet build`, publish thành `ordering-3`, rồi verify `catalog-4`:

```text
There were 1 non-fatal pact failures on pending pacts or interactions
Catalog catalog-4: this build may go on.
```

`catalog-4` đi được, còn `ordering-3` thì không. Đúng người phải đợi. Bỏ `.EnablePending()` rồi thử lại: Catalog bị chặn vì ý muốn của người khác.

**4. Field biến mất, số thành 0.** Ordering chết vì chia cho 0, cách chỗ sai ba bước. Mặc định `System.Text.Json` điền 0 khi thiếu field. Bật `RespectRequiredConstructorParameters` thì lỗi nói thẳng thiếu `unitsPerBox`. Contract chặn trước khi deploy, dòng này giúp tìm lỗi khi vẫn lọt.

## 🔭 Quan sát

- Mở <http://localhost:21800>: mỗi cặp consumer – provider một dòng, màu của lần kiểm tra cuối. Dòng "Example App" có sẵn trong broker. Biểu tượng lưới là **matrix**: bản nào đã kiểm tra với bản nào.
- Xem matrix bằng lệnh:

```powershell
dotnet run --project src/ShopFlow.Pipeline -- matrix ordering catalog
```

- Bấm vào tên cặp để đọc pact như tài liệu: ai gọi gì, cần gì.
- Trước khi bỏ một field, mở pact của mọi consumer. Câu hỏi "có ai dùng không?" trong kênh chat giờ có chỗ tra.
- `unknown` khác `false`: **chưa kiểm tra**, không phải hỏng. Trong CI, webhook `contract_requiring_verification_published` gọi provider chạy kiểm tra ngay khi có pact mới, và `can-i-deploy --retry-while-unknown` đợi kết quả.
- Version phải là **commit** (hoặc chứa nó). Publish pact khác với version cũ thì broker từ chối: `Cannot change the content of the pact`.
- Thư viện Pact gửi **thống kê ẩn danh** ra ngoài theo mặc định. Lab đã tắt bằng `PACT_DO_NOT_TRACK=true`. Trên Linux và macOS phải đặt biến này **trước** khi chạy `dotnet test`, vì đặt từ trong code .NET thì phần native không thấy.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 37/37 xanh.
- [ ] `catalog-2` bị chặn, `catalog-3` được đi.
- [ ] `ordering-2` (bỏ `total`) bị chặn vì Notification.
- [ ] Nói được thay đổi nào Pact không thấy, và vì sao.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (xoá container và dữ liệu của lab):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Contract test thay được integration test không?</summary>

Thay được phần "hai bên có hiểu nhau không": đường dẫn, tên field, kiểu, mã lỗi. Không thay được phần nghiệp vụ, timeout, mạng, cấu hình, quyền. Tôi dùng nó để bỏ phần lớn test E2E chỉ kiểm tra việc ghép nối, và giữ vài test E2E cho luồng quan trọng.
</details>

<details><summary>2. Consumer-driven nghĩa là consumer ra lệnh cho provider à?</summary>

Không. Consumer nói mình đang dựa vào cái gì. Yêu cầu mới vẫn phải nói chuyện với nhau. Pending pact bảo đảm một yêu cầu mới không chặn được provider. Điều đã từng đáp ứng thì thành lời hứa, provider muốn bỏ phải chờ consumer thôi dùng.
</details>

<details><summary>3. Pact khác gì so OpenAPI?</summary>

OpenAPI mô tả mọi thứ provider có, nên bỏ field nào cũng là phá vỡ. Pact chỉ chứa thứ consumer dùng, nên biết field nào bỏ được. Pact còn bắt được giá trị mà code rẽ nhánh theo, như tên trạng thái. Đổi lại, cả hai team phải tham gia.
</details>

<details><summary>4. `can-i-deploy` làm gì? Vì sao không chỉ xem build xanh?</summary>

Build xanh nói bản này hợp với contract mới nhất. Production có thể đang chạy bản cũ hơn. `can-i-deploy` tra bảng version đã kiểm tra với nhau, so với bản đang ở môi trường đích. Nó chỉ đúng khi mọi lần deploy đều được ghi lại.
</details>

<details><summary>5. Muốn bỏ một field đang có người dùng thì làm thế nào?</summary>

Consumer thôi dùng, publish contract mới, deploy. Khi mọi bản trên mọi môi trường đã thôi dùng, `can-i-deploy` của provider mới xanh, và lúc đó mới bỏ. Trong lúc chuyển thì gửi cả cũ lẫn mới. App mobile đã phát hành dùng `record-release`: bản cũ vẫn còn hiệu lực cho tới khi hết hỗ trợ.
</details>

<details><summary>6. Test event mà không cần Kafka thì có tin được không?</summary>

Tin được về nội dung message, với điều kiện test đi qua đúng mapping và serializer của production. Topic, key, thứ tự, gửi lặp thì không: phần đó cần vài test với Kafka thật.
</details>

<details><summary>7. Vì sao nhiều team bỏ Pact?</summary>

Contract quá chặt nên đỏ vì dữ liệu; không bật pending nên team này làm đỏ build của team kia; lấy Pact để kiểm tra nghiệp vụ; hoặc chỉ một bên tham gia. Tôi bắt đầu với một cặp service hay hỏng nhất, có cổng chặn thật, rồi mới nhân rộng.
</details>

**STAR mẫu:** *S* — Catalog bỏ một field, mọi đơn hàng lỗi 500 dù test hai bên đều xanh. *T* — biết trước khi deploy, không cần dựng cả hệ thống. *A* — viết contract cho API và event, provider kiểm tra trong pipeline với bản đang ở production và bản main, thêm cổng `can-i-deploy`, bật pending để team này không chặn team kia. *R* — thay đổi trong sự cố bị chặn sau 0,2 giây ở bước deploy; field không ai dùng thì bỏ được ngay. Trong năm thay đổi thử nghiệm, Pact bắt được hai trong ba thay đổi gây hỏng; cái còn lại đổi nghĩa của giá, phải giữ bằng quy ước đặt tên và một test E2E.

## 📚 Đọc thêm

- ⭐ [How Pact works](https://docs.pact.io/getting_started/how_pact_works) — hai nửa của một contract test.
- ⭐ [Can I Deploy](https://docs.pact.io/pact_broker/can_i_deploy) — matrix và cổng chặn.
- ⭐ [Contract tests vs functional tests](https://docs.pact.io/consumer/contract_tests_not_functional_tests) — dừng ở đâu.
- [Matching](https://docs.pact.io/getting_started/matching) — chặt ở request, lỏng ở response.
- [Provider states](https://docs.pact.io/getting_started/provider_states) — chuẩn bị dữ liệu cho provider.
- [Pending pacts](https://docs.pact.io/pact_broker/advanced_topics/pending_pacts) — vì sao một yêu cầu mới không chặn provider.
- [Consumer version selectors](https://docs.pact.io/pact_broker/advanced_topics/consumer_version_selectors) — chọn pact nào để kiểm tra.
- [Recording deployments and releases](https://docs.pact.io/pact_broker/recording_deployments_and_releases) — deploy khác release.
- [Pacticipant version numbers](https://docs.pact.io/pact_broker/pacticipant_version_numbers) — vì sao version là commit.
- [When to use Pact](https://docs.pact.io/getting_started/what_is_pact_good_for) — và khi nào đừng dùng.
- [Messaging pacts – PactNet](https://github.com/pact-foundation/pact-net/blob/master/docs/messaging-pacts.md) — contract cho event trong .NET.
- [Consumer-Driven Contracts – martinfowler.com](https://martinfowler.com/articles/consumerDrivenContracts.html) — bài gốc của ý tưởng.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| Kiểm tra provider đứng im khoảng 2 phút rồi đỏ | Cửa `/provider-states` trả 5xx, verifier thử lại với thời gian chờ tăng dần | Trạng thái lạ thì trả 400; đo được 0,16 giây thay vì khoảng 2 phút |
| `One or more of the setup state change handlers has failed` | Provider chưa biết câu trong `Given` | Thêm câu đó, đúng từng chữ |
| `Pacticipant Catalog not found` | `deploy` trước khi service từng publish hay verify | Làm bước `publish` / `verify` trước |
| `unknown` ở cột SUCCESS? | Hai bản đó chưa kiểm tra với nhau | Chạy `verify` cho bản provider đang ở production |
| `Cannot change the content of the pact` | Publish contract khác với version cũ | Mỗi commit một version |
| Sửa contract mà pipeline vẫn chạy bản cũ | Pipeline dùng `--no-build` | `dotnet build` trước |
| Provider đỏ, `Actual map is missing the following keys` | Thiếu field mà consumer cần | Trả field lại, hoặc chờ consumer thôi dùng |
| `Match.Decimal` đỏ với giá `185000` | Nó đòi số có phần thập phân | `Match.Number` |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
