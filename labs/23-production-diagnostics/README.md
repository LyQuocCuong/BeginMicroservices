# Lab 23 — Chẩn đoán production 🔥: "chạy vài tiếng là chậm, restart thì hết"

> Module 4 – Vận hành · ~4 giờ · Yêu cầu: Docker (~300 MB RAM trống), nên làm Lab 21 và 22 trước · Jira: [`TECH-237`](https://henryit.atlassian.net/browse/TECH-237)

## 🎫 Ticket

**SF-4230** · Người yêu cầu: **Khoa (SRE)** · Ưu tiên: **Critical** · Hạn: cuối tuần này

> **Khoa:** ba tuần nay, cứ sau khoảng sáu tiếng thì p99 trang sản phẩm nhảy từ 200 ms lên hơn 4 giây. Restart là hết, nên ca trực cứ restart. Tôi có **bốn** bản phát hành, bản nào cũng dính, mà tôi nghi mỗi bản một kiểu.
> **Hà (dev):** test xanh, review qua, máy em chạy cả buổi không sao. Mỗi bản chỉ thêm đúng một dòng vào trang sản phẩm mà.
> **Khoa:** lần này đừng đoán. Tôi muốn bốn bản postmortem, mỗi khẳng định có số hoặc stack đi kèm.

**Nhiệm vụ:** chẩn đoán bốn bản `amber`, `blue`, `coral`, `dune` **từ bên ngoài**, sửa, rồi viết postmortem.

> 🔒 **Luật chơi:** đừng mở `Releases/*.cs`, `EveningTests.cs` hay `solution/` trước khi bạn đã viết ra nguyên nhân kèm bằng chứng. Trong bài này mọi chỗ có đáp án đều được gấp lại. Mở code đọc thì năm phút là xong, và bạn không học được gì.

## 🔍 Vì sao vấn đề này xảy ra

Bốn lỗi khác nhau, nhưng có chung một kiểu: **mỗi request để lại một ít, hoặc giữ một thứ hơi lâu**. Một request thì không ai thấy. Vài nghìn request thì chạm trần, và trần đó không nằm trên dashboard CPU.

Vì sao máy dev không thấy?

| | Máy dev | Production |
|---|---|---|
| CPU | 32 luồng, thread pool bắt đầu với 32 thread | Container 2 CPU, bắt đầu với 2 |
| RAM | 32 GB, không giới hạn | Vài trăm MB, có giới hạn |
| Thời gian chạy | 10 phút giữa hai lần F5 | Vài ngày |
| Dữ liệu | 5 sản phẩm quen thuộc | Có cả sản phẩm lạ, hiếm khi ai mở |

```mermaid
flowchart LR
  D[Drill: khách tới đều đặn] --> S["shop<br/>2 CPU, heap 200 MB<br/>bản amber / blue / coral / dune"]
  S -->|pool 20 kết nối| DB[(PostgreSQL)]
  S -->|luôn mất 200 ms| R([Service đánh giá])
  F([Feed giá]) -->|20.000 giá mới mỗi giây| S
  T["dotnet-counters, stack, gcdump, dump, trace"] -.->|diagnostic port| S
```

`Drill` nén thời gian: một giây ở đây bằng vài phút của shop. 20 giây đầu là buổi chiều (30 trang mỗi giây), sau đó là buổi tối (120).

## 🛠️ Giải quyết

Đứng ở `start/`. Bật database và cài công cụ. Chúng nằm trong `dotnet-tools.json` của lab, không cài lên máy bạn:

```powershell
docker compose up -d --wait
```

```powershell
dotnet tool restore
```

| TODO | File | Việc |
|---|---|---|
| 1–4 | `docs/postmortems/*.md` | Chẩn đoán và viết postmortem cho từng bản |
| 1–4 | `Shop/Releases/*.cs` | Sửa, **sau khi** đã có bằng chứng |

`dotnet test` lúc đầu **8/16** đỏ: bốn bản không qua nổi một buổi tối, và bốn postmortem còn trống.

### Bước 1: nhìn từ ngoài, phân loại

Chạy bản khoẻ trước để biết "bình thường" là gì, rồi tới từng bản bệnh:

```powershell
dotnet run -c Release --project src/ShopFlow.Drill -- run healthy 60
```

```powershell
dotnet run -c Release --project src/ShopFlow.Drill -- run blue 60
```

Chưa cần công cụ nào, bảng triệu chứng đã loại được nửa số giả thuyết:

| CPU | Độ trễ | RAM | Nghĩ tới |
|---|---|---|---|
| Thấp | Tăng vọt | Ổn | Mọi người đang **đợi**: thread, kết nối, khoá, service khác |
| Thấp | Là một **số tròn** (5.00x ms) | Ổn | Timeout trong cấu hình. Tìm xem ai đặt số đó |
| Cao | Tăng dần | Răng cưa | Mỗi request làm việc **ngày càng nhiều**, hoặc GC |
| Tăng dần | Vẫn tốt | Chỉ đi lên | Rò rỉ. Độ trễ đẹp cho tới phút cuối |

**Bẫy: tin vào exception.** Có bản *không* hề có lỗi database mà vẫn ném ra hàng nghìn lỗi "connection pool has been exhausted". Exception cho biết **ai ngã**, không cho biết ai đẩy.

### Bước 2: giữ hiện trường

Khách đang kêu thì ai cũng muốn restart. Restart chữa cho khách và **xoá sạch bằng chứng**. Thoả thuận của lab ([ADR-024](solution/docs/ADR-024-keep-the-evidence-before-you-restart.md)): một phút lấy bằng chứng, rồi mới restart.

### Bước 3: đúng công cụ cho đúng câu hỏi

`Drill` in ra process id. Mở terminal thứ hai, cũng ở `start/`, và đợi tới lúc triệu chứng xuất hiện:

| Câu hỏi | Lệnh | Giá phải trả |
|---|---|---|
| Cái gì đang cạn? | `dotnet dotnet-counters monitor -p <pid> --counters System.Runtime,Npgsql` | Gần như không |
| Các thread đang đứng ở đâu? | `dotnet dotnet-stack report -p <pid>` | Rất ít |
| Cái gì chiếm bộ nhớ? | `dotnet dotnet-gcdump report -p <pid>` | Một lần gen2 GC, process **dừng lại** |
| Thời gian đi đâu? | `dotnet dotnet-trace collect -p <pid> --duration 00:00:10` | Vài phần trăm, file lớn |
| **Ai** đang giữ object này? | `dotnet dotnet-dump collect -p <pid>`, rồi `analyze` | Process dừng, file bằng cả RAM, chứa mọi bí mật |

Đi từ trên xuống: rẻ trước, đắt sau. Với bộ nhớ thì lấy gcdump **hai lần**, cách nhau 30 giây. Một lần chỉ cho thấy cái gì *lớn*. Hai lần mới cho thấy cái gì đang *lớn lên*.

**Bẫy của `dotnet-counters collect`:** trong file CSV, `thread.count` và `queue.length` được ghi theo kiểu `/ 1 sec`, tức là **thay đổi** trong giây đó. Thấy `4` nghĩa là mỗi giây thêm 4 thread, không phải có 4 thread.

### Bước 4: viết postmortem

Mẫu ở [`docs/postmortems/`](start/docs/postmortems/). Hai phần hay bị bỏ qua:

- **Giả thuyết sai đã loại.** Người sau sẽ nghĩ đúng như bạn lúc đầu, hãy tiết kiệm cho họ một tiếng.
- **Vì sao không ai thấy.** "Dev bất cẩn" không phải nguyên nhân, vì không sửa được. "Review không có cách nào thấy event này không được huỷ" thì sửa được.

### Bước 5: để máy lấy bằng chứng lúc 3 giờ sáng

`dotnet-monitor` nằm chờ, và khi một counter vượt ngưỡng thì tự lấy dump. Luật ở [`monitor.json`](solution/monitor.json). Bật nó ở terminal thứ hai **trước**, rồi mới chạy `Drill`:

```powershell
dotnet dotnet-monitor collect --diagnostic-port "\\.\pipe\shopflow-lab23" --configuration-file-path monitor.json --no-auth --no-http-egress --urls http://localhost:5331
```

Kết quả ở thư mục `out/`, không ai phải bấm gì:

| Bản | Luật đã nổ | Bằng chứng | Mở bằng |
|---|---|---|---|
| `blue` | Hàng đợi thread pool trên 20 suốt 5 giây | Dump nhỏ, 2,5 MB | `dotnet dotnet-dump analyze <file>`, rồi gõ `clrstack -all` |
| `amber` | Heap trên 60 MB suốt 5 giây | gcdump, 1 MB | `dotnet dotnet-gcdump report <file>` |

Mỗi luật có `ActionCount: 1`, để công cụ chẩn đoán không tự làm service sập thêm. Ngưỡng cũng phải thử: bản đầu của lab đặt 100 MB, và nó im lặng suốt 60 giây.

`--no-auth` chỉ dùng trên máy bạn. Trên production, ai gọi được `dotnet-monitor` là lấy được dump, tức là lấy được mọi mật khẩu trong bộ nhớ.

### 📏 Số đo

Đo ngày 2026-12-27: Windows 11, .NET 10.0.16, bản Release; shop chạy như một process với 2 CPU và heap tối đa 200 MB, PostgreSQL 17 trong Docker, 20.000 giá mới mỗi giây. Mỗi bản chạy một lần, 60 giây. Số của bạn sẽ khác, **hình dạng** thì không.

**Triệu chứng ở giây 55:**

| Bản | p50 | p99 | Lỗi | CPU | RAM | Diễn biến |
|---|---|---|---|---|---|---|
| `healthy` | 1 ms | 1 ms | 0% | 1% | 71 MB | Phẳng |
| `amber` | 1 ms | 3 ms | 0% | 34% | 196 MB | Độ trễ đẹp, RAM tăng 3 MB mỗi giây. Process **chết ở giây 97** |
| `blue` | 8,4 giây | 10 giây | 73% | 4% | 193 MB | Khoẻ tới giây 20, sập trong 15 giây |
| `coral` | 5.003 ms | 5.017 ms | 100% | 5% | 143 MB | Hoàn hảo tới khoảng giây 30, rồi chết hẳn |
| `dune` | 5,7 giây | 6,1 giây | 31% | 55% | 235 MB | Chậm **dần dần** từ giây 25 |

**Sau khi sửa, cùng một buổi tối:**

| Bản | p50 | p99 | Lỗi | CPU | RAM |
|---|---|---|---|---|---|
| `amber` | 1 ms | 2 ms | 0% | 2% | 71 MB |
| `blue` | 206 ms | 217 ms | 0% | 1% | 80 MB |
| `coral` | 2 ms | 2 ms | 0% | 1% | 71 MB |
| `dune` | 1 ms | 2 ms | 0% | 1% | 73 MB |

`blue` vẫn mất 206 ms, vì service đánh giá mất 200 ms. Sửa thread không làm người khác nhanh hơn. Cache hoặc tải phần đó sau là việc của ticket khác (Lab 13, Lab 06).

*Các con số trong postmortem lấy từ những lần chạy có gắn công cụ, nên lệch một chút so với bảng này.*

## ⚖️ So sánh phương án

| Lấy bằng chứng | Mạnh | Yếu |
|---|---|---|
| **Theo yêu cầu** (`dotnet-*`) | Không tốn gì khi không dùng, sâu nhất | Phải có người thức, và sự cố phải còn đang diễn ra |
| **Theo điều kiện** (`dotnet-monitor`) | Có bằng chứng lúc 3 giờ sáng, gần như miễn phí | Phải đoán trước ngưỡng. Chỉ thấy điều đã đoán |
| **Liên tục** (Pyroscope, Application Insights Profiler) | So sánh được "tuần này" với "tuần trước khi deploy", không cần tái hiện | Thêm một hệ thống phải vận hành, tốn thêm chút CPU ở **mọi** replica |

Lab chạy thật hai cách đầu. Cách thứ ba chỉ được giới thiệu: agent .NET của Pyroscope là một thư viện native phải tải riêng. Đọc link 📚 nếu bạn muốn thử.

| Restart | Khi nào hợp lý |
|---|---|
| Restart **ngay** | Khách đang mất tiền, và đã có dump từ `dotnet-monitor` |
| **Rút khỏi load balancer**, giữ process sống | Còn replica khác gánh được. Tốt nhất |
| Restart định kỳ mỗi đêm | Chỉ để tạm sống trong lúc sửa, và có ticket với ngày hết hạn |

**Khi nào không cần:**

- **Chậm ngay từ request đầu tiên:** tái hiện được ở máy dev, dùng profiler của Visual Studio hay Rider cho nhanh.
- **Chậm ở một service khác:** trace (Lab 20) chỉ ra ngay. Đừng lấy dump của nạn nhân.
- **Process chết và mất luôn:** không còn gì để gắn công cụ vào. Bật `DOTNET_DbgEnableMiniDump=1` để runtime tự ghi dump lúc chết.
- **Job chạy một phút rồi tắt:** rò rỉ không kịp thành vấn đề.

## 💥 Break & Fix

Bốn lỗi đã có sẵn, bạn không phải tạo thêm. Mỗi phần dưới đây có **gợi ý** trước, **lời giải** sau. Hãy mở từng cái một.

### `amber`

<details><summary>Gợi ý 1</summary>

Khách không phàn nàn gì cả. Cột nào đi lên mà không bao giờ đi xuống? Chạy thử 120 giây.
</details>

<details><summary>Gợi ý 2</summary>

`dotnet dotnet-gcdump report -p <pid>`, hai lần cách nhau 30 giây. Loại object nào tăng? Cột `Object Bytes` là kích thước của **một** object, nên nhân với `Count`. Số lượng đó gần bằng số gì trong bảng của `Drill`?
</details>

<details><summary>🔒 Lời giải</summary>

Event của một singleton giữ mọi object của những request đã xong. Trong dump có 4.477 `LivePrice`, dù mỗi lúc chỉ có vài request. `gcroot` in ra một chuỗi rất dài; hãy đọc **từ dưới lên**:

```text
-> ShopFlow.Shop.PriceFeed
-> System.Action<ShopFlow.Shop.PriceChange>
-> System.Object[]
-> System.Action<ShopFlow.Shop.PriceChange>
-> ShopFlow.Shop.Releases.LivePrice
```

CPU cũng tăng, vì mỗi giá mới gọi tất cả các object bị bỏ quên. **Fix:** `IDisposable` và `-=`. Đầy đủ: [amber.md](solution/docs/postmortems/amber.md).
</details>

### `blue`

<details><summary>Gợi ý 1</summary>

CPU chỉ vài phần trăm. Vậy mọi người đang đợi. Đợi **ở đâu**?
</details>

<details><summary>Gợi ý 2</summary>

`dotnet dotnet-stack report -p <pid>` sau giây thứ 35. Đừng đọc hết. Đếm xem dòng `ShopFlow` nào lặp lại nhiều nhất.
</details>

<details><summary>🔒 Lời giải</summary>

Sync-over-async. 116 trong 125 thread cùng đứng ở `Task.InternalWait` ← `Stars.Average`, tức là `.Result`. Service kia trả lời sau 200 ms như mọi khi, nhưng không còn thread nào để **đọc** câu trả lời. Lỗi "connection pool exhausted" chỉ là hậu quả: không có thread để chạy đoạn code trả kết nối.

**Fix:** `await` suốt đường đi. Tăng `ThreadPool.SetMinThreads` chỉ dời điểm gãy. Đầy đủ: [blue.md](solution/docs/postmortems/blue.md).
</details>

### `coral`

<details><summary>Gợi ý 1</summary>

p50 là 5.00x ms. Ai trong hệ thống này có con số 5 giây?
</details>

<details><summary>Gợi ý 2</summary>

So hai phía. `dotnet-counters` với `Npgsql` cho biết shop nghĩ gì về pool. `pg_stat_activity` (xem 🔭) cho biết PostgreSQL nghĩ gì về **cùng** những kết nối đó.
</details>

<details><summary>🔒 Lời giải</summary>

Rò rỉ kết nối. Shop nói 20 kết nối đang `used`, PostgreSQL nói cả 20 đang `idle`, và câu cuối của tất cả đều là truy vấn tồn kho. Đường `return` sớm của sản phẩm ngừng bán không trả kết nối. Chỉ 1% sản phẩm, nhưng mất là mất luôn.

`dotnet-stack` ở đây **không thấy gì**: các trang chờ bằng `await`, nên không thread nào đứng yên. Không thấy gì cũng là một bằng chứng.

**Fix:** `await using`. Tăng pool lên 100 chỉ làm sự cố đến muộn hơn 5 lần. Đầy đủ: [coral.md](solution/docs/postmortems/coral.md).
</details>

### `dune`

<details><summary>Gợi ý 1</summary>

RAM không chỉ đi lên, nó lên xuống. Có ai đó cấp phát rất nhiều rồi vứt đi ngay.
</details>

<details><summary>Gợi ý 2</summary>

Trong `dotnet-counters`, xem `total_allocated`, `gc.pause.time`, và kích thước heap của từng thế hệ. Thế hệ nào lớn bất thường? Object phải lớn cỡ nào mới vào đó?
</details>

<details><summary>🔒 Lời giải</summary>

Mỗi trang chép toàn bộ lịch sử giá (khoảng 25 MB sau 40 giây) để lấy 20 dòng. Cấp phát 3,4 GB mỗi giây, 54 lần gen2 GC mỗi giây, process đứng yên 41% thời gian. Heap nằm gần hết ở LOH.

**Fix:** giữ đúng thứ trang cần, 20 giá cuối của mỗi sản phẩm. Đổi sang Server GC hay thêm RAM thì chỉ đổi giờ sập. Đầy đủ: [dune.md](solution/docs/postmortems/dune.md).
</details>

## 🔭 Quan sát

PostgreSQL nghĩ gì về các kết nối của shop:

```powershell
docker compose exec postgres psql -U postgres shop -c "select state, count(*), left(query, 60) as query, max(now() - state_change) as since from pg_stat_activity where datname = 'shop' and pid <> pg_backend_pid() group by 1, 3"
```

Xem một luồng counter trực tiếp trong khi `Drill` chạy (thay `<pid>`):

```powershell
dotnet dotnet-counters monitor -p <pid> --counters System.Runtime,Npgsql
```

Trên production không ai ngồi gõ lệnh này. Cũng những metric đó, từ meter `System.Runtime` và `Npgsql`, đi qua OpenTelemetry vào Prometheus (Lab 20), và bốn dòng sau đáng có alert (Lab 21):

| Metric | Đáng lo khi | Lỗi |
|---|---|---|
| `dotnet.thread_pool.queue.length` | Lớn hơn 0 kéo dài | Thread pool starvation |
| `db.client.connection.count{state="used"}` | Bằng `max` kéo dài | Rò rỉ hoặc giữ kết nối lâu |
| `dotnet.gc.last_collection.heap.size` | Đi lên suốt nhiều giờ | Rò rỉ bộ nhớ |
| `dotnet.gc.pause.time` | Trên 10% thời gian | Cấp phát quá nhiều |

## ✅ Kiểm chứng

- [ ] Bốn postmortem của bạn có số hoặc stack cho từng khẳng định, và viết **trước khi** mở lời giải.
- [ ] `dotnet test` trong `solution/`: 16/16 xanh.
- [ ] Chạy lại `Drill` với cả bốn bản đã sửa: p99 vẫn đẹp ở giây 60.
- [ ] Bạn nói được vì sao `dotnet-stack` giải được `blue` mà vô dụng với `coral`.
- [ ] Trong `out/` có một dump mà **không ai** bấm nút lấy.

Dọn dẹp, xoá luôn dữ liệu của lab. File dump chứa cả connection string, nên nhớ xoá thư mục `out/`:

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Kể một lần bạn điều tra lỗi hiệu năng trên production.</summary>

Kể theo thứ tự: triệu chứng, giả thuyết, bằng chứng, nguyên nhân, cách ngăn. Xem STAR bên dưới. Điều người phỏng vấn muốn nghe là bạn **loại** giả thuyết thế nào, không phải bạn đoán trúng nhanh cỡ nào.
</details>

<details><summary>2. Thread pool starvation là gì, nhận ra thế nào?</summary>

Mọi thread của pool đều bị chặn, thường vì `.Result` hoặc `.Wait()`, nên việc mới phải xếp hàng. Dấu hiệu: độ trễ tăng vọt trong khi CPU thấp, số thread tăng chậm và đều, hàng đợi không rỗng. `dotnet-stack` cho thấy hàng loạt thread có cùng một đỉnh. Cách sửa là `await` suốt đường đi, không phải tăng số thread.
</details>

<details><summary>3. .NET có GC, sao vẫn rò rỉ bộ nhớ?</summary>

GC chỉ thu thứ không còn ai tham chiếu. Rò rỉ là khi có ai đó sống lâu mà vẫn giữ tham chiếu: event của singleton, `static` dictionary, cache không giới hạn, timer không dispose. Tôi lấy hai gcdump cách nhau, xem loại nào tăng, rồi dùng `gcroot` để biết ai đang giữ.
</details>

<details><summary>4. "The connection pool has been exhausted": bạn làm gì?</summary>

Chưa tăng pool. Tôi hỏi các kết nối đang làm gì. Database báo `active` thì truy vấn chậm hoặc đang chờ khoá. `idle in transaction` thì có ai gọi ra ngoài trong lúc mở transaction. `idle` trong khi app báo đang dùng thì là rò rỉ. Nếu app cũng không giữ nổi thread thì pool chỉ là nạn nhân.
</details>

<details><summary>5. Chọn dotnet-counters, stack, trace, gcdump hay dump?</summary>

Theo câu hỏi, và từ rẻ tới đắt. Counters: cái gì đang cạn. Stack: thread đứng ở đâu, ngay lúc này. Trace: thời gian đi đâu trong một khoảng, hợp với lỗi chập chờn. Gcdump: loại object nào nhiều, phải trả bằng một lần full GC. Dump: mọi thứ, nhưng process dừng, file lớn và chứa bí mật.
</details>

<details><summary>6. Large Object Heap có gì đặc biệt?</summary>

Object từ 85.000 byte vào thẳng đó, và chỉ được thu trong gen2 GC. Tạo nhiều mảng lớn sống ngắn thì sẽ có rất nhiều full GC. Cách sửa: không chép, xử lý theo dòng, hoặc mượn mảng từ `ArrayPool`.
</details>

<details><summary>7. Lỗi chỉ xảy ra sau sáu tiếng, máy dev không tái hiện được. Bạn làm gì?</summary>

Nén thời gian thay vì ngồi đợi: giới hạn CPU và RAM giống container, rồi tăng tần suất của việc đang nghi ngờ. Song song đó, đặt `dotnet-monitor` trên production với luật theo ngưỡng để lần tới có bằng chứng. Và hỏi: lúc chạy một mình thì thứ gì **khác** với production?
</details>

<details><summary>8. Lấy dump trên production có rủi ro gì?</summary>

Process dừng trong lúc ghi, có thể rớt health check và bị restart giữa chừng. File lớn bằng RAM, dễ đầy disk. Và nó chứa mọi thứ trong bộ nhớ: token, mật khẩu, dữ liệu khách. Vì vậy chỉ lấy ở một replica đã rút khỏi load balancer, lưu nơi có phân quyền, và tự xoá sau vài ngày.
</details>

**STAR mẫu:** *S* — trang sản phẩm chậm dần sau vài giờ, ba tuần liền ca trực chỉ biết restart. *T* — tìm nguyên nhân, không được đoán. *A* — tái hiện với đúng giới hạn CPU và RAM của container, đọc counters thấy CPU thấp mà hàng đợi thread dài, lấy stack và thấy 116 trong 125 thread đứng ở cùng một `.Result`; loại giả thuyết "database" dù có hàng nghìn exception connection pool; sửa bằng `await`, thêm alert cho hàng đợi thread pool và luật tự lấy dump. *R* — ở cùng 120 trang mỗi giây, p99 từ 10 giây còn 217 ms, lỗi từ 73% còn 0; lần sau bằng chứng được lấy tự động. (Đây là số của lab, trên laptop. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [Debug ThreadPool starvation – .NET](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/debug-threadpool-starvation) — cùng quy trình với `blue`, trên một app mẫu khác.
- ⭐ [Async Guidance – David Fowler](https://github.com/davidfowl/AspNetCoreDiagnosticScenarios/blob/master/AsyncGuidance.md) — danh sách những điều nên và không nên làm với `async`.
- ⭐ [Postmortem Culture – Google SRE](https://sre.google/sre-book/postmortem-culture/) — vì sao không đổ lỗi, và thế nào là một bản tốt.
- [Debug a memory leak](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/debug-memory-leak), [Debug high CPU](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/debug-highcpu), [Debug a deadlock](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/debug-deadlock) – .NET — ba bài thực hành kế tiếp.
- [dotnet-dump](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-dump), [dotnet-gcdump](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-gcdump), [dotnet-trace](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-trace) — mọi tham số, kèm cảnh báo về cái giá phải trả.
- [Built-in runtime metrics](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/built-in-metrics-runtime) và [Npgsql metrics](https://www.npgsql.org/doc/diagnostics/metrics.html) — tên metric để đặt alert.
- [Large object heap](https://learn.microsoft.com/en-us/dotnet/standard/garbage-collection/large-object-heap) — giải thích `dune`.
- [Diagnostics in containers](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/diagnostics-in-containers) và [Diagnostic port](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/diagnostic-port) — cần khi lên Kubernetes (Module 5).
- [Collection rules – dotnet-monitor](https://github.com/dotnet/dotnet-monitor/blob/main/documentation/collectionrules/collectionrules.md) — các điều kiện và hành động có sẵn.
- [Pyroscope cho .NET](https://grafana.com/docs/pyroscope/latest/configure-client/language-sdks/dotnet/) — continuous profiling, nếu bạn muốn đi tiếp.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `Port 5330 is taken` | Một `Drill` khác còn chạy | Ctrl+C ở terminal kia |
| `The shop did not start` | PostgreSQL chưa bật | `docker compose up -d --wait` |
| `dotnet-counters` không thấy process | Chạy với user khác, hoặc process đã tắt | Cùng user, lấy lại process id mới nhất |
| `Could not execute because the specified command or file was not found` | Chưa restore, hoặc đứng sai thư mục | `dotnet tool restore` ở `start/` hoặc `solution/` |
| `out/` trống dù `dotnet-monitor` đang chạy | Bật nó **sau** khi counter đã vượt, hoặc chưa đủ 5 giây | Bật trước `Drill`, chạy ít nhất 60 giây |
| `dotnet-dump` báo lỗi `ptrace` trong container | Thiếu quyền | `--cap-add=SYS_PTRACE` |
| `blue` không sập | Máy cho nó nhiều CPU hơn dự tính | Kiểm tra dòng "2 CPUs" của `Drill` |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
