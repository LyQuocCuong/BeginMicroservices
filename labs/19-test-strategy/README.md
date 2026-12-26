# Lab 19 — Chiến lược test: "Bộ E2E chạy 50 phút, đỏ ngẫu nhiên"

> Module 3 – Bảo mật & kiểm thử · ~2,5 giờ · Yêu cầu: Lab 07 (timeout, retry), Lab 08 (outbox), Lab 18 (contract), Docker; nên ôn BeginDDD Lab 20 · Jira: [`TECH-233`](https://henryit.atlassian.net/browse/TECH-233)

## 🎫 Ticket

**SF-4191** · Người yêu cầu: **Tuấn (Tech Lead)**, **Minh (Ordering)** · Ưu tiên: **High**

> **Minh:** bộ E2E chạy 50 phút, cứ vài lần lại đỏ một lần. Không ai đọc nữa, đỏ thì bấm chạy lại.
> **Tuấn:** hôm thứ Ba nó đỏ thật. Tụi mình bấm hai lần thì xanh, rồi deploy. Khách đặt được đơn **0 đồng** suốt 20 phút.

**Nhiệm vụ:** test đỏ phải có nghĩa là hỏng. Phần lớn lỗi phải thấy được trong dưới một phút, trên máy của từng người, không cần staging.

## 🔍 Vì sao vấn đề này xảy ra

Mở [`OldTests.cs`](start/old/ShopFlow.OldE2E.Tests/OldTests.cs). Nó là bản thu nhỏ của bộ test trong ticket, và có đủ bốn nguyên nhân hay gặp:

| Trong code | Vì sao đỏ ngẫu nhiên |
|---|---|
| `Task.Delay(1000)` rồi mới kiểm tra | Ngân hàng cần 100–900 ms, outbox thêm tới 250 ms. Có lúc 1 giây không đủ, còn lại thì chờ thừa |
| Mọi test dùng chung khách `C-1042` | Test chạy song song chen đơn vào danh sách của nhau |
| Chờ thật để đơn hết hạn thanh toán | Phải dựng một hệ thống riêng có hạn 5 giây, và test đó mất 7 giây |
| Test công thức giảm giá qua cả hệ thống | Muốn kiểm tra một phép nhân mà cần ba service, một database, một broker |

Điều tệ nhất không phải là chậm. Test đỏ vì hỏng thật và đỏ vì xui **trông giống hệt nhau**, nên cả hai được xử lý giống nhau: bấm chạy lại.

Cách sửa là đổi **chỗ dừng** của test:

```mermaid
flowchart LR
  T[Test] -->|HTTP| O
  subgraph CT["Component test: một service"]
    O[Ordering thật] --> DB[(PostgreSQL thật)]
    O --> Q[[RabbitMQ thật]]
  end
  O -->|HTTP| FC[Catalog giả]
  Q -.- T2[Test đóng vai Payment]
  FC -. "câu trả lời lấy từ" .- K[contracts/catalog-product.json]
  K -. "được kiểm tra bởi" .- C[Test của Catalog thật]
```

| Tầng | Trả lời câu hỏi | Số ca ở lab này |
|---|---|---|
| Unit | Phép tính có đúng ở mọi góc không? | 9 |
| **Component** | Service này có làm đúng việc của nó, kể cả khi hàng xóm hỏng? | 17 |
| Contract | Hàng xóm giả có giống hàng xóm thật không? | 3 |
| Toàn hệ thống | Các service có tìm thấy và hiểu nhau không? | 1 |

Còn 12 ca nữa kiểm tra chính các công cụ test, vì mọi người đều dựa vào chúng.

## 🛠️ Giải quyết

Vào `start/`. Lần chạy đầu có 26 hoặc 27 test đỏ trên 42:

```powershell
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `tests/ShopFlow.Testing/Wait.cs` | Chờ điều kiện thay vì chờ giờ |
| 2 | `tests/ShopFlow.Testing/Infrastructure.cs` | Mỗi test một database, một bộ queue |
| 3 | `FakeCatalog.cs`, `Contract.cs`, `CatalogClient.cs` | Catalog giả nói theo contract; sửa lỗi đơn 0 đồng |
| 4 | `tests/ShopFlow.Testing/FakeCatalog.cs` | Catalog giả biết hỏng |
| 5 | `src/ShopFlow.Ordering/CatalogClient.cs`, `Program.cs` | Ordering chịu được hàng xóm hỏng |
| 6 | `src/ShopFlow.Ordering/Workers.cs`, `Program.cs` | Đồng hồ đến từ bên ngoài |
| 7 | `tests/ShopFlow.System.Tests/PaidOrderTests.cs` | Một luồng qua cả hệ thống |
| 8 | `src/ShopFlow.FlakyHunter/Report.cs` | Đo test nào flaky |

Không có một con số, vì có một test đỏ hay không là tuỳ thứ tự chạy. TODO 2 sẽ sửa nó. Chạy riêng một project cho nhanh, ví dụ:

```powershell
dotnet test --project tests/ShopFlow.Testing.Tests
```

### 1. Chờ điều kiện, không chờ giờ

```csharp
await Wait.UntilAsync(() => OrderAsync(id, ct), order => order.Status == "Paid", ct);
```

Hỏi lại mỗi 25 ms và trả về **ngay** khi đúng. Giới hạn 30 giây chỉ để bỏ cuộc, nên đặt dài cũng không làm test xanh chậm đi. Khi bỏ cuộc, lỗi phải nói đã chờ gì và thấy gì lần cuối:

```text
Waited 30 s for order => order.Status == status. The last answer was: Order { ... Status = AwaitingPayment ... }
```

Chỉ `HttpRequestException` được coi là "chưa sẵn sàng". Bắt mọi exception thì một lỗi gõ sai trong test cũng mất 30 giây mới lộ ra.

**Chứng minh một việc không xảy ra** thì không có gì để chờ. Đừng ngủ 5 giây rồi kiểm tra. Gửi thêm một message **phía sau** và chờ message đó: Payment xử lý lần lượt, nên khi đơn thứ hai xong thì đơn thứ nhất cũng đã xong. Xem [`CashierTests.cs`](solution/tests/ShopFlow.Payment.Tests/CashierTests.cs).

### 2. Dùng chung container, không dùng chung dữ liệu

Bật container mất vài giây, `create database` mất vài mili giây. Vì vậy cả lần chạy có một PostgreSQL và một RabbitMQ, còn mỗi test có database riêng và tiền tố queue riêng. Không test nào phải dọn dẹp, và chạy song song thoải mái.

Trước TODO 2, đã đo: test `A_customer_sees_only_their_own_orders...` đỏ 4/5 lần dù code không đổi, vì thấy đơn của test khác.

Đừng dọn bằng cách xoá bảng trước mỗi test. Test khác đang chạy sẽ mất dữ liệu giữa chừng.

### 3. Hàng xóm giả phải nói thật

Đây là đơn 0 đồng của ticket. Trong `start/`, làm xong TODO 1 và 2 thì test về giá của Ordering **xanh**. Bật hệ thống thật và đặt một đơn:

```powershell
dotnet run --project src/ShopFlow.AppHost
```
```powershell
Invoke-RestMethod http://localhost:5291/orders -Method Post -ContentType application/json -Body '{"customerId":"C-1","sku":"TEA-01","quantity":2}'
```

```text
total      : 0
```

Catalog đã đổi `price` thành `unitPrice`. Ordering vẫn đọc `price`, và Catalog giả vẫn trả `price`, vì cùng một người gõ cả hai. Code và test **cùng tin một điều sai** nên chúng đồng ý với nhau.

Sửa ba chỗ:

1. Catalog giả lấy câu trả lời từ `contracts/catalog-product.json`, chỉ thay giá trị, không được thêm field.
2. Test của **Catalog thật** kiểm tra chính file đó. Đổi tên field thì Catalog tự đỏ. Đây là bản rút gọn của Lab 18; ngoài đời dùng Pact.
3. `[JsonRequired]` cho giá: thiếu field là lỗi 503, không phải giá 0.

### 4 và 5. Hàng xóm biết hỏng, và Ordering chịu được

Không ai nhờ được Catalog thật im lặng đúng một lần. Catalog giả thì được: `Fails()`, `HangsUp()`, `NeverAnswers()`, `BreaksOffHalfway()`. Nó chạy trên **cổng thật** thay vì thay `CatalogClient` bằng mock, vì timeout và retry nằm đúng trong phần mà mock bỏ đi.

Ordering được 2 giây cho cả việc, thử tối đa 3 lần, mỗi lần 500 ms. Làm TODO 4 xong thì làm luôn TODO 5: khi chưa có timeout, mỗi test "im lặng" chờ đủ 100 giây mặc định của `HttpClient`, đúng như khách sẽ phải chờ. Có hai bẫy thật:

- **Test treo mãi.** Polly tự lấy `TimeProvider` trong DI. Test đã thay nó bằng đồng hồ giả, nên khoảng nghỉ 50 ms không bao giờ hết. Sửa: `pipeline.TimeProvider = TimeProvider.System`.
- **Đứt giữa body thì retry không chạy.** `HttpClient` đọc body **sau khi** các handler đã xong, nên retry chỉ thấy phần header 200. Sửa: handler `WholeAnswer` nằm trong cùng, đọc hết body rồi mới trả ra. Lỗi này không phải của test, nó có thật trên production.

### 6. Đồng hồ đến từ bên ngoài

Hạn 15 phút là **thời gian nghiệp vụ**, nên lấy từ `TimeProvider`:

```csharp
ordering.Clock.Advance(TimeSpan.FromMinutes(14));   // chưa huỷ
ordering.Clock.Advance(TimeSpan.FromMinutes(1));    // huỷ
```

Timeout, retry, nhịp quét outbox là **thời gian kỹ thuật**, giữ đồng hồ thật. Trộn hai loại chính là bẫy đầu tiên ở trên.

Tạo `PeriodicTimer` trong field, không tạo trong `ExecuteAsync`. Từ .NET 10, `ExecuteAsync` chạy trên thread khác, nên test có thể tua đồng hồ trước khi timer kịp ra đời.

### 7. Một luồng qua cả hệ thống

`Aspire.Hosting.Testing` bật AppHost thật: ba process, hai container. Chỉ giữ thứ tầng dưới **không thể** thấy: tên service, chuỗi kết nối, và hai bên hiểu nhau. Kiểm tra cả `total`, vì "có đơn" chưa nói lên điều gì khi đơn 0 đồng.

Tầng này không thay được gì trong DI, vì mỗi service là một process riêng. Cần đồng hồ giả hay hàng xóm giả thì dùng component test.

### 8. Đo flaky

`FlakyHunter` chạy một bộ test nhiều lần mà không đổi gì:

```powershell
dotnet run --project src/ShopFlow.FlakyHunter -- tests/ShopFlow.Ordering.Tests/bin/Debug/net10.0/ShopFlow.Ordering.Tests.exe 5
```

Luôn đỏ là hỏng, lúc đỏ lúc xanh là flaky. Hai phép tính đáng nhớ:

- 100 test, mỗi test đỏ oan 1% số lần: cả bộ chỉ xanh **37%** số lần (0,99¹⁰⁰).
- Test đỏ 5% số lần: phải xanh **59 lần liên tiếp** mới chắc 95% là đã sửa. Chạy lại 3 lần thấy xanh không chứng minh gì.

### 📏 Số đo

Đo ngày 2026-12-26, bản Debug, một PC chạy Windows, Docker qua Rancher Desktop, image đã có sẵn.

**Độ ổn định** (FlakyHunter, 20 lần, không đổi code):

| Bộ test | Số lần xanh | Test flaky | Một lần chạy |
|---|---|---|---|
| E2E cũ, 13 ca, trên staging đang chạy sẵn | **5/20** | 4 | 11,5 giây |
| Component test của Ordering, 25 ca, gồm cả bật container | **20/20** | 0 | 11,9 giây |

Hai test "đơn mới nằm cuối danh sách" đỏ 11 và 13 lần (dữ liệu chung). `Order_gets_paid` đỏ tổng cộng 3 lần trong 80 lượt (ngủ 1 giây). 20 lần xanh chỉ loại được test đỏ từ 14% trở lên, không chứng minh được là không có test hiếm khi đỏ.

Tự đo lại bộ cũ, trong `solution/`. Hệ thống ở cửa sổ thứ nhất, với hạn thanh toán 5 giây:

```powershell
dotnet run --project src/ShopFlow.AppHost -- --PaymentWindow=00:00:05
```

Ở cửa sổ thứ hai (20 lần mất khoảng 4 phút):

```powershell
dotnet build old/ShopFlow.OldE2E.Tests
```
```powershell
$env:STAGING_URL = "http://localhost:5291"
```
```powershell
dotnet run --project src/ShopFlow.FlakyHunter -- old/ShopFlow.OldE2E.Tests/bin/Debug/net10.0/ShopFlow.OldE2E.Tests.exe 20
```

**Thời gian:**

| | E2E cũ | Mới |
|---|---|---|
| Trung bình một ca (không tính ca về giá) | 1,84 giây | 0,36 giây |
| Ca "quá hạn thanh toán" | 7,3 giây | 0,4 giây |
| Công thức giá | 0,5–1 giây **mỗi ca** (6 ca) | dưới 20 ms **cho cả 9 ca** |
| Cả bộ, từ con số không | 39,0 và 36,7 giây (13 ca) | 30,5 và 27,7 giây (41 ca) |

Từng project mới: Testing 1,5 giây, Catalog 0,5, Payment 8,2, Ordering 12,1, toàn hệ thống 27,4. Phần lớn là **bật container** (RabbitMQ mất khoảng 7 giây) và bật AppHost. Vì vậy ở lab nhỏ này cả bộ không nhanh hơn nhiều. Khác biệt nằm ở giá của **ca kế tiếp**: bộ 50 phút trong ticket lớn lên từ những ca 2–7 giây như thế. Số đo không tính thời gian build.

## ⚖️ So sánh phương án

| | E2E trên một staging chung | Môi trường tạm cho từng PR | Test trên production (canary, flag, giám sát) | Component test + contract |
|---|---|---|---|---|
| Thấy lỗi khi | Sau khi merge | Trước khi merge | Sau khi deploy, với ít khách | Trên máy của mình |
| Đỏ vì người khác | Thường xuyên | Ít | Không | Không |
| Thử được hàng xóm hỏng | Khó | Khó | Có, nhưng nguy hiểm | **Dễ** |
| Thấy lỗi cấu hình, hạ tầng | Một phần | Một phần | **Có**, đúng thứ khách gặp | Không |
| Chi phí | Một môi trường, nhiều giờ chờ | Hạ tầng và công dựng cho mỗi PR | Cần đo lường và rollback tốt | Công viết fake và giữ contract |

**Chọn thế nào:** bắt đầu bằng component test và contract. Giữ vài luồng toàn hệ thống. Thêm môi trường tạm khi cần người xem giao diện hoặc demo. Canary bù cho phần không test nào thấy (Lab 30).

**Khi nào không cần component test kiểu này:**

- Service chỉ chuyển tiếp dữ liệu, gần như không có logic: một test toàn hệ thống là đủ.
- Hai ba service của một team, deploy cùng nhau: chạy cả hệ thống bằng Aspire còn rẻ hơn viết fake.
- Phần tính toán thuần: unit test, đừng bật database cho một phép nhân.
- Bản thử nghiệm sẽ bỏ sau hai tuần.

## 💥 Break & Fix

Làm trong `solution/`. Sau mỗi bài, trả code về như cũ.

**1. Catalog đổi tên field.** Trong `src/ShopFlow.Catalog/Program.cs`, đổi `decimal UnitPrice` thành `decimal Price`. Chạy test của Ordering và của Catalog:

```powershell
dotnet test --project tests/ShopFlow.Catalog.Tests
```
```powershell
dotnet test --project tests/ShopFlow.Ordering.Tests
```

```text
The_real_answer_still_has_everything_the_contract_promises [FAIL]
    ["unitPrice: promised Number, got nothing"]
```

Ordering vẫn xanh, và như vậy là **đúng**: Ordering không đổi gì. Người làm hỏng mới là người thấy đỏ. Không có contract thì không ai đỏ cả.

**2. Bỏ đồng hồ của Polly.** Xoá dòng `pipeline.TimeProvider = TimeProvider.System;` rồi chạy:

```powershell
dotnet test --project tests/ShopFlow.Ordering.Tests
```

Test đứng im, không đỏ cũng không xanh (đã chờ 60 giây rồi dừng). Không có thông báo nào, nên đây là loại lỗi tốn thời gian nhất. **Cách tìm:** chạy từng test một, xem log cuối cùng. Ở đây là `OnRetry` của Polly rồi im lặng.

**3. Retry không thấy body.** Trong `Program.cs` của Ordering, xoá dòng `AddHttpMessageHandler<WholeAnswer>()`:

```text
One_trouble_is_repaired_by_asking_again(trouble: "half an answer") [FAIL]
    HttpStatusCode.Created but was HttpStatusCode.ServiceUnavailable
```

Ba kiểu hỏng còn lại vẫn xanh. Chỉ thử "Catalog trả 500" thì không bao giờ biết retry có lỗ hổng này.

**4. Đi tìm con số ngủ "vừa đủ".** Trong `Infrastructure.cs`, đổi thân của `Ear.HearsAsync` thành ngủ rồi nhìn một lần:

```csharp
await Task.Delay(200, ct);
return Heard.First(wanted);
```

Chạy FlakyHunter 8 lần với từng con số. Đã đo:

| Ngủ | Kết quả 8 lần chạy |
|---|---|
| 200 ms | 8 lần đỏ |
| 230 ms | **2 xanh, 6 đỏ** |
| 250 ms | 8 lần xanh |

250 ms trông như đã sửa xong. Thật ra nó chỉ cách chỗ hỏng 20 ms, và ngày máy build bận hoặc ai đó đổi nhịp outbox thì nó đỏ lại. Đó là cách những con số như `Task.Delay(1000)` ra đời. **Sửa:** chờ điều kiện.

## 🔭 Quan sát

Trong CI, theo dõi bộ test như theo dõi một service:

- **Tỉ lệ đỏ của từng test** trên nhánh chính, khi code không đổi. Đây là danh sách việc cần sửa.
- **Thời gian của bộ test** theo tuần. Nó chỉ tăng, trừ khi có người giữ.
- **Số lần bấm chạy lại.** Tăng nghĩa là mọi người đã thôi tin.
- **Khu cách ly:** số test và test cũ nhất. Đặt trần (ví dụ 8 test, hai tuần). Không có trần thì đó là nghĩa địa.

Khi test toàn hệ thống đỏ, mở dashboard của Aspire để xem log của từng service (`dotnet run --project src/ShopFlow.AppHost`).

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 42/42 xanh.
- [ ] FlakyHunter chạy test của Ordering 5 lần: không có test flaky.
- [ ] Đặt đơn qua AppHost: 2 gói `TEA-01` là 370.000, không phải 0.
- [ ] Đổi tên field ở Catalog thì test của Catalog đỏ.
- [ ] Nói được với từng test toàn hệ thống: tầng dưới không thấy điều gì?
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Lab không có `docker-compose.yml`: test và AppHost tự bật, tự dọn container.

## 🎤 Góc phỏng vấn

<details><summary>1. Bạn chia tỉ lệ test thế nào cho 8 service?</summary>

Tôi không bắt đầu từ tỉ lệ mà từ câu hỏi: lỗi này thấy được ở tầng rẻ nhất nào? Kết quả thường là: phần lớn là component test cho từng service, unit test ở chỗ có nhiều nhánh tính toán, contract cho mỗi cặp gọi nhau, và 5 đến 10 test toàn hệ thống cho luồng ra tiền. Google từng gợi ý 70/20/10, Spotify thì dồn vào giữa. Hai bên không mâu thuẫn: service nhỏ thì phức tạp nằm ở chỗ giao tiếp.
</details>

<details><summary>2. Test flaky thì bạn làm gì?</summary>

Đo trước: chạy nhiều lần cùng một bản, lấy tỉ lệ đỏ. Đưa vào khu cách ly có ticket và hạn, để bộ chính luôn đáng tin. Rồi tìm nguyên nhân: chờ cố định, dữ liệu chung, đồng hồ, thứ tự chạy. Cẩn thận: có khi test đúng và code có lỗi chạy đua thật. Tự động chạy lại sẽ giấu luôn lỗi đó.
</details>

<details><summary>3. Test một luồng bất đồng bộ thế nào?</summary>

Gửi message thật qua broker thật, rồi hỏi lại điều kiện với giới hạn dài. Muốn chứng minh không có gì xảy ra thì gửi thêm một message phía sau và chờ nó. Cách này cần xử lý theo thứ tự; nếu service chạy song song thì phải có dấu hiệu "đã xong" khác, ví dụ một dòng trong database.
</details>

<details><summary>4. Mock hàng xóm rồi thì lấy gì bảo đảm nó giống thật?</summary>

Contract mà cả hai bên cùng chạy. Fake lấy câu trả lời từ contract, bên thật kiểm tra contract trong pipeline của mình. Fake tự gõ tay thì sẽ cũ đi mà không ai hay.
</details>

<details><summary>5. Vì sao không dùng database trong bộ nhớ cho nhanh?</summary>

Vì nó là một database khác: khoá, kiểu dữ liệu, `on conflict`, `skip locked` không giống. Một container dùng chung và mỗi test một database thì mỗi ca chỉ tốn vài trăm mili giây.
</details>

<details><summary>6. `Aspire.Hosting.Testing` khác `WebApplicationFactory` thế nào?</summary>

Aspire bật cả hệ thống thành các process riêng: thấy lỗi ghép nối và cấu hình, nhưng không thay được gì bên trong. `WebApplicationFactory` chạy một service ngay trong test, thay được hàng xóm và đồng hồ. Tôi dùng cái sau cho phần lớn test, cái trước cho vài luồng.
</details>

**STAR mẫu:** *S* — bộ E2E đỏ ngẫu nhiên nên cả team bấm chạy lại, và một lỗi thật làm khách đặt được đơn 0 đồng. *T* — đỏ phải có nghĩa là hỏng, và biết trước khi merge. *A* — viết công cụ đo từng test flaky; chuyển phần lớn ca xuống component test với database và broker thật, dữ liệu riêng cho từng test, hàng xóm giả nói theo contract; chờ điều kiện thay vì ngủ; giữ một luồng ra tiền chạy qua cả hệ thống. *R* — từ 5/20 lần xanh lên 20/20; ca quá hạn thanh toán từ 7,3 xuống 0,4 giây; lỗi đổi tên field giờ đỏ ngay ở test của Catalog. Trong lúc làm còn tìm ra retry không chạy khi kết nối đứt giữa body. (Số trên là của lab; đi phỏng vấn thì thay bằng số của bạn.)

## 📚 Đọc thêm

- ⭐ [Testing Strategies in a Microservice Architecture](https://martinfowler.com/articles/microservice-testing/) — bản đồ các tầng, dạng slide.
- ⭐ [Eradicating Non-Determinism in Tests](https://martinfowler.com/articles/nonDeterminism.html) — cách ly và các nguyên nhân.
- ⭐ [Testing of Microservices – Spotify](https://engineering.atspotify.com/2018/01/testing-of-microservices) — hình tổ ong thay cho kim tự tháp.
- [Just Say No to More End-to-End Tests – Google](https://testing.googleblog.com/2015/04/just-say-no-to-more-end-to-end-tests.html) — vòng phản hồi tốt cần gì.
- [Flaky Tests at Google and How We Mitigate Them](https://testing.googleblog.com/2016/05/flaky-tests-at-google-and-how-we.html) — số liệu và cái giá của chạy lại.
- [Where do our flaky tests come from? – Google](https://testing.googleblog.com/2017/04/where-do-our-flaky-tests-come-from.html) — test càng lớn càng flaky.
- [The Practical Test Pyramid](https://martinfowler.com/articles/practical-test-pyramid.html) — ví dụ cho từng tầng.
- [Contract Test – martinfowler.com](https://martinfowler.com/bliki/ContractTest.html) — kiểm tra hàng giả bằng hàng thật.
- [Aspire: Testing overview](https://aspire.dev/testing/overview/) — làm được gì và không làm được gì.
- [Testing with FakeTimeProvider](https://learn.microsoft.com/en-us/dotnet/core/extensions/timeprovider-testing) — tua đồng hồ trong test.
- [xUnit: Running tests in parallel](https://xunit.net/docs/running-tests-in-parallel) — test nào chạy cùng lúc.
- [QA in Production](https://martinfowler.com/articles/qa-in-production.html) — phần mà không test nào thấy.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| Test treo, không đỏ | Có thứ đang chờ đồng hồ giả (Polly, timer) | Thời gian kỹ thuật dùng `TimeProvider.System` |
| `WaitTimeoutException` | Điều kiện không bao giờ đúng | Đọc phần `The last answer was` trước khi tăng giới hạn |
| `sorry, too many clients already` | Mỗi test một database, mỗi database một pool | `MaxPoolSize=10`, `max_connections=300` |
| `Docker is either not running or misconfigured` | Docker đang tắt | Mở Rancher Desktop |
| Fake không tắt được, test xong mà process còn | Handler giả chờ vô hạn | Chờ với `http.RequestAborted` |
| Tua đồng hồ mà không có gì xảy ra | Timer được tạo sau khi tua, hoặc dùng đồng hồ thật | Tạo timer trong field, truyền `clock` vào |
| Log đầy lỗi kết nối lúc AppHost khởi động | Health check hỏi trước khi container sẵn sàng | Bình thường; lọc bớt log trong test |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
