# Lab 00 — Vì sao (không) microservices: "CEO muốn chuyển sang microservices vì công ty X cũng làm"

> Module 0 – Nền tảng & phân rã · ~2 giờ · Ôn trước: BeginDDD Lab 27 (Modular Monolith) · Jira: `TECH-214`

## 🎫 Ticket

**SF-4001** · Người yêu cầu: **Tuấn (Tech Lead)** · Ưu tiên: **High**

> CEO đi hội thảo về và muốn "chuyển sang microservices trong quý này". Trước khi trả lời, tôi cần **số liệu của chính
> mình**: tách ra thì chậm đi bao nhiêu, tốn thêm bao nhiêu RAM, một service chết thì sao, và được lợi gì.
> Kết quả là một ADR nửa trang: tách hay không, điều kiện nào thì xem lại.

**Nhiệm vụ:** chạy cùng một use case checkout theo hai kiến trúc, đo, rồi viết ADR-001 của bạn.

## 🔍 Vì sao vấn đề này xảy ra

Microservices bán một thứ duy nhất: **độc lập** (từng team deploy, scale, chọn công nghệ mà không chờ team khác). Giá phải trả
là **mọi lời gọi hàm giữa hai module trở thành lời gọi qua mạng**.

| | Monolith | Modular monolith | Microservices | **Distributed monolith** |
|---|---|---|---|---|
| Đơn vị deploy | 1 | 1 | nhiều, **độc lập** | nhiều, nhưng **phải deploy cùng nhau** |
| Ranh giới module | mờ | rõ, có test canh | rõ, mạng ép buộc | mờ |
| Dữ liệu | chung | mỗi module một schema | mỗi service một database | **chung một database** |
| Giao dịch xuyên module | 1 transaction | thường 1 transaction | saga, bù trừ | lẫn lộn |
| Lỗi mới xuất hiện | — | — | mạng, timeout, lệch version | tất cả lỗi của microservices |
| Lợi ích độc lập | không | một phần (code) | **có** | **không** |

Cột cuối là kết cục tệ nhất: trả đủ giá, không nhận được gì.

**Tám ngộ nhận về mạng** (fallacies of distributed computing) là danh sách những điều code trong một process được phép tin còn
code phân tán thì không: mạng luôn chạy; độ trễ bằng 0; băng thông vô hạn; mạng an toàn; topology không đổi; chỉ có một người
quản trị; truyền tải miễn phí; mạng đồng nhất. Lab này cho bạn thấy ba điều đầu bảng bằng số.

**Độ sẵn sàng nhân với nhau.** Checkout cần cả 4 service cùng sống:

```text
1 service  99,9%            → chết  43 phút/tháng
4 service  0,999⁴ = 99,6%   → chết 173 phút/tháng   (giả sử lỗi độc lập)
```

**Conway's Law:** cấu trúc hệ thống đi theo cấu trúc giao tiếp của tổ chức. Một team 5 người vận hành 12 service thì vẫn là một
team, chỉ có thêm 11 pipeline.

```mermaid
flowchart LR
  subgraph M[Monolith: 1 process]
    C1[Checkout] --> A1[Catalog] & B1[Inventory] & P1[Payment]
  end
  subgraph S[Microservices: 4 process]
    C2[Checkout :5100] -- HTTP --> A2[Catalog :5101]
    C2 -- HTTP --> B2[Inventory :5102]
    C2 -- HTTP --> P2[Payment :5103]
  end
```

## 🛠️ Giải quyết

Code nghiệp vụ (`Checkout`) **giống hệt nhau** ở hai kiến trúc. Khác biệt nằm gọn trong
[`Program.cs`](solution/src/ShopFlow.Host/Program.cs): ba module là object trong process, hoặc là ba `HttpClient`. Nhờ vậy số đo
nói về kiến trúc, không phải về cách viết code. Dữ liệu cố ý để trong RAM để không đo nhầm tốc độ database.

| TODO | Việc | File |
|---|---|---|
| 1 | Client HTTP cho Inventory: phân biệt "hết hàng" (409) với "không gọi được" (exception) | `HttpClients.cs` |
| 2 | Trả hàng khi thanh toán bị từ chối **và** khi Payment không gọi được | `Checkout.cs` |
| 3 | Độ sẵn sàng của chuỗi nối tiếp | `AvailabilityMath.cs` |
| 4 | Ba service đọc dữ liệu **của mình** thay vì bảng của Catalog | `Landscape.cs` |

```powershell
cd labs/00-why-microservices/start
```

```powershell
dotnet test
```

**TODO 2 là điểm quan trọng nhất.** Trong monolith, một transaction tự hoàn tác. Khi tách ra, không ai hoàn tác giúp bạn:

```csharp
catch
{
    // Not the caller's token: a customer who closes the browser must not leave the stock locked.
    await inventory.ReleaseAsync(request.Sku, request.Quantity, CancellationToken.None);
    throw;
}
```

Bản thân lệnh hoàn tác cũng là lời gọi mạng nên **cũng hỏng được**. Test
`When_the_undo_fails_too_stock_is_lost_without_an_order` ghi lại đúng tình huống đó: hàng bị giữ, không có đơn nào. Lab này không
sửa, vì cách sửa thật sự là outbox (Lab 11) và workflow bền (Lab 15).

### 📏 Số đo

Chạy từ thư mục `solution/` (script tự bật host, dùng k6 trong Docker nếu máy chưa cài k6, và tự tắt những gì nó bật):

```powershell
powershell -ExecutionPolicy Bypass -File load/run.ps1 -Architecture monolith -Duration 15s
```

```powershell
powershell -ExecutionPolicy Bypass -File load/run.ps1 -Architecture services -Duration 15s
```

Đo ngày 2026-12-23, Ryzen 9 8940HX, 500 request/giây trong 15 giây, một lần chạy mỗi kiểu:

| | Monolith | 4 service | Thay đổi |
|---|---|---|---|
| p50 | 0,62 ms | 1,01 ms | +0,39 ms |
| p95 | 0,88 ms | 1,42 ms | +0,54 ms |
| p99 | 1,02 ms | 1,67 ms | +0,65 ms |
| RAM (working set) | 71 MB | 269 MB | ×3,8 |
| Lỗi | 0% | 0% | |

Đọc số cho đúng: đây là **trường hợp đẹp nhất** cho microservices, vì mọi thứ nằm trên một máy, không TLS, không qua load balancer.
Ba lời gọi thêm khoảng 0,4 ms. Trên mạng thật, mỗi lời gọi tốn thêm một vòng đi về giữa hai máy. Kết luận đáng nhớ:
**độ trễ hiếm khi là lý do để từ chối microservices; cách hỏng mới là lý do** (xem phần dưới).

## ⚖️ So sánh phương án

| Câu hỏi | Nghiêng về modular monolith | Nghiêng về microservices |
|---|---|---|
| Số team | 1–3 team, ngồi gần nhau | nhiều team chờ nhau để deploy |
| Ranh giới nghiệp vụ | còn đổi hằng tháng | ổn định, đã có module rõ |
| Tải | các phần tăng cùng nhau | một phần cần scale gấp nhiều lần phần còn lại |
| Yêu cầu cách ly | như nhau | một phần cần bảo mật / uptime / tuân thủ riêng |
| Vận hành | chưa có pipeline tự động, chưa có tracing | đã có deploy tự động, giám sát, on-call |

**Khi nào không cần microservices:** khi lý do là "code rối" (tách ra thì rối qua mạng), "để scale" mà chưa đo nút thắt, hoặc khi chưa
deploy tự động được **một** ứng dụng. Modular monolith cho phần lớn lợi ích về cấu trúc, và là bước đệm tốt nếu sau này phải tách.

ADR mẫu: [`solution/docs/ADR-001-modular-monolith-first.md`](solution/docs/ADR-001-modular-monolith-first.md).

## 💥 Break & Fix

### 1. Bốn service, một database

```powershell
dotnet run --project src/ShopFlow.SharedDb
```

Team Catalog đổi tên cột `price` và chỉ deploy Catalog. Kết quả thật:

```text
== After Catalog (and only Catalog) deployed: 3 of 4 services broken
   OK   Catalog    ok (20000000)
   DOWN Checkout   SQLite Error 1: 'no such column: price'.
   DOWN Inventory  SQLite Error 1: 'no such column: price'.
   DOWN Reporting  SQLite Error 1: 'no such column: price'.
```

Bốn process, bốn pipeline, nhưng không ai độc lập: **schema dùng chung là một contract không ai ký**. **Fix:** mỗi service giữ dữ
liệu của mình; phần cần từ Catalog đi qua contract (ở đây là bản sao giá).

```powershell
dotnet run --project src/ShopFlow.SharedDb -- --own
```

```text
== After Catalog (and only Catalog) deployed: 0 of 4 services broken
```

### 2. Tắt một service

```powershell
powershell -ExecutionPolicy Bypass -File load/run.ps1 -Architecture services -Down Payment -Rate 50 -Duration 10s
```

| 50 request/giây, Payment không chạy | Đo được |
|---|---|
| Lỗi | 100% (503) |
| Thời gian chờ để **nhận lỗi** | p50 = 4,05 giây |
| Request k6 phải bỏ vì hết user ảo rảnh | 79 |

Bất ngờ nằm ở 4 giây: "chết" không có nghĩa là "báo lỗi ngay". Trên máy Windows này, kết nối tới một cổng không ai nghe mất khoảng
2 giây mới bị từ chối (đo riêng: 2.026 ms), và `localhost` có hai địa chỉ (`::1`, `127.0.0.1`) nên thành khoảng 4 giây. Trong 4 giây
đó mỗi khách giữ một request đang mở. Trên hệ điều hành khác con số sẽ khác; bài học thì không: **phải tự đặt timeout** (Lab 07).

## 🔭 Quan sát

- `load/run.ps1` in RAM từng process: phần lớn 60–77 MB mỗi service là runtime .NET, trả lại từ đầu cho mỗi service.
- k6: `dropped_iterations` khác 0 nghĩa là hệ thống không theo kịp tốc độ khách đến, dù độ trễ trung bình có thể vẫn đẹp.
- Endpoint `/checkout` có nhánh 503 mà monolith không bao giờ đi vào. Mỗi nhánh như vậy là code, test và tài liệu phải thêm.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/` xanh cả 12 test (ban đầu đỏ 8).
- [ ] Tự chạy hai lần đo và điền bảng số của máy bạn.
- [ ] Giải thích được vì sao distributed monolith tệ hơn cả hai phương án còn lại.
- [ ] Tính được độ sẵn sàng của 6 service 99,95% nối tiếp (đáp án: khoảng 99,70%).
- [ ] Viết ADR-001 của riêng bạn trước khi mở bản mẫu.
- [ ] [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

## 🎤 Góc phỏng vấn

<details><summary>1. Khi nào bạn khuyên không dùng microservices?</summary>

Khi team nhỏ, nghiệp vụ còn thay đổi mạnh (ranh giới chưa ổn định), hoặc chưa có deploy tự động và giám sát. Lúc đó chi phí phân tán
đến ngay còn lợi ích độc lập chưa có ai dùng. Tôi đề xuất modular monolith: ranh giới rõ, có test kiến trúc, mỗi module một schema,
để khi thật sự cần thì tách từng phần.
</details>

<details><summary>2. Dấu hiệu của distributed monolith?</summary>

Phải deploy nhiều service cùng lúc; nhiều service đọc chung một database; một tính năng nhỏ mở PR ở 4 repo; không chạy test được một
service nếu thiếu các service khác; thư viện dùng chung chứa domain model và phải nâng cấp đồng loạt; một service chết thì cả hệ chết.
</details>

<details><summary>3. Microservices có giúp hệ thống nhanh hơn không?</summary>

Bản thân việc tách thì không: thêm serialize và vòng mạng. Nó giúp **scale riêng** phần nóng. Lab đo p50 tăng từ 0,62 lên 1,01 ms với
ba lời gọi trên cùng máy. Nếu chỉ cần chịu tải, thường nhân bản monolith sau load balancer là đủ và rẻ hơn.
</details>

<details><summary>4. Bốn service, mỗi cái uptime 99,9%. Cả luồng bao nhiêu?</summary>

Nếu cần cả bốn và lỗi độc lập: 0,999⁴ ≈ 99,6%, tức khoảng 173 phút/tháng thay vì 43. Cải thiện bằng cách giảm số lời gọi đồng bộ
(chuyển sang event), chạy nhiều replica, có fallback cho phần không bắt buộc. Thêm retry không sửa được một service đang chết hẳn.
</details>

<details><summary>5. Payment lỗi sau khi đã giữ hàng: bạn xử lý thế nào?</summary>

Không còn transaction chung nên phải bù trừ: gọi trả hàng. Dùng token riêng chứ không dùng token của request. Nhưng lệnh bù trừ cũng có
thể hỏng, nên cần ghi ý định vào nơi bền (outbox / saga / workflow) để làm lại, và cho reservation có hạn để tự hết hiệu lực.
</details>

**STAR mẫu:** *S* — ban lãnh đạo muốn chuyển toàn bộ sang microservices trong một quý. *T* — đưa ra quyết định dựa trên số liệu. *A* —
dựng cùng luồng checkout theo hai kiến trúc, đo độ trễ, RAM và hành vi khi một service chết; chứng minh database dùng chung làm 3/4
service hỏng khi đổi một cột; viết ADR chọn modular monolith, kèm điều kiện cụ thể để xem lại. *R* — công ty giữ một đơn vị deploy, đầu
tư vào pipeline và ranh giới module trước; việc tách sau đó chỉ làm cho phần có lý do rõ ràng.

## 📚 Đọc thêm

- ⭐ [Microservices](https://martinfowler.com/articles/microservices.html) — Lewis & Fowler: 9 đặc điểm chung, và những cái giá đi kèm.
- ⭐ [MonolithFirst](https://martinfowler.com/bliki/MonolithFirst.html) — vì sao nên bắt đầu bằng monolith, và ý kiến ngược lại.
- [MicroservicePremium](https://martinfowler.com/bliki/MicroservicePremium.html) — "phụ phí" của microservices và khi nào đáng trả.
- [MicroservicePrerequisites](https://martinfowler.com/bliki/MicroservicePrerequisites.html) — ba năng lực phải có trước khi bắt đầu.

## 🧯 Lỗi thường gặp

| Lỗi / hiểu lầm | Nguyên nhân | Cách sửa |
|---|---|---|
| `NotImplementedException: TODO Lab 00` | Chưa làm TODO | Xem bảng ở 🛠️ |
| Hết hàng mà API trả 503 | Gọi `EnsureSuccessStatusCode` trước khi xét 409 | Xét câu trả lời nghiệp vụ trước, lỗi sau |
| Hàng bị giữ sau khi khách đóng trình duyệt | Dùng token của request cho lệnh trả hàng | `CancellationToken.None` (hoặc token riêng có timeout) |
| k6 báo `connection refused` | Docker chưa chạy, hoặc host chưa bật | Mở Rancher/Docker Desktop, chạy bằng `load/run.ps1` |
| `address already in use` ở 5100–5103 | Host lần trước còn chạy | Tắt process cũ rồi chạy lại |
| "Tách ra thì code sẽ sạch hơn" | Nhầm ranh giới module với ranh giới process | Sửa ranh giới trong monolith trước (Lab 01) |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi học xong và đọc 📚: [QUIZ.md](QUIZ.md). Đạt khi ≥ 25/30.
