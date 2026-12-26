# Lab 13 — Cache phân tán: "Cache hết hạn đúng 12h, database sập lúc 12h"

> Module 2 – Dữ liệu phân tán · ~4 giờ · Yêu cầu: Lab 07 (timeout, circuit breaker), Docker · Jira: [`TECH-227`](https://henryit.atlassian.net/browse/TECH-227)

## 🎫 Ticket

**SF-4131** · Người yêu cầu: **Khoa (SRE)**, **Mai (Marketing)**, **anh Nam (kế toán)** · Ưu tiên: **Critical**

> **Khoa:** 11:55 job nạp sẵn 300 sản phẩm khuyến mãi vào Redis, TTL 5 phút. Đúng 12:00 mọi thứ hết hạn, 5.000 request cùng đọc lại, database đứng.
> **Mai:** chị đổi giá một sản phẩm, bấm F5 ba lần thấy hai giá khác nhau.
> **Anh Nam:** có đơn tính theo giá cũ. Và một khách lẻ chụp màn hình thấy giá của đại lý.

**Nhiệm vụ:** tái hiện 12 giờ trưa, sửa từng lớp và **đo lại sau mỗi lớp**; đổi giá thì mọi replica phải theo; Redis chết thì shop vẫn bán được.

## 🔍 Vì sao vấn đề này xảy ra

```mermaid
flowchart LR
  K[Khách] --> A[Catalog 1<br/>bộ nhớ riêng]
  K --> B[Catalog 2<br/>bộ nhớ riêng]
  K --> C[Catalog 3<br/>bộ nhớ riêng]
  A & B & C --> R[(Redis<br/>dùng chung)]
  A & B & C -->|khi không có trong cache| D[(PostgreSQL<br/>1 CPU)]
```

Cách viết quen tay là **cache-aside**: tìm trong Redis, không có thì hỏi database rồi tự ghi vào Redis. Nó đúng khi chỉ có một người. Khi đông người thì có **hai bệnh khác nhau**, hay bị gọi chung một tên:

| Bệnh | Chuyện gì xảy ra | Thuốc |
|---|---|---|
| **Nhiều key hết hạn cùng lúc** | 300 trang lưu cùng một phút thì hết hạn cùng một phút | TTL cộng trừ ngẫu nhiên (**jitter**) |
| **Stampede** trên một key nóng | Trang hết hạn, ai đến trước khi có kết quả mới đều đi hỏi database | Chỉ **một** người đi hỏi, số còn lại chờ (**single flight**) |

Cỡ của stampede tính được: *số request mỗi giây × thời gian một câu truy vấn*. Đáng sợ ở chỗ nó tự lớn: database bận thì câu truy vấn chậm hơn, chậm hơn thì càng nhiều người kịp đến và hỏi thêm.

Chuyện giá cả là bệnh thứ ba. Cache là **bản sao**, và ở đây có bốn bản: Redis và bộ nhớ của ba replica. Đổi bản gốc thì không bản sao nào tự biết.

## 🛠️ Giải quyết

Đứng ở thư mục lab: bật PostgreSQL (cổng 21300, giới hạn 1 CPU) và Redis (21301), xem sự cố với cache-aside hiện tại (lần đầu công cụ tạo dữ liệu, mất thêm vài giây), rồi chạy test. Lúc đầu 30/38 test đỏ:

```powershell
docker compose up -d --wait
cd start
dotnet run -c Release --project src/ShopFlow.Load -- noon hot 1
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `Caching/Expiry.cs` | TTL có jitter |
| 2 | `Caching/HybridPages.cs` | HybridCache: bộ nhớ + Redis, single flight |
| 3 | `Caching/HybridPages.cs`, `PriceChanges.cs` | Xoá theo tag, báo các replica khác |
| 4 | `Storefront.cs`, `Checkout.cs` | Thứ không được cache |
| 5 | `Caching/GuardedRedis.cs`, `CatalogApp.cs` | Redis là phụ thuộc tuỳ chọn |
| 6 | `DatabaseGate.cs` | Giới hạn số truy vấn xuống database |
| 7 | `Caching/StalePages.cs` | Trả bản cũ, làm mới ở phía sau |

Service có 7 mức (`Catalog:Level` 0 – 6), mức sau gồm mọi mức trước, để đo được từng lớp đáng giá bao nhiêu.

### 1. Jitter (TODO 1)

TTL 5 phút thành một số ngẫu nhiên từ 4 tới 6 phút. Một dòng code, và 300 trang hết hạn rải ra trong 2 phút thay vì một giây. Nó **không** giúp gì cho một key nóng: key đó vẫn chỉ có một thời điểm hết hạn.

### 2. HybridCache (TODO 2)

`Microsoft.Extensions.Caching.Hybrid` tìm trong bộ nhớ của process (**L1**), rồi Redis (**L2**), rồi mới gọi hàm load của bạn. Cùng một key thì chỉ một người gọi được chạy hàm load.

**Nó bảo vệ tới đâu?** Trong **một process**. Ba replica cùng thấy trống thì database nhận ba câu truy vấn, không phải một. Như vậy thường đã đủ tốt: số truy vấn bằng số replica, không bằng số khách.

- `Expiration` là TTL trong Redis, `LocalCacheExpiration` là TTL trong bộ nhớ.
- "Sản phẩm không tồn tại" (`null`) cũng được nhớ. Nếu không, ai đó gọi mã bậy liên tục là database lãnh đủ.
- Record có `sealed` và `[ImmutableObject(true)]` thì mọi request dùng chung một object, không phải deserialize lại.

### 3. Đổi giá (TODO 3)

Trang danh mục cũng hiện giá, và có nhiều trang. Vì vậy xoá theo **tag**: đổi giá sản phẩm 42 thì xoá tag `product:42` và `category:2`.

Bẫy lớn nhất của lab nằm ở đây. `RemoveByTagAsync` **không xoá gì cả**: nó ghi một mốc thời gian "cũ hơn lúc này là không hợp lệ". Replica khác thì:

1. Trang trong **bộ nhớ** của nó vẫn hợp lệ, vì không ai báo cho nó.
2. Hết TTL bộ nhớ, nó đọc Redis. Trang **cũ vẫn nằm đó**. Mốc thời gian của tag thì nó đã đọc một lần từ trước và **giữ luôn bản đã đọc**, nên nó tin trang cũ.

Vậy "đặt TTL bộ nhớ thật ngắn" không cứu được, trừ khi replica đã đổi giá có người đọc lại và ghi đè Redis. Cách sửa: mỗi replica nghe một kênh, nhận tin thì **tự** gọi `RemoveByTagAsync`. Lab dùng Redis pub/sub; tin có thể mất (pub/sub không lưu), nên TTL vẫn phải có.

Thứ tự bắt buộc: **commit database trước, xoá cache sau**. Làm ngược lại, người đọc chen vào giữa sẽ nạp lại giá cũ.

Còn một khe hở không bịt được: câu truy vấn **đang chạy** đã đọc giá cũ, bạn đổi giá và xoá tag, rồi câu truy vấn đó mới xong. Giá cũ nằm lại trong cache tới hết TTL (có test chứng minh). Đó là lý do có bước 4.

### 4. Thứ không được cache (TODO 4)

- **Luật tiền:** cache được *hiện* giá, chỉ database được *thu* tiền. Giá khác giá khách đã thấy thì trả `409` kèm giá mới để khách quyết định.
- **Dữ liệu của một khách không nằm dưới key chung.** Bản cũ cache "trang + giá của bạn" dưới `product:7:view`: đại lý vào trước, cả nước thấy giá đại lý. Giờ trang chung lấy từ cache, giá riêng là một câu truy vấn theo khoá chính, đủ rẻ để không cần cache.

### 5. Redis là phụ thuộc tuỳ chọn (TODO 5)

Mặc định, StackExchange.Redis cho lệnh **xếp hàng chờ** khi mất kết nối, tới timeout **5 giây**. Cache mà bắt khách chờ 5 giây thì tệ hơn không có cache.

- Timeout 200 ms, bọc ngoài là circuit breaker (Lab 07): 10 lời gọi mà nửa số lỗi thì ngừng hỏi Redis 5 giây.
- `BacklogPolicy.FailFast`: mất kết nối thì báo lỗi ngay.
- `/health/live` **không** kiểm tra Redis. Nếu có, Redis chết là load balancer rút cả ba replica đang còn chạy được.

### 6. Cổng vào database (TODO 6)

Mỗi replica chạy tối đa 4 câu truy vấn trang cùng lúc, 40 câu chờ. Dư thì `503` + `Retry-After` ngay. Thanh toán **không** đi qua cổng này, nên nó luôn còn connection.

### 7. Bản cũ còn hơn trang lỗi (TODO 7)

HybridCache 10.x **không có** stale-while-revalidate hay fail-safe: `HybridCacheEntryOptions` chỉ có `Expiration`, `LocalCacheExpiration` và `Flags`. Lab tự viết bản nhỏ: lưu trang kèm thời điểm `FreshUntil`, giữ nó 10 phút.

- Còn mới: trả ngay. Quá `FreshUntil`: **vẫn trả ngay bản cũ**, và một task phía sau đi lấy bản mới. Lấy lỗi thì bản cũ ở lại.
- Giá đã đổi thì xoá tag, nên không ai nhận bản cũ của một giá đã biết là sai.

Trên hệ thật, cân nhắc [FusionCache](https://github.com/ZiggyCreatures/FusionCache) (MIT, bản 2.10.0): có sẵn fail-safe, backplane báo các replica, khoá phân tán để ba replica chỉ load một lần, và dùng được qua chính kiểu `HybridCache` (`AsHybridCache()`).

### 8. Đo

Công cụ tự bật ba replica (cổng 5231 – 5233), tạo tải, rồi tắt chúng. Ba lệnh mất lần lượt khoảng 1,5 · 1,5 và 1 phút:

```powershell
dotnet run -c Release --project src/ShopFlow.Load -- noon hot
dotnet run -c Release --project src/ShopFlow.Load -- noon many
dotnet run -c Release --project src/ShopFlow.Load -- price
```

### 📏 Số đo

Đo ngày 26/12/2026: Windows 11, ba replica bản Release, PostgreSQL 17 (1 CPU) và Redis 8.8 trong Docker, 1.000 sản phẩm, 800.000 dòng đơn hàng. TTL rút xuống 10 giây cho nhanh. **3 lần chạy, ghi thấp nhất – cao nhất.** Khách bỏ đi sau 5 giây.

**Một sản phẩm nóng** hết hạn giữa lúc có 2.000 lượt xem mỗi giây (tải 10 giây):

| Mức (cộng dồn) | Lượt hỏi database | Đỉnh mỗi giây | p50 | p99 | Lâu nhất | Trang trả được |
|---|---|---|---|---|---|---|
| 0. Không cache | 19.630 – 19.681 | 2.055 – 2.115 | 5.004 – 5.011,8 ms | 5.022,6 – 5.028,8 ms | 5.038 – 5.039,8 ms | 3,3 – 3,7% |
| 1. Cache-aside | 31 – 34 | 31 – 34 | 1,2 ms | 2,1 – 3,2 ms | 233,6 – 321,6 ms | 100% |
| 2. + jitter | 31 – 32 | 31 – 32 | 1,2 ms | 2,1 – 3 ms | 227,6 – 335 ms | 100% |
| 3. HybridCache | 3 | 3 | 0,3 ms | 1 – 2,1 ms | 43,7 – 59,7 ms | 100% |
| 6. + trả bản cũ | 3 | 3 | 0,3 – 0,4 ms | 1 – 1,7 ms | 13,3 – 32,8 ms | 100% |

**300 sản phẩm** nạp cùng lúc, cũng 2.000 lượt xem mỗi giây:

| Mức (cộng dồn) | Lượt hỏi database | Đỉnh mỗi giây | p50 | p99 | Lâu nhất | Trang trả được |
|---|---|---|---|---|---|---|
| 0. Không cache | 18.964 – 19.980 | 2.061 – 2.225 | 5.007,3 – 5.008,7 ms | 5.022,4 – 5.027,7 ms | 5.034,8 – 5.042,7 ms | 2,9 – 3% |
| 1. Cache-aside | 4.460 – 5.043 | 1.030 – 1.080 | 1,4 – 1,5 ms | 5.013,4 – 5.015 ms | 5.026,4 – 5.040,2 ms | 77,6 – 80,9% |
| 2. + jitter | 325 – 344 | 88 – 103 | 1,2 ms | 6,7 – 7,1 ms | 51,9 – 71,1 ms | 100% |
| 3. HybridCache | 311 – 316 | 83 – 96 | 0,4 ms | 5,8 – 6,1 ms | 48 – 53,7 ms | 100% |
| 6. + trả bản cũ | 309 – 317 | 78 – 88 | 0,4 ms | 1,6 ms | 7,5 – 16,4 ms | 100% |

Đọc hai bảng này:

- **Cache-aside với một key nóng**: khoảng 30 người cùng hỏi một thứ, khớp với công thức ở trên nếu một lần load mất khoảng 16 ms. Database chịu được. Jitter **không** đổi gì.
- **Cache-aside với 300 key**: đây mới là 12 giờ trưa. 300 trang mà tới 4.460 – 5.043 lượt hỏi. Database chậm đi, càng chậm càng nhiều người hỏi trùng, và khoảng **một phần năm** số khách bỏ đi sau 5 giây.
- **Jitter** đưa số lượt hỏi về gần 300 và không ai phải chờ. Với bệnh này, một dòng code là đủ.
- **HybridCache** đưa key nóng về đúng **3** lượt hỏi, và p50 thấp hơn vì đa số trang nằm sẵn trong bộ nhớ.
- **Trả bản cũ** không giảm số lượt hỏi. Nó bỏ thời gian chờ: người chờ lâu nhất từ 233,6 – 321,6 ms còn 13,3 – 32,8 ms.

Ở mức 0, "lượt hỏi" là số request **muốn** hỏi database. Phần lớn xếp hàng chờ connection tới lúc khách bỏ đi.

> **Các con số này phụ thuộc database, và thiết lập đã được chỉnh.** Lần đo đầu trong ngày (PostgreSQL 2 CPU, 400.000 dòng đơn hàng, chạy **một** lần) **không** có sự cố 12 giờ: cache-aside với 300 key chỉ hỏi 322 lượt, trả được 100% trang, p99 6,5 ms. Tác giả giảm còn 1 CPU và tăng gấp đôi dữ liệu để database gần ngưỡng chịu đựng, rồi mới đo 3 lần như trên. Đọc bảng như "chuyện gì xảy ra **khi** database gần ngưỡng", không phải "cache-aside luôn sập".

**Đổi giá ở replica 1**, TTL bộ nhớ 3 giây, TTL Redis 20 giây ± 20%. Thời gian lâu nhất mà replica 2 và 3 còn hiện giá cũ:

| Cách làm | Giá cũ còn hiện |
|---|---|
| Chỉ tag; replica 1 có người đọc lại | 2.995 – 3.008 ms |
| Chỉ tag; **không ai đọc lại ở replica 1** | 17.428 – 19.122 ms |
| **Tag + báo mọi replica** (50 lần đổi giá mỗi lần chạy) | 45 – 61 ms |
| Mức 6, mất tin báo | 17.686 – 20.484 ms |
| Mức 6 + báo mọi replica (50 lần đổi giá) | 44 – 47 ms |

Hai dòng đầu là cùng một đoạn code. Chỉ khác ở chỗ sau khi đổi giá có ai đọc lại trên replica 1 không. Đó là kiểu lỗi "lúc bị lúc không". Dòng "mất tin báo" cho thấy vì sao TTL vẫn phải có: nó là giới hạn trên của cái sai.

## ⚖️ So sánh phương án

**Cache ở đâu?**

| Cách | Được | Cái giá | Hợp khi |
|---|---|---|---|
| **Không cache** | Luôn đúng, không thêm gì để hỏng | Database chịu hết | Database còn thừa sức, query có index đúng |
| Trong RAM (`IMemoryCache`) | Nhanh nhất, không thêm hạ tầng | Mỗi replica một bản, tải database tăng theo số replica; deploy là trống; không có single flight | Một replica, hoặc dữ liệu gần như không đổi |
| Redis (`IDistributedCache`) | Một bản chung, sống qua deploy | Mỗi lần đọc một chuyến mạng; tự lo stampede; thêm một thứ có thể chết | Nhiều replica, dữ liệu lớn hơn RAM một process |
| **HybridCache** (lab này) | Hai tầng, single flight, tag | Bộ nhớ các replica lệch nhau; không có bản cũ dự phòng | Mặc định tốt cho service .NET nhiều replica |
| CDN / cache HTTP | Request không tới service của bạn, gần khách | Khó xoá ngay, chỉ cho trang công khai | Ảnh, trang giống nhau cho mọi người; `stale-while-revalidate` có sẵn trong chuẩn HTTP |

**Báo các replica bằng gì?**

| Cách | Được | Cái giá |
|---|---|---|
| Chỉ TTL ngắn | Không cần gì thêm | Sai trong suốt TTL của **Redis**, không phải TTL bộ nhớ |
| **Redis pub/sub** (lab này) | Có sẵn Redis, nhanh | Replica mất kết nối thì mất tin |
| Event `PriceChanged` qua Kafka / RabbitMQ (Lab 08, 09) | Service khác cũng nghe được, không mất tin | Mỗi replica cần consumer group (hoặc queue) **riêng**; chung group thì chỉ một replica nhận |
| Đưa version vào key (`product:42:v7`) | Không cần xoá | Phải biết version hiện tại, tức là lại đọc một nơi khác |

**Khi nào không cần:** database còn thừa sức và câu truy vấn nhanh khi có index đúng. Thêm index trước, thêm cache sau. Dữ liệu ít ai đọc lại lần thứ hai thì cache chỉ tốn chỗ. Một replica thì `AddHybridCache()` không cần Redis đã đủ: vẫn có single flight.

Quyết định đầy đủ: [ADR-014](solution/docs/ADR-014-hybridcache-optional-redis.md).

## 💥 Break & Fix

### Break 1: Redis chết giữa giờ cao điểm

900 lượt xem và 20 đơn mỗi giây trên 1.000 sản phẩm. Công cụ `docker kill` container Redis **của lab** ở giây thứ 4 và bật lại ở giây 14 (cả lệnh mất khoảng 2,5 phút):

```powershell
dotnet run -c Release --project src/ShopFlow.Load -- redis dead
```

Số liệu của 10 giây không có Redis, 3 lần chạy, cùng điều kiện như 📏:

| Mức (cộng dồn) | Hỏi database, đỉnh mỗi giây | Trang trả được | `503` | Khách bỏ đi | Trang p50 | Đơn hàng thành công | Đơn p99 | Sau khi Redis về: trang trả được |
|---|---|---|---|---|---|---|---|---|
| 2. + jitter | 893 – 910 | 1,3 – 2,2% | 0% | 97,8 – 98,7% | 5.003,8 – 5.006,2 ms | 100% | 15,1 – 58,5 ms | 5,4 – 9,5% |
| 3. HybridCache | 342 – 353 | 39,4 – 44,3% | 0% | 55,7 – 60,6% | 5.001,3 – 5.002 ms | 73 – 76,5% | 5.014,7 – 5.015,4 ms | 69,6 – 74,9% |
| 4. + bảo vệ Redis | 366 – 378 | 63,4 – 66,7% | 0% | 33,3 – 36,6% | 2.656,3 – 3.047,9 ms | 9 – 9,5% | 5.013 – 5.024,3 ms | 54,7 – 59,9% |
| 5. + cổng database | 201 – 212 | 72,6 – 74,3% | 25,7 – 27,4% | 0% | 0,7 – 0,9 ms | 100% | 107,5 – 162,5 ms | 74,6 – 78,7% |
| 6. + trả bản cũ | 143 – 157 | 100% | 0% | 0% | 0,3 ms | 100% | 11,2 – 14,3 ms | 100% |

TTL ở đây là 20 giây. Đọc từ trên xuống:

- **Mức 2:** mỗi trang chờ Redis 5 giây rồi mới tới lượt database, lúc đó khách đã đi. Đơn hàng vẫn tốt, vì các trang còn chưa kịp chạm tới database. **Mức 3:** bộ nhớ của từng replica đỡ được một phần.
- **Mức 4: bỏ Redis nhanh, database chết nhanh.** Trang khá hơn, nhưng đơn hàng chỉ còn 9 – 9,5%: câu truy vấn trang chiếm hết connection. Thêm timeout mà không giới hạn tải phía sau thì chỉ **dời** sự cố sang chỗ đắt hơn.
- **Mức 5:** mọi đơn đều thành công. Khoảng một phần tư số trang nhận `503` ngay, không ai phải chờ rồi bỏ đi.
- **Mức 6:** khách không thấy gì. Bản cũ trong bộ nhớ gánh gần hết. Nó chỉ có cho trang mà replica đó **đã từng mở**: replica vừa khởi động thì không có gì để đỡ.

Cột cuối: Redis về nhưng **rỗng**, nên sự cố chưa hết. Mức 2 tới 5 còn khổ thêm ít nhất 6 giây nữa.

> **Với database khoẻ hơn thì mức 4 là đủ.** Lần đo đầu (2 CPU, nửa số dữ liệu, TTL 10 giây, chạy **một** lần): mức 4 trả được 100% trang và 100% đơn, còn mức 5 lại từ chối 2,1% số trang. Ba thứ đổi cùng lúc nên không kết luận được thứ nào quyết định. Cổng database là bảo hiểm cho lúc tải vượt sức database; hãy đo trên database của bạn để biết ngưỡng ở đâu.

### Break 2: Redis không chết, chỉ chậm 1 giây

```powershell
dotnet run -c Release --project src/ShopFlow.Load -- redis slow
```

Redis vẫn khoẻ, kết nối vẫn mở; một proxy TCP giữ mỗi câu trả lời lại 1 giây.

| Mức (cộng dồn) | Hỏi database, đỉnh mỗi giây | Trang trả được | `503` | Khách bỏ đi | Trang p50 | Đơn hàng thành công | Đơn p99 | Sau khi Redis về: trang trả được |
|---|---|---|---|---|---|---|---|---|
| 2. + jitter | 3 – 15 | 100% | 0% | 0% | 998 – 1.000 ms | 100% | 6,7 – 8,2 ms | 90,3 – 92,3% |
| 3. HybridCache | 4 – 9 | 100% | 0% | 0% | 0,4 ms | 100% | 8,4 – 11,4 ms | 99,9 – 100% |
| 4. + bảo vệ Redis | 407 – 413 | 63,2 – 66,2% | 0% | 33,8 – 36,8% | 2.685,2 – 2.950,6 ms | 12 – 13% | 5.015,3 – 5.018 ms | 65,8 – 67,3% |
| 5. + cổng database | 202 – 208 | 71,6 – 73,4% | 26,6 – 28,4% | 0% | 0,8 ms | 100% | 124,5 – 216 ms | 86,4 – 87,6% |
| 6. + trả bản cũ | 119 – 146 | 100% | 0% | 0% | 0,3 ms | 100% | 8,1 – 9,3 ms | 100% |

Bất ngờ: **mức 2 và 3 trả được 100% trang**. Cache vẫn đúng, chỉ chậm, và khách chờ 1 giây thì chịu được. Mức 4 coi "chậm" là "chết", dồn hết tải xuống database, và làm đơn hàng tụt còn 12 – 13%. **Bài học:** đừng thêm breaker cho Redis khi database không gánh nổi toàn bộ tải và chưa có cổng. Có đủ cả ba lớp (mức 6) thì cả hai kiểu hỏng đều không ai thấy.

### Break 3: giá đại lý lộ ra ngoài

Bản `start/` có sẵn lỗi này. Test `A_negotiated_price_is_never_shown_to_another_customer` đỏ: đại lý mở trang trước, khách lẻ mở sau và thấy 80.000 thay vì 107.000. Không có exception, không có log. **Fix:** TODO 4. Khi review code, câu hỏi cần đặt là *"hai khách khác nhau có được cùng một câu trả lời không?"*

## 🔭 Quan sát

Bật một replica bằng `dotnet run --project src/ShopFlow.Catalog -- --urls http://localhost:5230`, rồi ở terminal khác:

```powershell
1..20 | ForEach-Object { Invoke-RestMethod "http://localhost:5230/products/$(1 + $_ % 5)" | Out-Null }
Invoke-RestMethod http://localhost:5230/stats
Invoke-RestMethod -Method Put -ContentType application/json -Body '{"price":99000}' http://localhost:5230/products/2/price
docker exec sf13-redis redis-cli --scan --pattern "catalog:*product:2"
```

- Lệnh cuối cho thấy điều nói ở bước 3: sau khi "xoá", `catalog:product:2` **vẫn còn**, bên cạnh nó là mốc thời gian `catalog:__MSFT_HCT__product:2`.
- `/stats` là tổng của meter `ShopFlow.Catalog`: `lookups_hit`, `lookups_stale`, `lookups_miss`, `page_queries`, `rejected`, `redis_failures`.

Xem trực tiếp bằng `dotnet-counters` (`dnx` của .NET 10 tải và chạy công cụ, không cần cài):

```powershell
dnx dotnet-counters --yes -- monitor --name ShopFlow.Catalog --counters ShopFlow.Catalog,Microsoft-Extensions-HybridCache
```

- Nguồn thứ hai là bộ đếm có sẵn của HybridCache: hit của L1, hit của L2, số request được gộp (`Total Stampede Joins`).
- **Hit ratio** = (hit + stale) / tổng. Đừng chỉ nhìn nó: từ 95% xuống 90% nghe như 5%, nhưng số truy vấn tới database **gấp đôi**.
- Đặt cảnh báo cho: truy vấn trang mỗi giây, `redis_failures`, `rejected`, và tỷ lệ `stale` kéo dài. Lab 20 dựng dashboard.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 38/38 xanh.
- [ ] `noon hot`: mức 3 có 3 câu truy vấn, đúng bằng số replica.
- [ ] `price`: có tin báo thì cả ba replica đổi giá trong một phần nhỏ của giây.
- [ ] `redis dead 6`: mọi trang và mọi đơn đều thành công.
- [ ] Giải thích được: vì sao TTL bộ nhớ ngắn không đủ khi xoá theo tag, và vì sao chỉ thêm timeout cho Redis có thể làm đơn hàng hỏng nhiều hơn.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp, đứng ở thư mục lab: `docker compose down -v` (xoá container **và** dữ liệu của lab).

## 🎤 Góc phỏng vấn

<details><summary>1. Cache stampede là gì và chống thế nào?</summary>

Một key nóng hết hạn, mọi request đang đến đều thấy trống và cùng hỏi database. Chống bằng single flight (một người đi lấy, số còn lại chờ) hoặc trả bản cũ và làm mới ở phía sau. Nhiều key hết hạn cùng lúc là chuyện khác, chống bằng jitter.
</details>

<details><summary>2. HybridCache có bảo đảm chỉ một câu truy vấn không?</summary>

Chỉ trong một process. N replica thì tối đa N câu. Muốn đúng một thì cần khoá phân tán, và thường không đáng: N nhỏ, còn khoá thì thêm độ trễ và một thứ có thể hỏng.
</details>

<details><summary>3. Vì sao xoá cache khó?</summary>

Có nhiều bản sao ở nhiều nơi, tin báo xoá có thể mất, và một câu truy vấn đang chạy có thể ghi lại dữ liệu cũ **sau** khi đã xoá. Vì vậy: commit trước rồi mới xoá, báo mọi replica, luôn có TTL làm lưới đỡ, và quyết định quan trọng (tiền) không đọc từ cache.
</details>

<details><summary>4. Redis chết thì hệ thống nên làm gì?</summary>

Chạy tiếp như một service không có Redis, có kiểm soát: bỏ cuộc sớm, ngừng hỏi Redis một lúc, giới hạn số truy vấn xuống database, trả bản cũ trong bộ nhớ. Hai điều không làm: dồn hết tải xuống database, và để health check đánh dấu service là hỏng. Khi Redis về, nó rỗng, nên giới hạn phải còn đó.
</details>

<details><summary>5. Khách thấy giá 100, lúc thanh toán là 120. Xử lý sao?</summary>

Gửi giá khách đã thấy kèm đơn. Server đọc giá từ database; khác nhau thì không thu tiền, trả giá mới và hỏi lại. Âm thầm thu 120 là mất khách, âm thầm thu 100 thì ai cũng có thể tự gửi giá mình thích.
</details>

**STAR mẫu:** *S* — 300 trang khuyến mãi hết hạn cache cùng lúc 12 giờ, database quá tải, khoảng 20% khách bỏ đi; giá trên web lệch nhau giữa các replica. *T* — qua được giờ cao điểm mà không nâng cấp database, giá đổi là thấy ngay, Redis chết vẫn bán được. *A* — tái hiện bằng tải thật; thêm jitter và single flight; báo mọi replica khi giá đổi; cho Redis thành phụ thuộc tuỳ chọn, chặn số truy vấn xuống database và trả bản cũ; tách giá thanh toán khỏi cache. *R* — số lượt hỏi database từ khoảng 4.500 – 5.000 còn khoảng 330 – 340, giá cũ còn hiện từ 17 – 19 giây còn dưới 0,1 giây, Redis chết 10 giây mà 100% đơn thành công. *(Khi kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [HybridCache – ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/performance/caching/hybrid) — đọc kỹ mục tag và hai ghi chú ở "Cache storage".
- ⭐ [Caching challenges and strategies – AWS](https://aws.amazon.com/builders-library/caching-challenges-and-strategies/) — "nghiện cache", soft TTL / hard TTL, cache ngoài chết thì làm gì.
- [Fail-Safe](https://github.com/ZiggyCreatures/FusionCache/blob/main/docs/FailSafe.md) và [Backplane](https://github.com/ZiggyCreatures/FusionCache/blob/main/docs/Backplane.md) – FusionCache — bản hoàn chỉnh của TODO 7 và TODO 3.
- [RFC 5861](https://www.rfc-editor.org/rfc/rfc5861) — `stale-while-revalidate` và `stale-if-error` cho cache HTTP và CDN, chỉ vài trang.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `NotImplementedException: TODO Lab 13 (n)` | Chưa làm TODO | Theo bảng ở 🛠️ |
| Xoá tag rồi mà replica khác vẫn cũ | Bộ nhớ của nó không được báo, và Redis còn trang cũ | TODO 3b, 3c |
| Mỗi trang mất đúng 5 giây khi Redis tắt | Lệnh chờ trong backlog của StackExchange.Redis | `BacklogPolicy.FailFast` và timeout riêng |
| `HybridCache` không ghi gì vào Redis | Chưa đăng ký `IDistributedCache`, hoặc dùng `AddDistributedMemoryCache` (bị bỏ qua) | Đăng ký cache Redis như `CatalogApp.cs` |
| `Something already listens on http://localhost:5231` | Còn replica của lần chạy trước bị ngắt giữa chừng | Tìm bằng `Get-NetTCPConnection -LocalPort 5231`, tắt đúng process đó |
| `docker start sf13-redis failed`, hoặc Redis vẫn tắt sau khi ngắt `redis dead` | Công cụ bị ngắt trước khi bật lại Redis | `docker compose up -d --wait` |
| `port is already allocated` (21300, 21301) | Cổng đang có chương trình khác dùng | Đổi cổng trong `docker-compose.yml`; đặt `LAB13_DATABASE`, `LAB13_REDIS` cho công cụ đo, `Catalog__Database`, `Catalog__Redis` cho service |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
