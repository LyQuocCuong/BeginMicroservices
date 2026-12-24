# Lab 03 — Nền tảng local với Aspire: "Người mới mất 2 ngày mới chạy được hệ thống"

> Module 0 – Nền tảng & phân rã · ~2 giờ · Yêu cầu: Lab 00–02, Docker đang chạy; nên ôn BeginDDD Lab 35 · Jira: `TECH-217`

## 🎫 Ticket

**SF-4031** · Người yêu cầu: **Tuấn (Tech Lead)** · Ưu tiên: **High**

> Bạn mới vào team mất **2 ngày** mới đặt được đơn hàng đầu tiên trên máy mình: 5 repo, 12 container, README sai cổng, thiếu
> một biến môi trường mà "ai cũng biết". Khoa (SRE) thì than mỗi service log một kiểu, health check một kiểu: `/healthz`, `/ping`,
> `/health`. Tuần trước Inventory chết vài phút, orchestrator restart luôn cả Catalog và Ordering.

**Acceptance Criteria**

- [ ] Một lệnh chạy cả hệ thống: PostgreSQL, Catalog, Inventory, Ordering. Không cấu hình tay.
- [ ] Mọi service trả lời `/health/live` và `/health/ready` với cùng một ý nghĩa, và ghi cùng một dạng log cho mỗi request.
- [ ] Inventory chết thì **chỉ** Inventory bị restart. Ordering vẫn sống, đơn mới nhận `503` rõ ràng.
- [ ] Ordering gọi hàng xóm bằng **tên**, không bằng địa chỉ.
- [ ] `dotnet new shopflow-service` sinh ra một service build được và đạt chuẩn ngay.

## 🔍 Vì sao có vấn đề này?

Với monolith, "chạy hệ thống" là bấm F5. Tách thành service thì kiến thức về cách ghép chúng lại (cổng nào, database nào, ai gọi ai) rơi
ra khỏi code, nằm trong README, trong đầu người cũ, trong file `.env` gửi qua chat. Không có gì kiểm tra những thứ đó, nên chúng sai dần.

Chuyện thứ hai là **chuẩn chung**. Mỗi team tự viết health check, và ai cũng viết hợp lý theo cách của mình. `start/` có đủ ba phương ngữ:

| Service | Endpoint | Trả lời thật ra có nghĩa là |
|---|---|---|
| Catalog | `/healthz` | "OK" luôn luôn, kể cả khi database đã mất |
| Inventory | `/ping` | Process còn chạy, không nói gì về database |
| Ordering | `/health` | "Catalog **và** Inventory cũng khoẻ" |

Orchestrator (Kubernetes ở Lab 25) không đọc được ý định của bạn. Nó chỉ thấy mã trạng thái rồi **hành động**: restart, hoặc ngừng gửi
traffic. Vì vậy một health check trả lời sai câu hỏi còn nguy hiểm hơn không có health check.

## 🛠️ Giải quyết vấn đề

```
        dotnet run --project src/ShopFlow.AppHost        (dashboard: logs, traces, metrics)
                              │ khởi động + tiêm cấu hình
     ┌────────────────────────┼───────────────────────────┐
     ▼                        ▼                           ▼
  catalog ◄── http://catalog ─ ordering ─ http://inventory ──► inventory
     │                        │                           │
     ▼                        ▼                           ▼
  db catalog              db ordering                db inventory      (một server PostgreSQL, ba database)

  Cả ba dùng ShopFlow.ServiceDefaults: telemetry · service discovery · log request · /health/live · /health/ready
```

### Bước 1: hai câu hỏi sức khoẻ khác nhau (TODO 1)

| | `/health/live` | `/health/ready` |
|---|---|---|
| Câu hỏi | Process này có hỏng tới mức phải **restart** không? | Ngay lúc này tôi có **làm việc được** không? |
| Trả lời sai thì | Bị giết và chạy lại | Bị rút khỏi load balancer, vẫn sống |
| Kiểm gì | Không kiểm gì. Trả lời được đã là câu trả lời | Thứ service **sở hữu**: database của nó |
| Không kiểm gì | Database, hàng xóm | Hàng xóm |

```csharp
app.MapHealthChecks("/health/live",  new() { Predicate = _ => false });                          // không chạy check nào
app.MapHealthChecks("/health/ready", new() { Predicate = check => check.Tags.Contains("ready") });
```

Phép thử nhanh cho mỗi check: *"restart tôi có sửa được chuyện này không?"* Database chết thì restart service không giúp gì, còn làm hệ thống
khó hồi phục hơn, vì mọi instance cùng khởi động và cùng mở kết nối vào một database vừa sống lại.

Vì sao readiness cũng không hỏi hàng xóm? Ordering vẫn **xem được đơn cũ** khi Inventory chết. Báo "not ready" sẽ tắt luôn phần đang chạy tốt.
Lỗi của hàng xóm xử lý ở từng request: `503`, timeout ngắn, và ở Lab 07 là circuit breaker.

### Bước 2: một dòng log cho mỗi request (TODO 2)

Mặc định ASP.NET Core ghi khoảng năm dòng cho một request. Chuẩn ShopFlow là **một** dòng có cấu trúc với `Method`, `Path`, `StatusCode`,
`Duration`, giống nhau ở mọi service, nên một câu truy vấn log dùng được cho tất cả. Request tới `/health/*` không được ghi, vì probe gọi
vài giây một lần và sẽ che hết những dòng cần đọc.

Log đi ra **stdout** và OTLP, không ghi file. Đó là yếu tố XI của 12-factor: ứng dụng không cần biết log của nó được lưu ở đâu.

### Bước 3: ba service về cùng một chuẩn (TODO 3)

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();                       // telemetry, health, log, service discovery
builder.AddServiceDatabase(ProductStore.Schema);    // tuỳ chọn: không phải service nào cũng có database

var app = builder.Build();
app.UseServiceDefaults();
```

Database chưa sẵn sàng thì service **vẫn khởi động**, báo "not ready" và tự thử lại mỗi giây. Nếu nó tự thoát, orchestrator sẽ restart nó
trong vòng lặp dù bản thân nó không có lỗi.

#### Nên chia sẻ code gì giữa các service?

| Nên | Không nên |
|---|---|
| Telemetry, health check, log, service discovery | Entity, `Order`, `Product`, quy tắc nghiệp vụ |
| Template sinh code (chép một lần, sau đó là của bạn) | "Common.dll" chứa mọi thứ tiện tay |
| Contract có version (Lab 05) | DbContext hay repository dùng chung (Lab 02) |

`InventoryClient` và `CatalogClient` nằm **trong** Ordering và chỉ khai báo field Ordering cần (`ProductReply(decimal Price)`). Chép 3 dòng này
rẻ hơn một package `Catalog.Models` buộc hai team nâng version cùng nhau.

Thư viện chung thành **gánh nặng** khi: đổi nó phải deploy mọi service cùng lúc, nó kéo theo phiên bản thư viện khác mà team không muốn, hoặc
nó bắt đầu biết về nghiệp vụ. Lab dùng project reference vì mọi thứ ở một repo. Với nhiều repo, hãy phát hành NuGet package có version và để mỗi
team tự nâng.

### Bước 4: gọi bằng tên (TODO 4)

```csharp
builder.Services.AddHttpClient<CatalogClient>(http => http.BaseAddress = new("http://catalog"));
```

`http://catalog` không phải DNS thật. Handler service discovery tra cấu hình `services:catalog:http:0`, tức biến môi trường
`services__catalog__http__0`, rồi thay địa chỉ trước khi gửi. AppHost đặt biến này. Trên Kubernetes, tên service là DNS thật và **code không
đổi**. Đây là yếu tố III của 12-factor: thứ gì khác nhau giữa các môi trường thì nằm ở môi trường, không nằm trong code.

### Bước 5: cả hệ thống là code (TODO 5)

```csharp
var postgres = builder.AddPostgres("postgres").WithImageTag("17-alpine");

var catalog = AddService("catalog", "ShopFlow.Catalog");
var inventory = AddService("inventory", "ShopFlow.Inventory");
AddService("ordering", "ShopFlow.Ordering").WithReference(catalog).WithReference(inventory);
```

- `WithReference(database)` tiêm `ConnectionStrings__database`; `WithReference(catalog)` tiêm địa chỉ của Catalog.
- `WaitFor(database)` chỉ dùng cho database của chính service. Ordering **không** `WaitFor` hàng xóm: ở production không ai khởi động service theo
  thứ tự đẹp, nên lỗi phụ thuộc thứ tự phải lộ ra ngay trên máy bạn.
- Một server PostgreSQL cho nhẹ máy, nhưng mỗi service một **database** và chỉ được đưa connection string của mình. Để đơn giản, cả ba dùng chung user
  `postgres`. Ở production mỗi service cần một tài khoản riêng chỉ vào được database của mình (Lab 28).

### Bước 6: service thứ tư trong vài phút

Template nằm ở [`shared/templates/shopflow-service`](../../shared/templates/shopflow-service). Chạy từ thư mục gốc của solution (ví dụ `system/`):

```powershell
dotnet new install ../shared/templates/shopflow-service
```

```powershell
dotnet new shopflow-service -n ShopFlow.Shipping -o src/Services/ShopFlow.Shipping --port 5134
```

Còn ba việc tay, template có nhắc: thêm vào solution, thêm một dòng `AddService("shipping", "ShopFlow.Shipping")` trong AppHost, và khai báo service
trong `ServiceHosts.cs` để bộ test chuẩn chạy cho nó. Gỡ template: `dotnet new uninstall <đường dẫn đầy đủ tới thư mục template>`.

### 📏 Số đo

Đo ngày 24/12/2026 trên máy dev (Windows 11, 32 luồng CPU, PostgreSQL 17 trong Docker/Rancher Desktop), đã build sẵn, image đã có trên máy, trong lúc
các tiến trình build khác cũng đang chạy. "Chạy được" nghĩa là **đặt được một đơn đi qua cả ba service**.

| | Dựng tay | AppHost |
|---|---|---|
| Lệnh phải gõ | 7 (1 `docker run`, 3 `createdb`, 3 service) | **1** |
| Địa chỉ và connection string phải tự điền | 5 (3 connection string, 2 địa chỉ hàng xóm) | **0** |
| Giờ máy tới đơn đầu tiên | **3,4–4,1 s** (4 lần, đã viết thành script) | 10,8–17,8 s (6 lần) |
| Log, trace, metrics | 3 cửa sổ terminal | Một dashboard |

Đọc kỹ dòng thứ ba: **AppHost chậm hơn** một script viết sẵn, vì nó còn dựng dashboard và bộ điều phối. Cái nó tiết kiệm không phải giờ máy mà là 7
lệnh và 5 giá trị mà người mới có thể gõ sai, và chúng được test mỗi lần CI chạy. Con số "2 ngày" trong ticket là bối cảnh, không phải số đo.

Sinh service mới từ template mất **0,4 s**; bộ test chuẩn tăng từ 14 lên 18 test và xanh ngay (đo khi chưa có test service discovery).

## ⚖️ So sánh phương án

| | Aspire AppHost | Docker Compose | Chạy thẳng trên Kubernetes local |
|---|---|---|---|
| Mô tả hệ thống bằng | C#/TypeScript, có kiểu, refactor được | YAML | Manifest/Helm |
| Sửa code rồi chạy lại | Chạy project trực tiếp, F5 debug được | Build lại image, hoặc mount code | Build, push/load image, rollout |
| Nối dây | `WithReference` tự tiêm | Tự viết biến môi trường | Service DNS + ConfigMap/Secret |
| Quan sát | Dashboard OpenTelemetry có sẵn | Tự thêm | Tự cài |
| Test cả hệ | `Aspire.Hosting.Testing` | Script hoặc Testcontainers | Cluster tạm trong CI |
| Giống production | Vừa phải | Vừa phải | **Cao nhất** |
| Hợp khi | Team chủ yếu .NET, vòng lặp code–chạy nhanh | Nhiều ngôn ngữ, chỉ cần hạ tầng phụ trợ | Kiểm tra manifest, probe, network policy |

Lab chọn Aspire cho vòng lặp hằng ngày, và sẽ dùng Kubernetes từ Module 5 cho những gì chỉ Kubernetes mới kiểm được. Lý do đầy đủ ở
[ADR-004](solution/docs/ADR-004-local-platform.md).

**Khi nào không cần:** một service với một database thì `docker run postgres` và F5 là đủ; thêm AppHost chỉ thêm một project phải nâng version. ServiceDefaults
cũng vậy: dưới 2–3 service, hãy viết thẳng trong `Program.cs`, đợi tới khi thật sự lặp lại rồi mới tách. Template chỉ đáng công khi bạn tạo service mới
thường xuyên.

## 💥 Break & Fix: "kiểm cho kỹ" giết cả hệ thống

**Phá:** một dev cẩn thận cho liveness của Catalog hỏi Inventory, và liveness của Ordering hỏi Catalog. Nghe hợp lý: "tôi chỉ khoẻ khi thứ tôi cần cũng khoẻ".
Rồi Inventory chết. `LivenessCascadeTests` dựng đúng tình huống đó bằng service thật chạy trong bộ nhớ và đếm số service có liveness hỏng.

| Inventory chết | Service bị restart |
|---|---|
| Liveness hỏi hàng xóm | **3 / 3**: inventory, catalog, ordering |
| Liveness chỉ nói về process của mình | **1 / 3**: inventory |

Chuỗi này lan **bắc cầu**: Ordering không hề hỏi Inventory, nó chỉ hỏi Catalog. Ở hệ thống thật còn tệ hơn con số, vì restart hàng loạt làm mất cache, dồn
kết nối vào database, và nếu hai service hỏi vòng nhau thì có thể không service nào xanh trở lại trước.

**Sửa:** liveness không chạy check nào, readiness chỉ kiểm database của mình, và có test chuẩn cho **mọi** service để không ai lặng lẽ thêm lại.

Chạy thật với database (24/12/2026, 3 lần cho cùng kết quả), Ordering trả lời:

| | `/health/live` | `/health/ready` |
|---|---|---|
| Bình thường | 200 | 200 |
| Dừng container PostgreSQL | **200** | **503** |
| Bật lại PostgreSQL | 200 | 200, không cần restart service |

> **Còn một lỗ hổng, cố ý để lại.** Nếu lệnh giữ hàng bị **timeout**, Ordering không biết Inventory đã giữ hay chưa: có thể hàng đã bị trừ mà không có đơn. "Timeout"
> nghĩa là "không biết", không phải "không". Lab 07 xử lý phần gọi lại an toàn, Lab 11 (outbox) và Lab 15 (saga) xử lý phần bù trừ.

## 🔭 Quan sát

```powershell
dotnet run --project labs/03-local-platform-aspire/solution/src/ShopFlow.AppHost
```

Mở link dashboard in ra ở console (cổng `5135`, có token đăng nhập).

1. **Resources:** ba service, `postgres` và ba database. Bấm vào `ordering` và xem biến môi trường: `ConnectionStrings__database`,
   `services__catalog__http__0`. Đó là toàn bộ "phép màu".
2. Đặt một đơn:

   ```powershell
   Invoke-RestMethod http://localhost:5133/orders -Method Post -ContentType 'application/json' -Body '{"sku":"CASE","quantity":2}'
   ```

3. **Traces:** tìm `POST /orders` và đếm span: gọi Catalog, gọi Inventory, các câu SQL. Lab 20 đi sâu phần này.
4. **Stop** `inventory` trong dashboard rồi đặt đơn lại: nhận `503`, trong khi `http://localhost:5133/health/live` và `/health/ready` vẫn `200`.

`Ctrl+C` để dừng, Aspire tự xoá container.

## ✅ Kiểm chứng

Làm bài ở `start/`: build được, **14/15** test nhanh đỏ và test toàn hệ thống đỏ. Làm TODO 1 → 5 theo thứ tự.

| TODO | File | Test chuyển xanh |
|---|---|---|
| 1, 2, 3 | `ServiceDefaults.cs`, ba `Program.cs` | `ServiceStandardTests`, `LivenessCascadeTests` |
| 4 | `Ordering/Program.cs` | `ServiceDiscoveryTests` |
| 5 | `AppHost.cs` | `WholeSystemTests` (cần Docker) |

TODO 1 và 2 chưa làm test nào xanh cho tới khi các service dùng chuẩn ở TODO 3.

```powershell
dotnet run --project labs/03-local-platform-aspire/start/tests/ShopFlow.Platform.Tests
```

```powershell
dotnet run --project labs/03-local-platform-aspire/start/tests/ShopFlow.AppHost.Tests
```

| Bộ test ở `solution/` | Số test | Thời gian đo được |
|---|---|---|
| `ShopFlow.Platform.Tests` (không cần Docker) | 15 xanh | ~1 s |
| `ShopFlow.AppHost.Tests` (container + 3 process thật) | 1 xanh | ~45 s |

Đo lại số khởi động và kiểm tra template:

```powershell
powershell -ExecutionPolicy Bypass -File labs/03-local-platform-aspire/solution/measure.ps1
```

```powershell
powershell -ExecutionPolicy Bypass -File shared/templates/test-template.ps1
```

Tự kiểm bằng mắt: vì sao chỉ có **một** test toàn hệ thống? Vì nó chậm gấp hàng chục lần và chỉ chứng minh được một thứ mà test khác không thấy: dây nối giữa các phần.

## 🎤 Góc phỏng vấn

<details><summary><b>1. Liveness và readiness khác gì nhau?</b></summary>

Liveness hỏi "có cần restart không", readiness hỏi "có nên gửi traffic không". Liveness hỏng thì process bị giết; readiness hỏng thì instance bị rút khỏi load balancer
nhưng vẫn sống. Vì vậy liveness chỉ nói về bản thân process, còn readiness kiểm những thứ service sở hữu và cần để làm việc.
</details>

<details><summary><b>2. Có nên kiểm database trong liveness không?</b></summary>

Không. Restart service không sửa được database, và khi database chớp nhoáng mất kết nối thì mọi instance của mọi service dùng nó bị restart cùng lúc. Kiểm ở readiness. Lưu ý thêm:
nếu mọi instance cùng "not ready" thì cũng không còn ai nhận traffic, nên check phải nhanh và chỉ gồm phụ thuộc thật sự bắt buộc.
</details>

<details><summary><b>3. Nên chia sẻ code gì giữa các microservice?</b></summary>

Chia sẻ phần kỹ thuật cắt ngang ít đổi: telemetry, health, log, discovery. Không chia sẻ domain model hay data access, vì khi đó đổi nghiệp vụ của một team sẽ buộc team khác deploy theo.
Lặp lại một DTO ba dòng rẻ hơn một package dùng chung. Nếu là nhiều repo thì phát hành package có version, để mỗi team tự chọn lúc nâng.
</details>

<details><summary><b>4. Service discovery hoạt động thế nào?</b></summary>

Code gọi theo tên, nền tảng đổi tên thành địa chỉ. Với Aspire là cấu hình `services__<tên>__http__0` do AppHost tiêm và một `HttpMessageHandler` tra cứu. Trên Kubernetes là DNS của
Service, địa chỉ ổn định đứng trước nhiều pod. Các hệ khác dùng registry như Consul. Lợi ích là code không đổi giữa các môi trường.
</details>

<details><summary><b>5. Aspire có thay Kubernetes hay Docker Compose không?</b></summary>

Không thay Kubernetes: Aspire là lớp mô tả, chạy và quan sát hệ thống lúc phát triển, có thể sinh ra artifact để deploy, nhưng không phải runtime production. Nó thay được phần lớn việc
của Compose trên máy dev, nhất là với team .NET cần F5 debug. Compose vẫn hợp lý khi chỉ cần dựng hạ tầng phụ trợ hoặc team không dùng .NET.
</details>

<details><summary><b>6. Kể ba yếu tố 12-factor bạn áp dụng thật.</b></summary>

Config ở biến môi trường (connection string, địa chỉ hàng xóm); log ra stdout để nền tảng thu gom; process stateless và disposable, khởi động nhanh, chịu được việc bị giết bất kỳ lúc nào.
Thêm dev/prod parity: test chạy với PostgreSQL thật cùng major version, không thay bằng SQLite.
</details>

**STAR mẫu** *(tình huống của lab; khi đi phỏng vấn hãy thay bằng trải nghiệm và con số của chính bạn)*

- **S:** Hệ thống ba service, mỗi service một kiểu health check. Một service chết kéo theo hai service khác bị restart; người mới phải gõ 7 lệnh và tự điền 5 cấu hình.
- **T:** Chuẩn hoá để lỗi không lan, và để cả hệ thống chạy bằng một lệnh.
- **A:** Tách liveness khỏi readiness, gom phần kỹ thuật vào một thư viện nhỏ không chứa nghiệp vụ, viết bộ test chuẩn chạy cho mọi service, mô tả hệ thống bằng AppHost, làm template cho service mới.
- **R:** Số service bị restart khi một service chết giảm từ 3 xuống 1; 7 lệnh còn 1. Tôi cũng đo và nói rõ cái giá: khởi động chậm hơn script viết tay, 10,8–17,8 s so với 3,4–4,1 s.

## 📚 Đọc thêm

- ⭐ [What is Aspire?](https://aspire.dev/get-started/what-is-aspire/): Aspire là gì, không phải là gì.
- ⭐ [Health checks in ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/health-checks): `Predicate`, tag, "Separate readiness and liveness probes".
- [The Twelve-Factor App](https://12factor.net/): đọc kỹ [Config](https://12factor.net/config), [Processes](https://12factor.net/processes),
  [Disposability](https://12factor.net/disposability), [Dev/prod parity](https://12factor.net/dev-prod-parity), [Logs](https://12factor.net/logs).

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `ConnectionStrings:database is not configured` | Chạy service trực tiếp, không qua AppHost | Chạy AppHost, hoặc đặt biến `ConnectionStrings__database` |
| Resource `postgres` không lên | Docker/Rancher Desktop chưa chạy | Mở Rancher Desktop, đợi `docker info` thành công |
| `No such host is known (catalog)` | Thiếu `AddServiceDefaults()` hoặc AppHost thiếu `WithReference(catalog)` | Thêm phần còn thiếu, xem biến môi trường trong dashboard |
| Cảnh báo `ASPIRE012`, `AddProject` obsolete | Code mẫu cũ dùng `Aspire.AppHost.Sdk` | Aspire 17: `Microsoft.NET.Sdk` + `Aspire.Hosting.Dotnet`, `AddDotnetProject` |
| `NU1903` YamlDotNet 18.1.0 | Package bắc cầu của Aspire 17.0.2 có lỗ hổng đã công bố | Ghim 18.1.2 trong `Directory.Packages.props` và tham chiếu từ AppHost; bỏ khi Aspire nâng |
| Còn container `postgres-xxxxxxxx` sau khi chạy | AppHost bị kill, không phải `Ctrl+C` | Xem `docker ps`, xoá đúng container đó |
| Đo khởi động ra 0,1 s | Service cũ còn chiếm cổng và trả lời thay | `measure.ps1` từ chối chạy khi cổng `5133` bận; tắt service cũ |

## 🧠 Quiz

[QUIZ.md](QUIZ.md): 30 câu, đạt từ **25/30**.
