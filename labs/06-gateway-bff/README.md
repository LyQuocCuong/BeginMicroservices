# Lab 06 — API Gateway & BFF: "Frontend phải biết địa chỉ của 7 service"

> Module 1 – Giao tiếp · ~2,5 giờ · Yêu cầu: Lab 00–03, Docker; nên ôn AzureEntra Lab 15 · Jira: [TECH-220](https://henryit.atlassian.net/browse/TECH-220)

## 🎫 Ticket

**SF-4061** · Người yêu cầu: **Linh (PO)** và **Khoa (SRE)** · Ưu tiên: **High**

> **Linh:** tuần trước đổi tên một service là trang web trắng. Sao trình duyệt lại phải biết địa chỉ của 7 service?
> **Khoa:** đối tác **acme** đang gửi 500 request/giây vào API đơn hàng, khách mua hàng thật thì chờ. Hợp đồng của họ là 100 request/giây.
> Tôi sẽ chạy 3 gateway để không có điểm chết duy nhất.

**Nhiệm vụ:** một cửa vào chung bằng YARP, một BFF ghép trang chi tiết đơn (service phụ hỏng thì vẫn có trang), và giới hạn theo từng
client, đúng cả khi có 3 gateway.

## 🔍 Vì sao vấn đề này xảy ra

Trình duyệt gọi thẳng từng service thì mọi chi tiết nội bộ trở thành hợp đồng công khai: địa chỉ, tên, cách chia service.

| Vấn đề | Hậu quả |
|---|---|
| Web giữ địa chỉ từng service | Đổi tên hay tách service là phải phát hành lại web |
| Một trang gọi 3 service qua Internet | Ba lượt đi về, và web phải tự xử lý từng kiểu lỗi |
| Service nào cũng tự kiểm key, tự giới hạn | Làm ba lần, sai ba kiểu |
| Không ai giới hạn đối tác | Đối tác chiếm hết connection tới database, khách xếp hàng phía sau |

Hai lớp, hai nhiệm vụ khác nhau. **API gateway** lo việc kỹ thuật chung cho mọi client: định tuyến, nhận diện, giới hạn (gánh hộ như vậy gọi
là *offloading*). **BFF** (Backend for Frontend) là backend của **một** loại client, ở đây là web: ghép dữ liệu theo trang, do team web sở hữu.

```mermaid
flowchart LR
  B[Trình duyệt] --> LB[Load balancer]
  P[Đối tác acme] --> LB
  LB --> G1[Gateway 1] & G2[Gateway 2] & G3[Gateway 3]
  G1 & G2 & G3 -. đếm chung .-> R[(Redis)]
  G2 -- /web --> F[Web BFF]
  G2 -- /api/orders --> O[Ordering]
  G2 -- /api/products --> C[Catalog]
  F --> O & C & S[Shipping]
```

## 🛠️ Giải quyết

Đứng trong `start/`, chạy test. Test tự bật Redis bằng Testcontainers. Lúc đầu 20/26 đỏ (vài warning "unread parameter" sẽ hết khi làm xong):

```powershell
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `ShopFlow.Gateway/appsettings.json` | Thêm route cho BFF và Catalog |
| 2 | `ShopFlow.Gateway/Clients.cs` | Nhận diện client từ API key, ghi đè header định danh |
| 3 | `ShopFlow.Gateway/ClientRateLimiting.cs` | Giới hạn theo client trong RAM, 429 kèm `Retry-After` |
| 4 | `ShopFlow.Web.Bff/OrderPageComposer.cs` | Trả một phần khi service phụ hỏng hoặc chậm |
| 5 | `ShopFlow.Services/OrderingApi.cs` | Chuyển luật miễn phí ship từ gateway về Ordering |
| 6 | `RedisCounter.cs`, `RedisFixedWindowLimiter.cs` | Bộ đếm chung bằng Lua |
| 7 | hai file trên | Redis hỏng thì làm gì |

`ShopFlow.Services` gộp Ordering, Catalog, Shipping vào một project cho gọn; khi chạy chúng là ba process riêng.

### 1. Định tuyến: đổi địa chỉ chỉ sửa một chỗ

YARP là thư viện reverse proxy chạy trên ASP.NET Core. Hai khái niệm: **route** (đường dẫn nào) trỏ tới **cluster** (service nào, ở địa chỉ nào).
Route có sẵn `orders` là mẫu: `Match.Path`, `RateLimiterPolicy`, và `Transforms` để bỏ tiền tố `/api` trước khi chuyển đi.

Mỗi route phủ **cả một service**. Khi team Catalog thêm endpoint, gateway không phải sửa. Service nào không có route thì bên ngoài không
gọi được (thử `/api/shipments/1`: 404).

### 2. Nhận diện client: một lần, ở cửa

Middleware đổi `X-Api-Key` thành `Client(Id, PermitLimit)`. Không có key thì tính theo IP. Key lạ thì 401.

YARP copy mọi header của người gọi sang service. Vì vậy gateway phải **xoá** `X-Client-Id` mà người gọi tự đặt rồi ghi giá trị của mình.
Quên bước này thì ai cũng tự xưng là đối tác khác được. Key cũng dừng ở đây, không đi tiếp vào log của các service.

Header này chỉ đáng tin khi service **không** nhận request từ đường nào khác ngoài gateway. Token thật cho từng người dùng là việc của Lab 16.

### 3. Giới hạn theo client, đếm trong RAM

Middleware rate limiting của ASP.NET Core làm phần lớn việc; route chỉ gọi tên policy. Ba điều cần chọn:

- **Chia theo client** (partition key = `Client.Id`). Một bộ đếm chung cho tất cả thì acme khoá luôn khách mua hàng.
- **429, không phải 503.** Mặc định của middleware là 503, nghĩa là "chúng tôi hỏng", và client sẽ báo nhầm sự cố.
- **`Retry-After`** để client biết khi nào quay lại. `QueueLimit = 0`: cho xếp hàng ở gateway chỉ là dời hàng chờ từ service sang gateway.

### 4. Trang chi tiết đơn: thiếu thì nói rõ là thiếu

| Phần | Loại | Khi hỏng |
|---|---|---|
| Đơn hàng (Ordering) | Bắt buộc | 503, không có trang |
| Tên, ảnh sản phẩm (Catalog) | Phụ | Còn SKU, số lượng, giá |
| Vận chuyển (Shipping) | Phụ | Trống, kèm lý do |

Mỗi phần phụ có **hạn chờ riêng 300 ms**. Shipping chỉ cần mã đơn nên gọi song song với Ordering. Kết quả khi Shipping chậm:

```json
{ "id": 1, "total": 550000, "lines": [ … ], "shipment": null,
  "missing": [ { "section": "shipment", "reason": "timeout" } ], "isComplete": false }
```

- `shipment: null` mà **không** có trong `missing` nghĩa là "chưa giao cho hãng vận chuyển" (Shipping trả 404). Có trong `missing` nghĩa là "không
  hỏi được". Gộp hai trường hợp làm một là nói sai với khách.
- Trang thiếu có `Cache-Control: no-store`, nếu không lỗ hổng còn nằm trong cache sau khi Shipping đã sống lại.
- Khách đóng tab cũng huỷ request, nhưng đó không phải lỗi của service nên không ghi vào `missing`.

### 5. Luật nghiệp vụ về đúng nhà

`FreeShippingRule.cs` trong gateway sửa JSON của Ordering: đơn từ 500.000 đ thì `shippingFee = 0`. Chuyển luật sang `ShippingFee.For` ở Ordering, xoá
file và dòng `UseMiddleware<FreeShippingRule>()`. Vì sao: xem Break 2.

### 6. Bộ đếm chung ở Redis

Redis chạy một script Lua trọn vẹn, không lệnh nào khác chen vào giữa. Script tăng bộ đếm (`INCR`), hỏi thời gian còn lại (`PTTL`), key chưa có hạn thì đặt (`PEXPIRE`), rồi trả về cả hai con số.

Gửi `INCR` và `PEXPIRE` thành hai lệnh rời thì gateway có thể chết ở giữa. Key đó không bao giờ hết hạn, và client bị chặn **mãi mãi**. Hỏi
"key có hạn chưa" thay vì "có phải lần đếm đầu tiên" còn sửa luôn được key hỏng có sẵn.

`RedisFixedWindowLimiter` kế thừa `RateLimiter`, nên route, policy, 429 giữ nguyên. Middleware hỏi **đồng bộ** trước; ta trả lời "chưa được" để nó
gọi bản async, tránh khoá thread khi chờ Redis.

### 7. Redis hỏng thì sao

Cho qua hết (*fail open*): acme lại tràn vào, đúng lúc hệ thống đang yếu. Từ chối hết (*fail closed*): bộ đếm hỏng mà đóng cửa hàng. Cách thứ
ba: **đếm tại chỗ, giới hạn chia cho số replica**, gần đúng mà shop vẫn bán. Lab chọn cách này.

Trường hợp khó chịu nhất không phải Redis chết mà là **treo**: kết nối còn đó nhưng không ai trả lời. Vì vậy:

- Hạn chờ riêng **100 ms**, thay cho 5 giây mặc định của StackExchange.Redis.
- Lỗi 3 lần liên tiếp thì **nghỉ gọi Redis 1 giây**, sau đó chỉ một request đi thử.

Với endpoint chống dò mật khẩu thì ngược lại: Redis hỏng nên **từ chối**.

### 8. Chạy cả hệ thống

Đứng ở thư mục lab: bật Redis của lab (cổng 20600), rồi vào `solution/` (hoặc `start/` khi đã xong TODO). Script bật 3 service, BFF, 3 gateway; Ctrl+C
là tắt hết:

```powershell
docker compose up -d --wait
cd solution
powershell -ExecutionPolicy Bypass -File .\run.ps1
```

Ở cửa sổ thứ hai: mở trang, làm Shipping chậm 5 giây, mở lại trang (vẫn 200, `missing` có `shipment`), rồi trả Shipping về bình thường.

```powershell
curl.exe -i -H "X-Api-Key: demo-key-storefront" http://localhost:5160/web/orders/1
curl.exe -X POST -d "" http://localhost:5166/chaos/slow
curl.exe -i -H "X-Api-Key: demo-key-storefront" http://localhost:5160/web/orders/1
curl.exe -X POST -d "" http://localhost:5166/chaos/ok
```

### 📏 Số đo

Đo ngày 25/12/2026: Windows 11, bản Release, 3 gateway, Redis 8.8.6 trong Docker (Rancher Desktop). Database của Ordering là **giả lập**: 8 kết
nối, mỗi truy vấn khoảng 32 ms, tức chừng 250 truy vấn/giây. Lặp lại bằng `run.ps1 -Scenario noisy | partial | cost`.

**Khách mở trang đơn (50/giây) trong 10 giây acme gửi 500/giây** (2 lần chạy, ghi khoảng; trang không trả được là 503 sau 2 giây chờ; p50, p99 tính trên trang trả được):

| Giới hạn cho acme | Trang trả được / 500 | p50 | p99 |
|---|---|---|---|
| (acme im lặng) | 500 | 32 ms | 33 – 34 ms |
| Không giới hạn (`-Store Off`) | **88 – 89** | 1.017 – 1.029 ms | 1.993 – 1.994 ms |
| Đếm trong RAM, 3 gateway | 315 – 321 | 1.156 – 1.218 ms | 1.985 – 1.999 ms |
| Đếm chung ở Redis | **500** | 33 ms | 249 ms |
| Redis, ô 200 ms (`-WindowMs 200`) | **500** | 33 ms | **79 – 80 ms** |

**Trang đơn khi service phụ hỏng** (20/giây trong 5 giây, một lần chạy; "ghép ngây thơ" là composer trong `start/`):

| Tình huống | Ghép ngây thơ | Trả một phần |
|---|---|---|
| Shipping trả 500 | 0/100 trang | 100/100, p50 27 ms |
| Shipping chậm 5 giây | p50 5.042 ms | p50 306 ms |
| Catalog chậm 5 giây | p50 5.037 ms | p50 333 ms |

**Giá của một chặng** (200/giây, 3 vòng): gọi thẳng Catalog p50 0,2 ms; qua gateway đếm trong RAM 0,5 ms; qua gateway đếm ở Redis 1,1 – 1,2 ms. Load test, gateway và Redis
cùng một máy; ngoài thật phải cộng thêm độ trễ mạng.

## ⚖️ So sánh phương án

**Sản phẩm gateway nào?**

| | Hợp khi | Cái giá |
|---|---|---|
| **YARP** (MIT) | Team .NET, muốn mở rộng bằng C# và test bằng xUnit | Tự viết quản lý key, portal, giới hạn phân tán |
| Kong (Apache-2.0) | Cần plugin có sẵn, quản lý nhiều API, nhiều ngôn ngữ | Thêm một hệ thống và cách cấu hình riêng để học. Image `kong` trên Docker Hub mới nhất là 3.9.5, trong khi tài liệu bản Enterprise đã tới 3.14 (xem ngày 25/12/2026) |
| Envoy (Apache-2.0) | Kubernetes, service mesh, nhiều giao thức | Cấu hình dài; sửa hành vi khó hơn C#. Gặp lại ở Lab 25 |

**Một gateway chung hay mỗi client một BFF?** Không phải chọn một. Gateway chung lo kỹ thuật, BFF lo nội dung trang.

- *Chỉ gateway*: ít thứ phải chạy, nhưng web tự gọi nhiều lần và tự ghép.
- *Ghép trang ngay trong gateway*: bớt một service, nhưng gateway biết nghiệp vụ và mọi team chờ nhau.
- ***Gateway + BFF cho web*** (lab này): web đổi trang theo nhịp của mình; thêm một chặng mạng và một service để vận hành.
- *Mỗi client một BFF*: mobile và web không vướng nhau; code lặp, chỉ đáng khi hai client thật sự khác.

**Đếm kiểu gì, ở đâu?**

| Cách | Hợp khi | Cái giá |
|---|---|---|
| RAM | Một replica, hoặc chỉ cần chặn thô | N replica cho qua gấp N |
| RAM, giới hạn chia N | Số replica cố định, tải chia đều | Autoscale là sai; dùng làm đường lui |
| **Redis fixed window** (lab này) | Cần đúng và dễ hiểu | Một lượt gọi Redis mỗi request; dồn cục đầu ô; ranh giới hai ô có thể cho gấp đôi |
| Redis token bucket / sliding window | Cần đều tay hơn | Script dài hơn, nhiều trạng thái hơn |

**Khi nào không cần:** một web gọi một backend thì backend đó đã là BFF. Hai, ba service nội bộ và không có đối tác ngoài thì reverse proxy của hạ tầng
(Gateway API ở Lab 25) là đủ. Một replica thì đếm trong RAM là đúng, đừng thêm Redis. Rate limit cũng không thay được dịch vụ chống DDoS.

Quyết định đầy đủ: [ADR-007](solution/docs/ADR-007-thin-gateway-shared-limits.md).

## 💥 Break & Fix

### Break 1: bộ đếm trong RAM với 3 gateway

```powershell
powershell -ExecutionPolicy Bypass -File .\run.ps1 -Scenario limit -Store Memory
powershell -ExecutionPolicy Bypass -File .\run.ps1 -Scenario limit -Store Redis
```

Đo 3 lần, giới hạn 100/giây, acme gửi 500/giây trong 10 giây:

| Bộ đếm | Cho qua |
|---|---|
| RAM, 3 gateway | **282 – 294/giây** (mỗi gateway 93 – 100) |
| Redis, 3 gateway | **100,0/giây** (mỗi gateway khoảng 33) |

Chưa tới 300 vì ô trong RAM được một timer 100 ms làm mới nên dài hơn 1 giây chút ít. Không có lỗi nào hiện ra. Test với một gateway thì luôn đúng, nên lỗi chỉ lộ ở production, và nặng thêm mỗi lần autoscale. **Fix:** đếm ở một nơi, bằng Redis.

### Break 2: khuyến mãi đặt trong gateway

"Chỉ tháng 12 thôi: miễn ship từ 300.000. Để ở gateway cho nhanh." Test `Break_and_fix_a_promotion_in_the_gateway…` làm đúng như vậy. Đơn số 9
(300.000 đ) có **hai câu trả lời**: phí ship là **0** với đối tác (gateway → Ordering) và **30.000** trên web (gateway → BFF → Ordering).

BFF gọi thẳng Ordering nên không đi qua luật đó. Mọi job nội bộ cũng vậy. Sửa tiếp bằng cách chép luật sang BFF thì có hai bản để lệch nhau.
Phần tổ chức còn đau hơn: Marketing muốn đổi mức tiền thì phải xin **team gateway**, và bản phát hành đó chạm vào request của **tất cả** team.
Hàng chờ của mọi người gom về một chỗ.

**Fix:** luật nằm ở service giữ dữ liệu. `GatewayStaysThinTests` giữ gateway mỏng: không tham chiếu `System.Text.Json` (không đọc body), không tham
chiếu project ShopFlow nào, mỗi route phủ cả một service. Ai nhét luật vào lần nữa thì CI đỏ.

### Break 3: đúng giới hạn mà khách vẫn chậm

Với Redis, acme được đúng 100/giây, vậy mà p99 của khách vẫn là 249 ms thay vì 34 ms. Lý do: acme gửi 500/giây nên dùng hết 100 lượt trong **0,2 giây
đầu** của mỗi ô. Trong 0,2 giây đó database chỉ kịp làm khoảng 50 truy vấn, số còn lại xếp hàng, và khách đứng sau.

**Fix:** cùng hạn mức, chia nhỏ hơn: 20 lượt mỗi 200 ms. p99 còn 79 – 80 ms. Chạy lại: `.\run.ps1 -Scenario noisy -WindowMs 200`.
Ô nhỏ thì khắt khe hơn với client gửi dồn hợp lệ. Muốn vừa đều vừa cho phép dồn một chút thì dùng token bucket.

### Break 4: Redis treo

```powershell
powershell -ExecutionPolicy Bypass -File .\run.ps1 -Scenario limit -Store Redis -PauseRedis
```

Script `docker pause` Redis của lab rồi mở lại khi xong. Đo hai lần: vẫn cho qua **99/giây** (mỗi gateway 33), không có lỗi nào khác
429. Log có 3 dòng `Redis does not answer`, mỗi gateway một dòng.

Bản nháp của lab tạm nghỉ Redis ngay sau **một** lần chậm quá 50 ms. Lúc máy bận, một lần giật là cả gateway sang bộ đếm riêng, và acme được 1.301
request thay vì 1.000. Vì vậy mới có quy tắc 3 lần liên tiếp và hạn chờ 100 ms.

## 🔭 Quan sát

- `run.ps1` ghi log vào `out/`. Tìm `Redis does not answer` và `Redis is back`: thời gian giữa hai dòng là lúc giới hạn chỉ gần đúng.
- Log BFF `Order page without shipment: timeout`: khách không thấy lỗi 500 nào, nên phải đếm dòng này mới biết Shipping đang hỏng.
- Metric có sẵn của ASP.NET Core: meter `Microsoft.AspNetCore.RateLimiting`, số đếm `aspnetcore.rate_limiting.requests` có nhãn kết quả. Vẽ lên Grafana ở Lab 20.
- Số lượt chạy script trong Redis: `docker exec sf06-redis redis-cli info commandstats`.
- Đáng đặt cảnh báo: tỉ lệ 429 theo từng client (client quen bỗng tăng), tỉ lệ trang thiếu, thời gian chạy bằng bộ đếm tại chỗ.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 26/26 xanh.
- [ ] `-Scenario limit`: Memory cho qua khoảng gấp 3, Redis đúng khoảng 100/giây.
- [ ] Tắt Shipping, trang đơn vẫn 200 và nói rõ thiếu gì.
- [ ] Giải thích được khác nhau giữa `shipment: null` và `shipment` nằm trong `missing`.
- [ ] Giải thích được vì sao luật miễn phí ship không ở gateway, và mỗi loại endpoint nên làm gì khi Redis hỏng.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp, ở thư mục lab: `docker compose down`.

## 🎤 Góc phỏng vấn

<details><summary>1. API gateway có phải điểm chết duy nhất không?</summary>

Có, nếu chạy một bản. Vì vậy gateway không giữ trạng thái, chạy nhiều replica sau load balancer, và trạng thái chung (bộ đếm) để ở Redis kèm đường
lui. Nó vẫn là chỗ mọi request đi qua, nên một cấu hình sai ảnh hưởng tất cả: thay đổi phải nhỏ, có test, và phát hành dần.
</details>
<details><summary>2. Logic nào không được đặt ở gateway?</summary>

Luật nghiệp vụ: giá, khuyến mãi, điều kiện đơn hàng. Người gọi nội bộ không đi qua gateway nên nhận kết quả khác, và mọi team phải chờ team
gateway. Đặt ở đó: TLS, nhận diện, giới hạn, định tuyến, log. Phân quyền chi tiết ("đơn này của ai") vẫn ở service.
</details>
<details><summary>3. Gateway và BFF khác nhau thế nào?</summary>

Gateway phục vụ mọi client bằng việc kỹ thuật giống nhau, do team nền tảng giữ. BFF phục vụ một client, ghép dữ liệu theo trang của client đó, do
team frontend giữ. Hai thứ thường đi cùng nhau.
</details>
<details><summary>4. Trang cần dữ liệu của ba service, một service hỏng thì sao?</summary>

Chia phần bắt buộc và phần phụ. Phần phụ có hạn chờ riêng; quá hạn hoặc lỗi thì trả trang kèm danh sách phần thiếu và lý do, không cache. Phần
bắt buộc hỏng thì 503. Không được trả chỗ trống im lặng, vì khách hiểu thành "không có".
</details>
<details><summary>5. Thiết kế rate limiter cho nhiều replica?</summary>

Khoá theo client, đếm ở Redis bằng một script nguyên tử có đặt hạn, trả 429 kèm `Retry-After`. Hạn chờ Redis ngắn, hỏng thì đếm tại chỗ với giới hạn
chia cho số replica. Fixed window là điểm bắt đầu; cần đều hơn thì ô nhỏ, sliding window hoặc token bucket.
</details>
<details><summary>6. Giới hạn đúng 100/giây mà database vẫn nghẽn, vì sao?</summary>

Fixed window cho phép dùng hết 100 lượt trong vài phần mười giây đầu. Tổng đúng nhưng dồn cục, hàng chờ connection vẫn dài. Chia ô nhỏ hơn hoặc dùng
token bucket. Nếu việc tốn kém là số request chạy cùng lúc thì giới hạn **đồng thời** (concurrency limiter) mới đúng thứ cần chặn.
</details>

**STAR mẫu:** *S* — một đối tác gửi gấp 5 lần hợp đồng, trang đơn hàng của khách có 82% lượt mở không trả được. *T* — bảo vệ khách mà không cắt đối tác, với 3
gateway. *A* — nhận diện client ở gateway, đếm chung ở Redis bằng Lua, có đường lui khi Redis treo, và đo lại; phát hiện fixed window 1 giây vẫn dồn
cục nên chia ô 200 ms. *R* — 0 lỗi cho khách trong lúc đối tác vẫn gửi 500 request/giây, p99 khoảng 80 ms, và đối tác được đúng 100/giây. *(Khi kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [Overview of YARP](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/yarp/yarp-overview) — reverse proxy làm gì với một request, khi nào chọn YARP.
- ⭐ [Backends for Frontends](https://learn.microsoft.com/en-us/azure/architecture/patterns/backends-for-frontends) — ai sở hữu BFF, khi nào không nên dùng.
- [YARP: rate limiting](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/yarp/rate-limiting) — gắn policy vào route, tắt policy.
- [Rate limiting middleware in ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/performance/rate-limit) — bốn thuật toán, và mục về nhiều instance.
- [Gateway Offloading](https://learn.microsoft.com/en-us/azure/architecture/patterns/gateway-offloading) — đọc mục "Problems and considerations".
- [Redis INCR](https://redis.io/docs/latest/commands/incr/) — mục "Pattern: rate limiter", có đúng lỗi key không hết hạn.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `NotImplementedException: TODO Lab 06 (6)` | Chưa làm TODO 6 | Theo bảng ở 🛠️ |
| Sửa `appsettings.json` mà gateway không đổi | Gateway đọc bản copy trong `bin/` | Build lại (`run.ps1` tự build) |
| Route đúng mà vẫn 404 | Service nhận cả tiền tố `/api` | Thêm `PathRemovePrefix` |
| `ports in use: 516x` | Lần chạy trước còn mở | Ctrl+C ở cửa sổ đó |
| Log `Redis does not answer` ngay khi khởi động | Chưa bật Redis của lab | `docker compose up -d --wait` |
| Mọi khách không có key bị 429 cùng lúc | Sau load balancer, gateway chỉ thấy một IP | Cấu hình `ForwardedHeaders`, chỉ tin proxy của mình |
| Đổi `PermitLimit` lúc đang chạy không có tác dụng | `ClientDirectory` đọc cấu hình lúc khởi động | Khởi động lại gateway |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
