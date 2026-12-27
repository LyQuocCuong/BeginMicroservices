# Lab 22 — Load test & capacity: "Black Friday gấp 10 lần, cần bao nhiêu máy?"

> Module 4 – Vận hành · ~3 giờ · Yêu cầu: Docker (~2 GB RAM trống), nên làm Lab 07 trước · Jira: [`TECH-236`](https://henryit.atlassian.net/browse/TECH-236)

## 🎫 Ticket

**SF-4221** · Người yêu cầu: **anh Đức (CFO)** · Ưu tiên: **High** · Hạn: 3 tuần trước Black Friday

> **Đức:** marketing nói cao điểm sẽ có 100 khách vào mỗi giây, gấp 10 lần ngày thường. Mình cần bao nhiêu máy, trong bao lâu? Mình cần **con số** để duyệt chi, không cần "chắc là đủ".
> **Khoa (SRE):** năm ngoái đã test với 100 user, xanh hết. Vậy mà 9 giờ tối hôm đó cả trang sản phẩm cũng không mở nổi. CPU lúc đó có 30%. Tụi mình bật thêm máy, không ăn thua.

**Nhiệm vụ:** tìm xem bài test năm ngoái sai ở đâu, tìm và gỡ thứ đã làm shop sập, rồi đưa cho anh Đức một con số **có cách tính**.

## 🔍 Vì sao vấn đề này xảy ra

Có hai cái sai, và cái thứ nhất che cái thứ hai.

**Bài test hỏi sai câu.** "100 khách mỗi giây" là tốc độ khách **tới**. "100 user" là số người **đang ở trong shop**. Hai con số này nối với nhau bằng **định luật Little**:

> số người bên trong = số người tới mỗi giây × thời gian mỗi người ở lại

Một lượt khách ở lại 4,9 giây. Muốn có 100 khách mỗi giây thì phải có khoảng **490** người bên trong. Còn 100 user thì chỉ là khoảng **20 khách mỗi giây**.

**Thứ làm sập không phải là CPU.** Mỗi checkout lấy một số hoá đơn từ **một dòng duy nhất** trong database, rồi giữ dòng đó suốt 0,3 giây ngân hàng suy nghĩ. Mỗi lúc chỉ một người giữ được, nên cả shop bán tối đa 1 / 0,3 ≈ 3 đơn mỗi giây. Ngày thường chưa tới 1 đơn mỗi giây, không ai thấy gì.

```mermaid
flowchart LR
  K[k6: 100 khách/giây] --> S1[shop 1] & S2[shop 2] & S3[shop N]
  S1 & S2 & S3 -->|pool 20 kết nối| DB[(PostgreSQL)]
  DB --- R["dòng invoice_counter<br/>mỗi lúc một người giữ"]
  S1 & S2 & S3 -.->|0,3 giây, trong lúc GIỮ dòng đó| B([Ngân hàng])
```

## 🛠️ Giải quyết

Đứng ở `start/`. Bật shop với 4 replica, mỗi replica nửa CPU:

```powershell
dotnet run --project src/ShopFlow.Drill -- up 4
```

`start/` và `solution/` dùng chung container, nên đổi thư mục thì chạy lại lệnh trên. Mỗi container có **giới hạn CPU**. Không có giới hạn thì bạn đang đo cái laptop của mình.

**Bước 0 — chạy lại bài test năm ngoái:**

```powershell
dotnet run --project src/ShopFlow.Drill -- run last-year
```

Xanh hết. Bạn sẽ tìm ra vì sao nó không có nghĩa gì. Giờ chạy test, lúc đầu **29/33** đỏ:

```powershell
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `Capacity/Laws.cs` | Bốn định luật, mỗi cái một dòng |
| 2 | `k6/black-friday.js` | Khách tới theo **tốc độ**, không theo số user |
| 3 | `k6/breakpoint.js` | Tăng dần cho tới khi gãy, rồi dừng |
| 4 | `Shop/Checkout.cs` | Gỡ nút thắt. **Đo trước khi sửa!** |
| 5 | `Capacity/CapacityPlan.cs` | Bao nhiêu replica? Khi nào thì bao nhiêu cũng không đủ? |
| 6 | `docs/capacity-black-friday.md` | Câu trả lời cho anh Đức |

### Bước 1: một lượt khách, không phải một request

[`k6/lib/visit.js`](solution/k6/lib/visit.js) có sẵn: xem danh sách, xem hai sản phẩm, 30% bỏ vào giỏ, 8% trả tiền, và **nhìn màn hình** trung bình 2 giây giữa mỗi lần bấm. Ba điều dễ bỏ qua:

- Đơn vị là **lượt khách**. Anh Đức và marketing nói về khách, không nói về request.
- Tỉ lệ 8% quyết định tất cả. Kịch bản chỉ mở trang chủ thì không bao giờ tìm ra nút thắt này. Lấy tỉ lệ từ số liệu thật của shop.
- `noVUConnectionReuse` và DNS xoay vòng: không có chúng, k6 giữ kết nối cũ và dồn khách vào vài replica.

### Bước 2: open model

| | Closed model (`constant-vus`) | **Open model** (`constant-arrival-rate`) |
|---|---|---|
| Khách mới tới khi | có người đi ra | tới giờ thì tới |
| Shop chậm đi thì | tải **tự giảm** | khách dồn lại, như thật |
| Hợp với | số người cố định: nhân viên kho, worker, batch | web công khai |

[`black-friday.js`](solution/k6/black-friday.js) dùng open model. Có hai con số phải để ý:

- `preAllocatedVUs`: mỗi người đang ở trong shop cần một VU. Lấy định luật Little, nhân 4 để dành chỗ cho lúc shop chậm.
- `dropped_iterations: count==0`: hết VU thì k6 **bỏ qua** khách mới, và chỉ ghi vào metric này. Không có ngưỡng này thì open model lặng lẽ biến thành closed model. Đo thử ở shop cũ với chỉ 100 VU: 3.123 khách không được gửi, trong khi mọi p95 đều xanh.

[`breakpoint.js`](solution/k6/breakpoint.js) tăng dần số khách rồi tự dừng khi gãy.

**Bẫy: p95 của cả bài test.** Bản đầu của lab chỉ có một ngưỡng p95 chung. Shop cũ tới hạn ở khoảng 44 khách/giây, mà k6 mãi tới 73 mới kêu, vì nửa đầu êm ả che cho nửa sau. Bản hiện tại đánh dấu khách theo bậc ("tới lúc có tối đa 50 khách/giây"), và **mỗi bậc phải tự giữ lời hứa**. Kết quả: gãy ở bậc 40–50.

### Bước 3: ai đang bận?

k6 nói được là **chậm**, không nói được **vì sao**. Vì vậy `Drill run` nhìn phía bên kia trong lúc k6 chạy, và chia cho số lượt khách:

| Bản cũ, 4 replica, 100 khách/giây | Mỗi lượt khách dùng | Bận, trung bình cả bài |
|---|---|---|
| CPU của shop (4 × 0,5) | 9,5 ms | 33% |
| CPU của PostgreSQL | 1,9 ms | 13% |
| **Dòng số hoá đơn** | 12,3 ms | **85%** |
| Kết nối đang đợi khoá | | trung bình 51, cao nhất 79 trên 80 |

CPU rảnh, PostgreSQL rảnh, mà shop thì sập. **Khoá không tốn CPU, RAM hay disk, nên không dashboard nào tô đỏ nó.** Phải hỏi thẳng PostgreSQL xem các kết nối đang đợi gì (`pg_stat_activity`, `wait_event_type = 'Lock'`).

Vì sao **trang sản phẩm** cũng chết, dù nó không cần số hoá đơn? Mỗi checkout đứng chờ khoá vẫn cầm một kết nối. Pool có 20. Khi cả 20 đều đang đứng chờ, trang sản phẩm không còn kết nối nào để đọc.

### Bước 4: gỡ nút thắt

[`Checkout.cs`](solution/src/ShopFlow.Shop/Checkout.cs). Ngân hàng vẫn chậm như cũ. Chỉ là không ai phải đợi ngân hàng **của người khác** nữa:

1. Ghi đơn `pending`, trả kết nối lại.
2. Gọi ngân hàng. Không transaction, không kết nối.
3. Transaction ngắn: lấy số hoá đơn, đổi đơn sang `paid`, commit. Dòng chung bị giữ khoảng 3 ms thay vì 300 ms.

**Bẫy:** đảo thứ tự thì có thêm một trạng thái mới. Service chết ngay sau khi ngân hàng trừ tiền thì đơn đứng ở `pending`. Như vậy vẫn tốt hơn bản cũ: ở bản cũ transaction bị huỷ, tiền mất mà **không còn dấu vết nào** của đơn. Job dọn đơn `pending` không nằm trong lab này.

### Bước 5: từ số đo tới số máy

Đừng nhân 10 số máy. Hãy tính theo **demand**: mỗi lượt khách dùng bao nhiêu *giây* của từng tài nguyên, không tính thời gian chờ. Gần điểm gãy thì thời gian trả lời tăng vọt, còn demand thì không, nên đo được mà không cần làm sập hệ thống.

**Bẫy: đo lúc quá êm.** Ở 20 khách/giây, PostgreSQL có vẻ tốn 3,4 ms mỗi lượt. Ở 100 khách/giây chỉ còn 1,6 ms: các việc nền chạy đều đều dù có khách hay không, và lúc vắng thì ít khách phải "gánh" chúng. Con số đầu khiến `plan` nói 200 khách/giây là không thể. Con số sau nói 9 replica là đủ. CPU của shop cũng vậy: trên cùng một replica, 9,3 ms ở 20 khách/giây và 7,7 ms ở 70; vừa bật lên thì tới 11,3 ms. Hãy đo lại ở tải **gần với tải thật** trước khi hứa.

| Định luật | Công thức | Dùng để |
|---|---|---|
| Little | L = X × W | Bao nhiêu VU, bao nhiêu kết nối |
| Utilisation | U = X × D / m | Tài nguyên này bận bao nhiêu |
| Trần | X tối đa = m / D | Gãy ở đâu, và **ai gãy trước** |
| Hàng đợi (M/M/1) | chậm đi 1 / (1 − U) lần | Vì sao dừng ở 60%: 60% là 2,5 lần, 90% là 10 lần, 95% là 20 lần |

[`CapacityPlan.cs`](solution/src/ShopFlow.Capacity/CapacityPlan.cs) chia tài nguyên làm hai loại, và đây là ý quan trọng nhất của lab:

- **Mỗi replica mang theo phần của mình** (CPU của shop): số replica = nhu cầu / 60%, làm tròn lên, cộng **một** máy dự phòng.
- **Cả shop dùng chung** (CPU của PostgreSQL, dòng số hoá đơn): thêm replica không đổi gì. Vượt trần thì câu trả lời đúng là **"không số máy nào đủ"**.

```powershell
dotnet run --project src/ShopFlow.Drill -- plan 10 100 200
```

### Bước 6: câu trả lời cho anh Đức

Bản mẫu: [capacity-black-friday.md](solution/docs/capacity-black-friday.md). Câu đầu tiên là câu trả lời. Phần quan trọng nhì là "điều có thể làm con số này sai".

### 📏 Số đo

Đo ngày 2026-12-27: Windows 11, Docker 32 luồng CPU, 23 GB RAM; shop 0,5 CPU mỗi replica, PostgreSQL 17 với 1 CPU, k6 2.4.0. Mỗi lượt 40 giây, chạy một lần. Trang có 10.000 vòng PBKDF2 để giả chi phí của trang thật, "ngân hàng" là chờ 300 ms. Số của bạn sẽ khác, **hình dạng** thì không.

**100 khách mỗi giây, trước và sau khi sửa checkout:**

| | Bản cũ, 4 replica | **Bản mới, 5 replica** |
|---|---|---|
| Trang sản phẩm, p95 | 4,8 giây | **5 ms** |
| Checkout, p95 | 30 giây | **313 ms** |
| Lỗi | 4,6% | 0% |
| Dòng số hoá đơn bị giữ, mỗi lượt khách | 23 ms (đo lúc khoẻ) | 0,2 ms |

Thêm một replica không phải là lý do: Break 3 cho thấy bản cũ có 8 replica vẫn sập.

**Tính trước, rồi làm gãy thật:**

| | Trần tính từ demand | `breakpoint` gãy ở bậc |
|---|---|---|
| Bản cũ, 4 replica | **44** (dòng số hoá đơn) | **40–50** |
| Bản mới, 1 replica | 44 nếu đo ở 20 khách/giây, 65 nếu đo ở 70 | 80–90 |
| Bản mới, 2 replica | gấp đôi: 88 tới 130 | 160–180 |
| Bản mới, 4 replica | 176 tới 260 | chưa gãy ở 300, nhưng p95 của trang đã từ 5 lên 47 ms |

Với dòng bị khoá, bản tính trúng ngay. Với CPU, nó **thấp hơn thực tế**, vì hai lý do: demand giảm khi đông khách, và hàng đợi cần vài giây mới dài ra trong lúc k6 vẫn đang tăng tải. Vì vậy đừng lấy số của breakpoint làm công suất: ở 70 khách/giây một replica vẫn xanh trong 25 giây, nhưng theo phép tính thì CPU đã cần 107%, tức là hàng đợi chỉ có dài ra. Sai về phía thận trọng thì vẫn dùng để duyệt chi được.

`plan` sau khi đo ở 100 khách/giây:

| Khách mỗi giây | 10 | 100 | 150 | 200 |
|---|---|---|---|---|
| Bản mới | 2 replica | **5** | 7 | 9 |
| Bản cũ | 2 | không số nào đủ: tối đa 26 khách/giây | | |

## ⚖️ So sánh phương án

| Kiểu test | Câu hỏi | Trong lab |
|---|---|---|
| **Smoke** | Kịch bản có chạy không? | `run black-friday RATE=1 DURATION=10s` |
| **Load** | Ngày thường có ổn không? | `RATE=10` |
| **Stress** | Cao điểm có ổn không? | `RATE=100` |
| **Spike** | Tăng vọt trong vài giây thì sao, và có **hồi lại** không? | `black-friday` vào thẳng 100 khách/giây, không dốc lên |
| **Soak** | Sau nhiều giờ có rò rỉ gì không? | `RATE=60 DURATION=4h`, xem Lab 23 |
| **Breakpoint** | Gãy ở đâu, gãy thế nào? | `run breakpoint` |

| Cách trả lời "cần bao nhiêu máy" | Mạnh | Yếu |
|---|---|---|
| Nhân theo tỉ lệ (10 lần khách, 10 lần máy) | Nhanh | Sai ngay khi có một thứ dùng chung |
| Chỉ load test | Thấy cả điều không ngờ tới | Chỉ biết đúng điểm đã thử, tốn máy |
| Chỉ tính theo demand | Rẻ, biết được nút thắt **kế tiếp** | Chỉ thấy tài nguyên mà bạn đã nghĩ tới |
| **Tính trước, load test để kiểm chứng** (lab) | Hai cách kiểm tra lẫn nhau | Tốn công hơn |
| Autoscaling | Theo kịp nhu cầu lạ | Bật máy mất thời gian, và vẫn không cứu được thứ dùng chung (Lab 25, 29) |

| Số hoá đơn liên tục | Mạnh | Yếu |
|---|---|---|
| **Dòng đếm, giữ thật ngắn** (lab) | Không có lỗ hổng, có số ngay | Vẫn có trần, chỉ là cao hơn nhiều |
| `SEQUENCE` | Gần như không có trần | Rollback để lại lỗ hổng |
| Job cấp số sau | Checkout không đụng tới dòng này | Khách thấy số muộn hơn |

**Khi nào không cần:**

- **App nội bộ vài chục người:** một bài smoke test trong CI là đủ.
- **Chưa có số liệu khách thật:** kịch bản bịa cho ra con số bịa. Đo tỉ lệ thật trước đã.
- **Chưa biết lời hứa với khách** (Lab 21): không có "p95 dưới 500 ms" thì không có câu trả lời "đủ" hay "không đủ".
- **Serverless trả theo lượt gọi:** không phải đếm máy, nhưng database phía sau thì vẫn phải tính y như vậy.

## 💥 Break & Fix

### Break 1: bài test xanh, shop sập

Ở `start/` với 4 replica, chạy `run last-year`, rồi `run black-friday` (sau TODO 2). Cùng một shop, cùng một "100":

| | `last-year`: 100 user | `black-friday`: 100 khách/giây |
|---|---|---|
| Lượt khách xong mỗi giây | 18 | 69 (và dồn lại) |
| Trang sản phẩm, p95 | 8 ms | **4,8 giây** |
| Checkout, p95 | 776 ms | **30 giây** |
| Lỗi | 0% | 4,6% |
| k6 nói | xanh hết | gãy cả ba lời hứa |

Bài test năm ngoái không sai. Nó trả lời đúng cho 18 khách mỗi giây, là một câu hỏi không ai hỏi.
**Fix:** khách tới theo tốc độ thì test theo tốc độ. Luôn đọc dòng "visits per second" trước khi đọc p95.

### Break 2: cú đứng hình biến mất khỏi báo cáo

`freeze.js` làm shop đứng hình 3 giây. Trên giấy, cả hai bản đều gửi 50 request mỗi giây:

```powershell
dotnet run --project src/ShopFlow.Drill -- run freeze MODEL=closed
```

```powershell
dotnet run --project src/ShopFlow.Drill -- run freeze MODEL=open
```

| | closed | open |
|---|---|---|
| Request đã gửi | 1.361 | 1.502 |
| p95 | 9 ms | 1.685 ms |
| **p99** | **10 ms** | **3.172 ms** |
| Lâu nhất | 2.950 ms | 3.572 ms |
| k6 nói | xanh hết | gãy |

Bản closed có 10 user. Cả 10 đứng đợi, nên cú đứng hình chỉ để lại 10 mẫu chậm. Khoảng 140 request **đáng lẽ phải gửi** trong 3 giây đó thì không ai gửi, và không ai biết. Đây là **coordinated omission**: công cụ đo lịch sự đứng chờ cùng với hệ thống nó đang đo.
**Fix:** open model, hoặc công cụ tính thời gian từ lúc request *đáng lẽ* được gửi (wrk2).

### Break 3: thêm máy

Ở `start/`, thử `up 2`, `up 4`, `up 8`, mỗi lần chạy `run black-friday`:

| Replica | Đơn bán được mỗi giây | Trang sản phẩm, p95 | Lỗi | PostgreSQL bận |
|---|---|---|---|---|
| 2 | 2,7 | 5,0 giây | 9,6% | 12% |
| 4 | 2,8 | 4,8 giây | 4,6% | 13% |
| 8 | 2,7 | 3,0 giây | **10,9%** | **50%** |

Gấp bốn số máy, bán được y như cũ. Với 8 replica còn có loại lỗi mới: 8 × 20 = 160 kết nối, trong khi PostgreSQL chỉ cho 100. Phần CPU tăng thêm của PostgreSQL không bán thêm được đơn nào.

**Fix:** TODO 4. Tăng pool lên 100 cũng không giúp: chỉ có thêm chỗ để đứng chờ.

## 🔭 Quan sát

Trong lúc `run black-friday` đang chạy ở `start/`, hỏi PostgreSQL xem ai đang đợi ai:

```powershell
docker compose exec postgres psql -U postgres shop -c "select state, wait_event_type, wait_event, left(query, 60) as query, count(*) from pg_stat_activity where datname = 'shop' group by 1,2,3,4 order by 5 desc"
```

Bạn sẽ thấy một hàng dài `Lock` ở câu `UPDATE invoice_counter`, và **một** kết nối `idle in transaction`. Kẻ đứng yên đó là người đang giữ khoá, và nó đang đợi ngân hàng. Trên production, `idle in transaction` lâu gần như luôn là lỗi: có ai đó gọi ra ngoài trong lúc mở transaction.

Xem CPU từng container:

```powershell
docker stats --no-stream
```

Nhìn cả container `k6`. Máy phát tải mà hết CPU thì bạn đang đo k6, không phải đo shop.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `solution/`: 33/33 xanh.
- [ ] Bạn nói được vì sao "100 user" chỉ là 20 khách mỗi giây, không cần nhìn lại bài.
- [ ] `run black-friday` với 5 replica: xanh hết, `Never sent` bằng 0.
- [ ] `plan` cho biết thứ gì sẽ gãy trước, và `run breakpoint` cho thấy điều đó gần đúng.
- [ ] Bản trả lời cho CFO dài không quá một trang, và một người không viết code đọc hiểu.

Dọn dẹp, xoá luôn dữ liệu của lab:

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Tăng số replica mà throughput không tăng: vì sao?</summary>

Vì nút thắt không nằm trong replica. Có một thứ dùng chung mà mọi replica đều phải xếp hàng: một dòng bị khoá, CPU của database, một partition, một API có giới hạn. Tôi đo xem mỗi request giữ từng tài nguyên bao lâu, tài nguyên nào gần 100% thì là nó. Trong bài của tôi, 2 hay 8 replica đều bán khoảng 3 đơn mỗi giây, vì checkout giữ khoá trong lúc đợi ngân hàng. Thêm replica có khi còn làm tệ hơn, vì thêm kết nối vào database.
</details>

<details><summary>2. Open model và closed model khác nhau thế nào?</summary>

Closed model có số user cố định, user mới chỉ bắt đầu khi user cũ xong, nên hệ thống chậm thì tải tự giảm. Open model gửi theo tốc độ định trước, không cần biết hệ thống nhanh hay chậm. Web công khai là open: khách ở nhà không đợi khách khác xong. Tôi dùng closed cho worker hoặc nhân viên nội bộ có số người cố định.
</details>

<details><summary>3. Coordinated omission là gì?</summary>

Công cụ đo đợi câu trả lời rồi mới gửi tiếp, nên lúc hệ thống đứng hình thì nó cũng ngừng đo. Những request đáng lẽ rơi vào lúc tệ nhất thì không được gửi, và p99 đẹp hơn sự thật. Cách tránh: gửi theo lịch, và tính cả request bị bỏ. Với k6 là arrival-rate executor cùng ngưỡng cho `dropped_iterations`.
</details>

<details><summary>4. Bạn dùng định luật Little vào việc gì?</summary>

L = X × W. Tính số VU cho load test: 100 lượt mỗi giây, mỗi lượt 5 giây là 500 VU. Tính connection pool: 200 truy vấn mỗi giây, mỗi truy vấn 5 ms là trung bình 1 kết nối bận, nên pool 100 là quá thừa. Và kiểm tra báo cáo: ba con số không khớp nhau thì có con số đo sai.
</details>

<details><summary>5. Làm sao tính số máy cho đợt cao điểm?</summary>

Bắt đầu từ dự báo lượt khách mỗi giây, không phải số user. Đo mỗi lượt tốn bao nhiêu giây CPU ở từng tầng khi hệ thống khoẻ. Số replica bằng nhu cầu chia cho 60% công suất một replica, làm tròn lên, cộng máy dự phòng cho một lần chết hoặc deploy. Sau đó kiểm tra trần của những thứ dùng chung. Cuối cùng chạy load test đúng tải đó để xác nhận.
</details>

<details><summary>6. Vì sao không chạy server ở 90% cho tiết kiệm?</summary>

Vì hàng đợi. Với khách tới ngẫu nhiên, thời gian trả lời tăng cỡ 1 / (1 − U): 50% là 2 lần, 90% là 10 lần. Ở 90% thì khách tăng thêm một chút là sập, và mất một máy thì các máy còn lại vượt 100%. Batch job không ai đợi thì chạy 90% được.
</details>

<details><summary>7. CPU 30% mà hệ thống chậm, bạn tìm ở đâu?</summary>

Có ai đó đang **đợi**, không phải đang làm. Tôi xem khoá trong database, connection pool cạn, thread pool, lời gọi ra ngoài, và CPU throttling của container. Với PostgreSQL thì xem `pg_stat_activity`: ai đang `Lock`, ai đang `idle in transaction`. Trace cho thấy khoảng trống giữa các span cũng giúp nhiều (Lab 20).
</details>

<details><summary>8. Connection pool nên đặt bao nhiêu?</summary>

Nhỏ hơn nhiều người nghĩ. Điểm bắt đầu phổ biến là số core của database nhân 2, cộng số ổ đĩa, cho **tất cả** replica cộng lại. PostgreSQL mặc định chỉ có 100 kết nối, nên 8 replica với pool 20 là đã vượt. Pool cạn thường là triệu chứng: có ai giữ kết nối quá lâu. Tăng pool chỉ dời hàng đợi vào trong database.
</details>

**STAR mẫu:** *S* — sắp Black Friday, dự báo gấp 10 lần; năm trước đã test xanh mà vẫn sập. *T* — đưa cho CFO số máy có căn cứ. *A* — đổi load test sang open model theo lượt khách mỗi giây, đo demand của từng tài nguyên, phát hiện checkout giữ khoá một dòng dùng chung trong lúc gọi ngân hàng, tách lời gọi đó ra khỏi transaction, tính lại số replica rồi kiểm chứng bằng breakpoint test. *R* — ở cùng 100 khách mỗi giây, trang sản phẩm từ 4,8 giây còn 5 ms, đơn bán được từ 2,8 lên khoảng 8 mỗi giây; câu trả lời là 5 replica, kèm giới hạn 380 khách mỗi giây của database. (Đây là số của lab, trên laptop. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [Open and closed models – k6](https://grafana.com/docs/k6/latest/using-k6/scenarios/concepts/open-vs-closed/) — hai mô hình, ngắn và rõ.
- ⭐ [Arrival-rate VU allocation](https://grafana.com/docs/k6/latest/using-k6/scenarios/concepts/arrival-rate-vu-allocation/) và [Dropped iterations](https://grafana.com/docs/k6/latest/using-k6/scenarios/concepts/dropped-iterations/) – k6 — cần bao nhiêu VU, và khi thiếu thì sao.
- ⭐ [Handling Overload – Google SRE](https://sre.google/sre-book/handling-overload/) — vì sao "queries per second" là thước đo tồi.
- [Load test types](https://grafana.com/docs/k6/latest/testing-guides/test-types/), [Breakpoint testing](https://grafana.com/docs/k6/latest/testing-guides/test-types/breakpoint-testing/), [Soak testing](https://grafana.com/docs/k6/latest/testing-guides/test-types/soak-testing/) – k6 — chọn kiểu test nào.
- [Running large tests – k6](https://grafana.com/docs/k6/latest/testing-guides/running-large-tests/) — máy phát tải cũng cần capacity.
- [wrk2](https://github.com/giltene/wrk2) — phần cuối README giải thích coordinated omission bằng số.
- [Open Versus Closed: A Cautionary Tale](https://www.usenix.org/conference/nsdi-06/open-versus-closed-cautionary-tale) — bài báo gốc, NSDI 2006.
- [Little's law](https://en.wikipedia.org/wiki/Little%27s_law) — ví dụ cửa hàng rất dễ hiểu.
- [Using load shedding to avoid overload – Amazon](https://aws.amazon.com/builders-library/using-load-shedding-to-avoid-overload/) — hệ thống nên cư xử thế nào **sau** điểm gãy.
- [About Pool Sizing – HikariCP](https://github.com/brettwooldridge/HikariCP/wiki/About-Pool-Sizing) — vì sao pool nhỏ nhanh hơn.
- [Capacity planning – Azure Well-Architected](https://learn.microsoft.com/en-us/azure/well-architected/performance-efficiency/capacity-planning) — quy trình đầy đủ, cho cả tổ chức.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `Never sent` lớn hơn 0 | Hết VU: shop quá chậm, hoặc `preAllocatedVUs` quá ít | Xem "s each" rồi tính lại bằng định luật Little |
| `sorry, too many clients already` | Số replica × pool vượt 100 kết nối của PostgreSQL | Giảm pool. Sau TODO 4 không cần pool lớn nữa |
| Mỗi lượt khách đột nhiên tốn CPU gấp đôi | Replica vừa bật, JIT còn đang biên dịch | Làm nóng trước khi đo. `Drill up` đã làm việc đó |
| Một replica bận, các replica khác rảnh | k6 giữ kết nối cũ | `noVUConnectionReuse` và `dns.select: roundRobin` |
| Cột `busy` toàn 0 % | Chưa làm TODO 1 | Viết `Laws.Utilisation` |
| `couldn't be found on local disk` khi tự gọi k6 trong Git Bash | Git Bash đổi `/scripts` thành đường dẫn Windows | Dùng `Drill run`, hoặc PowerShell |
| `The shop is closed` | Chưa bật shop, hoặc vừa đổi thư mục | `Drill up 4` |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
