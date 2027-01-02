# Lab 33 — Khôi phục thảm hoạ: "Ai đó chạy DELETE không WHERE"

> Module 6 – Vận hành nâng cao · 🔥 challenge · ~3 giờ · Yêu cầu: xong Lab 09, Lab 11 và Lab 25, Docker, `kubectl`, `helm` · Jira: [`TECH-247`](https://henryit.atlassian.net/browse/TECH-247)

## 🎫 Ticket

**SF-4331** · Người yêu cầu: **Hà (quản lý kho)** · Ưu tiên: **Critical**

> **Hà (quản lý kho), 10:52:** màn hình kho trống trơn. Không có đơn nào để đóng gói, không có cả sản phẩm.
> **Khoa (SRE):** mọi dashboard đều xanh. Khách vẫn đặt hàng, vẫn trả tiền… Ai vừa vào database Inventory?
> **Minh (Payment), nhỏ giọng:** mình xoá một sản phẩm test. Lúc 10:14. Mình nghĩ là mình có gõ `WHERE`.
> **Khoa (SRE):** khôi phục Inventory về 10:14 thì được. Nhưng Ordering với Payment đang ở 10:52. 38 phút đơn hàng ở giữa thì sao?

**Nhiệm vụ:** lấy lại dữ liệu, đưa ba service về cùng một câu chuyện, và **chứng minh** là không sót đơn nào.

## 🔍 Vì sao vấn đề này xảy ra

- **Không ai báo lỗi.** `DELETE FROM products` đúng cú pháp. `ON DELETE CASCADE` xoá nốt một triệu dòng giữ hàng. Sau đó đơn mới tới, Inventory thấy "sản phẩm lạ", ghi một dòng warning rồi bỏ qua.
- **Standby không cứu được.** Nó lặp lại mọi thứ, gồm cả `DELETE`.
- **Microservices làm việc khôi phục khó hơn.** Với một database duy nhất, quay về 10:14 là cả công ty quay về 10:14. Với ba database, khôi phục một cái là tạo ra **hai sự thật**.

Hai con số phải hỏi trước khi có sự cố:

```mermaid
flowchart LR
  B["Bản sao cuối cùng"] -->|"RPO: mất bao nhiêu dữ liệu?"| X(("💥")) -->|"RTO: bao lâu thì chạy lại?"| O["Khách mua được"]
```

## 🛠️ Giải quyết

```mermaid
flowchart LR
  O[Ordering] -->|orders| K[[Kafka]]
  K --> P[Payment]
  K --> I[Inventory]
  I --> D[(inventory-db<br/>primary + standby)]
  D -->|"WAL liên tục + backup đêm"| S[("S3")]
  S -->|"về 10:14"| N[("database mới")]
  I -.->|switch| N
  R{{Recovery}} -.->|đối soát| O & I & P
```

Vào `start/` (lần đầu khoảng 5 phút rưỡi):

```powershell
.\lab.ps1 up
```

| TODO | File | Việc |
|---|---|---|
| 1 | `k8s/inventory-db.yaml` | Gửi WAL ra S3 liên tục, và một bản backup đầy đủ để bắt đầu |
| 2 | `k8s/restore.yaml` | Dừng đúng lúc; database mới cũng phải có lưu trữ |
| 3 | `Inventory/OrderConsumer.cs`, `Stock.cs` | Vị trí đọc Kafka nằm trong database |
| 4 | `Recovery/Books.cs` | Đối soát ba sổ |
| 5 | `Inventory/Corrections.cs` | Sửa dữ liệu có ticket, có người duyệt, có dấu vết |

### Bước 1: backup đang có thật sự có gì?

ShopFlow có một job `pg_dump` chạy mỗi đêm, xanh từ hai năm nay. Chưa ai từng khôi phục nó. Thử xem:

```powershell
.\lab.ps1 dump
```

```text
pg_dump: OK, 26935997 bytes
  corrections: 0 alive, MISSING in the dump
  positions: 3 alive, MISSING in the dump
  products: 20 alive, 20 in the dump
  receipts: 0 alive, MISSING in the dump
  reservations: 1000500 alive, 1000500 in the dump
```

Job được viết khi Inventory có hai bảng. **Không ai cần backup. Người ta cần khôi phục.** Backup chưa từng khôi phục thử chỉ là một niềm tin.

### Bước 2: quay về được bất kỳ phút nào (TODO 1, 2)

PostgreSQL ghi mọi thay đổi vào **WAL** trước khi ghi vào bảng. Giữ một bản sao đầy đủ cộng toàn bộ WAL sau đó, bạn phát lại được tới *đúng giây bạn muốn*: **point-in-time recovery (PITR)**. Làm TODO 1, 2 rồi:

```powershell
.\lab.ps1 deploy
```

```powershell
.\lab.ps1 drill
```

`drill` khôi phục bản mới nhất ra một database tạm, đo thời gian, so bảng, rồi xoá đi. Đây là lệnh đáng tự động hoá nhất lab.

### Bước 3: hai sự thật (TODO 3)

Khôi phục Inventory về 10:14 rồi, service đọc tiếp Kafka từ đâu? Bình thường **Kafka** giữ vị trí của consumer group, và Kafka đang ở 10:52: "bạn đọc hết rồi mà". 38 phút đơn hàng biến mất, lag bằng 0, không một dòng lỗi.

Cách sửa: cất vị trí **cùng chỗ với dữ liệu**, trong cùng transaction.

```csharp
UPDATE positions SET next_offset = $3 WHERE partition = $1 AND next_offset = $2   -- cùng transaction với việc trừ kho
.SetPartitionsAssignedHandler((_, partitions) => ... stock.NextOffset(p.Partition))  // database bảo đọc từ đâu
```

Giờ khôi phục database là **khôi phục luôn vị trí**. Nó tự biết mình đã lỡ những gì. Event có thể tới hai lần cũng không sao, vì mã đơn là khoá chính và kho chỉ trừ cho dòng mới thêm.

### Bước 4: chạy sự cố

Cửa sổ thứ nhất, cho khách mua trong một phút:

```powershell
.\lab.ps1 trade 60
```

Cửa sổ thứ hai, trong lúc đó:

```powershell
.\lab.ps1 accident
```

```powershell
.\lab.ps1 receive p3 500
```

Một xe hàng vừa tới *sau* sự cố. Nhớ nó. Bây giờ là 10:52, tìm phút 10:14:

```powershell
.\lab.ps1 when
```

```text
2027-01-02T06:33:47.916Z   statement: DELETE FROM products;
```

Tìm được vì server ghi log mọi câu lệnh **của người** (`ALTER ROLE developer SET log_statement = 'all'`), còn của service thì không. Khôi phục, thay giờ của bạn vào:

```powershell
.\lab.ps1 restore "2027-01-02T06:33:47.916Z"
```

Lệnh này tạo **một database mới bên cạnh**. Database hỏng vẫn còn nguyên. Xem thử rồi mới chuyển:

```powershell
.\lab.ps1 switch
```

```powershell
.\lab.ps1 rescue "2027-01-02T06:33:47.916Z"
```

`rescue` lấy xe hàng lúc nãy. Nó không nằm trong Kafka, cũng không có trong bản khôi phục; **chỉ database hỏng biết**. Xoá database hỏng quá sớm là sự cố thứ hai.

### Bước 5: chứng minh (TODO 4, 5)

```powershell
.\lab.ps1 reconcile
```

```text
4550 orders, 4550 reservations, 4550 charges since 12:37:28
  The books agree.
```

Đối soát hỏi mỗi service `GET /books` rồi so từng đơn. Ordering là sổ gốc, vì nó là bên đã nói chuyện với khách. Chỗ nào còn lệch thì:

- **Thiếu giữ hàng** → máy sửa được: `repair`, mặc định chỉ *in kế hoạch*, có giới hạn số lượng, cần `--apply`.
- **Có trừ tiền mà không có đơn**, hoặc lệch số tiền → **người quyết định**. Máy không biết nên hoàn tiền hay dựng lại đơn.

Mọi lần sửa đi qua API, có ticket, người duyệt, giá trị trước và sau, trong cùng transaction với thay đổi. Danh sách đó chỉ thêm được: một trigger từ chối `UPDATE` và `DELETE`.

### 📏 Số đo

Đo ngày 2027-01-02 trên laptop, cluster một node, kho S3 cùng máy, 50 đơn mỗi giây, một triệu dòng cũ.

| | Kết quả |
|---|---|
| Số dòng trên standby sau `DELETE` | 0 sản phẩm |
| Khôi phục lần đầu, phải phát lại nhiều WAL | **khoảng 1 phút 55 giây** |
| Khôi phục khi có backup mới, ít WAL phải phát lại | 37–44 giây |
| Inventory đọc bù 4.460 đơn sau `switch` | xong trong 4 giây, tính cả khởi động lại |
| Đơn bị sót, vị trí do Kafka giữ (`start/`) | **1.073** đơn đã trả tiền, lag báo 0 |
| Đơn bị sót, vị trí trong database (`solution/`) | **0** |
| `drill` khi chưa kịp lưu đoạn WAL cuối (RPO) | mất 2 phút 53 giây |
| `repair` 760 đơn | 5,5 giây |

**RTO ở đây là RTO của lab.** Thời gian thật gồm cả 38 phút chưa ai biết, 10 phút tìm xem ai làm gì, và thời gian tải backup: 500 GB ở 100 MB/giây là hơn 80 phút. Hãy đo bằng dữ liệu của bạn.

**RPO tối đa 5 phút** vì một đoạn WAL được gửi đi khi đầy, hoặc sau 5 phút (`archive_timeout`). Lỗi kiểu `DELETE` thì không mất gì, vì database còn sống và lệnh `restore` gửi nốt đoạn cuối trước.

## ⚖️ So sánh phương án

| | Standby | Standby chạy trễ (1 giờ) | `pg_dump` hằng đêm | Backup + WAL (PITR) | Snapshot ổ đĩa |
|---|---|---|---|---|---|
| Máy chết | ✅ vài giây | ⚠️ phải đuổi kịp | ❌ chậm | ⚠️ vài phút tới vài giờ | ⚠️ |
| `DELETE` không `WHERE` | ❌ | ✅ nếu biết trong 1 giờ | ⚠️ mất tới 24 giờ | ✅ | ⚠️ về lúc chụp |
| Mất cả vùng | ⚠️ nếu ở vùng khác | ⚠️ | ✅ nếu cất nơi khác | ✅ nếu cất nơi khác | tuỳ |
| RPO | gần 0 | gần 0 | 24 giờ | ~5 phút | khoảng giữa hai lần chụp |
| Dùng thêm cho | đọc | – | đổi phiên bản, chép một bảng | dựng môi trường thử | nhân bản nhanh |

Hệ thống thật cần **standby cho máy chết, và PITR cho người lầm**. Cái này không thay cái kia.

**Ba cách dùng bản khôi phục:**

| | Khi nào |
|---|---|
| Chép ngược đúng phần bị xoá sang database đang chạy | Chỉ một bảng hỏng, phần còn lại vẫn đúng. Nhẹ nhất, hãy hỏi câu này trước |
| Chuyển hẳn sang bản khôi phục rồi phát lại event (lab) | Hỏng rộng, hoặc không biết hỏng tới đâu |
| Đưa cả ba service về cùng một phút | Gần như không bao giờ: bạn xoá đơn và tiền thật của khách |

**Khi nào không cần:** dữ liệu dựng lại được từ chỗ khác: read model, chỉ mục tìm kiếm, cache. Ở đó kế hoạch khôi phục là "xoá đi, đọc lại từ đầu" (Lab 12), và chỉ cần đo xem mất bao lâu. Trên cloud, database có quản lý đã làm sẵn PITR; việc của bạn còn lại là **diễn tập, đối soát, và phần event**.

## 💥 Break & Fix

Làm trong `solution/`. Cho `kubectl` nói chuyện với cluster của lab:

```powershell
$env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)
```

1. **Quên ghi giờ.** Sau một lần `accident`, chạy `.\lab.ps1 restore` không có giờ.

   <details><summary>Kết quả</summary>

   Khôi phục thành công. **0 sản phẩm.** PostgreSQL phát lại mọi thứ trong kho lưu trữ, gồm cả `DELETE`.

   Thử thêm một giờ ở tương lai: `recovery ended before configured recovery target was reached`, database không lên. PostgreSQL chỉ dừng khi gặp transaction *đầu tiên sau* giờ đó; không có thì nó coi là hỏng. Và luôn ghi múi giờ: không ghi thì CloudNativePG hiểu là UTC, lệch bảy tiếng ở Hà Nội.
   </details>

2. **Backup ngừng chạy, không ai biết.**

   ```powershell
   kubectl scale deployment s3 -n backup --replicas=0
   ```

   Chạy `trade 30`. Khách có thấy gì không? Có gì đỏ không?

   <details><summary>Chỗ duy nhất thấy được</summary>

   Khách không thấy gì. `kubectl get cluster.postgresql.cnpg.io -n shop` vẫn ghi **Cluster in healthy state**. Chỉ có điều kiện `ContinuousArchiving` là `False`, và `failed_count` trong `pg_stat_archiver` tăng dần.

   WAL chưa gửi được thì PostgreSQL phải giữ lại. Đủ lâu thì đầy đĩa, và database dừng: backup hỏng trở thành sập hẳn (bạn đã thấy đĩa đầy ở Lab 32). Cần alert cho "lần lưu trữ thành công cuối cùng cách đây bao lâu". Bật lại bằng `--replicas=1`: các đoạn WAL đang chờ tự đi hết trong vài giây.
   </details>

3. **Kafka quên trước bạn.** Backup giữ 30 ngày, Kafka giữ event 7 ngày. Sau `accident`, chạy `.\lab.ps1 expire` (Kafka xoá hết event cũ), rồi `restore` với giờ đúng và `switch`.

   <details><summary>Kết quả và cách sửa</summary>

   Inventory **dừng đọc và kêu**: `Kafka has already deleted events that are missing here`. Đó là nhờ `AutoOffsetReset.Error`. Với `Earliest` hay `Latest` nó sẽ đi tiếp như không có gì, và 760 đơn biến mất trong im lặng.

   ```powershell
   .\lab.ps1 skip --ticket SF-4331 --by khoa
   ```

   ```powershell
   .\lab.ps1 repair --ticket SF-4331 --by khoa
   ```

   Lần đầu `repair` từ chối: 760 lớn hơn giới hạn 100. Số lớn thường có nghĩa là *câu hỏi sai* (Inventory chỉ đang chậm?). Kiểm tra rồi mới thêm `--max 760 --apply`. Xem dấu vết:

   ```powershell
   .\lab.ps1 sql "SELECT * FROM corrections ORDER BY id LIMIT 5"
   ```
   </details>

4. **Lần này Ordering mất dữ liệu.** Xoá ba đơn trong database của Ordering:

   ```powershell
   kubectl exec deployment/books-db -n shop -- psql -U shop -d ordering -c 'DELETE FROM orders WHERE id IN (SELECT id FROM orders ORDER BY ordered_at DESC LIMIT 3)'
   ```

   Chờ 10 giây, `reconcile`, rồi `repair`. Vì sao kế hoạch sửa là 0?

   <details><summary>Trả lời</summary>

   `ChargedForNobody: 3` và `ReservedForNobody: 3`. Ordering là sổ gốc, và sổ gốc vừa quên ba khách. Máy mà "sửa" theo sổ gốc thì sẽ xoá giữ hàng và hoàn tiền cho ba đơn có thật. Nên nó đưa cho người.

   Đơn vẫn còn: event `orders` trong Kafka có đủ nội dung. Dựng lại từ đó, trước khi hết 7 ngày.
   </details>

5. **Hai lần sự cố trong một ngày.** Sau khi `switch`, xoá khối `plugins` trong `restore.yaml`, làm lại một vòng `accident` → `restore` → `switch`, rồi thử thêm một vòng nữa. Lần thứ hai khôi phục từ đâu?

   <details><summary>Trả lời</summary>

   Không từ đâu cả: `inventory-db-… does not start, so it is gone again`, và bản backup sau `switch` cũng `failed`. Database khôi phục là database *mới*: nó cần kho lưu trữ riêng và một bản backup đầy đủ riêng ngay lập tức. Vì vậy `switch` chạy backup luôn, và có test `A_restored_database_has_an_archive_again`.
   </details>

## 🔭 Quan sát

Xem tận mắt những gì nằm trong kho (mỗi bucket là một thư mục):

```powershell
kubectl exec deployment/s3 -n backup -- sh -c 'ls /data/inventory/*/base /data/inventory/*/wals/* | tail -20'
```

Tên file WAL bắt đầu bằng **timeline**: `00000001…` trước lần khôi phục, `00000002…` sau đó. Nhờ vậy lịch sử mới không ghi đè lịch sử cũ, và bạn được thử nhiều mốc giờ khác nhau.

Bốn con số nên có trên dashboard và có alert:

| Số | Vì sao |
|---|---|
| Lần lưu trữ WAL thành công gần nhất | Đây là RPO *ngay lúc này* |
| Lần diễn tập thành công gần nhất, và mất bao lâu | Đây là RTO *thật* |
| Số chỗ lệch khi đối soát | Phát hiện sau 1 giờ thay vì khi kho gọi điện |
| Số đơn bị bỏ qua vì "sản phẩm lạ" | Sự cố này đã hiện ở đây từ giây đầu tiên |

Lưu ý: vị trí không còn nằm trong Kafka, nên công cụ đo lag theo consumer group (KEDA ở Lab 29 cũng vậy) không thấy Inventory nữa. Dùng `GET http://127.0.0.1:5441/lag`.

## ✅ Kiểm chứng

```powershell
dotnet run --project tests/ShopFlow.Lab33.Tests
```

`solution/`: **18/18 xanh**. `start/`: 12 đỏ, 6 xanh. Cần Docker: test chạy PostgreSQL và Kafka thật, và "khôi phục" bằng `CREATE DATABASE … TEMPLATE` nên chỉ mất vài giây.

Lab xong khi sau một lần `accident`, `reconcile` trả lời `The books agree.` và số p3 trong kho có tính xe 500 cái của Hà.

Trong lab bạn gõ `drill` và `reconcile` bằng tay. Ở hệ thống thật hai lệnh này phải tự chạy theo lịch, và có người nhận khi chúng đỏ ([ADR-034](solution/docs/ADR-034-restore-beside.md)).

## 🎤 Góc phỏng vấn

<details><summary>1. Replica có phải là backup không?</summary>

Không. Replica chống máy chết: nó giống bản chính *ngay bây giờ*, kể cả cái sai. Backup chống lỗi của người và của code: nó cho bạn *quá khứ*. Trong lab của tôi standby mất sạch dữ liệu cùng lúc với primary. Replica chạy trễ là ở giữa: cứu được nếu phát hiện kịp.
</details>

<details><summary>2. RPO và RTO khác nhau thế nào? Ai quyết định?</summary>

RPO nhìn về sau: được phép mất bao nhiêu dữ liệu. RTO nhìn về trước: được phép ngừng bao lâu. Nghiệp vụ quyết định, sau khi kỹ thuật nói giá. Tôi sẽ hỏi cho từng loại dữ liệu: đơn hàng cần khác với lịch sử xem trang.
</details>

<details><summary>3. Khôi phục một service, các service khác đã đi tiếp. Làm gì?</summary>

Không kéo các service khác lùi theo. Khôi phục bên cạnh, cho service đọc lại event từ đúng chỗ nó dừng, với handler idempotent. Muốn vậy, vị trí phải được khôi phục cùng dữ liệu. Rồi đối soát với service là sổ gốc, phần còn lệch thì sửa có kiểm toán.
</details>

<details><summary>4. Vì sao không dựa vào offset của Kafka?</summary>

Vì offset và dữ liệu là hai kho. Khôi phục một kho là chúng lệch nhau. Ghi cùng một transaction thì không lệch được, và còn bỏ được một kiểu xử lý trùng. Cái giá: công cụ đo lag không thấy nữa, và phải tự lo việc hai pod cùng giữ một partition. Tôi dùng `UPDATE … WHERE next_offset = <cái tôi mong đợi>`.
</details>

<details><summary>5. Phát lại event có gì nguy hiểm?</summary>

Ba thứ. Tác động ra ngoài: gửi lại email, trừ tiền lại; cần khoá idempotent ở tận nơi nhận. Event đã bị xoá: so thời gian giữ của Kafka với của backup, và dừng lại khi thiếu. Quyết định khác đi: cùng event nhưng dữ liệu xung quanh khác thì kết quả có thể khác với điều đã nói với khách, nên mới cần đối soát.
</details>

<details><summary>6. Làm sao biết backup dùng được?</summary>

Khôi phục nó, theo lịch, tự động. Kiểm ba điều: đủ bảng, dòng mới nhất cũ bao lâu, mất bao nhiêu phút. GitLab năm 2017 có `pg_dump`, snapshot và bản sao; khi cần thì kho `pg_dump` trống rỗng mà không ai hay, và họ lấy lại được nhờ một snapshot do một kỹ sư chụp tay khoảng sáu giờ trước.
</details>

<details><summary>7. Ngăn chuyện này từ đầu thế nào?</summary>

Người chỉ được đọc; quyền ghi xin theo giờ và có ghi log. Thay đổi dữ liệu đi qua script có review, chạy trong transaction, in số dòng trước khi commit. Bỏ `ON DELETE CASCADE` ở bảng quan trọng: không có nó, câu `DELETE` kia đã báo lỗi. Xoá mềm cho thứ người dùng xoá. Và đừng phạt người gõ lệnh: nếu Minh sợ thì 38 phút đã thành ba ngày.
</details>

**STAR mẫu:** *S* — một câu `DELETE` xoá sạch dữ liệu kho, standby xoá theo, đơn hàng vẫn vào. *T* — lấy lại dữ liệu mà không kéo lùi đơn và tiền của khách. *A* — dựng PITR, khôi phục thành database mới, đưa vị trí đọc Kafka vào database để service tự đọc bù, cứu hàng nhập từ database hỏng, viết đối soát ba service và công cụ sửa có duyệt. *R* — số đơn sót từ 1.073 về 0, khôi phục trong khoảng hai phút, và một bài diễn tập đo RTO, RPO thật. (Đây là số của lab, trên laptop với một triệu dòng. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [PostgreSQL: Continuous Archiving and PITR](https://www.postgresql.org/docs/current/continuous-archiving.html) — gốc của mọi công cụ. Đọc kỹ phần 25.3.5 và 25.3.6 về timeline.
- ⭐ [GitLab: postmortem sự cố database 31/01/2017](https://about.gitlab.com/blog/postmortem-of-database-outage-of-january-31/) — một đội giỏi, một đêm dài, và các backup không dùng được. Đọc phần phân tích "The 5 Whys".
- [CloudNativePG: Recovery](https://cloudnative-pg.io/docs/current/recovery/) và [WAL archiving](https://cloudnative-pg.io/docs/current/wal_archiving/) · [plugin Barman Cloud](https://cloudnative-pg.io/plugin-barman-cloud/docs/usage/).
- [Google SRE Book: Data Integrity](https://sre.google/sre-book/data-integrity/) — ba lớp: xoá mềm, backup, phát hiện sớm.
- [Confluent: Kafka Consumer](https://docs.confluent.io/platform/current/clients/consumer.html) — đoạn "Coordinating offset commits with external systems" chính là TODO 3.
- [AWS REL09-BP04: khôi phục thử định kỳ](https://docs.aws.amazon.com/wellarchitected/latest/reliability-pillar/rel_backing_up_data_periodic_recovery_testing_data.html) · [Azure: chiến lược khôi phục thảm hoạ](https://learn.microsoft.com/en-us/azure/well-architected/reliability/disaster-recovery) · [Azure PostgreSQL: backup và restore](https://learn.microsoft.com/en-us/azure/postgresql/backup-restore/concepts-backup-restore).

## 🧯 Lỗi thường gặp

| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `requested plugin is not available` ở bản backup đầu tiên | Vừa bật backup cho database đang chạy, pod chưa kịp có plugin | `.\lab.ps1 deploy` tự làm lại; tự tay thì `.\lab.ps1 backup` |
| Backup đứng ở `started` nhiều phút | Chờ checkpoint chạy chậm. Tôi từng chờ 4 phút 46 giây | `immediateCheckpoint: true` trong `ObjectStore` |
| `recovery ended before configured recovery target was reached` | Không có transaction nào sau giờ đó trong kho lưu trữ | Chọn giờ sớm hơn, hoặc bỏ giờ để lấy tất cả |
| Database mới không lên, báo kho lưu trữ không trống | Tên đã dùng ở lần trước, WAL cũ còn đó | Mỗi lần khôi phục một tên mới |
| `switch` cảnh báo Kafka đã xoá event | Database quay về xa hơn thời gian giữ của Kafka | Break & Fix 3 |
| `reconcile` lúc nào cũng lệch vài đơn | Đơn đang trên đường | Lệnh đã bỏ qua 10 giây cuối; chờ lag về 0 |
| `when` không in gì | Pod của database đã khởi động lại, log cũ mất | Hệ thống thật gửi log ra ngoài (Lab 20) |

## 🧠 Quiz

[QUIZ.md](QUIZ.md) — 30 câu, đạt ≥ 25.

**Dọn dẹp:** `.\lab.ps1 down` chỉ xoá cluster `sf33`.
