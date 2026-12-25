# Lab 07 — Resilience: "Payment chậm 5 giây kéo sập cả trang web"

> Module 1 – Giao tiếp · ~4 giờ · Yêu cầu: Lab 04 (idempotency), Docker; nên ôn BeginDDD Lab 35 · Jira: [`TECH-221`](https://henryit.atlassian.net/browse/TECH-221)

## 🎫 Ticket

**SF-4071** · Người yêu cầu: **Khoa (SRE)** và **Linh (PO)** · Ưu tiên: **Critical**

> **Khoa:** 20 giờ thứ Sáu, ngân hàng trả lời mỗi giao dịch mất **5 giây**. Nó không chết, chỉ chậm. Hai phút sau **trang chủ** cũng treo, dù
> trang chủ không gọi thanh toán. Ngân hàng khoẻ lại rồi mà mình vẫn phải restart mới xong.
> **Linh:** ngân hàng chậm thì chịu, nhưng khách phải xem hàng được. Và đừng đuổi khách đang muốn mua.
> **Anh Nam (kế toán):** hôm đó có khách báo lỗi mà thẻ vẫn bị trừ tiền.

**Nhiệm vụ:** tái hiện sự cố, thêm từng lớp bảo vệ, **đo lại sau mỗi lớp**, và cho hệ thống tự hồi phục.

## 🔍 Vì sao vấn đề này xảy ra

```mermaid
flowchart LR
  K[Khách] --> W[Web :5170]
  W -->|trang chủ, đặt hàng| O[Ordering :5171]
  O --> DB[(PostgreSQL<br/>pool 30 connection)]
  O -->|chỉ khi đặt hàng| P[Payment :5172]
  P -->|tối đa 10 phiên| B[Ngân hàng giả lập]
```

Ordering viết theo cách rất tự nhiên: mở transaction, ghi đơn, gọi Payment, rồi commit. "Một transaction thì không bao giờ có đơn chưa trả tiền."
Nhưng connection database bị **giữ suốt lúc chờ Payment**.
**Little's law** cho biết cần bao nhiêu connection: *số việc đang dở = tốc độ đến × thời gian mỗi việc*.

- Bình thường: 40 đơn/giây × 0,1 giây = 4 connection.
- Thứ Sáu: 40 đơn/giây × 5 giây = **200** connection, trong khi pool có 30.

Pool cạn thì **mọi** trang cần database đều xếp hàng, kể cả trang chủ (nó chỉ đếm số đơn đang chờ). Đó là **cascading failure**: phần hỏng kéo
phần lành hỏng theo.
Vì vậy service **chậm** nguy hiểm hơn service **chết**. Chết thì lời gọi lỗi ngay và trả lại tài nguyên. Chậm thì mỗi lời gọi cầm tài nguyên mà
không ai báo lỗi, nên dashboard lỗi vẫn xanh.
Code `async` không cứu được: thread rảnh, nhưng connection, bộ nhớ và chỗ trong pool vẫn có hạn.

## 🛠️ Giải quyết

Bật PostgreSQL của lab (cổng 20700), đứng ở thư mục lab:

```powershell
docker compose up -d --wait
```

Vào `start/`. Xem sự cố trước (công cụ tự bật ba service, tạo tải, rồi tắt chúng), sau đó chạy test. Lúc đầu 22/34 test đỏ:

```powershell
dotnet run -c Release --project src/ShopFlow.Load -- incident 0
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `RequestBudget.cs` | Ngân sách thời gian đi theo request qua mọi service |
| 2 | `CallProtection.cs` | Timeout cho từng lần thử và cho cả lời gọi |
| 3 | `CallProtection.cs`, `RetryBudget.cs` | Retry có backoff, jitter và retry budget |
| 4 | `CallProtection.cs` | Bulkhead và circuit breaker |
| 5 | `ChargePayment.cs` | Thu tiền idempotent |
| 6 | `ProviderGate.cs` | Load shedding, bỏ việc đã hết hạn |
| 7 | `PlaceOrder.cs`, `PendingPayments.cs` | Lưu đơn trước, thu tiền sau |

### 1. Ngân sách timeout cho cả chuỗi (TODO 1, 2)

Ba service tự đặt timeout riêng thì khách đã đóng trang mà phía sau vẫn làm. Thay vào đó, Web đặt **một** ngân sách 2,5 giây; mỗi lời gọi mang theo
phần còn lại trong header `X-Budget-Ms`:

Web 2.500 ms → Ordering còn khoảng 2.490 → Payment nhận 1.000 (timeout của một lần thử) → lần thử thứ hai nhận phần còn lại, nhỏ hơn.

- Truyền **số mili-giây còn lại**, không truyền giờ đồng hồ: đồng hồ hai máy không bao giờ khớp hẳn. gRPC làm giống vậy (Lab 05).
- Service được **rút ngắn** ngân sách, không được kéo dài.
- Hết ngân sách thì `CancellationToken` của request bị huỷ, các việc đang chờ tự dừng. Vì vậy phải truyền `ct` xuống tận cùng.
- Giữ lại 200 ms để Ordering còn kịp trả lời khách sau khi Payment không trả lời.

### 2. Retry đúng chỗ, đúng lúc (TODO 3)

Retry chữa lỗi **ngẫu nhiên và ngắn**. Nó không chữa được chậm. Các quy tắc trong `Retry()`:

| Quy tắc | Vì sao |
|---|---|
| Chờ lâu dần (exponential backoff) + ngẫu nhiên (jitter) | Để các client không quay lại cùng một lúc |
| **Retry budget 10%**: mỗi lần gọi đầu góp 0,1 token, mỗi lần retry tốn 1 token | Mọi thứ đều lỗi thì tải chỉ tăng khoảng 10%, không tăng gấp ba |
| Không retry khi nhận `503` + `Retry-After` | Payment nói "tôi đầy rồi", gọi lại ngay chỉ làm nó đầy thêm |
| Không retry khi sắp hết ngân sách | Khách sẽ không thấy kết quả đó |
| **Chỉ Ordering retry**, và chỉ an toàn sau khi thu tiền đã idempotent | Xem Break 1 và bước 4 |

### 3. Bulkhead và circuit breaker (TODO 4)

- **Bulkhead** (vách ngăn tàu): tối đa 15 lời gọi Payment cùng lúc. Lời gọi thứ 16 bị từ chối **ngay**, nên còn khoảng một nửa pool cho các trang
  khác. Nó có tác dụng từ giây đầu tiên.
- **Circuit breaker** (cầu dao): trong 5 giây có từ 10 lời gọi và một nửa bị lỗi thì ngừng gọi 3 giây, rồi cho **một** lời gọi đi thử. Payment được nghỉ,
  khách nhận câu trả lời ngay.

Thứ tự các lớp, từ ngoài vào trong: `bulkhead → timeout tổng → retry → breaker → timeout từng lần`. Breaker nằm trong retry nên đếm từng lần thử, và
nằm ngoài timeout vì **không có timeout thì breaker không bao giờ thấy "chậm"**: chưa có lời gọi nào lỗi cả.

### 4. Thu tiền idempotent (TODO 5)

Timeout có nghĩa là **không biết**, không phải "chưa trừ tiền". Muốn gọi lại thì gọi hai lần cũng chỉ được trừ một lần (Lab 04):

- `PUT /payments/{orderId}`: mã đơn là khoá. Đã thu rồi thì trả lại biên lai cũ; khác số tiền thì `422`.
- Hai lần thử chạy cùng lúc đều thấy database trống. Vì vậy gửi mã đơn làm idempotency key **cho cả ngân hàng**.
- Khi đã gọi ngân hàng thì không huỷ giữa chừng nữa, và ghi lại kết quả dù người gọi đã bỏ đi.

### 5. Load shedding: biết từ chối (TODO 6)

Ngân hàng cho 10 phiên cùng lúc. Người thứ 11 phải xếp hàng trong Payment. Hàng dài vô hạn thì ai cũng chờ quá hạn, và Payment bận phục vụ toàn người
đã bỏ đi. Vì vậy hàng chờ chỉ có 20 chỗ, đầy thì trả `503` + `Retry-After` ngay; ai hết ngân sách thì tự rời hàng.

### 6. Fallback có nghĩa nghiệp vụ (TODO 7)

Bốn lớp đầu cứu trang chủ, nhưng khách vẫn không mua được. Linh chốt: **nhận đơn, thu tiền sau**.

1. Lưu đơn "chờ thanh toán" rồi **trả connection**.
2. Gọi Payment. Có kết quả thì ghi vào đơn: `201` hoặc `402`.
3. Không biết kết quả thì trả `202 Accepted`. Worker `PendingPayments` thu tiền sau, cùng mã đơn, mỗi lúc tối đa 4 đơn để không đè Payment vừa khoẻ lại.
4. Thẻ bị từ chối là câu trả lời rõ ràng, **không** được biến thành "chờ thanh toán". Kho không giao đơn đang chờ.

### Hedging: chỉ cho việc đọc

Trang xem đơn (`GET /orders/{id}`) thỉnh thoảng rơi vào một replica mệt. **Hedging**: 50 ms chưa có trả lời thì gửi thêm một request giống hệt, lấy câu nào
đến trước. Code có sẵn trong `WebApp.cs` (`AddStandardHedgingHandler`), tối đa **một** request thêm.
Chỉ dùng cho việc đọc hoặc việc idempotent. Client đặt hàng là client khác và không hedge. Chọn thời điểm quanh p95: sớm hơn thì tải tăng nhiều.

### 7. Đo từng lớp

Mỗi mức gồm lớp đó và mọi lớp trước nó. Cả bảng mất khoảng 3 phút. Thay `incident` bằng `flaky` (lỗi ngẫu
nhiên) hoặc `hedge` (lần đọc chậm) để chạy hai thí nghiệm còn lại:

```powershell
dotnet run -c Release --project src/ShopFlow.Load -- incident
```

### 📏 Số đo

Đo ngày 25/12/2026: Windows 11, ba service bản Release, PostgreSQL 17 trong Docker. Mỗi giây 100 lượt mở trang chủ và 40 lượt đặt hàng; khách bỏ đi sau
5 giây. Số liệu của **10 giây ngân hàng cần 5 giây cho mỗi giao dịch**, 3 lần chạy, ghi thấp nhất – cao nhất. Máy còn chạy việc khác lúc đo.

| Mức (cộng dồn) | Trang chủ dưới 1 giây | Trang chủ p50 | Checkout được nhận | Checkout p50 | Lời gọi tới Payment |
|---|---|---|---|---|---|
| 0. Không có gì | **7,6 – 9,3%** | 4.264 – 4.299 ms | 12,6 – 15,2% | 5.004 – 5.008 ms | 231 – 238 |
| 1. + ngân sách timeout | 30,4 – 32,4% | 1.319 – 1.386 ms | 19,2 – 19,7% | 2.057 – 2.121 ms | 337 – 338 |
| 2. + retry có budget | 21,6 – 21,9% | 1.548 – 1.557 ms | 19,8 – 20,0% | 2.301 – 2.306 ms | 355 – 357 |
| 3. + bulkhead | **100%** | 2 ms | 3,7 – 3,8% | 3 – 5 ms | 150 – 151 |
| 4. + circuit breaker | 100% | 2 – 4 ms | 0,0 – 0,2% | 3 – 8 ms | **59 – 62** |
| 5. + load shedding | 100% | 2 – 7 ms | 0,0 – 0,2% | 3 – 16 ms | 62 – 66 |
| 6. + lưu trước, thu tiền sau | 100% | 2 – 16 ms | **100%** | 5 – 37 ms | 58 – 62 |

Đọc bảng này:

- **Mức 1 chưa đủ.** Timeout 1 giây × 40 đơn/giây = 40 connection, vẫn hơn 30. Timeout chỉ cứu được khi *tốc độ × timeout* nhỏ hơn pool.
- **Mức 2 làm trang chủ tệ hơn một chút.** Retry không chữa được chậm. Nhờ budget, lời gọi chỉ tăng 5 – 6%.
- **Mức 3 cứu trang chủ**, và gần như mọi checkout bị từ chối ngay. Mức 4 cho Payment nghỉ: ít lời gọi hơn một nửa.
- **Mức 5 không đổi gì ở đây**: bulkhead đã chỉ cho 15 lời gọi, hàng chờ không bao giờ đầy. Giá trị của nó thấy ở Break 2.
- **Chỉ mức 6 bán được hàng.** Mọi checkout trong 10 giây đó là "chờ thanh toán". Lúc ngừng tải còn 305 – 390 đơn chờ, 10 – 13 giây sau hết sạch. p99 vẫn
  2.137 – 2.313 ms: những khách đầu tiên, trước khi breaker mở.
- **Nếu chỉ được làm một việc:** bỏ hết các lớp, chỉ lưu đơn trước rồi trả connection (`incident save-first-only`), trang chủ đã 100% dưới 1 giây. Nhưng
  checkout vẫn chỉ được 13,2 – 14,0%. Sửa thiết kế trước, thêm lớp bảo vệ sau.

| Thí nghiệm khác | Không có | Có |
|---|---|---|
| Lỗi ngẫu nhiên 5% (`flaky`, 3 lần × 600 đơn) | 3,84 – 7,17% checkout lỗi | **0 lỗi**, tốn 626 – 632 lời gọi thay vì 600 |
| 3% lần đọc mất 500 ms (`hedge`, 3 lần × 2.000 trang) | p99 508 – 511 ms | p99 **57 – 148 ms**, thêm 3,1 – 5,3% lượt đọc |

Hedging cũng có mặt trái: ở một lần chạy thử, có lẽ vì CPU đang bận, đa số lần đọc chậm hơn 50 ms, nên 2.005 trang thành 3.638 lượt đọc và chỉ 11,4% trang
trả được. Ba lần đo ở trên không lặp lại chuyện này, nhưng đó đúng là kiểu lỗi cần đề phòng.

## ⚖️ So sánh phương án

**Đặt retry ở đâu?** Chỉ chọn **một** nơi, vì số lần thử nhân với nhau.

| Nơi | Được | Cái giá |
|---|---|---|
| Trình duyệt / app | Chịu được mạng di động chập chờn | Làm lại cả chuỗi; không kiểm soát được bản app cũ |
| Gateway (Lab 06) | Một chỗ cấu hình | Không biết request nào idempotent; làm lại phần đã xong |
| **Service gọi trực tiếp** (lab này) | Biết nghiệp vụ, có idempotency key, có fallback | Mỗi ngôn ngữ, mỗi team phải làm đúng |
| Service mesh (Lab 31) | Không sửa code, chung cho mọi ngôn ngữ | Chỉ thấy HTTP; rất dễ cộng thêm vào retry có sẵn trong code |

**Chọn lớp nào cho vấn đề nào?**

| Vấn đề | Lớp giúp được | Lớp không giúp |
|---|---|---|
| Lỗi lẻ tẻ, hết ngay | Retry | Bulkhead, breaker |
| Dependency chậm | Timeout + bulkhead + breaker | Retry (còn làm nặng thêm) |
| Mình bị gọi quá nhiều | Load shedding, deadline | Breaker ở phía mình |
| Một số ít lần đọc rất chậm | Hedging | Breaker |
| Khách vẫn phải mua được | Fallback nghiệp vụ, hoặc chuyển sang event (Lab 08) | Mọi lớp kỹ thuật còn lại |

**Dùng `AddStandardResilienceHandler()` cho nhanh?** Đủ tốt cho việc đọc. Cần sửa hai chỗ: mặc định nó retry **cả POST**, và timeout tổng 30 giây là quá dài cho
một trang web. Nó cũng không có retry budget và không truyền deadline.

**Khi nào không cần:** một ứng dụng gọi một dependency mà trang nào cũng cần thì bulkhead và breaker không bảo vệ được gì: dependency hỏng là hỏng hết.
Tải thấp, công cụ nội bộ: **timeout hợp lý** và một lần retry cho việc đọc là đủ. Riêng timeout thì lúc nào cũng cần.

Quyết định đầy đủ: [ADR-008](solution/docs/ADR-008-one-tier-retries-order-first.md).

## 💥 Break & Fix

### Break 1: ba tầng, mỗi tầng thử 3 lần

Team nào cũng cẩn thận: Web thử 3 lần, Ordering 3 lần, Payment 3 lần. Ngân hàng đang lỗi, và **một** khách bấm **một** lần:

```powershell
dotnet run -c Release --project src/ShopFlow.Load -- multiply
```

Ngân hàng nhận **27** lời gọi, khách thấy `503`. Khi chỉ Ordering thử 3 lần: **3** lời gọi, khách nhận `202` (đơn chờ thanh toán).
3 × 3 × 3 = 27: ngân hàng đang yếu nhất thì có thể nhận tải gấp 27 lần.
**Fix:** một tầng retry. Tầng khác nhận lỗi thì chuyển lên, hoặc trả kết quả giảm cấp.

### Break 2: ngân hàng khoẻ lại, shop vẫn chết

Cấu hình như Break 1, thêm hai thói quen phổ biến: không truyền deadline, hàng chờ không giới hạn. Ngân hàng chậm **8 giây** rồi bình thường trở lại. Tải
không đổi, 40 đơn/giây, chưa tới một nửa sức của ngân hàng (100 đơn/giây):

```powershell
dotnet run -c Release --project src/ShopFlow.Load -- metastable
```

Một trong 3 lần chạy (hai lần kia giống về hình dạng), mỗi dòng là 2 giây:

| Giai đoạn | Khách bấm | Trả lời tốt | Lời gọi tới Payment | Hàng chờ |
|---|---|---|---|---|
| Bình thường | 80 | 80 | 81 | 0 |
| Ngân hàng chậm, giây thứ 8 | 80 | 0 | 522 | 1.269 |
| Ngân hàng **khoẻ lại**, 2 giây sau | 80 | **0** | 683 | 1.950 |
| Khoẻ lại được 14 giây | 80 | **0** | 721 | 5.173 |
| Restart Payment, 2 giây đầu | 80 | 124 | 903 | 587 |
| Restart được 10 giây | 80 | **36** | 577 | 1.606, lại tăng |
| Đóng cửa, chờ khách ra hết, restart, mở lại | 80 | 74 – 82 | 80 | **0** |

Cùng cấu hình, cùng tải, mà hệ thống có **hai trạng thái đều bền**: khoẻ và chết. Đó là **metastable failure**. Vòng luẩn quẩn:
hàng chờ dài hơn timeout nên câu trả lời nào cũng tới trễ → trễ thì retry, 80 lượt bấm thành khoảng 720 lời gọi trong khi ngân hàng chỉ làm được 200 giao dịch
mỗi 2 giây → Payment dành toàn bộ sức cho người đã bỏ đi, hàng chờ dài thêm.

Tệ nhất: **539 – 573 đơn đã bị trừ tiền** mà khách không nhận được câu trả lời tốt. Đó là các cuộc gọi của anh Nam.
**Cái gì đưa nó về?** Restart xoá hàng chờ, nhưng retry đang chờ ở tầng trên đổ xuống và hàng chờ lại dài ra. Phải **cắt tải**: ngừng nhận khách, đợi retry
cạn, xoá hàng chờ, rồi mở lại.

**Fix:** với đủ các lớp, cùng sự cố đó cho kết quả: checkout vẫn được nhận suốt, hàng chờ không quá 15, 4 giây sau khi ngân hàng khoẻ thì đơn chờ đã được thu tiền
đều, 0 đơn "trừ tiền mà báo lỗi", không ai phải restart. Ba thứ phá vòng luẩn quẩn: deadline (không làm việc cho người đã đi), hàng chờ ngắn, retry một tầng có budget.

## 🔭 Quan sát

Trong lúc một thí nghiệm đang chạy, mở terminal khác:

```powershell
Invoke-RestMethod http://localhost:5172/stats
(Invoke-RestMethod http://localhost:5171/stats).unknown
```

- Lệnh đầu: `waiting` (độ dài hàng chờ), `shed` (bị từ chối), `expired` (rời hàng vì hết hạn), `providerCalls` so với `charges`.
- Lệnh sau: vì sao Payment không cho kết quả: `timeout`, `BrokenCircuitException`, `RateLimiterRejectedException` (bulkhead đầy) hay `HTTP 503`.
- Trên hệ thật, Polly tự phát metric `resilience.polly.strategy.events` (meter `Polly`). Đặt cảnh báo cho: **tỷ lệ retry / lần gọi đầu**, breaker mở, bulkhead từ
  chối, độ dài hàng chờ, số đơn chờ thanh toán lâu nhất. Lab 20 dựng dashboard.
- Đừng chỉ nhìn tỷ lệ lỗi hay latency trung bình. Trong sự cố này trang chủ không trả lỗi, nó chỉ chậm.
- Công cụ đo dùng **open-loop**: khách đến đều đặn dù shop chưa trả lời khách trước. Kiểu "16 người dùng, ai xong mới gọi tiếp" tự chậm lại theo shop và giấu
  mất sự cố.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 34/34 xanh.
- [ ] `incident 6`: trang chủ gần như 100% dưới 1 giây, 100% checkout được nhận, và sau đó không còn đơn chờ.
- [ ] `multiply`: 27 lời gọi, rồi còn 3.
- [ ] `metastable`: phần "All layers on" tự hồi phục, không cần restart.
- [ ] Giải thích được vì sao breaker cần timeout, và vì sao timeout khi thu tiền không phải là "thất bại".
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (xoá container **và** dữ liệu của lab):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Vì sao một service chậm nguy hiểm hơn một service chết?</summary>

Chết thì lời gọi lỗi ngay và trả lại tài nguyên. Chậm thì mỗi lời gọi giữ connection, bộ nhớ, chỗ trong pool. Theo Little's law, latency tăng 50 lần thì số việc
đang dở cũng tăng 50 lần, tới khi pool chung cạn và phần không liên quan cũng dừng.
</details>

<details><summary>2. Khi nào không được retry?</summary>

Lỗi vĩnh viễn (4xx, thẻ bị từ chối). Thao tác không idempotent. Server nói đang quá tải. Hết ngân sách thời gian. Một tầng khác đã retry. Và khi phần lớn lời
gọi đều lỗi: đó là lúc retry budget phải chặn lại.
</details>

<details><summary>3. Thiết kế timeout cho chuỗi 4 service thế nào?</summary>

Bắt đầu từ thời gian khách chịu chờ, đặt ở service đầu tiên, truyền phần còn lại xuống. Mỗi service lấy số nhỏ hơn giữa ngân sách nhận được và giới hạn của mình.
Timeout của một lần thử chọn theo percentile của service phía sau, ví dụ p99,9. Chừa lại thời gian để trả lời khi lời gọi thất bại.
</details>

<details><summary>4. Circuit breaker và bulkhead khác nhau chỗ nào, cần cả hai không?</summary>

Bulkhead giới hạn số lời gọi cùng lúc, có tác dụng ngay. Breaker cần đủ lỗi mới mở, sau đó không gọi nữa. Bulkhead bảo vệ mình; breaker còn cho phía kia thời gian
hồi phục. Amazon thận trọng với breaker vì nó thêm một trạng thái khó test, và chọn giới hạn retry bằng token bucket.
</details>

<details><summary>5. Nguyên nhân gốc đã hết mà hệ thống vẫn chết. Vì sao và làm gì?</summary>

Đó là metastable failure: retry và hàng chờ do sự cố sinh ra đủ để giữ hệ thống quá tải. Giảm mạnh tải hoặc tắt retry, xoá hàng chờ, rồi mở lại dần. Restart mà
không giảm tải thì thường chết lại. Phòng trước bằng deadline, hàng chờ ngắn, retry một tầng có budget.
</details>

<details><summary>6. Gọi cổng thanh toán bị timeout, bạn trả lời khách thế nào?</summary>

Kết quả là "không biết". Lưu đơn ở trạng thái chờ thanh toán, nói thật với khách, rồi hỏi lại với cùng idempotency key tới khi có kết quả. Không tạo giao dịch mới và
không báo "thất bại".
</details>

**STAR mẫu:** *S* — ngân hàng trả lời chậm 5 giây, vài phút sau cả trang chủ cũng treo, và không tự hồi phục. *T* — ngân hàng chậm thì khách vẫn xem và đặt được
hàng, không trừ tiền hai lần. *A* — tái hiện sự cố dưới tải, tìm ra connection database bị giữ trong lúc chờ Payment; lưu đơn trước rồi mới gọi; thêm ngân sách
timeout, bulkhead, breaker, retry một tầng có budget; thống nhất với PO trạng thái "chờ thanh toán"; đo lại sau từng lớp. *R* — trang chủ dưới 1 giây từ 8% lên 100%,
checkout được nhận từ khoảng 13% lên 100%, hệ thống tự hồi phục thay vì phải restart. *(Khi kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [Addressing Cascading Failures – Google SRE](https://sre.google/sre-book/addressing-cascading-failures/) — vì sao quá tải lan ra, deadline propagation, các bước xử lý khi đang cháy.
- ⭐ [Timeouts, retries, and backoff with jitter – AWS](https://aws.amazon.com/builders-library/timeouts-retries-and-backoff-with-jitter/) — chọn timeout, vì sao retry là "ích kỷ".
- [Handling Overload – Google SRE](https://sre.google/sre-book/handling-overload/) — đọc mục "Deciding to Retry": retry budget 10% và quy tắc một tầng.
- [Build resilient HTTP apps – .NET](https://learn.microsoft.com/en-us/dotnet/core/resilience/http-resilience) — standard handler, hedging handler và giá trị mặc định.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `Something already answers on http://localhost:517x` | Lần chạy trước bị tắt ngang, service còn sống | `Get-NetTCPConnection -LocalPort 5172 -State Listen`, rồi `Stop-Process -Id` đúng PID đó |
| `Payment did not start. Is PostgreSQL running?` | Chưa bật container của lab | `docker compose up -d --wait` |
| `port is already allocated` (20700) | Cổng đang bị dùng | Đổi cổng trong `docker-compose.yml` và trong hai `appsettings.json`; đặt biến `LAB07_SERVER` cho công cụ tải |
| Breaker không mở dù Payment rất chậm | Thiếu timeout từng lần thử | TODO 2 trước, TODO 4 sau |
| Test `All_attempts_together…` đỏ, lời gọi treo | `TimeoutGenerator` trả về 0; Polly hiểu là không có timeout | Dùng `TimeLeft()`, không bao giờ nhỏ hơn 1 ms |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
