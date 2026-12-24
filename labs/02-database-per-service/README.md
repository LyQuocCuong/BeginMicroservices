# Lab 02 — Database riêng cho từng service: "Tách bảng Inventory mà không được dừng bán hàng"

> Module 0 – Nền tảng & phân rã · ~3 giờ · Yêu cầu: Lab 00, Lab 01, Docker; nên ôn BeginDDD Lab 27, 34, 35 · Jira: `TECH-216`

## 🎫 Ticket

**SF-4021** · Người yêu cầu: **chị Hoa (trưởng kho)** và **Tuấn (Tech Lead)** · Ưu tiên: **High**

> **Chị Hoa:** quý tới kho đổi cách quản lý tồn kho, bảng `inventory.stock` phải đổi theo.
> **Tuấn:** báo cáo của kho đang JOIN thẳng `ordering.orders` với `inventory.stock`, nên không ai dám đổi bảng nào. Tách tồn kho sang
> database riêng. **Shop nhận đơn 24/7: không dừng, không mất đơn, và phải có nút quay lui.**

**Nhiệm vụ:** chuyển bảng tồn kho sang database `inventory` trong lúc khách vẫn đặt hàng, có công cụ so khớp, và thay câu JOIN.

## 🔍 Vì sao vấn đề này xảy ra

Bảng mà team khác đọc thẳng là một **hợp đồng công khai không ai ký**. Đổi tên một cột là báo cáo của team khác gãy.

Nguyên tắc **database per service**: dữ liệu của service là riêng tư, bên ngoài chỉ lấy được qua API của nó. Nguyên tắc dễ hiểu, cái
khó là **đi từ database chung sang đó khi hệ thống đang chạy**:

| Cách nghĩ ra đầu tiên | Vì sao hỏng |
|---|---|
| Copy bảng rồi đổi connection string | Đơn đến trong lúc copy thì mất |
| Ghi vào cả hai nơi là xong | Dữ liệu cũ chưa có bên mới; lần ghi thứ hai có thể lỗi |
| Dừng shop một đêm | Mất doanh thu; phát hiện lỗi vào sáng hôm sau thì muốn lùi lại phải dừng thêm lần nữa |

Lời giải là **expand / contract** (parallel change): thêm cái mới, chuyển dần sang, rồi mới bỏ cái cũ. Mỗi bước nhỏ và lùi được.

```mermaid
flowchart LR
  A[OldOnly] --> B[DualWrite<br/>ghi cũ, copy sang mới<br/>+ backfill]
  B --> C[ReadNew<br/>đọc từ mới]
  C --> D[NewPrimary<br/>ghi mới, copy về cũ]
  D --> E[NewOnly<br/>hết đường lùi]
  D -. lùi .-> C
  C -. lùi .-> B
  B -. lùi .-> A
```

## 🛠️ Giải quyết

Bật PostgreSQL của lab (cổng 5434), đứng ở thư mục lab:

```powershell
docker compose up -d --wait
```

Vào `start/`, chạy test (test tự bật một PostgreSQL riêng bằng Testcontainers). Lúc đầu 14/20 test đỏ:

```powershell
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `StockStore.cs` | Upsert có version: bản cao hơn thắng |
| 2 | `Inventory.cs` | Dual write: copy thay đổi sang database phụ |
| 3 | `Migration/Migrator.cs` | Backfill theo trang (keyset), chạy lại được |
| 4 | `Migration/Migrator.cs` | Chuyển phase dưới khoá độc quyền |
| 5 | `StockReport.cs` | Thay JOIN bằng API composition |

### 1. Dual write: luôn có MỘT database chính

Database chính quyết định khách có được giữ hàng không. Database phụ chỉ nhận bản sao. Copy lỗi thì **đơn vẫn thành công**; hệ thống
đếm lại, ghi log, và để `repair` vá sau. Hai lần ghi không chung transaction, nên dual write **không bao giờ** là bằng chứng hai bên
giống nhau.

### 2. Backfill: copy phần đã có từ trước

Bật dual write **trước**, backfill **sau**. Làm ngược lại thì đơn đến giữa hai bước sẽ không có ở bên mới.

- Lô 500 dòng, mỗi lô một transaction ngắn, nghỉ 5 ms giữa các lô.
- Lấy trang kế bằng `WHERE sku > khoá_cuối`, không dùng `OFFSET`: trang cuối cũng nhanh như trang đầu.
- Chạy lại từ đầu lúc nào cũng được, vì copy một dòng hai lần không đổi gì.

Chỗ nguy hiểm: trang vừa đọc xong thì có đơn mới, rồi trang **cũ** mới được ghi. Vì vậy mỗi dòng tồn kho có `version`:

```sql
ON CONFLICT (sku) DO UPDATE SET … WHERE excluded.version > mine.version
```

Dòng giữ hàng (reservation) không cần version, vì nó chỉ đi một chiều: *đang giữ → đã trả*.

### 3. Chuyển phase: chờ người đang ghi, rồi mới đổi

Mỗi lượt ghi giữ khoá **chung** từ lúc đọc phase tới lúc ghi xong. Lệnh chuyển giữ khoá **độc quyền**. Nhờ vậy không có đơn nào bắt
đầu khi "cũ là chính" mà kết thúc khi "mới là chính".

Việc so từng dòng tốn cỡ giây nên chạy khi shop vẫn mở. Dưới khoá chỉ so **tổng** của hai bên, mất vài chục mili-giây. Còn lệch thì
từ chối chuyển.

### 4. Nút quay lui

Ở `NewPrimary`, mỗi lượt ghi vẫn được copy **ngược về** database cũ. Phát hiện sai thì lùi về `ReadNew` mà không mất đơn nào. Chỉ sang
`NewOnly` khi đã tin hẳn, ví dụ sau một chu kỳ báo cáo tháng.

### 5. Mất gì khi hai bảng ở hai database

| Trước | Sau |
|---|---|
| Một transaction cho đơn và tồn kho | Giữ hàng (idempotent theo mã đơn) → ghi đơn → **trả hàng nếu lỗi** |
| Foreign key | API kiểm tra; báo cáo chịu được SKU lạ |
| JOIN | **API composition**: Ordering đưa top sản phẩm, Inventory trả tồn kho trong **một** lượt gọi |

Process chết đúng lúc giữa "giữ hàng" và "ghi đơn" thì hàng bị giữ mãi. Lab này chấp nhận lỗ hổng đó; Lab 11 (outbox) và Lab 15 (saga)
sẽ vá.

### 6. Tự tay đi từng bước

Đứng trong `start/` (khi đã xong TODO) hoặc `solution/`:

```powershell
dotnet run --project src/ShopFlow.Migrator -- reset
```

```powershell
dotnet run --project src/ShopFlow.Migrator -- switch DualWrite
```

```powershell
dotnet run --project src/ShopFlow.Migrator -- backfill
```

```powershell
dotnet run --project src/ShopFlow.Migrator -- verify
```

```powershell
dotnet run --project src/ShopFlow.Migrator -- switch ReadNew
```

### 7. Diễn tập có tải thật

Script bật API ở cổng 5120, cho 16 khách vừa xem vừa đặt hàng liên tục, đi hết các phase (có cả một lần lùi), rồi tắt API. Khoảng 40 giây.
Lệnh này **reset dữ liệu của lab**:

```powershell
powershell -ExecutionPolicy Bypass -File .\rehearse.ps1
```

### 📏 Số đo

Đo ngày 24/12/2026: PostgreSQL 17 trong Docker (Rancher Desktop), Windows 11, API bản Release, 20.000 sản phẩm + 200.000 dòng giữ hàng.
**3 lần chạy, ghi khoảng thấp nhất – cao nhất.** Lúc đo máy còn chạy việc khác nên p99 dao động nhiều.

| | Kết quả |
|---|---|
| Đơn nhận trong lúc chuyển | 19.407 – 22.288 mỗi lần chạy |
| Lỗi khách nhìn thấy | **0** |
| Dòng giữ hàng bị mất | **0**, tổng giữ hàng khớp |
| Backfill (~230.000 dòng) | 12,5 – 22,9 giây |
| So khớp từng dòng, shop vẫn mở | 0,6 – 3,0 giây |
| Ghi phải chờ khi chuyển phase có so tổng | **30 – 101 ms** |
| Ghi phải chờ ở bước không so (`DualWrite`, `NewOnly`) | 6 – 31 ms |

| Phase | Đặt hàng p50 | p99 | Lâu nhất |
|---|---|---|---|
| OldOnly | 10,2 – 11,2 ms | 18,0 – 51,9 ms | 184,9 ms |
| DualWrite | 15,2 – 19,1 ms | 75,4 – 98,0 ms | 227,7 ms |
| DualWrite + backfill | 14,3 – 19,3 ms | 23,3 – 76,0 ms | 107,8 ms |
| ReadNew | 13,6 – 26,3 ms | 31,9 – 111,8 ms | 135,8 ms |
| NewPrimary | 14,1 – 31,9 ms | 25,3 – 103,3 ms | 137,6 ms |
| NewOnly | 11,6 – 18,7 ms | 19,8 – 61,2 ms | 78,7 ms |

Cái giá của dual write: thêm một lần ghi, p50 tăng khoảng 4–9 ms. Đó là lý do không nên ở mãi trong các phase giữa.

## ⚖️ So sánh phương án

**Tách tới mức nào?**

| Mức | Được | Cái giá |
|---|---|---|
| Schema riêng + user và quyền riêng | Chặn được JOIN trái phép; vẫn chung backup, dễ vận hành | Chung bản nâng cấp, chung tài nguyên |
| **Database riêng, chung server** (lab này) | Không JOIN được; dump và khôi phục từng database | Mất transaction và FK; một server hỏng là cả hai hỏng |
| Server riêng | Độc lập về tải, phiên bản, loại database | Thêm chi phí và việc vận hành |

**Chuyển bằng cách nào?**

| Cách | Hợp khi | Cái giá |
|---|---|---|
| Dừng hệ thống, dump rồi restore | Có khung giờ bảo trì, dữ liệu nhỏ | Dừng bán |
| **Dual write trong ứng dụng + backfill** | Sửa được mọi chỗ ghi; ít bảng | Phải tự viết so khớp |
| CDC (Debezium, Lab 11) | Bảng lớn, nhiều chỗ ghi, code cũ không sửa được | Thêm Kafka Connect; bản sao trễ một chút |
| Logical replication của PostgreSQL | Copy nguyên bảng, cùng loại database | Khó đổi cấu trúc bảng giữa đường |

**Khi nào không cần:** một team, một nhịp release thì **schema riêng kèm phân quyền** trong một database là đủ (BeginDDD Lab 27). Có khung
giờ dừng được mười phút thì dump rồi restore rẻ hơn toàn bộ lab này rất nhiều.

Lab dùng một user PostgreSQL cho gọn. Trên hệ thật, mỗi service một user và chỉ có quyền trên database của mình.

Quyết định đầy đủ: [ADR-003](solution/docs/ADR-003-inventory-owns-its-database.md).

## 💥 Break & Fix

### Break 1: chuyển đọc trước khi backfill

"Dual write chạy rồi, chuyển đọc luôn cho nhanh." Ép bằng `--force`:

```powershell
powershell -ExecutionPolicy Bypass -File .\rehearse.ps1 -Break read-early
```

Đo 3 lần: trong 3 giây ở trạng thái đó, khách gặp **819 – 884 lần "không tìm thấy sản phẩm"**, và khoảng **219.500 – 219.700 dòng lệch**.
Không có lỗi 500 nào, nên dashboard lỗi vẫn xanh. Càng khó thấy hơn: sản phẩm bán chạy "tự hiện lại" sau đơn đầu tiên, vì dual write vừa copy nó.

**Fix:** lùi về `DualWrite` (vài chục mili-giây), backfill, `verify` về 0, rồi chuyển lại. Bỏ `--force` thì công cụ tự từ chối.

### Break 2: upsert không có version

Xoá dòng `WHERE excluded.version > mine.version` rồi diễn tập lại. Hai lần đo, `verify` báo **4 dòng** và **2 dòng** lệch trên khoảng 230.000. Lỗi
hiếm và im lặng như vậy, nếu không so khớp thì vài tuần sau kho mới phát hiện.

### Break 3: báo cáo cũ vẫn trả lời

Sau `NewOnly`, `GET /reports/stock-join` vẫn chạy, không lỗi, nhưng số tồn kho đã cũ. Sau một lần diễn tập, bảng cũ thiếu **1.639** đơn vị giữ hàng so
với bảng mới.

**Fix:** dùng `/reports/stock`, và kết thúc bước contract bằng cách đổi tên hoặc thu quyền đọc bảng cũ. Gãy to tiếng tốt hơn sai im lặng.

## 🔭 Quan sát

- `status`: phase, tổng số dòng hai bên, bất biến *tổng đang giữ = tổng các dòng giữ hàng*.
- Log `Copy of SKU-… failed; repair will pick it up`: một lần copy bị lỗi. Trên hệ thật, biến nó thành metric và đặt cảnh báo.
- `verify` có thể thấy dòng lệch giả vì đọc hai database ở hai thời điểm, nên công cụ đọc lại các dòng nghi ngờ rồi mới kết luận.
- Trên hệ thật: chạy `verify` định kỳ suốt giai đoạn chuyển, không chỉ trước khi bấm nút.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 20/20 xanh.
- [ ] Diễn tập xong: 0 lỗi, 0 dòng mất, invariant `ok`.
- [ ] `switch ReadNew` bị từ chối khi chưa backfill.
- [ ] Giải thích được vì sao phải bật dual write trước backfill.
- [ ] Giải thích được cái gì giúp lùi từ `NewPrimary` về `ReadNew`.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (xoá container **và** dữ liệu của lab):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Tách một bảng sang database khác mà không dừng hệ thống, bạn làm thế nào?</summary>

Bật dual write với database cũ là chính, backfill theo lô, so khớp tới khi lệch bằng 0, chuyển đọc, rồi chuyển ghi nhưng vẫn copy ngược
về bên cũ. Chạy ổn một thời gian mới bỏ bảng cũ. Mỗi bước deploy riêng và lùi được, trừ bước cuối.
</details>

<details><summary>2. Dual write có vấn đề gì?</summary>

Hai lần ghi không nằm trong một transaction. Lần hai có thể lỗi, hoặc process chết ở giữa. Vì vậy phải chọn một bên làm chính, cho
phép copy lỗi mà không làm hỏng đơn, và có công cụ so khớp. Dual write chỉ nên là trạng thái tạm; đồng bộ lâu dài thì dùng outbox hoặc CDC.
</details>

<details><summary>3. Báo cáo cần dữ liệu của 5 service thì làm sao?</summary>

Ít dữ liệu và cần số mới nhất: API composition, gọi theo lô để tránh N+1. Lọc, sắp xếp chéo nhiều service hoặc dữ liệu lớn: dựng một
read model nhận event từ các service (CQRS), hoặc kho dữ liệu riêng. Không cấp quyền đọc thẳng database của nhau.
</details>

<details><summary>4. Rollback một migration dữ liệu thế nào?</summary>

Chuẩn bị đường lùi trước khi đi: sau khi đổi database chính vẫn ghi ngược về bên cũ. Lùi khi đó chỉ là đổi phase. Tách riêng bước
không lùi được (xoá bảng, xoá cột) và làm sau cùng.
</details>

<details><summary>5. Không còn transaction chung thì giữ đơn hàng và tồn kho đúng bằng cách nào?</summary>

Giữ hàng trước, idempotent theo mã đơn để gọi lại không trừ hai lần. Ghi đơn sau; lỗi thì trả hàng (compensation). Trường hợp process
chết ở giữa cần outbox hoặc saga để làm nốt.
</details>

<details><summary>6. Database per service có nghĩa mỗi service một server?</summary>

Không. Schema hoặc database riêng trên cùng server, với user và quyền riêng, đã giữ được ranh giới. Tách server khi tải, phiên bản
hoặc yêu cầu độ sẵn sàng thật sự khác nhau.
</details>

**STAR mẫu:** *S* — báo cáo kho JOIN thẳng bảng đơn hàng nên hai team không ai đổi được bảng, trong khi shop bán 24/7. *T* — đưa tồn
kho sang database riêng, không dừng, có đường lùi. *A* — đi qua năm phase với dual write có version, backfill theo lô, so khớp từng dòng,
khoá chuyển phase, và diễn tập cả lần lùi dưới tải. *R* — khoảng 20.000 đơn trong lúc chuyển, 0 lỗi, 0 dòng mất, mỗi lần chuyển ghi chỉ phải
chờ dưới 0,11 giây. *(Khi kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [Database per service](https://microservices.io/patterns/data/database-per-service.html) — ba mức tách, cách dựng rào chắn, và những gì phải trả giá.
- ⭐ [Parallel Change](https://martinfowler.com/bliki/ParallelChange.html) — ba bước expand, migrate, contract, áp dụng cả cho database lẫn API.
- [Microservices – Fowler & Lewis](https://martinfowler.com/articles/microservices.html) — đọc mục "Decentralized Data Management".

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `NotImplementedException: TODO Lab 02 (n)` | Chưa làm TODO | Theo bảng ở 🛠️ |
| `REFUSED DualWrite -> ReadNew: … rows differ` | Chưa backfill, hoặc có lần copy lỗi | `backfill`, `verify`, còn lệch thì `repair` |
| Test báo Docker không chạy | Rancher Desktop đang tắt | Mở lại, đợi `docker info` chạy được |
| `port is already allocated` (5434) | Có PostgreSQL khác dùng cổng này | Đổi cổng trong `docker-compose.yml`, đặt biến `LAB02_SERVER` (Migrator) và `Database__Server` (API) |
| `port 5120 is in use` | Có API đang chạy sẵn | Tắt nó, hoặc thêm `-Port 5121` |
| Lệnh chuyển phase chờ mãi khi có tải | Dùng `SELECT … FOR SHARE` làm khoá: người đọc mới liên tục chen trước | Dùng advisory lock như `PhaseGate` |
| Pool cạn khi nhiều đơn bị từ chối cùng lúc | Giữ một connection lại xin thêm từ cùng pool | Đọc trên cùng connection, như `StockStore.ReserveAsync` |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
