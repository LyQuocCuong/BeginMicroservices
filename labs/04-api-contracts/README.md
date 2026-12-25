# Lab 04 — API contract và idempotency: "Mobile bản cũ crash sau khi backend đổi field"

> Module 1 – Giao tiếp · ~3 giờ · Yêu cầu: Lab 02, Docker; nên ôn BeginDDD Lab 19 · Jira: [TECH-218](https://henryit.atlassian.net/browse/TECH-218)

## 🎫 Ticket

**SF-4041** · Người yêu cầu: **Linh (PO)** và **Tuấn (Tech Lead)** · Ưu tiên: **High**

> **Linh:** thứ Sáu backend đổi `total` từ số sang `{amount, currency}` để chuẩn bị bán ở Thái Lan. App bản cũ mở lịch sử đơn là crash,
> mà bản cũ vẫn còn **30% người dùng**. Cùng tuần, CSKH nhận khiếu nại: mạng chậm, khách bấm "Đặt hàng" hai lần, **bị hai đơn**.
> **Tuấn:** cần hai thứ: thay đổi làm hỏng client cũ phải bị chặn **trước khi merge**, và bấm bao nhiêu lần cũng chỉ một đơn.

**Nhiệm vụ:** cho v1 và v2 chạy song song, thêm một bước CI bắt breaking change, và làm cho việc đặt hàng **idempotent** (gọi lại
nhiều lần, kết quả như gọi một lần).

## 🔍 Vì sao vấn đề này xảy ra

**Chuyện 1: contract.** Bạn deploy server lúc nào cũng được, nhưng không ép được điện thoại của khách cập nhật app. Mọi thứ response
đã trả ra đều có thể đang được ai đó đọc. Tên field, kiểu dữ liệu, format lỗi, danh sách giá trị của enum đều là **contract**.

| Thay đổi | Client cũ | Gọi là |
|---|---|---|
| Thêm field vào response, thêm tham số không bắt buộc, thêm endpoint | Vẫn chạy (nếu bỏ qua field lạ) | **Additive** |
| Đổi kiểu, đổi tên, xoá field | Crash hoặc hiển thị sai | **Breaking** |
| Thêm header bắt buộc, siết luật kiểm tra | Bị 400 | **Breaking** |
| Thêm giá trị enum trong response | Có thể rơi vào nhánh "không thể xảy ra" | **Breaking** nếu enum không khai báo là mở |

**Chuyện 2: đơn đôi.** Client gửi `POST`, hết giờ chờ mà chưa thấy trả lời. Nó không biết đơn đã tạo hay chưa. Không gửi lại thì có
thể mất đơn, gửi lại thì có thể thành hai đơn. Server không tự phân biệt được "gửi lại" với "muốn mua thêm một cái nữa".

Cách giải: client tạo một mã cho **ý định mua hàng**, gửi trong header `Idempotency-Key`, và gửi lại **đúng mã đó** khi thử lại.

```mermaid
sequenceDiagram
  participant A as Lần bấm 1
  participant DB as PostgreSQL
  participant B as Lần bấm 2 (cùng key)
  A->>DB: BEGIN, INSERT key → 1 dòng: tôi là người đầu tiên
  B->>DB: BEGIN, INSERT key → chờ vì key đang bị giữ
  A->>DB: INSERT order, lưu response, COMMIT
  DB-->>B: 0 dòng: key đã có chủ
  B->>DB: SELECT response đã lưu
  Note over A,B: cả hai nhận 201 với cùng một mã đơn
```

## 🛠️ Giải quyết

Bật PostgreSQL của lab (cổng 20400), đứng ở thư mục lab:

```powershell
docker compose up -d --wait
```

Vào `start/`, chạy test (test tự bật container riêng). Lúc đầu 26/43 test đỏ:

```powershell
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `Contracts.cs` | Trả lại cho v1 đúng hình dạng đã công bố |
| 2 | `contracts/.oasdiff.yaml` | Gate phải làm CI đỏ, không chỉ in ra |
| 3 | `Program.cs` | Thông báo ngày deprecated và ngày sunset của v1 |
| 4 | `Orders.cs` | Phân trang bằng cursor |
| 5 | `IdempotencyKey.cs` | Kiểm tra key và tính fingerprint |
| 6 | `Idempotency.cs`, `Schema.cs` | Key, đơn, response trong một transaction; unique constraint |
| 7 | `Idempotency.cs` | Không chờ mãi: quá hạn thì trả 409 |

### 1. Hai version, hai DTO

v1 và v2 đọc cùng một dòng trong database nhưng có **record riêng**. Đổi cột trong database thì chỉ sửa chỗ map. v1 giữ nguyên cả
những thứ xấu: danh sách là array trần (không có chỗ thêm `nextCursor`), lỗi là `{"error": "…"}` thay vì ProblemDetails. App cũ đang đọc
chúng.

`Idempotency-Key` ở v2 là bắt buộc, còn ở v1 chỉ là **tuỳ chọn**: bắt buộc ở v1 lại là một breaking change nữa.

### 2. Gate trong CI

Contract đã công bố nằm trong `contracts/`. Mỗi lần build sinh lại OpenAPI vào `out/`, script so hai bên bằng
[oasdiff](https://github.com/oasdiff/oasdiff) (Apache-2.0, chạy trong container, không cần mạng):

```powershell
powershell -ExecutionPolicy Bypass -File .\check-contract.ps1; "exit code: $LASTEXITCODE"
```

Chạy ở `start/` lúc **chưa làm gì**: nó in `3 error` rồi vẫn kết luận OK với exit code 0. Test `The_code_keeps_the_published_contract`
cũng xanh dù app cũ đã crash. Đó là TODO 2: pipeline chỉ nhìn exit code.

Trong pipeline chỉ cần gọi script này sau bước build. Sau khi release, chạy thêm `-Publish` để contract mới thành mốc so sánh; script từ
chối nếu còn breaking change.

### 3. Lịch khai tử v1

Mỗi response của v1 mang theo:

```
Deprecation: @1796083200
Sunset: Wed, 30 Jun 2027 00:00:00 GMT
Link: <https://developers.shopflow.example/orders/v1-to-v2>; rel="deprecation"; …
```

`Deprecation` (RFC 9745) nói từ bao giờ không nên dùng nữa, `Sunset` (RFC 8594) nói bao giờ ngừng trả lời. Hai header có format ngày khác
nhau vì lý do lịch sử. Chúng chỉ **thông báo**, không tự tắt gì cả.
Bẫy: `Effective(2027, 6, 30)` lấy múi giờ của máy chạy. Trên máy UTC+7, header ra `Tue, 29 Jun 2027 17:00:00 GMT`.

### 4. Cursor thay cho số trang

`?page=2` nghĩa là "bỏ qua 20 dòng". Có đơn mới chen vào giữa hai lần tải thì mọi dòng tụt xuống một, và khách thấy một đơn hai lần. Cursor
nghĩa là "tiếp sau dòng này":

```sql
WHERE customer_id = $1 AND (created_at, id) < ($3, $4) ORDER BY created_at DESC, id DESC LIMIT $2
```

Phải so **cả hai** cột: hai đơn có thể trùng thời điểm, chỉ so `created_at` là mất đơn. Cursor gửi ra dạng chuỗi mờ (opaque) để sau này đổi
cách sắp xếp mà không cần version mới. API xin thừa một dòng để biết còn trang sau hay không, khỏi phải `COUNT(*)`.

### 5. Idempotency-Key: năm tình huống

| Tình huống | Trả lời | Vì sao |
|---|---|---|
| Lần đầu | Chạy bình thường, lưu response | |
| Gửi lại sau khi xong | Response cũ, thêm `Idempotent-Replayed: true` | Khách thấy đúng đơn của mình |
| Gửi lại khi lần đầu **còn đang chạy** | Chờ tối đa 2 giây, rồi **409** + `Retry-After` | Đa số trường hợp bấm hai lần được trả lời luôn |
| Cùng key, **khác body** | **422** | Đây là lỗi của client, không phải gửi lại |
| Lần đầu lỗi hoặc process chết | Chạy lại như lần đầu | Mọi thứ đã rollback |

Server nhận ra "khác body" nhờ **fingerprint**: SHA-256 của method, path và body. Key được lưu kèm mã khách, nên đoán được key của người
khác cũng không đọc được đơn của họ.

Quy tắc dễ nhớ: **key được giữ khi và chỉ khi kết quả của nó được giữ.** Đơn bị từ chối vì sai SKU thì khách sửa rồi gửi lại bằng key cũ.
Key được xoá sau 24 giờ. Gửi lại muộn hơn thế sẽ thành đơn mới, vì vậy thời hạn này phải ghi trong tài liệu API.

### 6. Tự tay thử

Đứng trong `start/` (khi đã xong TODO) hoặc `solution/`:

```powershell
dotnet run --project src/ShopFlow.Ordering.Api -- --urls http://localhost:5140
```

Ở cửa sổ khác, chạy khối này **hai lần** rồi so `id` (`X-Customer-Id` chỉ đóng vai access token cho gọn, Lab 16 làm thật):

```powershell
$h = @{ 'X-Customer-Id' = 'me'; 'Idempotency-Key' = 'my-first-order' }
Invoke-RestMethod http://localhost:5140/v2/orders -Method Post -Headers $h -ContentType application/json -Body '{"sku":"SKU-1","quantity":2}'
```

### 📏 Số đo

Đo ngày 25/12/2026: PostgreSQL 17 trong Docker (Rancher Desktop, giới hạn 512 MB), Windows 11, API bản Release. **3 lần chạy, ghi khoảng thấp
nhất – cao nhất.** Lúc đo máy còn chạy nhiều việc khác nên số dao động mạnh; hãy nhìn tỉ lệ giữa các cột, đừng nhìn từng mili-giây.

| | Kiểm tra rồi ghi | Một transaction |
|---|---|---|
| Khách bấm hai lần cùng lúc (500 cặp), bị hai đơn | **500/500** | **0/500** |
| Process chết sau `INSERT` đơn, gửi lại (3/3 lần) | **2 đơn** | **1 đơn** |
| p50 đặt hàng, không gửi key (16 request song song) | 4,8 – 7,0 ms | 5,6 – 7,8 ms |
| p50 đặt hàng, có key | 10,0 – 15,6 ms | 12,6 – 16,2 ms |

Cái giá của key là khoảng **6,5 – 8,4 ms** mỗi đơn trên máy này: thêm vài lượt gọi database, mà mỗi lượt đều phải qua lớp chuyển cổng của Docker.

| Danh sách 200.000 đơn, trang 100 dòng | Số trang (`OFFSET`) | Cursor |
|---|---|---|
| Trang 1 | 3,0 – 12,7 ms | 3,8 – 10,9 ms |
| Trang 200 | 7,1 – 10,6 ms | 3,7 – 4,0 ms |
| Trang 2.000 | **105,9 – 278,5 ms** | **2,2 – 9,7 ms** |

Trang đầu hai cách như nhau, khác biệt chỉ lộ ra khi đi sâu. Tự đo lại: `measure.ps1` không tham số, khoảng 2 phút.

## ⚖️ So sánh phương án

**Đặt version ở đâu?**

| Cách | Được | Cái giá |
|---|---|---|
| **URL** (`/v2/orders`), lab này | Nhìn là thấy: log, trình duyệt, cache, gateway | Cùng một đơn có hai URL |
| Header hoặc media type | URL không đổi | Khó thử tay; cache phải biết `Vary`; quên header là rơi vào version mặc định |
| Không version, chỉ thêm | Không phải nuôi hai bản | Không bao giờ dọn được sai lầm cũ; phải có gate thật chặt |

Nên làm cả hai: **mặc định chỉ thêm**, chỉ mở v2 khi thật sự không tránh được.

**Giữ idempotency bằng cách nào?**

| Cách | Hợp khi | Cái giá |
|---|---|---|
| **Một transaction + unique constraint** (lab này) | Mọi việc nằm trong một database | Request trùng giữ một connection trong lúc chờ |
| Commit key trước với hạn giữ (lease), làm sau | Handler gọi cổng thanh toán hoặc service khác | Có trạng thái dở dang; lease hết hạn quá sớm thì chạy hai lần |
| Mã đơn do client tạo, `PUT /orders/{id}` | Client tạo được UUID, thao tác là "tạo đúng cái này" | Không trả lại nguyên response cũ |
| Redis `SET NX` | Chặn bớt request trùng, mất vài cái không sao | Key và đơn không chung transaction |

**Bắt breaking change bằng gì?** Diff OpenAPI rẻ và nhanh nhưng chỉ thấy **hình dạng**. Đổi `total` từ đồng sang nghìn đồng thì nó im lặng.
Contract test với Pact (Lab 18) kiểm tra thứ client **thật sự dùng**.

**Khi nào không cần:** client và server cùng một repo, deploy cùng lúc (ví dụ web BFF) thì không cần version, cứ sửa cả hai. `GET`, `PUT`,
`DELETE` vốn đã idempotent nên không cần key. Thao tác lặp lại vô hại (đánh dấu đã đọc) cũng vậy.

Quyết định đầy đủ: [ADR-005](solution/docs/ADR-005-api-versions-and-idempotency.md).

## 💥 Break & Fix

### Break 1: "kiểm tra rồi ghi"

Bản này có sẵn trong code (`CheckThenWrite`), và ai cũng từng viết như vậy:

```csharp
if (await FindAsync(key) is { } seen) return seen;   // 1. chưa có
var response = await handler();                      // 2. tạo đơn
await SaveAsync(key, response);                      // 3. ghi key
```

Test gửi lần lượt đều xanh. Test `At_the_same_time_both_create_an_order` cho hai request cùng qua bước 1 rồi mới thả cả hai: luôn ra **hai
đơn**, không phụ thuộc may rủi. Còn ngoài đời thì bao nhiêu phần trăm? Script bật API, tạo 500 cặp bấm hai lần, đếm đơn, rồi tắt API:

```powershell
powershell -ExecutionPolicy Bypass -File .\measure.ps1 -Only tap
```

Đo 3 lần, bản "kiểm tra rồi ghi", số cặp bị hai đơn trên 500:

| Lần bấm thứ hai đến sau | Handler chỉ ghi database | Handler làm thêm 50 ms việc khác |
|---|---|---|
| 0 ms | **500** | **500** |
| khoảng 23 – 29 ms | 0 – 199 | **500** |
| khoảng 103 – 105 ms | 0 | 0 – 26 |

Khoảng hở dài đúng bằng thời gian xử lý. Trên máy dev nhanh thì lỗi gần như không thấy; lên production, database chậm một chút là nó hiện ra,
đúng lúc khách sốt ruột bấm lại. Bản một transaction: **0 đơn đôi** ở cả 6 ô, cả 3 lần chạy.

**Fix:** để database chọn người thắng. `INSERT … ON CONFLICT DO NOTHING` vừa kiểm tra vừa giành chỗ trong **một** bước, nhờ primary key
`(customer_id, key)`. Thêm `lock` trong C# không cứu được: có hai replica là có hai cái lock.

### Break 2: process chết giữa đường

Script giết process API ngay sau `INSERT` đơn hàng, bật lại, rồi gửi lại cùng key:

```powershell
powershell -ExecutionPolicy Bypass -File .\measure.ps1 -Only crash
```

"Kiểm tra rồi ghi": đơn còn đó nhưng key chưa kịp lưu, gửi lại thành **2 đơn**. "Một transaction": database trống trơn, gửi lại ra đúng
**1 đơn**. Unique constraint một mình **không** cứu được nếu key và đơn commit riêng. Phải chung transaction.

### Break 3: thêm `refunded` vào enum trạng thái

Thêm `Refunded` vào `OrderStatus` rồi chạy `check-contract.ps1`: 3 lỗi `response-property-enum-value-added` cho mỗi contract, exit code 1. App cũ được viết khi
chỉ có ba trạng thái. **Fix:** v1 map trạng thái mới về giá trị cũ gần nghĩa nhất; ở API mới, khai báo enum là mở ngay từ đầu.

## 🔭 Quan sát

Khi API đang chạy bằng `dotnet run`, xem metric (lần đầu sẽ tải công cụ `dotnet-counters` của Microsoft từ NuGet):

```powershell
dnx -y dotnet-counters monitor --name ShopFlow.Ordering.Api --counters ShopFlow.Ordering
```

- `shopflow.api.requests{api.version}`: **câu trả lời cho "tắt v1 được chưa?"**. Còn khác 0 là còn người dùng.
- `shopflow.idempotency.requests{outcome}`: `Replayed` tăng vọt nghĩa là client đang phải gửi lại nhiều, thường do server chậm. `KeyReused`
  khác 0 là có client dùng sai key. `StillRunning` tăng là handler lâu hơn 2 giây.
- Response phát lại không đi qua endpoint nên không có header `Deprecation`. Đếm người dùng v1 bằng metric, đừng đếm bằng header.
- Trên hệ thật, thêm tên và phiên bản app vào **log** (không đưa vào metric, vì quá nhiều giá trị khác nhau) để biết phải nhắc ai nâng cấp.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 43/43 xanh.
- [ ] `check-contract.ps1` trả exit code 0; đổi thử kiểu một field của v1 thì trả 1.
- [ ] `measure.ps1 -Only tap`: chế độ `OneTransaction` có 0 đơn đôi.
- [ ] Giải thích được vì sao `SELECT` rồi `INSERT` không đủ, dù có transaction.
- [ ] Giải thích được khi nào trả 409, khi nào trả 422.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (xoá container **và** dữ liệu của lab):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Thiết kế API thanh toán an toàn khi client retry?</summary>

Client tạo `Idempotency-Key` cho mỗi ý định thanh toán và gửi lại đúng key đó. Server giành key bằng unique constraint, so fingerprint, lưu
kết quả để trả lại. Vì có gọi cổng thanh toán nên không gói tất cả vào một transaction: lưu trạng thái từng bước, truyền một key cố định
sang cổng thanh toán, và có job đối soát các giao dịch dở dang.
</details>

<details><summary>2. Hai request cùng key đến cùng một mili-giây thì sao?</summary>

Kiểm tra rồi mới ghi thì cả hai đều thấy "chưa có". Phải gộp kiểm tra và giành chỗ vào một thao tác nguyên tử: `INSERT` trên unique
constraint. Người đến sau chờ, rồi nhận lại response của người đầu; chờ quá hạn thì 409.
</details>

<details><summary>3. Thay đổi nào là breaking? Thêm giá trị enum có breaking không?</summary>

Breaking là khi client làm đúng contract cũ có thể ngừng chạy: xoá, đổi tên, đổi kiểu, siết luật, thêm tham số bắt buộc. Thêm giá trị enum
trong response cũng tính, vì client có thể không có nhánh xử lý; trừ khi contract nói trước là danh sách sẽ còn dài ra.
</details>

<details><summary>4. Tắt một version cũ như thế nào?</summary>

Công bố ngày, gửi header `Deprecation` và `Sunset`, viết hướng dẫn chuyển đổi, đo lưu lượng theo version và tìm ra ai còn dùng. Gần tới ngày thì
tắt thử vài phút (brownout) để phát hiện người quên. Hết lưu lượng mới xoá, trả 410 một thời gian.
</details>

<details><summary>5. Có nên lưu cả response lỗi theo key không?</summary>

Tuỳ handler có để lại tác dụng phụ không. Ở đây lỗi là rollback hết, nên không lưu và cho chạy lại. Stripe API v1 lưu cả lỗi 500, vì lúc đó có
thể tiền đã trừ, chạy lại mới nguy hiểm.
</details>

**STAR mẫu:** *S* — backend đổi kiểu một field làm app cũ (30% người dùng) crash, và khách bấm hai lần bị hai đơn. *T* — chặn breaking change
trước khi merge, và bảo đảm mỗi lần mua chỉ có một đơn. *A* — khôi phục v1, mở v2 có lịch khai tử, thêm bước CI so OpenAPI; tái hiện lỗi đơn đôi
bằng một test chắc chắn, rồi đưa key, đơn và response vào một transaction với unique constraint. *R* — bấm hai lần cùng lúc: từ 500/500 cặp bị
đơn đôi xuống 0/500; process chết giữa đường cũng chỉ còn một đơn; đổi lại mỗi đơn chậm thêm dưới 9 ms. *(Khi kể trong phỏng vấn, hãy thay bằng số
liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [API design best practices](https://learn.microsoft.com/en-us/azure/architecture/best-practices/api-design) — đọc mục "Implement versioning"; bốn cách version và ảnh hưởng tới cache.
- ⭐ [The Idempotency-Key HTTP Header Field](https://datatracker.ietf.org/doc/draft-ietf-httpapi-idempotency-key-header/) — vẫn là **bản nháp** IETF (bản 09, 11/2026); khi nào 400, 409, 422.
- ⭐ [Idempotent requests – Stripe](https://docs.stripe.com/api/idempotent_requests) — một hệ thống thật chọn lưu gì, giữ bao lâu.
- [RFC 9745 – Deprecation header](https://www.rfc-editor.org/rfc/rfc9745.html) — ngắn, nói rõ quan hệ với `Sunset`.
- [RFC 9457 – Problem Details](https://www.rfc-editor.org/rfc/rfc9457.html) — đọc mục 3: `type` là khoá chính, `title` chỉ để người đọc.
- [We need tool support for keyset pagination](https://use-the-index-luke.com/no-offset) — vì sao `OFFSET` vừa chậm vừa sai.
- [API Versioning – Version Policies](https://dotnet.github.io/aspnet-api-versioning/aspnet-core/version-policies.html) — cách khai báo hai chính sách trong .NET.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `NotImplementedException: TODO Lab 04 (n)` | Chưa làm TODO | Theo bảng ở 🛠️ |
| `42P10: there is no unique or exclusion constraint matching the ON CONFLICT specification` | Bảng chưa có primary key; `CREATE TABLE IF NOT EXISTS` không sửa bảng cũ | Sửa `Schema.cs`, rồi `docker compose down -v` và `up` lại |
| Build lỗi ở `Microsoft.Extensions.ApiDescription.Server.targets`, có stack trace của Npgsql | Build khởi động app để lấy OpenAPI, và app đòi database | Chặn bằng `GetEntryAssembly() … "GetDocument.Insider"` như trong `Program.cs` |
| `Could not load file or assembly 'Microsoft.OpenApi, Version=2.13.0.0'` khi build | `Asp.Versioning.OpenApi` kéo bản `Microsoft.OpenApi` cũ hơn bản mà công cụ sinh tài liệu cần | Tham chiếu thẳng `Microsoft.AspNetCore.OpenApi` |
| `40P01: deadlock detected` khi bật thêm một instance lúc có tải | `CREATE INDEX IF NOT EXISTS` vẫn khoá bảng dù index đã có | Kiểm tra trước như `DatabaseSetup`; trên hệ thật chạy migration riêng |
| `port is already allocated` (20400) | Cổng đang bận | Đổi cổng trong `docker-compose.yml`, đặt biến `ConnectionStrings__Ordering` (API) và `LAB04_DB` (DoubleTap) |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
