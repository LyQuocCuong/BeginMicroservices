# Lab 12 — CQRS và read model: "Trang lịch sử đơn gọi 5 service, mất 3 giây"

> Module 2 – Dữ liệu phân tán · ~4 giờ · Yêu cầu: Lab 09, Docker (~1,7 GB RAM); nên ôn BeginDDD Lab 17, 33 và BeginElastic Lab 09–13 · Jira: [`TECH-226`](https://henryit.atlassian.net/browse/TECH-226)

## 🎫 Ticket

**SF-4121** · Người yêu cầu: **Linh (PO)** và **team CSKH** · Ưu tiên: **High**

> **Linh:** khách mở "Đơn của tôi" phải chờ 3 giây.
> **CSKH:** khách gọi tới đọc tên hoặc số điện thoại, tôi phải mở từng màn hình để tìm. Gõ "nguyen" không ra "Nguyễn". Tôi cũng cần lọc "trả bằng thẻ, giao GHN, giao gần nhất trước".
> **Vy (Security):** có khách yêu cầu xoá dữ liệu cá nhân. Dựng thêm một bản sao thì phải xoá được cả bản sao đó.

**Nhiệm vụ:** dựng service `OrderHistory` từ event trên `orders.v1`: MongoDB cho trang của khách, Elasticsearch cho CSKH. Trạng thái không được lùi, dựng lại không downtime, và xoá được một người.

## 🔍 Vì sao vấn đề này xảy ra

Sau Lab 02, mỗi service giữ dữ liệu riêng. Một dòng trên trang lịch sử cần: đơn (Ordering), thanh toán (Payment), giao hàng (Fulfilment), tên sản phẩm (Catalog), khách (Customers).

- Trang cũ gọi **lần lượt**, và gọi lại cho **từng đơn**: 20 đơn thành 82 lượt gọi (N+1).
- Bộ lọc của CSKH nằm ở **hai** service. Không service nào tự trả lời được, nên phải kéo hết về rồi ghép trong RAM.

**CQRS** (Command Query Responsibility Segregation): tách model để **ghi** khỏi model để **đọc**. **Read model** (còn gọi là materialized view) là bản dữ liệu ghép sẵn đúng hình dạng màn hình cần, được cập nhật từ event.

```mermaid
flowchart LR
  O[Ordering] -- "event, key = mã đơn" --> T[(orders.v1)]
  T -- group v1 --> F1[OrderHistory v1]
  T -- group v2, từ event đầu tiên --> F2[OrderHistory v2]
  F1 --> M1[(Mongo orders_v1)] & E1[(Elastic orders-v1)]
  F2 --> M2[(Mongo orders_v2)] & E2[(Elastic orders-v2)]
  P{{con trỏ + alias: bản nào đang live?}} --> M1 & E1
  P -.-> M2 & E2
  UI[Trang của khách, CSKH] --> P
```

## 🛠️ Giải quyết

Bật Kafka (một broker cho nhẹ), MongoDB và Elasticsearch. Đứng ở thư mục lab:

```powershell
docker compose up -d --wait
```

Vào `start/`, chạy test (test tự bật container riêng bằng Testcontainers). Lúc đầu 18/37 test đỏ:

```powershell
dotnet test
```

| TODO | File (`src/`) | Việc |
|---|---|---|
| 1 | `ShopFlow.ReadModels/OrderProjection.cs` | Áp dụng event theo version của đơn: trùng, đến sớm, bị thiếu |
| 2 | `ShopFlow.Shop/HistoryComposer.cs` | API composition gộp lượt gọi, hết N+1 |
| 3 | `ShopFlow.ReadModels/SupportIndex.cs` | Tìm tên không dấu |
| 4 | `ShopFlow.ReadModels/SupportIndex.cs` | Chặn bản ghi cũ đè bản mới |
| 5 | `ShopFlow.ReadModels/OrderHistoryStore.cs` | Chờ tới version vừa ghi (read your own writes) |
| 6 | `ShopFlow.ReadModels/ReadModelSwitch.cs` | So khớp rồi mới đổi thế hệ, đổi alias trong một request |
| 7 | `ShopFlow.ReadModels/PersonalDataEraser.cs` | Xoá dữ liệu cá nhân ở mọi bản sao |

Tạo 20.000 đơn (59.221 event), rồi bật hai app ở hai terminal:

```powershell
dotnet run --project src/ShopFlow.Drill -- seed
```

```powershell
dotnet run --project src/ShopFlow.Shop
```

```powershell
dotnet run --project src/ShopFlow.OrderHistory
```

`ShopFlow.Shop` (cổng 5220) là **năm service giả lập trong một process**. Mỗi lượt gọi vẫn đi qua HTTP thật và chờ thêm 25–37 ms (`Shop:LatencyMs`), thay cho mạng và database của service đó. `ShopFlow.OrderHistory` (cổng 5221) vừa đọc Kafka vừa trả lời truy vấn.

### 1. Sửa trang cũ trước, đừng vội dựng read model

Hỏi mỗi service **một lần** với danh sách mã, và hỏi song song những gì không phụ thuộc nhau: 82 lượt còn 5, 3,1 giây còn dưới 0,1 giây. Nếu ticket chỉ có trang của khách thì **dừng ở đây được rồi**.

Bảng lọc của CSKH mới là chỗ composition đuối: muốn biết *tổng số* và *20 dòng đầu* thì phải lấy hết đơn giao bằng GHN, hỏi Payment từng trăm mã, rồi tự lọc. 135 lượt gọi, 13.152 dòng qua mạng để hiện 20.

### 2. Mỗi đơn một document, áp dụng event theo version

`OrderProjection.Apply` là hàm thuần: document cũ + event → document mới. Không đụng database nên test rất nhanh.

Ordering là **chủ duy nhất** của đơn, nên chỉ nó được đánh số event của đơn: 1, 2, 3… Số đó chính là **version** của đơn sau event ấy.

| Event đến | Nghĩa là | Làm gì |
|---|---|---|
| `Sequence ≤ Version` | Trùng, hoặc đang tua lại | Bỏ qua, không ghi gì |
| `Sequence = Version + 1` | Đúng lượt | Áp dụng, rồi áp dụng tiếp các event đang chờ |
| `Sequence > Version + 1` | Có event ở giữa chưa tới (**gap**) | Cất vào `Pending`, trạng thái giữ nguyên |

Thứ tự ghi: **MongoDB → Elasticsearch → commit offset**. Process chết ở bất cứ đâu thì cả lô đến lại:

- MongoDB: event cũ bị bỏ qua. Ghi kèm điều kiện `Revision` cũ (optimistic lock), nên hai consumer lỡ cùng giữ một partition cũng không đè nhau.
- `SaveAsync` trả về **mọi** document của lô, kể cả cái không đổi. Lần trước có thể chết trước khi kịp ghi Elasticsearch.
- Elasticsearch: gửi `Revision` làm **external version**. Bản cũ đến muộn bị từ chối với mã 409, và 409 ở đây là bình thường.

`Version` là chuyện của **đơn** (khách dùng). `Revision` đếm số lần ghi **document** (kỹ thuật): xoá dữ liệu cá nhân làm `Revision` tăng, còn `Version` thì không.

### 3. Khách vừa đặt xong mà không thấy đơn

Read model trễ vài chục mili-giây. Khách bấm "Đặt hàng" rồi mở ngay trang lịch sử thì đơn **chưa có**. Mở `http://localhost:5221` và thử ba nút:

| Cách | Làm thế nào | Hợp khi | Cái giá |
|---|---|---|---|
| Trả đơn về luôn | `POST /orders` trả đủ đơn; trang "Đặt thành công" dùng nó, không đọc read model | Luôn nên làm | Chỉ giúp đúng trang đó |
| **Chờ version** | Trang gửi `?orderId=…&version=1`; server chờ tối đa 0,5 giây | Trang mở ngay sau khi ghi | Request đó chậm thêm một nhịp; quá giờ phải báo `upToDate: false` |
| Optimistic UI | Trình duyệt tự chèn đơn (mờ, "đang xử lý"), xác nhận sau | App giàu tương tác | Hai nơi cùng biết "một đơn trông thế nào" |

Cần số tuyệt đối đúng (hoàn tiền, tồn kho) thì **hỏi thẳng service chủ**, đừng hỏi read model.

### 4. Dựng lại mà không dừng

Bản `v1` đang chạy dùng analyzer (bộ tách và chuẩn hoá chữ) không bỏ dấu. **Không đổi được analyzer của field đã có dữ liệu**: chữ đã lưu theo cách cũ. Vì vậy phải dựng `v2`:

1. **Dựng cạnh nhau:** collection, index và consumer group mới, đọc từ event đầu tiên.
2. **So khớp từng document.** Đơn vẫn đổi trong lúc so, nên cái nào lệch thì đọc lại lần nữa. Lag bằng 0 **không** thay được bước này.
3. **Đổi:** alias của Elasticsearch bỏ `v1` và thêm `v2` trong **một** request, sau đó đổi con trỏ trong MongoDB.
4. **Giữ `v1` chạy tiếp** vài ngày. Quay lui là đổi ngược lại, không thiếu đơn nào. Muốn bỏ hẳn: tắt process của nó, rồi `drop --generation v1`.

Xem cả bốn bước trong khoảng 30 giây, có người đọc liên tục và đơn mới vẫn vào (`OrderHistory` phải đang chạy):

```powershell
dotnet run --project src/ShopFlow.Drill -- rebuild
```

Làm thật thì `v2` là một process riêng. Bật nó ở terminal mới:

```powershell
dotnet run --project src/ShopFlow.OrderHistory -- --ReadModel:Generation=v2 --urls http://localhost:5222
```

Đợi lag của `v2` về 0, so khớp, đổi, thử tìm `nguyen thi anh`, rồi quay lui:

```powershell
dotnet run --project src/ShopFlow.Drill -- status
dotnet run --project src/ShopFlow.Drill -- compare
dotnet run --project src/ShopFlow.Drill -- switch --to v2
Invoke-RestMethod "http://localhost:5221/support/search?q=nguyen thi anh&take=3"
dotnet run --project src/ShopFlow.Drill -- switch --to v1
```

Tìm kiếm còn hai chi tiết: chữ "ễ" có thể được gửi thành **ba ký tự rời** nên phải đưa về dạng NFC, và số điện thoại được đưa về một dạng (`+84 900 000 077` = `0900000077`), kèm 4 số cuối.

### 5. "Xoá dữ liệu của tôi"

Muốn dựng lại thì topic phải giữ event **mãi mãi** (lab đặt `retention.ms=-1`, khác 30 ngày của Lab 09). Nhưng event trong Kafka không sửa, không xoá từng cái được. Hai yêu cầu này chỉ đi cùng nhau nếu event không chứa dữ liệu đọc được.

- **Crypto-shredding:** tên, số điện thoại, địa chỉ trong `OrderPlaced` được mã hoá AES-GCM bằng **khoá riêng của từng khách**. Xoá khoá là mọi event, mọi bản sao, mọi backup của topic thành vô nghĩa.
- **Tombstone** (gửi key với value `null`) chỉ dùng được với topic *compacted* và key theo mã khách. `orders.v1` không thoả cả hai.
- MongoDB và Elasticsearch giữ bản **đọc được**, nên phải lau ở **mọi thế hệ**, kể cả bản không live.
- Thứ tự: **khoá trước, bản sao sau**. Làm ngược lại thì một consumer đang tua lại ghi tên vào lại ngay sau khi bạn lau.

```powershell
dotnet run --project src/ShopFlow.Drill -- erase --customer C-00002
```

Đơn hàng vẫn còn (kế toán cần), chỉ người mua biến mất. Lệnh này chạy lại được; nên chạy lại sau vài phút để bắt đơn đang trên đường đi. Trên hệ thật còn log, cache, kho dữ liệu, **và bản sao lưu của chính kho khoá**. Khoá
phải do service Customers giữ, bọc bằng KMS (Lab 28); lab để trong MongoDB cho gọn. Elasticsearch còn giữ document cũ trên đĩa tới khi gộp segment.

**Luật nói gì** (đọc ngày 25/12/2026, không phải tư vấn pháp lý): GDPR Điều 17 cho quyền xoá, trừ các trường hợp như phải giữ theo luật. Ở Việt Nam, [Luật 91/2025/QH15](https://english.luatvietnam.vn/dan-su/law-on-personal-data-protection-law-no-91-2025-qh15-405135-d1.html) có
hiệu lực từ 01/01/2026; Điều 14 quy định việc xoá và cả trường hợp không thực hiện. Nghị định 356/2025/NĐ-CP, Điều 5: phản hồi trong 2 ngày làm việc, xoá trong 20 ngày, gia hạn một lần tối đa 20 ngày.

### 📏 Số đo

Đo ngày 25/12/2026: Windows 11, Docker (Rancher Desktop), bản Release, 20.000 đơn, 10 request song song, mọi thứ trên một máy. **3 lần chạy, ghi khoảng thấp nhất – cao nhất.** Lệnh: `dotnet run -c Release --project src/ShopFlow.Drill -- measure` (hai app cũng chạy bản Release).

| Màn hình | Cách | Lượt gọi | Dòng qua mạng | p50 | p95 |
|---|---|---|---|---|---|
| 20 đơn của khách | Composition, N+1 | 82 | 94 | 3.115 – 3.145 ms | 3.216 – 3.269 ms |
| | Composition, gộp + song song | 5 | 92 | 77,6 – 78,5 ms | 93,5 – 94,0 ms |
| | **Read model** (MongoDB) | 1 | 20 | **6,5 – 6,8 ms** | 9,2 – 16,6 ms |
| Thẻ + GHN, mới giao trước, có tổng số | Composition (1 request một lúc) | 135 | 13.152 | 786 – 793 ms | 816 – 834 ms |
| | **Read model** (MongoDB) | 1 | 20 | **6,0 – 6,8 ms** | 8,8 – 9,8 ms |
| CSKH tìm số điện thoại | Elasticsearch | 1 | – | 3,4 – 8,7 ms | 4,1 – 15,3 ms |
| CSKH tìm tên | Elasticsearch | 1 | – | 4,7 – 12,3 ms | 7,7 – 27,2 ms |

Số của composition phụ thuộc gần như hoàn toàn vào độ trễ giả lập mình đặt. Hãy nhìn **số lượt gọi và số dòng**, đó mới là phần không đổi khi mang sang hệ thật.

| | Kết quả |
|---|---|
| Mở trang ngay sau khi đặt, không gửi version | **100/100 lần không thấy đơn** (cả 3 lần đo) |
| Có gửi mã đơn + version | 0/100 lần thiếu; thấy đơn sau p50 66 – 67 ms, p95 70 ms |
| Dựng `v2` từ đầu (59.321 – 61.333 event) | 18,3 – 19,8 giây, 3.014 – 3.245 event mỗi giây |
| So khớp 20.203 – 21.019 đơn + đổi | 1,4 – 2,1 giây |
| Lỗi khi dựng, đổi và quay lui | **0** trên 8.513 – 10.539 lượt đọc mỗi lần diễn tập |

## ⚖️ So sánh phương án

| Tình huống | API composition | Read model | Kho dữ liệu (warehouse) | Chọn |
|---|---|---|---|---|
| Trang 20 đơn của một khách | 5 lượt gọi, luôn mới | Nhanh, trễ một chút | Quá chậm để cập nhật | Composition trước; đông người đọc thì read model |
| Lọc, sắp xếp, đếm qua nhiều service | Kéo hết về RAM | Index đúng câu hỏi | Được, nhưng dữ liệu cũ | **Read model** |
| Tìm theo tên, không dấu, số điện thoại | Không | Elasticsearch | Không | **Read model** |
| Một service nguồn đang hỏng | Trang hỏng theo, hoặc thiếu cột | Vẫn đọc được | Vẫn đọc được | Read model |
| Doanh thu 3 năm theo vùng, câu hỏi mới mỗi tuần | Không | Mỗi câu hỏi một bảng, không xuể | Đúng việc | **Kho dữ liệu** |
| Số phải tuyệt đối đúng lúc này (hoàn tiền) | Hỏi thẳng service chủ | Có thể cũ | Cũ | **Service chủ** |

**Projection xử lý event sai thứ tự thế nào?**

| Cách | Hợp khi | Cái giá |
|---|---|---|
| Version cao nhất thắng | Event mang **toàn bộ** trạng thái | Với event chỉ chứa phần thay đổi thì mất dữ liệu |
| **Chờ cho đủ số** (lab này) | Event chỉ chứa phần thay đổi | Mất hẳn một event là đơn đứng lại, phải có cảnh báo |
| Nhận event rồi gọi lại service chủ | Ít event, cần chắc chắn đúng | Read model lại phụ thuộc service nguồn; tua lại là dội request |

**MongoDB và Elasticsearch, có cần cả hai?** Không bắt buộc. Elasticsearch cũng trả lời được trang của khách, nhưng document mới chỉ tìm thấy sau lần refresh kế (mặc định 1 giây). PostgreSQL với cột JSONB và extension `unaccent`, `pg_trgm` có thể đủ cho cả hai việc khi dữ liệu nhỏ, và bớt được hai hệ phải vận hành.

**Khi nào không cần:** một màn hình, vài chục dòng, 2–3 service thì gộp lượt gọi là xong. Các module còn chung một database thì viết câu JOIN. CQRS cũng không bắt buộc hai database, hay event sourcing. Read model là thêm một hệ phải giám sát, dựng lại, và **thêm một bản sao dữ liệu cá nhân phải xoá**.

Quyết định đầy đủ: [ADR-013](solution/docs/ADR-013-order-history-read-model.md).

## 💥 Break & Fix

### Break 1: "đã giao" rồi lại thành "đã trả tiền"

Cùng key, cùng partition, sao vẫn sai thứ tự? Vì Kafka chỉ giữ thứ tự **ghi vào**. Bên gửi `OrderPaid` bị lỗi, thử lại sau, trong khi `OrderShipped` đã đi. Công cụ dựng đúng cảnh đó trong topic riêng, lần nào cũng giống nhau:

```powershell
dotnet run --project src/ShopFlow.Drill -- out-of-order
```

2.000 đơn đã giao: 100 đơn có `OrderPaid` đến sau, 200 đơn có `OrderPaid` đến hai lần, 1 đơn mất hẳn `OrderPaid`. Đo ngày 25/12/2026, cả 3 lần cho cùng kết quả:

| | Event đến sau cùng thắng | Theo version (TODO 1) |
|---|---|---|
| Đã giao nhưng trang ghi "đã trả tiền" | **300** | 0 |
| Đơn thiếu event | Không ai biết | **1**, chỉ đích danh đơn và số bị thiếu |

Event **trùng** cũng làm trạng thái lùi (200 trong 300 đơn), không chỉ event sai thứ tự. **Fix:** version theo từng đơn. Đơn thiếu event sẽ đứng ở "đã đặt": tìm bằng `/status`, rồi nhờ Ordering gửi lại event đó.

### Break 2: dựng lại từ topic chỉ giữ 30 ngày

Kafka xoá nửa cũ của topic, như retention vẫn làm. Rồi dựng `v2` "từ đầu":

```powershell
dotnet run --project src/ShopFlow.Drill -- short-retention
```

`v2` có lag bằng 0, không lỗi nào, nhưng **thiếu 963 trên 2.000 đơn**, và 37 đơn chỉ còn nửa sau của câu chuyện. Lệnh đổi bị từ chối, `v1` vẫn live.

**Fix:** chọn một nguồn đầy đủ. Giữ event vô thời hạn (lab này, đi kèm mã hoá), hoặc chụp snapshot từ database của Ordering rồi đọc tiếp topic từ thời điểm đó (Debezium ở Lab 11 làm được).

### Break 3: tự thử

Trong `solution/`, xoá dòng `Version` và `VersionType` của `SupportIndex.SaveAsync` rồi chạy test: bản ghi cũ đến muộn đè bản mới. Đổi thứ tự trong `EraseAsync` (lau trước, xoá khoá sau) thì test vẫn **xanh**, vì khoảng hở quá ngắn. Loại lỗi này phải tìm bằng suy luận, không phải bằng test.

## 🔭 Quan sát

```powershell
Invoke-RestMethod http://localhost:5221/status
```

- `lag`: read model đang trễ bao nhiêu event. Đặt cảnh báo theo **thời gian** trễ, vì khách cảm nhận giây chứ không phải số event.
- `gaps`: đơn đang chờ event bị thiếu. Đang đọc dồn thì có vài đơn là thường; **lag bằng 0 mà vẫn còn gap** là mất event thật.
- Tắt `ShopFlow.Shop` (Ctrl+C) rồi mở `http://localhost:5221`: danh sách vẫn hiện. Trang composition thì không.
- Tắt Elasticsearch (`docker stop sf12-elasticsearch`): log báo `not saved, will try again`, lag tăng, không mất gì. Nhưng MongoDB cũng ngừng tiến theo, vì hai kho chung một consumer. Muốn độc lập thì tách hai group, mỗi bên tự lo event sai thứ tự.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 37/37 xanh.
- [ ] `measure`: trang của khách từ 82 lượt gọi còn 5, rồi còn 1.
- [ ] `out-of-order`: cột thứ hai có 0 đơn lùi và 1 đơn thiếu event.
- [ ] `rebuild`: 0 lỗi; `nguyen thi anh` tìm được ở `v2`, không tìm được sau khi quay lui.
- [ ] `erase`: tìm theo số điện thoại ra 0 đơn, tổng số đơn không đổi.
- [ ] Giải thích được vì sao "version cao nhất thắng" chưa đủ với event ở lab này.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (tắt hai app bằng Ctrl+C, rồi xoá container **và** dữ liệu của lab):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Khách vừa đặt xong mà không thấy đơn trong lịch sử, bạn xử lý thế nào?</summary>

Đó là eventual consistency. Trang "đặt thành công" dùng luôn dữ liệu mà lệnh ghi trả về. Trang lịch sử gửi kèm mã đơn và version, server chờ read model tới version đó, có giới hạn thời gian; quá hạn thì hiện "đang xử lý". Mình đo độ trễ và đặt cảnh báo, chứ không chỉ hy vọng nó nhanh.
</details>
<details><summary>2. API composition hay read model?</summary>

Bắt đầu bằng composition: gộp lượt gọi, chạy song song. Chuyển sang read model khi phải lọc, sắp xếp, đếm trên dữ liệu của nhiều service, khi lượng đọc lớn, hoặc khi trang phải sống dù service nguồn hỏng. Cái giá là dữ liệu trễ và thêm một hệ phải vận hành.
</details>
<details><summary>3. <code>OrderShipped</code> đến trước <code>OrderPaid</code> thì sao?</summary>

Service chủ đánh số event theo đơn. Read model chỉ áp dụng số kế tiếp, số nhỏ hơn là trùng, số lớn hơn thì cất lại và báo thiếu. Nếu event mang toàn bộ trạng thái thì chỉ cần giữ version cao nhất.
</details>
<details><summary>4. Kafka đã giữ thứ tự theo key, sao còn cần version?</summary>

Kafka giữ thứ tự ghi vào một partition. Bên gửi thử lại, hai relay cùng gửi, tăng số partition, hay đẩy lại từ dead letter đều làm sai thứ tự trước khi tới Kafka. Và at-least-once nghĩa là event có thể trùng.
</details>
<details><summary>5. Đổi cấu trúc read model mà không dừng hệ thống?</summary>

Dựng thế hệ mới bên cạnh với consumer group riêng, đọc lại từ đầu, so khớp từng document, rồi đổi alias. Thế hệ cũ vẫn chạy để quay lui. Điều kiện: nguồn event còn đủ từ đầu, hoặc có snapshot.
</details>
<details><summary>6. Khách yêu cầu xoá dữ liệu mà event nằm trong Kafka thì làm sao?</summary>

Mã hoá phần cá nhân bằng khoá riêng từng khách, xoá khoá là event không đọc được nữa. Sau đó lau các read model, cache, kho dữ liệu, và tính cả bản sao lưu của kho khoá. Phần phải giữ theo luật như chứng từ thì giữ, nhưng tách khỏi danh tính. Việc này nên có Legal xác nhận.
</details>
<details><summary>7. CQRS có bắt buộc event sourcing không?</summary>

Không. CQRS chỉ là tách model ghi và model đọc, có thể trong cùng một database. Event sourcing là cách lưu trạng thái bằng chuỗi event. Hai thứ hay đi cùng nhau nhưng độc lập.
</details>

**STAR mẫu:** *S* — trang lịch sử gọi 5 service 82 lần, mất 3,1 giây; CSKH không tìm được khách theo tên không dấu. *T* — trả lời nhanh, không để trạng thái lùi, đổi được cấu trúc mà không dừng, xoá được dữ liệu cá nhân. *A* — gộp lượt gọi trước (còn 78 ms), rồi dựng read model từ
Kafka vào MongoDB và Elasticsearch, áp dụng event theo version của đơn, dựng thế hệ mới song song và so khớp trước khi đổi alias, mã hoá dữ liệu cá nhân theo từng khách. *R* — p50 khoảng 7 ms, bảng lọc từ 0,79 giây còn khoảng 7 ms, 0 lỗi khi đổi và quay lui, 300 đơn hiển thị sai trong bài thử còn 0. *(Khi
kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [Pattern: CQRS](https://microservices.io/patterns/data/cqrs.html) và [API composition](https://microservices.io/patterns/data/api-composition.html) — hai trang ngắn, đọc phần *Resulting context*.
- ⭐ [Materialized View](https://learn.microsoft.com/en-us/azure/architecture/patterns/materialized-view) — làm mới, đổi bản an toàn, vòng đời dữ liệu trong view.
- [CQRS trên Azure Architecture Center](https://learn.microsoft.com/en-us/azure/architecture/patterns/cqrs) — khi nào nên và không nên dùng.
- [Elasticsearch: Aliases](https://www.elastic.co/docs/manage-data/data-store/aliases) — đổi alias nguyên tử, `must_exist`.
- [Elasticsearch: Index API](https://www.elastic.co/docs/api/doc/elasticsearch/operation/operation-index) — mục *Versioning*, external version.
- [Điều 17 GDPR](https://gdpr-info.eu/art-17-gdpr/) và [GDPR and Kafka](https://www.conduktor.io/blog/gdpr-kafka-right-to-erasure) — quyền xoá, và bốn cách làm với Kafka (bài của một hãng bán công cụ mã hoá).

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `NotImplementedException: TODO Lab 12 (n)` | Chưa làm TODO | Theo bảng ở 🛠️ |
| `orders.v1 exists already` khi `seed` | Đã tạo dữ liệu rồi | Dùng tiếp, hoặc `docker compose down -v` rồi làm lại |
| `REFUSED v2 is not the same…` | `v2` còn lag, thiếu event cũ, hoặc `v1` đã dừng | `status` xem lag và gap, `compare` xem đơn lệch |
| `rebuild` báo `v1 must be live` | `OrderHistory` chưa chạy, hoặc `v2` đang live | Bật `OrderHistory`, `switch --to v1` |
| Tạo đơn xong, CSKH tìm chưa ra | Elasticsearch refresh mỗi giây | Chờ 1 giây; test gọi `RefreshAsync` |
| Process .NET tắt ngang, không có log lỗi, ngay lần chạy đầu | Confluent.Kafka 2.16.0 crash (access violation) khi gọi `ListConsumerGroups…` đúng lúc broker mới tinh đang tạo group đầu tiên | Đọc offset bằng `consumer.Committed()`, như `OrdersTopic.LagAsync` |
| Lệnh Elasticsearch báo lỗi lạ sau khi nâng client | Client 9.6 chỉ cam kết chạy với server 9.6 trở lên; lab dùng server 9.5.8 và chỉ gọi API cơ bản | Trên hệ thật: nâng server trước, client sau |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
