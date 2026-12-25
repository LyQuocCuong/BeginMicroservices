# Lab 05 — gRPC nội bộ: "Trang giỏ hàng gọi Catalog 40 lần"

> Module 1 – Giao tiếp · ~2,5 giờ · Yêu cầu: Lab 04, .NET 10 (không cần Docker) · Jira: [TECH-219](https://henryit.atlassian.net/browse/TECH-219)

## 🎫 Ticket

**SF-4051** · Người yêu cầu: **Linh (PO)** và **Khoa (SRE)** · Ưu tiên: **High**

> **Linh:** khách có 40 món trong giỏ thì trang giỏ hàng quay mãi. Giỏ ba món thì bình thường.
> **Khoa:** mỗi lần mở giỏ là Catalog nhận 40 request nối đuôi nhau. Có người đề nghị "chuyển sang gRPC cho nhanh". Đo giúp tôi xem nhanh
> lên là nhờ gRPC hay nhờ cái khác. Hôm qua Inventory treo mà Cart và Catalog cũng treo theo, xử lý luôn chuyện đó.

**Nhiệm vụ:** lấy 40 giá trong một lượt gọi, chứng minh bằng số đo phần lợi đến từ đâu, và làm cho lời gọi nội bộ không treo, không dồn vào
một replica.

## 🔍 Vì sao vấn đề này xảy ra

Code của trang giỏ hàng trông rất bình thường:

```csharp
foreach (var sku in skus) prices.Add(await rest.GetFromJsonAsync<CartPrice>($"/prices/{sku}", ct));
```

Mỗi vòng lặp chờ một **round trip** (đi và về qua mạng). Đây là bài toán **N+1** quen thuộc của ORM, chỉ khác là mỗi lần hỏi phải đi qua mạng:

```mermaid
sequenceDiagram
  participant Cart
  participant Catalog
  Note over Cart,Catalog: từng cái một: 40 round trip
  loop 40 lần
    Cart->>Catalog: giá của SKU này?
    Catalog-->>Cart: 6.36
  end
  Note over Cart,Catalog: theo lô: 1 round trip
  Cart->>Catalog: giá của 40 SKU này?
  Catalog-->>Cart: 40 giá
```

**gRPC là gì?** Một cách gọi hàm qua mạng, gồm ba phần:

| Phần | Nghĩa |
|---|---|
| File `.proto` | Hợp đồng: service, method, message. Từ đó sinh ra code cho cả server lẫn client |
| Protobuf | Định dạng nhị phân. Trên dây chỉ có **số** của field, không có tên |
| HTTP/2 | Nhiều lời gọi chạy song song trên **một** kết nối TCP |

Không phần nào trong ba phần đó làm mất đi 39 round trip thừa. Giữ câu này lại, lát nữa kiểm bằng số.

## 🛠️ Giải quyết

Lát cắt của lab có ba phần: `Cart` (người gọi) → `Catalog` (giá, REST và gRPC) → `Inventory` (tồn kho, gRPC). Hợp đồng nằm ở
`src/ShopFlow.Contracts/Protos/`. Vào `start/`, chạy test. Lúc đầu **13/26 test đỏ**, mất khoảng nửa phút vì có test phải chờ hết giờ:

```powershell
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `Catalog/CatalogService.cs` | `GetPrices`: 40 SKU, một câu query, có giới hạn |
| 2 | `Cart/CartPrices.cs` | Gọi batch **có deadline** |
| 3 | `Inventory/InventoryService.cs` | `WatchStock`: stream tồn kho, dọn dẹp khi client rời đi |
| 4 | `Catalog/CatalogHost.cs`, `Inventory/InventoryService.cs` | Truyền deadline và lệnh huỷ sang chặng thứ hai |
| 5 | `Contracts/Protos/catalog.proto` | Cấm dùng lại field đã xoá |
| 6 | `Cart/BalancedChannel.cs` | Chia đều tải cho mọi replica |

### 1. Batch ở server

```protobuf
rpc GetPrices (GetPricesRequest) returns (GetPricesResponse);
```

Một API theo lô tốt có ba điểm:

- **Một câu query** cho cả lô (`WHERE sku = ANY(...)`). Nếu server lại lặp `Find(sku)` thì N+1 chỉ dời từ mạng xuống database.
- **Có giới hạn** (ở đây 200). Quá thì trả `INVALID_ARGUMENT`; client tự chia nhỏ.
- **Lỗi từng phần:** một SKU đã bị xoá không được làm hỏng cả giỏ. SKU lạ nằm trong `unknown_skus`, lời gọi vẫn thành công.

### 2. Gọi có deadline

**Deadline** là *thời điểm* (UTC) mà sau đó người gọi không chờ nữa. gRPC **không có deadline mặc định**: không đặt là chờ mãi. (`HttpClient` thì có
`Timeout` mặc định 100 giây.)

Giá trong `.proto` là `optional int64 price_cents`: Protobuf không có `decimal`, còn `double` không giữ chính xác được 0.1. Chữ `optional`
giúp phân biệt "Catalog không gửi giá" với "giá bằng 0", nên Cart không bao giờ bán 0 đồng vì nhầm.

### 3. Stream tồn kho

Trang sản phẩm muốn thấy tồn kho đổi ngay. Thay vì hỏi lại mỗi giây, **server streaming**: hỏi một lần, server gửi mức hiện tại, rồi gửi tiếp mỗi khi có
thay đổi.

- Stream này không tự kết thúc. Client huỷ thì `context.CancellationToken` báo cho server; server phải bỏ người xem ra khỏi danh sách.
- Người đọc chậm không được làm đầy bộ nhớ server. `StockWatch` chỉ nhớ **SKU nào đã đổi**, nên 10.000 thay đổi của một SKU gom lại thành một message mới nhất.

Xem tận mắt, mở ba cửa sổ PowerShell trong `solution/` (hoặc `start/` khi xong TODO 3):

```powershell
dotnet run --project src/ShopFlow.Inventory
```

```powershell
dotnet run --project src/ShopFlow.Bench -- watch
```

```powershell
Invoke-RestMethod -Method Put "http://127.0.0.1:5152/stock/SKU-000001?onHand=3"; Invoke-RestMethod http://127.0.0.1:5152/stats
```

Cửa sổ thứ hai hiện ngay số mới. Bấm Ctrl+C ở đó rồi gọi lại `/stats`: `watchers` về 0.

### 4. Truyền deadline sang chặng thứ hai

`GetOffers` cần giá và tồn kho, nên Catalog gọi tiếp Inventory. Khách chỉ chờ Cart 500 ms thì Inventory cũng không nên làm quá 500 ms đó. Có hai việc,
thiếu một là hỏng:

- **Phía gọi** (Catalog): client factory có `EnableCallContextPropagation()`. Mọi lời gọi con nhận deadline **và** cancellation token của lời gọi cha.
- **Phía bị gọi** (Inventory): đưa `context.CancellationToken` vào mọi chỗ chờ. Runtime chỉ *báo* là đã huỷ, không tự dừng được method.

### 5. Đổi `.proto` mà không vỡ ai

Ngày trước giá là `double price = 2`, nay là `price_cents = 4`. Cách đổi an toàn chính là expand / contract của Lab 02:

| Bước | Message | Client cũ | Client mới |
|---|---|---|---|
| Expand | gửi cả field 2 và 4 | đọc đúng | đọc đúng |
| Contract, khi không còn client cũ | chỉ còn field 4, `reserved 2` | đọc ra **0**, không có lỗi | đọc đúng |

`ContractTests` chứng minh từng dòng của bảng này, và cả chuyện **dùng lại số 2** cho field khác: giá 12.5 cũ đọc ra thành 0, hoặc thành
4.623.226.492.472.524.800, tuỳ kiểu. Cả hai đều **không báo lỗi**. Vì vậy số và tên của field đã xoá phải `reserved`; ai dùng lại thì `protoc` từ chối: `Field "stock" uses reserved number 2.`

| An toàn | Vỡ |
|---|---|
| Thêm field, thêm method, thêm service | Đổi số của field, đổi sang kiểu không tương thích |
| Xoá field **rồi reserved**, khi không ai còn đọc | Dùng lại số cũ |
| Đổi tên message | Đổi tên package, service, method (chúng là URL → `UNIMPLEMENTED`) |

Bắt buộc phải vỡ thì mở package mới `shopflow.catalog.v2` chạy song song với `v1`.

### 6. Chia tải ở phía client

Xem 💥 Break 2 trước, rồi làm TODO 6: **resolver** trả lời "có những replica nào", **balancer** `round_robin` trả lời "lời gọi này đi đâu".

### 📏 Số đo

Chạy lại trên máy bạn (khoảng 45 giây, dùng cổng trống bất kỳ):

```powershell
dotnet run --project src/ShopFlow.Bench -c Release -- compare
```

Đo ngày 25/12/2026 trên Windows 11 (32 luồng CPU), bản Release, **3 lần chạy, ghi khoảng thấp nhất – cao nhất**. Client và server chung một process, giá nằm trong RAM,
không TLS. Máy còn chạy việc khác (CPU 49–57%), nên process đo được đặt ưu tiên High. "Mạng 2 ms" là proxy giữ mỗi gói lại 1 ms cho mỗi chiều.

| 40 giá, một khách | p50, mạng 2 ms | p50, loopback | Giỏ/giây, loopback, 16 khách |
|---|---|---|---|
| REST từng cái | 89,6 – 91,8 ms | 3,99 – 5,48 ms | 1.921 – 2.506 |
| REST song song | 3,08 – 3,18 ms | 1,08 – 1,44 ms | 2.898 – 3.847 |
| **REST batch** | **2,33 – 2,57 ms** | 0,17 – 0,26 ms | 38.434 – 53.458 |
| gRPC từng cái | 93,9 – 97,2 ms | 7,27 – 8,07 ms | 960 – 1.530 |
| gRPC song song | 2,54 – 2,64 ms | 0,58 – 0,65 ms | 3.324 – 5.026 |
| **gRPC batch** | **2,33 – 2,45 ms** | 0,20 – 0,32 ms | 31.200 – 40.649 |

**Số byte đi trên dây cho một giỏ** (kể cả header HTTP; ba lần đo giống hệt nhau):

| | Gửi | Nhận | Tổng |
|---|---|---|---|
| REST từng cái | 2.320 | 8.432 | 10.752 |
| REST batch | 671 | 2.301 | **2.972** |
| gRPC từng cái | 10.960 | 2.309 | **13.269** |
| gRPC batch | 743 | 946 | **1.689** |

Riêng body của câu trả lời batch: JSON 2.141 byte, Protobuf 909 byte. Nén gzip thì còn 342 và 292: dữ liệu lặp lại nhiều, nên nén xong hai bên gần bằng nhau.

**Đọc kết quả, và trả lời Khoa:**

- **Batch là thứ làm trang nhanh lên:** 90 ms còn 2,3 ms, nhanh khoảng 36–39 lần, mà vẫn là REST.
- **Chỉ đổi sang gRPC thì không nhanh hơn**, thậm chí chậm hơn một chút. Vẫn 40 round trip.
- **Giữa hai cách batch, độ trễ ngang nhau.** gRPC không thắng ở đây; trên loopback REST batch còn nhỉnh hơn. Phần gRPC thật sự thêm là **ít hơn 43% số byte**.
- **gRPC từng cái tốn nhiều byte nhất.** Bắt gói 40 lời gọi: 9.562 trên 11.136 byte gửi đi là header, vì client .NET gửi lại nguyên header mỗi lần. Message càng nhỏ thì phần này càng lấn át.
- **Gọi song song** cho khách cảm giác gần bằng batch, nhưng Catalog vẫn làm 40 việc: cùng CPU đó chỉ phục vụ được số giỏ ít hơn 12–14 lần (REST).

Giới hạn của phép đo: giá nằm trong RAM. Với database thật, 40 query so với 1 query nhiều khả năng làm khoảng cách của batch còn lớn hơn, nhưng lab không đo. p99 của "gRPC song song" trên loopback là
20–21 ms ở cả ba lần chạy; lab chưa tìm ra nguyên nhân.

## ⚖️ So sánh phương án

| Cách | Hợp khi | Cái giá |
|---|---|---|
| **REST batch** | Đã có REST, chỉ cần hết N+1; trình duyệt và đối tác cũng gọi | Deadline, stream, sinh client phải tự lo |
| **gRPC batch** (lab này) | Gọi nội bộ, nhiều lượt, cần hợp đồng chặt, deadline, streaming | Thêm một giao thức phải vận hành; body nhị phân; phải lo cân bằng tải |
| REST hoặc gRPC gọi song song | Không sửa được server | Server vẫn chịu 40 request và 40 query |
| Message / event (Lab 08) | Không cần câu trả lời ngay | Dữ liệu trễ một chút; cần broker |
| Giữ bản sao giá ở Cart (Lab 08, 13) | Đọc rất nhiều, giá ít đổi | Phải chấp nhận giá cũ trong thời gian ngắn |

**Cân bằng tải cho gRPC:**

| Cách | Hợp khi | Cái giá |
|---|---|---|
| **Phía client**: resolver + `round_robin` | Ít loại client, muốn độ trễ thấp | Mỗi client phải biết danh sách replica và cấu hình đúng |
| Proxy L7 (Envoy, YARP) | Nhiều ngôn ngữ, muốn client đơn giản | Thêm một chặng mạng, thêm một thứ phải vận hành |
| Service mesh (Lab 31) | Đã có mesh | Chi phí của cả mesh |
| L4 (Service thường của Kubernetes) | HTTP/1.1 | **Không chia được** gRPC, xem Break 2 |

**Khi nào không cần gRPC:** chỉ có N+1 thì **một endpoint REST batch là đủ**, sửa trong một buổi chiều. API cho trình duyệt cũng nên giữ REST, vì trình duyệt không gọi thẳng
gRPC được. Vài service, một team, tải thấp thì thêm giao thức thứ hai là thêm việc mà không ai thấy lợi.

Quyết định đầy đủ: [ADR-006](solution/docs/ADR-006-grpc-for-internal-calls.md).

## 💥 Break & Fix

### Break 1: không đặt deadline

Inventory treo (vẫn sống, chỉ không trả lời). 300 giỏ hàng hỏi Catalog, Catalog hỏi Inventory. Đứng trong `solution/`:

```powershell
dotnet run --project src/ShopFlow.Bench -c Release -- hang
```

Trạng thái sau 2 giây, đo 3 lần ngày 25/12/2026, lần nào cũng vậy:

| | Giỏ còn chờ | Catalog đang bận | Inventory đang bận |
|---|---|---|---|
| Không deadline | **300** | **300** | **300** |
| Deadline 500 ms, chỉ ở chặng đầu | 0 | **300** | **300** |
| Deadline 500 ms, truyền tiếp | 0 | 0 | 0 |

Dòng giữa nguy hiểm nhất vì nhìn từ Cart thì đã ổn: khách nhận lỗi sau 500 ms. Nhưng phía sau, hai service vẫn giữ 300 lời gọi **cho những người đã
bỏ đi**. Khách bấm thử lại thì con số đó chỉ tăng. Mỗi lời gọi treo còn chiếm một **stream**; mỗi kết nối HTTP/2 của Kestrel mặc định chứa 100 stream,
nên ở đây Catalog phải mở 3–4 kết nối tới Inventory.

**Fix:** đặt deadline ở nơi bắt đầu, truyền tiếp (TODO 4), và đưa token vào mọi chỗ chờ. Deadline cứu tài nguyên, không cứu câu trả lời: khách
vẫn thấy lỗi. Retry, circuit breaker và fallback là chuyện của Lab 07.

### Break 2: ba replica, một replica làm hết

Khoa tăng Catalog lên 3 replica sau một load balancer **L4** (chia theo kết nối TCP, không hiểu HTTP):

```powershell
dotnet run --project src/ShopFlow.Bench -c Release -- balance
```

6.000 lời gọi, đo 3 lần ngày 25/12/2026, tỉ lệ mỗi replica nhận:

| | A | B | C | Kết nối tới A / B / C |
|---|---|---|---|---|
| gRPC qua L4, 30 lời gọi cùng lúc | **100%** | **0%** | **0%** | 1 / 0 / 0 |
| gRPC qua L4, 300 cùng lúc | 30 – 65% | 13 – 47% | 22 – 30% | 2 / 1–2 / 1 |
| REST (HTTP/1.1) qua L4, 30 cùng lúc | 32 – 34% | 33% | 33 – 34% | 10 / 10 / 10 |
| gRPC, `round_robin` ở client, 30 cùng lúc | 33,3 – 33,4% | 33,3% | 33,3% | mỗi replica 1 |

HTTP/1.1 mỗi kết nối chỉ chở một request một lúc, nên 30 khách mở 30 kết nối và L4 chia đều. gRPC dồn cả 30 vào **một** kết nối sống lâu. Load balancer chỉ
được chọn đúng một lần, lúc kết nối mở ra. Tăng thêm replica cũng không ai dùng tới.

Dòng thứ hai là cái bẫy: load test với 300 lời gọi cùng lúc vượt giới hạn 100 stream, client mở thêm kết nối, nên **replica nào cũng có việc và trông như đã
chia tải**. Tỉ lệ đó là may rủi, mỗi lần chạy một khác. Channel vừa tạo mà nhiều lời gọi ập tới cùng lúc cũng đôi khi mở hai kết nối (8 trên 300 lần thử).

**Fix:** `BalancedChannel` (TODO 6). Chỉ thêm resolver là chưa đủ, vì balancer mặc định là `pick_first`: vẫn một replica nhận hết. Trên Kubernetes dùng
`dns:///` với **headless service** (DNS trả về IP của từng pod) và đặt `refreshInterval` để thấy pod mới.

## 🔭 Quan sát

- `GET /stats` của mỗi service: `total`, `active` (lời gọi đang chạy), `watchers`. `active` tăng mà `total` gần như đứng yên nghĩa là có thứ đang treo.
- Trên hệ thật, gRPC cho .NET có sẵn event counter ở `Grpc.AspNetCore.Server` và `Grpc.Net.Client`: `current-calls`, `calls-failed`,
  `calls-deadline-exceeded`. Xem bằng công cụ `dotnet-counters`. Cảnh báo khi `calls-deadline-exceeded` tăng.
- So `total` **giữa các replica**, đừng chỉ xem tổng. Break 2 không hiện ra ở tổng số request, cũng không sinh lỗi nào.
- Lỗi gRPC vẫn là HTTP 200; mã thật nằm ở `grpc-status` trong trailer. Dashboard chỉ đếm HTTP 5xx sẽ xanh mãi.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 26/26 xanh.
- [ ] `compare`: chỉ ra được phần nào nhờ batch, phần nào nhờ gRPC.
- [ ] `hang`: dòng cuối toàn số 0.
- [ ] `balance`: dòng cuối chia đều ba phần.
- [ ] Giải thích được vì sao với 300 lời gọi cùng lúc thì cả ba replica đều có việc.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

## 🎤 Góc phỏng vấn

<details><summary>1. gRPC nhanh hơn REST bao nhiêu?</summary>

Không có một con số chung. Tôi đã đo: gọi từng cái một thì gRPC không nhanh hơn, còn tốn nhiều byte hơn vì header. Gọi theo lô thì cả hai cùng nhanh, gRPC gửi nhận ít hơn 43% số byte còn độ trễ ngang nhau.
Lý do tốt để chọn gRPC là hợp đồng chặt, deadline, streaming, sinh code; tốc độ chỉ là phần cộng thêm.
</details>

<details><summary>2. Vì sao load balancer L4 không chia đều gRPC?</summary>

L4 chia kết nối. gRPC dùng một kết nối HTTP/2 lâu dài cho mọi lời gọi, nên kết nối rơi vào replica nào thì replica đó nhận hết. Cần thứ chia được theo từng lời gọi: proxy L7,
service mesh, hoặc client tự cân bằng.
</details>

<details><summary>3. Trình duyệt gọi gRPC được không?</summary>

Không trực tiếp, vì trình duyệt không cho JavaScript điều khiển HTTP/2 ở mức gRPC cần. Có gRPC-Web, JSON transcoding, hoặc phổ biến nhất: BFF nói REST với trình duyệt và gRPC với bên trong (Lab 06).
</details>

<details><summary>4. Deadline khác timeout chỗ nào?</summary>

Timeout là khoảng thời gian cho một lời gọi. Deadline là một thời điểm cho cả chuỗi. Nếu ba tầng mỗi tầng timeout 5 giây thì tầng dưới vẫn làm việc khi khách đã bỏ đi; truyền một deadline thì cả ba cùng dừng.
</details>

<details><summary>5. Xoá một field trong .proto thế nào?</summary>

Thêm field mới, gửi cả hai, chờ mọi client chuyển sang, rồi xoá field cũ và `reserved` cả số lẫn tên. Xoá sớm thì client cũ đọc ra giá trị mặc định mà không có lỗi. Dùng lại số cũ thì dữ liệu sai âm thầm.
</details>

<details><summary>6. Thiết kế một API theo lô cần để ý gì?</summary>

Giới hạn kích thước, một câu query cho cả lô, lỗi từng phần, và không dựa vào thứ tự kết quả: trả kèm khoá để người gọi tự ghép.
</details>

**STAR mẫu:** *S* — trang giỏ hàng 40 món gọi Catalog 40 lần nối tiếp; có đề xuất chuyển hết sang gRPC. *T* — làm trang nhanh và chỉ ra đúng nguyên nhân trước khi đổi công nghệ. *A* — đo sáu
cách gọi trên cùng dữ liệu, thêm API theo lô, dùng gRPC cho phần nội bộ cần deadline và streaming, truyền deadline qua chặng thứ hai, cân bằng tải ở client. *R* — với mạng 2 ms, từ khoảng 90 ms còn
2,4 ms, trong đó gần như toàn bộ nhờ batch; Inventory treo không còn giữ lời gọi của service khác; ba replica nhận đều 33%. *(Khi kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [Performance best practices with gRPC](https://learn.microsoft.com/en-us/aspnet/core/grpc/performance) — dùng lại channel, giới hạn stream, cân bằng tải, khi nào thay unary bằng stream.
- ⭐ [Deadlines and cancellation](https://learn.microsoft.com/en-us/aspnet/core/grpc/deadlines-cancellation) — hành vi ở hai phía và cách truyền tiếp.
- ⭐ [Client-side load balancing](https://learn.microsoft.com/en-us/aspnet/core/grpc/loadbalancing) — resolver, balancer, DNS trên Kubernetes.
- [Versioning gRPC services](https://learn.microsoft.com/en-us/aspnet/core/grpc/versioning) — thay đổi nào vỡ ở mức giao thức, mức .NET, mức hành vi.
- [Protobuf language guide](https://protobuf.dev/programming-guides/proto3/) — đọc "Assigning Field Numbers", "Updating A Message Type" và "Unknown Fields".
- [Use gRPC in browser apps](https://learn.microsoft.com/en-us/aspnet/core/grpc/browser) — trang ngắn, đủ cho câu phỏng vấn số 3.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `NotImplementedException: TODO Lab 05 (n)`, hoặc `RpcException` mã `Unknown` | Chưa làm TODO; lỗi ở server tới client thành `Unknown` | Theo bảng ở 🛠️ |
| `HTTP/2 error code 'HTTP_1_1_REQUIRED'` | Gọi gRPC vào cổng REST. Không có TLS thì một cổng không nói được cả HTTP/1.1 lẫn HTTP/2 | Dùng cổng gRPC (5151, 5153), hoặc bật TLS |
| `curl` vào cổng gRPC trả 400 | Chiều ngược lại: HTTP/1.1 vào cổng chỉ nhận HTTP/2 | Dùng cổng REST (5150, 5152) |
| Lời gọi đầu tiên mất khoảng 2 giây | Địa chỉ là `localhost`: Windows thử IPv6 trước, mà service chỉ nghe `127.0.0.1` | Dùng `127.0.0.1` |
| `Unable to determine the TLS configuration of the channel` | Địa chỉ `static:///` hoặc `dns:///` không nói `http` hay `https` | Đặt `Credentials` cho channel |
| `Unable to propagate server context values to the call` | Client có propagation nhưng được gọi ngoài một gRPC call, ví dụ từ endpoint REST | `EnableCallContextPropagation(o => o.SuppressContextNotFoundErrors = true)` và tự truyền deadline |
| Test TODO 4 vẫn đỏ dù đã bật propagation | Inventory vẫn chờ bằng `CancellationToken.None` | Làm cả 4a và 4b |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
