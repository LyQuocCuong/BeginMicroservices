# Lab 14 — Flash sale 🔥: "100 chiếc iPhone, 10.000 người bấm cùng lúc"

> Module 2 – Dữ liệu phân tán · ~5 giờ · Yêu cầu: Lab 08 (event), Lab 13 (Redis), Docker; nên ôn BeginDDD Lab 18 · Jira: [`TECH-228`](https://henryit.atlassian.net/browse/TECH-228)

## 🎫 Ticket

**SF-4141** · Người yêu cầu: **Mai (Marketing)**, **Khoa (SRE)**, **anh Nam (kế toán)** · Ưu tiên: **Critical**

> **Mai:** thứ Sáu mở bán 100 iPhone giá sốc. Lần trước hệ thống bán **137 chiếc**, chị phải xin lỗi 37 người.
> **Khoa:** lần trước database bị khoá 4 phút. Người không mua iPhone cũng không mở nổi trang sản phẩm khác.
> **Anh Nam:** mỗi khách một chiếc. Và hệ thống nói "của bạn" thì sổ sách phải có người đó.

**Nhiệm vụ:** viết bốn cách bán, cho chạy **cùng một kịch bản**, chọn bằng số đo. Rồi làm hỏng từng cách để biết nó để lại gì.

## 🔍 Vì sao vấn đề này xảy ra

Code của đợt trước đọc tồn kho, quyết định, rồi ghi số mới:

```mermaid
sequenceDiagram
  participant A as Khách A (replica 1)
  participant P as PostgreSQL
  participant B as Khách B (replica 2)
  A->>P: SELECT stock → 1
  B->>P: SELECT stock → 1
  A->>P: ghi đơn, stock = 0
  B->>P: ghi đơn, stock = 0
  Note over P: 2 đơn, 1 chiếc. Cột stock nhìn vẫn đẹp
```

Đây là **lost update**: không lỗi, không log, và cột `stock` không tố cáo ai. Muốn biết bán lố phải **đếm đơn**.

`lock` của C# không cứu được: có hai replica, và mỗi process có `lock` riêng. Chỗ chặn phải nằm ở nơi cả hai cùng đi qua.

Chuyện thứ hai, "database khoá 4 phút", là bệnh khác. 10.000 người muốn **một dòng**, nên họ xếp hàng. Câu hỏi là *đứng ở đâu*: nếu mỗi người cầm một connection trong lúc chờ thì pool cạn, và trang không liên quan cũng phải chờ theo.

## 🛠️ Giải quyết

Bật PostgreSQL (cổng 21400) và Redis (21401), đứng ở thư mục lab:

```powershell
docker compose up -d --wait
```

Vào `start/`. Xem lại sự cố (công cụ tự bật hai replica ở cổng 5240 và 5241 rồi tự tắt), sau đó chạy test. Lúc đầu 29/33 test đỏ:

```powershell
dotnet run -c Release --project src/ShopFlow.Load -- rush Naive
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `Desks/RowLockDesk.cs` | Bản 1: khoá dòng |
| 2 | `Desks/OptimisticDesk.cs` | Bản 2: ghi có điều kiện, thua thì đọc lại |
| 3 | `Desks/SaleLock.cs`, `Desks/RedisLockDesk.cs` | Bản 3: khoá Redis + fencing token |
| 4 | `Desks/RedisLuaDesk.cs` | Bản 4: script Lua |
| 5 | `Handover/OrderHandover.cs` | Chuyển đơn từ Redis sang PostgreSQL |
| 6 | `Reconciler.cs` | Đối soát hai bên |
| 7 | `WaitingRoom.cs` | Phòng chờ và thẻ vào cửa |

Mọi bản đều trả lời qua `ISaleDesk.BuyAsync(customerId)`. "Mỗi khách một chiếc" do khoá chính `(item_id, customer_id)` của bảng `purchase` bảo đảm.

### 1. Khoá dòng (pessimistic)

`SELECT … FOR UPDATE` trong transaction: người sau chờ người trước commit. Đúng số lượng, dễ hiểu. Khoá sống bằng transaction, nên quên mở transaction trước câu đọc thì coi như không khoá.

### 2. Ghi có điều kiện (optimistic)

Đọc `stock` và `version` không khoá; ghi kèm `WHERE version = …`. Đổi 0 dòng nghĩa là có người nhanh hơn: **đọc lại và quyết định lại**, vì có thể đã hết hàng. Nhìn thêm `ConditionalDesk` (viết sẵn, bản 2b). Để database tự tính thì không còn khoảng hở nào giữa đọc và ghi:

```sql
WITH taken AS (UPDATE sale_item SET stock = stock - 1 WHERE item_id = $1 AND stock > 0 RETURNING item_id)
INSERT INTO purchase (item_id, customer_id) SELECT item_id, $2 FROM taken RETURNING customer_id
```

### 3. Khoá trong Redis

Khoá này là một **lease**: có hạn, vì người giữ có thể chết. Ba chi tiết hay sai:

- **Lấy khoá và đặt hạn trong một lệnh** (`SET key owner NX PX ms`). Tách hai lệnh mà chết ở giữa thì khoá không bao giờ mở.
- **Chỉ xoá khoá của mình.** Hết hạn rồi mới `DEL` là mở nhầm khoá của người khác. So chủ và xoá trong một script (Redis 8.4+ có sẵn `DELEX key IFEQ owner`).
- **Phát số tăng dần kèm khoá** (fencing token). Vì sao cần: xem Break 1.

### 4. Lua: quyết định trong bộ nhớ Redis

Redis chạy một script từ đầu tới cuối, không ai chen vào. Trong một script: kiểm tra khách, trừ tồn, nhớ người mua, và **ghi đơn vào stream**. Khách nhận `202 Reserved`: "máy là của bạn, sổ sách theo sau". Tên key dạng `sale:{iphone}:stock`. Phần trong ngoặc nhọn (hash tag) giữ mọi key của script trên cùng một node khi dùng Redis Cluster.

### 5. Chuyển đơn sang PostgreSQL

```mermaid
flowchart LR
  K[Khách] --> L[Script Lua<br/>stock − 1, buyers, stream]
  L --> S[(Redis stream<br/>orders)]
  S --> W1[Worker replica 1]
  S --> W2[Worker replica 2]
  W1 & W2 -->|ghi trước, XACK sau| P[(PostgreSQL<br/>purchase)]
  P -. đối soát: tồn = tổng − đã bán .-> L
```

Worker đọc theo **consumer group**: mỗi tin đến một worker và nằm trong danh sách *pending* tới khi được `XACK`. Ghi PostgreSQL trước rồi mới `XACK`, nên tin có thể được xử lý hai lần, và `ON CONFLICT DO NOTHING` làm lần hai vô hại. Worker chết thì worker khác lấy tin bỏ dở bằng `XAUTOCLAIM` sau 5 giây.

### 6. Đối soát, và phòng chờ

**Đối soát** đóng sale trong chốc lát, chuyển nốt stream, so hai bên. Quy tắc duy nhất: **PostgreSQL là sự thật, tồn = tổng − đã bán**.
**Phòng chờ** phát cho mỗi khách một số. Cửa cho 200 người mỗi giây đi qua, tính bằng *số giây từ lúc mở × 200*, nên không cần job nền. Đến lượt thì khách nhận **thẻ có chữ ký và hạn dùng**; nút mua kiểm tra thẻ mà không hỏi Redis hay database. Bấm F5 vẫn giữ số cũ. Hết hàng thì cả phòng được báo về ngay.

### 7. Tự tay thử

Mở sale 2 chiếc, bật shop (bản Lua). Ở cửa sổ khác, mua thử với khách 1, lại khách 1, rồi 2 và 3. Khách 3 nhận lỗi 409 (hết hàng). Xong thì Ctrl+C để trả cổng cho các thí nghiệm khác:

```powershell
dotnet run --project src/ShopFlow.Load -- open 2
dotnet run --project src/ShopFlow.FlashSale
```

```powershell
Invoke-RestMethod -Method Post http://localhost:5240/sale/buy -ContentType application/json -Body '{"customerId":1}'
Invoke-RestMethod http://localhost:5240/sale/status
```

### 📏 Số đo

Đo ngày 26/12/2026: Windows 11, bản Release, hai replica (mỗi cái tối đa 40 connection), PostgreSQL 17 (2 CPU) và Redis 8.8.6 trong Docker (Rancher Desktop), tất cả trên một máy. 100 chiếc, 10.000 lượt bấm trong 2 giây, 5 % là bấm đúp, khách bỏ đi sau 10 giây; cùng lúc có 100 lượt/giây mở một trang sản phẩm **không liên quan**. Trang này bình thường có p99 1,6 – 10,8 ms. **3 lần chạy, ghi khoảng thấp nhất – cao nhất**; mỗi lần khoảng 75 giây:

```powershell
dotnet run -c Release --project src/ShopFlow.Load -- rush
```

| Bản | Bán | Bán lố | Trả lời dứt khoát/giây | p50 | p99 | Connection bận nhất | Trang khác, p99 |
|---|---|---|---|---|---|---|---|
| Đợt trước (đọc rồi ghi) | 2.334 – 2.784 | **2.234 – 2.684** | 330 – 400 | 5.003 – 5.010 ms | 5.413 – 5.509 ms | 80/80 | 5.012 – 5.033 ms |
| 1. Khoá dòng | 100 | 0 | 1.271 – 1.644 | 2.433 – 3.205 ms | 4.041 – 5.074 ms | 80/80 | **3.987 – 5.001 ms** |
| 2a. Optimistic (`version`) | 100 | 0 | 3.606 – 3.748 | 856 – 937 ms | 1.856 – 2.013 ms | 80/80 | 975 – 1.068 ms |
| 2b. Một câu `UPDATE` | 100 | 0 | 3.435 – 3.801 | 410 – 513 ms | 656 – 841 ms | 80/80 | 638 – 830 ms |
| 3. Khoá Redis + fencing | 100 | 0 | **69 – 82** | 3.012 – 3.019 ms | 3.057 – 3.149 ms | 2 – 3 | 24 – 114 ms |
| 4. Lua + stream | 100 | 0 | 4.977 – 4.991 | **1,6 – 3,3 ms** | 8,4 – 19,6 ms | 2 | 3,8 – 15,4 ms |

Đọc bảng này thế nào:

- **Bản khoá dòng bán đúng mà vẫn làm sập shop.** Trang không liên quan chờ tới 5 giây, vì cả 80 connection đang xếp hàng trước một dòng. Có lần chạy 9 % khách nhận "thử lại".
- **Optimistic vứt đi 1.337 – 1.464 lần ghi** để bán 100 chiếc. Một câu `UPDATE` không vứt lần nào.
- **Khoá Redis: 96 % khách nhận "thử lại"**, dù hàng đã hết từ lâu, vì hỏi "còn không" cũng phải có khoá. Khoảng 670.000 – 760.000 lần thử lấy khoá. Database thì rảnh.
- **4.990/giây của Lua chưa phải giới hạn của nó**, mà là nhịp khách đến (5.000/giây).
- Bản đợt trước bán 2.500 chiếc chứ không phải 137, vì lần này đông hơn và bấm dồn hơn. Hai replica đọc cùng một con số rất nhiều lần.

**Thêm phòng chờ** (200 người mỗi giây), 4 lần chạy lệnh `room`:

| | Trang khác, p99 | Khách chờ tới khi có câu trả lời, p50 | Số người tới được nút mua |
|---|---|---|---|
| Khoá dòng | 3.467 – 4.175 ms | 2.067 – 2.449 ms | tất cả |
| Khoá dòng + phòng chờ | **42 – 128 ms** | 902 – 949 ms | 181 – 222 |
| Lua | 3,0 – 5,0 ms | 1,5 – 1,7 ms | tất cả |
| Lua + phòng chờ | 18 – 81 ms | 819 – 831 ms | 105 – 106 |

Phòng chờ cứu bản khoá dòng. Với bản Lua thì ở đây nó **chỉ làm chậm thêm**: bản thân nút mua không phải chỗ nghẽn. Nó vẫn đáng có nếu phía sau còn đăng nhập, thanh toán, email.

**Vì sao dùng công cụ C# thay cho k6?** Lab cần giết process đúng dòng code, đếm connection trong `pg_stat_activity`, và so từng khách đã nghe "của bạn" với bảng `purchase`; viết chung một chương trình thì gọn. Còn k6 chạy trong container phải đi vòng qua
mạng của Docker mới ra tới shop trên Windows. Kiểu tải thì giống executor `constant-arrival-rate` của k6: **open model**, khách đến theo nhịp riêng, không chờ người trước.

## ⚖️ So sánh phương án

Bốn bản đều bán đúng 100. Khác nhau ở chỗ khách đứng chờ, và ở việc phải vận hành sau đó:

| Bản | Khách chờ ở đâu | Process chết thì còn lại gì | Phải vận hành thêm | Hợp khi |
|---|---|---|---|---|
| Khoá dòng | Trong database, tay cầm connection | Không gì cả: PostgreSQL tự rollback | Không | Ít người tranh, logic nhiều bước |
| Optimistic | Không chờ, nhưng làm lại | Không gì cả | Không | Hiếm khi va chạm |
| **Một câu `UPDATE`** | Trong database, rất ngắn | Không gì cả | Không | **Mặc định** |
| Khoá Redis + fencing | Trong process, hỏi lại liên tục | Khoá treo tới hết hạn | Redis, bộ đếm token | Bảo vệ việc **ngoài** database, chỉ để đỡ tốn công |
| Lua + stream | Hầu như không chờ | Tin pending, worker khác làm nốt | Redis có AOF, worker, đối soát, diễn tập | Rất đông người, rất ít hàng |

**Khi nào không cần Redis:** gần như luôn luôn. Hàng thường, vài chục đơn mỗi giây trên một sản phẩm: dùng **một câu `UPDATE … WHERE stock > 0`** rồi đi về. Nó đúng, không thêm hạ tầng, không cần đối soát. **Khi nào không cần phòng chờ:** khi phần đắt nhất phía sau nút mua chịu được cả đám đông.

**Khoá để đỡ tốn công, hay khoá để đúng?** Đây là câu hỏi của Martin Kleppmann, và nên hỏi trước khi chọn khoá:

| | Khoá hỏng thì sao | Dùng gì |
|---|---|---|
| **Đỡ tốn công** (efficiency) | Làm thừa một lần: gửi lại email, tính lại báo cáo | Một Redis, `SET NX PX` là đủ |
| **Để đúng** (correctness) | Bán lố, trừ tiền hai lần, hỏng dữ liệu | Để nơi lưu dữ liệu quyết định: điều kiện khi ghi, khoá duy nhất, fencing token |

**Redlock** lấy khoá trên đa số của N Redis độc lập (thường 5). Hai tác giả tranh luận, và cả hai đều đáng đọc:

- **Kleppmann:** an toàn của Redlock dựa vào giả định về thời gian (process không dừng lâu, mạng không trễ lâu, đồng hồ không nhảy). Nó cũng không phát số tăng dần. Với việc "đỡ tốn công" thì 5 node là thừa; với việc "phải đúng" thì chưa đủ.
- **antirez** (người viết Redis): giả định các máy đếm giây gần như nhau là hợp lý, và Redlock có kiểm tra lại thời gian sau khi lấy khoá. Dừng *sau* bước đó là vấn đề của mọi khoá có hạn. Và nếu nơi lưu đã biết từ chối token cũ thì cần gì khoá mạnh nữa? Ông đồng ý Redis nên đếm hạn bằng đồng hồ monotonic; trang tài liệu Redis hiện nay vẫn ghi là chưa.

Lab này nghiêng về đâu? Ý cuối của antirez khớp với điều bạn vừa viết ở TODO 3: `UPDATE … WHERE fence = $3` về bản chất là optimistic concurrency. Bỏ phần khoá, chỉ giữ số tăng dần, thì kết quả **vẫn đúng**, chỉ tốn công hơn. Vì vậy với tiền và tồn kho: đừng hỏi "khoá nào đủ mạnh", hãy để database từ chối lần ghi sai. Quyết định đầy đủ: [ADR-015](solution/docs/ADR-015-flash-sale-stock-in-redis.md).

## 💥 Break & Fix

### Break 1: người giữ khoá ngủ quên, hai người cùng ghi

Còn **một** chiếc. Khách 1 lấy được khoá, đọc "còn 1", rồi process dừng 4 giây (garbage collection, máy ảo bị treo, máy quá tải). Hạn khoá là 1 giây. Chỗ dừng là một dòng code cố định, nên lần nào chạy cũng ra kết quả này (2 lần chạy):

```powershell
dotnet run -c Release --project src/ShopFlow.Load -- pause
```

| | Khách 2 (đến sau) | Khách 1 (tỉnh dậy) | Kết quả |
|---|---|---|---|
| Không fencing | `Sold` ở giây 1,3 – 1,4 | `Sold` ở giây 4,3 – 4,7 | **2 đơn cho 1 chiếc**, cột `stock` ghi 0 |
| Có fencing | `Sold` ở giây 1,2 – 1,3 | `Busy` ở giây 4,2 – 4,3 | 1 đơn, đúng |

Khách 1 tỉnh dậy và ghi theo điều nó đã đọc từ lâu. Nó **không biết** mình mất khoá. Kiểm tra hạn ngay trước khi ghi cũng không cứu được, vì process có thể dừng đúng giữa lúc kiểm tra và lúc ghi.
**Fix:** mỗi lần cấp khoá phát một số lớn hơn. PostgreSQL nhớ số lớn nhất đã thấy và từ chối số cũ:

```mermaid
sequenceDiagram
  participant A as Khách 1
  participant P as PostgreSQL (fence)
  participant B as Khách 2
  A->>P: đọc với token 33 → còn 1
  Note over A: ngủ 4 giây, khoá hết hạn
  B->>P: đọc với token 34 → còn 1, fence = 34
  A->>P: ghi với token 33
  P-->>A: 0 dòng: bị từ chối
  B->>P: ghi với token 34 → bán
```

Chi tiết ít người nói: phải **ghi token ngay từ lúc đọc**. Nếu chỉ kiểm tra khi ghi, trong hình trên token 33 vẫn lọt, vì lúc đó 34 mới đọc chứ chưa ghi. Test cuối của `T3_RedisLockTests` dựng đúng thứ tự này.

### Break 2: process chết ngay sau khi trừ tồn

Công cụ giết process thật tại đúng một bước, rồi hỏi hai bên còn gì (2 lần chạy):

```powershell
dotnet run -c Release --project src/ShopFlow.Load -- crash
```

| Bản, chết ở đâu | Ngay sau khi chết | Khách kế tiếp chờ | Để yên thì sao |
|---|---|---|---|
| Khoá dòng, trước commit | PostgreSQL còn 100, 0 đơn | 0,23 – 0,25 giây | Sạch |
| Optimistic, trước commit | PostgreSQL còn 100, 0 đơn | 0,22 – 0,29 giây | Sạch |
| Khoá Redis, trước commit | Còn 100, 0 đơn, **khoá vẫn treo** | **1,99 – 2,01 giây** (hạn khoá 2 giây) | Sạch sau khi hết hạn |
| Redis hai bước, sau khi trừ | **Redis còn 99, PostgreSQL 0 đơn** | 0,25 – 0,27 giây | **Mất 1 chiếc mãi mãi**, tới khi đối soát |
| Lua, worker chưa ghi | Redis 99, 0 đơn, 1 tin đang chờ | 0,02 – 0,03 giây | Worker khác làm nốt sau 5 giây |
| Lua, worker chưa `XACK` | Redis 99, 1 đơn, 1 tin đang chờ | 0,02 – 0,03 giây | Tin được xử lý lần hai, vẫn 1 đơn |

Khoảng 0,25 giây ở cột "chờ" là chi phí request đầu tiên của một process mới bật, không phải hậu quả của lần chết. Khách của bản hai bước không nhận được câu trả lời nào, vì kết nối đứt. Đối soát tìm thấy họ trong danh sách người mua và ghi đơn vào sổ. **Fix:** đưa `XADD` vào cùng script với `DECR` (TODO 4); `RedisTwoStepsDesk` giữ lại cách cũ để so sánh.

### Break 3: Redis khởi động lại giữa đợt sale

3.000 chiếc, 1.000 lượt bấm mỗi giây. Giây thứ hai: `docker kill sf14-redis`, rồi bật lại. Công cụ dựng lại container Redis với từng kiểu lưu, xong trả về cấu hình ban đầu. Khoảng 75 giây. Số lượng lấy từ 4 lần chạy; p50 và p99 là của khách mua được trước lúc giết Redis, lấy từ 3 lần (lần còn lại máy bận build):

```powershell
dotnet run -c Release --project src/ShopFlow.Load -- redis
```

| Redis lưu thế nào, bật lại rồi làm gì | Bán (có 3.000) | Đã nghe "của bạn" nhưng không có đơn | p50 | p99 |
|---|---|---|---|---|
| Không lưu; script khởi động **nạp lại 3.000** | **4.945 – 4.955** | 14 – 15 khách | 1,3 – 1,4 ms | 2,3 – 6,2 ms |
| Không lưu; **đối soát** | 3.000 | 0 – 15 khách | 1,3 ms | 3,5 – 5,6 ms |
| AOF `everysec`; đối soát | 3.000 | 0 | 1,3 – 1,4 ms | 3,1 – 3,4 ms |
| AOF `always`; đối soát | 3.000 | 0 | 10,5 – 11,6 ms | 16,3 – 17,7 ms |

- **Mất key tồn kho phải hiểu là "đóng cửa", không phải "còn đủ".** Script Lua trả `Closed` khi thiếu key. Người trực "sửa nhanh" bằng cách nạp lại 3.000 là bán lại số đã bán.
- **Đối soát cứu số lượng, không cứu được lời hứa.** Những khách kia bấm trong tích tắc cuối: Redis đã gật, worker chưa kịp chép. Không còn bản ghi nào về họ.
- **`everysec` không mất gì ở đây, và đó chưa phải bằng chứng an toàn.** Chỉ process bị giết; dữ liệu đã nằm trong bộ nhớ của kernel. Máy mất điện thì theo tài liệu Redis có thể mất khoảng một giây. Lab này không đo được trường hợp đó.
- `always` chờ đĩa trước khi trả lời, nên p50 tăng khoảng 8 lần. Chuyển sang replica (failover) cũng có thể mất dữ liệu, vì Redis sao chép bất đồng bộ.
- Vài khách nhận "thử lại" mà thật ra đã có máy (0 – 7 người mỗi lần chạy với `always`): Redis làm xong nhưng câu trả lời rơi mất. Họ bấm lại và nhận `AlreadyBought`. Vì vậy script kiểm tra "đã mua" **trước** "hết hàng".

## 🔭 Quan sát

- `GET /sale/status`: tồn và số đơn ở PostgreSQL, tồn và số người mua ở Redis, số đơn **đang trên đường**, số lần thử bị vứt đi.
- Tin chờ xác nhận và ai đang giữ; ai đang chờ khoá trong PostgreSQL (câu sau chạy lúc đang `rush RowLock`):

```powershell
docker exec sf14-redis redis-cli XPENDING "sale:{iphone}:orders" postgres
docker exec sf14-postgres psql -U shopflow -d inventory -c "SELECT wait_event_type, wait_event, count(*) FROM pg_stat_activity WHERE application_name = 'shop' GROUP BY 1, 2"
```

- Trên hệ thật, đặt cảnh báo cho: `số đơn > tổng số hàng` (phải luôn sai), đơn trên đường tăng mãi, thời gian chờ connection của pool, tỉ lệ `Busy`.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 33/33 xanh.
- [ ] `rush`: bốn bản của bạn bán đúng 100, cột `over` bằng 0. Bản `Naive` thì không.
- [ ] `pause`: có fencing thì 1 đơn cho 1 chiếc. `crash`: bản Lua tự hết `on the way`, không cần ai giúp.
- [ ] Giải thích được vì sao trang sản phẩm chậm theo ở bản khoá dòng, và vì sao mất key tồn kho phải hiểu là "đóng cửa".
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (xoá container **và** dữ liệu của lab):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Thiết kế hệ thống flash sale / bán vé.</summary>

Hỏi trước: bao nhiêu hàng, bao nhiêu người, bán lố có chấp nhận được không, có chọn chỗ không. Rồi đi từ ngoài vào: phòng chờ cho vào theo nhịp; quyết định bán ở **một** chỗ nguyên tử; khoá duy nhất cho
"mỗi khách một chiếc"; thanh toán và email đi bất đồng bộ; đối soát và nút đóng sale. Bắt đầu bằng một câu `UPDATE` có điều kiện, chỉ thêm Redis khi số đo đòi hỏi. Bán vé có giữ chỗ thì thêm hạn giữ và bước trả chỗ.
</details>

<details><summary>2. Redis lock có đủ an toàn cho tiền không?</summary>

Tự nó thì không. Khoá có hạn, và người giữ có thể dừng lâu hơn hạn rồi vẫn ghi; Redis chuyển sang replica cũng có thể quên khoá. Nơi lưu tiền phải tự từ chối lần ghi sai: điều kiện khi ghi, khoá duy nhất, hoặc fencing token. Khi đó khoá Redis chỉ còn để đỡ tốn công.
</details>

<details><summary>3. `SELECT FOR UPDATE` cho kết quả đúng, sao vẫn làm sập shop?</summary>

Người xếp hàng trước dòng bị khoá đang giữ connection. Pool cạn thì mọi trang dùng chung pool đều chờ. Cách chữa: transaction ngắn hơn, một câu lệnh thay cho bốn, pool riêng cho sale (bulkhead, Lab 07), hoặc phòng chờ.
</details>

<details><summary>4. Redis trừ tồn xong mà PostgreSQL chưa kịp ghi thì process chết?</summary>

Trừ tồn và ghi stream trong một script, nên đơn không biến mất. Worker ghi PostgreSQL rồi mới `XACK`; chết giữa chừng thì worker khác nhận lại, và ghi lặp vô hại. Đây là ý tưởng của outbox (Lab 11), đặt trong Redis.
</details>

<details><summary>5. Redis mất một giây dữ liệu cuối thì sao?</summary>

PostgreSQL không bị bán lố, nếu tồn kho được tính lại từ số đã bán. Nhưng vài người đã nhận "của bạn" mà không còn trong sổ. Muốn không mất: `appendfsync always` và chậm hơn, hoặc chỉ nói "thành công" sau khi PostgreSQL đã ghi. Đó là quyết định nghiệp vụ, nên hỏi Marketing trước ngày sale.
</details>

**STAR mẫu:** *S* — đợt sale trước bán lố, cả shop đứng theo. *T* — bán đúng 100 chiếc cho 10.000 người, trang khác không bị ảnh hưởng. *A* — viết bốn cách sau một interface, đo cùng một kịch bản open-loop, chọn Lua + stream, thêm phòng chờ, rồi giết process và Redis để kiểm tra đối soát. *R* — 100 chiếc bán đúng 100 trong cả 3 lần chạy, p99 dưới 20 ms, trang không liên quan từ p99 4 – 5 giây (bản khoá dòng) xuống dưới 16 ms; giết Redis giữa chừng vẫn không bán lố. *(Khi kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [How to do distributed locking](https://martin.kleppmann.com/2016/02/08/how-to-do-distributed-locking.html) — khoá để đỡ tốn công hay để đúng, và fencing token.
- ⭐ [Is Redlock safe?](http://antirez.com/news/101) — câu trả lời của tác giả Redis. Đọc cả hai rồi tự quyết định.
- ⭐ [Distributed Locks with Redis](https://redis.io/docs/latest/develop/clients/patterns/distributed-locks/) — cách lấy và trả khoá cho đúng, Redlock, và mục cảnh báo ở cuối trang.
- [Redis persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/) — đọc mục "How durable is the append only file?".
- [Redis Streams](https://redis.io/docs/latest/develop/data-types/streams/) — đọc mục consumer groups, automatic claiming, persistence.
- [Open and closed models](https://grafana.com/docs/k6/latest/using-k6/scenarios/concepts/open-vs-closed/) — vì sao kiểu tải quyết định kết quả đo.
- [Cloudflare Waiting Room](https://developers.cloudflare.com/waiting-room/about/) — một phòng chờ thật: ngưỡng, thứ tự, tự làm mới.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `NotImplementedException: TODO Lab 14 (n)` hoặc `RedisServerException: TODO …` | Chưa làm TODO | Theo bảng ở 🛠️ |
| `http://localhost:5240 did not start` khi chạy bản Lua trong `start/` | Worker gọi TODO 5 chưa làm và process dừng | Làm xong TODO 4 và 5 rồi mới `rush RedisLua` |
| `Something already listens on http://localhost:5240` | Shop bật bằng tay còn chạy | Ctrl+C ở cửa sổ đó |
| Ai cũng nhận `Closed` | Chưa `open`, hoặc lần đối soát trước chết giữa chừng | `-- open`, hoặc `-- reconcile` |
| Ai cũng nhận `Busy` ở bản khoá, sau khi xoá dữ liệu Redis | Bộ đếm token đếm lại từ 1, thấp hơn `fence` trong PostgreSQL | `-- reconcile` |
| `port is already allocated` (21400, 21401) | Cổng bị chương trình khác dùng | Đổi cổng trong `docker-compose.yml`, đặt `LAB14_DATABASE`, `LAB14_REDIS` cho công cụ, `Sale__Database`, `Sale__Redis` cho shop |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
