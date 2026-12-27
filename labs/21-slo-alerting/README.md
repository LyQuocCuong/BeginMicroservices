# Lab 21 — SLO: "Mỗi đêm 60 cảnh báo, không ai đọc nữa"

> Module 4 – Vận hành · ~3 giờ · Yêu cầu: Lab 20 (metric), Docker (~1 GB RAM trống) · Jira: [`TECH-235`](https://henryit.atlassian.net/browse/TECH-235)

## 🎫 Ticket

**SF-4211** · Người yêu cầu: **Khoa (SRE)** · Ưu tiên: **High**

> **Khoa:** đêm nào điện thoại cũng kêu khoảng 60 lần. "CPU cao", "RAM cao", rồi tự hết. Mình tắt chuông từ tuần trước.
> **Khoa:** hôm 18 thì 40 phút liền không đơn nào được xác nhận. Không cảnh báo nào kêu. Chị Hà bên CSKH gọi mới biết.
> **Khoa:** mình chỉ muốn bị gọi dậy khi **khách hàng thật sự bị ảnh hưởng**. Còn lại để sáng mai.

**Nhiệm vụ:** định nghĩa lời hứa với khách bằng con số, thay cảnh báo CPU bằng cảnh báo trên lời hứa đó, và **chứng minh** bộ luật mới tốt hơn trước khi bật.

## 🔍 Vì sao vấn đề này xảy ra

CPU 93% lúc 2 giờ sáng là máy đang chạy báo cáo, đúng việc của nó. Luật cũ canh **nguyên nhân có thể có**, mà nguyên nhân thì vô số, và phần lớn không làm ai đau. Trong khi đó đơn bị kẹt thì CPU lại *thấp*.

Cảnh báo tốt canh **triệu chứng**: khách có đang bị ảnh hưởng không? Muốn hỏi câu đó cho máy trả lời, cần ba khái niệm:

| | Là gì | Trong lab |
|---|---|---|
| **SLI** | Con số đo được: việc tốt / tổng số việc | 99,95% checkout tốt |
| **SLO** | Mục tiêu cho con số đó, trong một khoảng thời gian | ≥ 99,9% trong 30 ngày |
| **Error budget** | Phần được phép hỏng: 100% − SLO | 0,1%, tức 43 phút sập hoàn toàn |

(**SLA** là hợp đồng: trễ thì đền tiền. SLO là mục tiêu nội bộ, nên đặt chặt hơn SLA.)

Error budget biến cuộc cãi nhau "ổn định hay tính năng mới" thành phép trừ. Còn budget thì cứ deploy. Hết thì dừng, lo ổn định trước.

**Burn rate** là tốc độ tiêu budget. Bằng 1 thì vừa đủ 30 ngày. Bằng 14,4 thì sau 50 giờ là hết. Cảnh báo theo burn rate tự trả lời được "gấp tới mức nào", thứ mà ngưỡng cố định không làm được.

```mermaid
flowchart LR
  C([Khách]) -->|POST /checkout| O[Ordering]
  O --> DB[(PostgreSQL)]
  J[Judge: quá 2 phút chưa trả lời?] --> DB
  O & J -->|"shopflow_sli_events_total<br/>slo, result = good / bad"| P[Prometheus<br/>luật burn rate]
  P --> A[Alertmanager<br/>gộp, chọn đường]
  A -->|page| T([Điện thoại])
  A -->|ticket| K([Để sáng mai])
  P --> G[Grafana: budget còn lại]
```

## 🛠️ Giải quyết

Đứng ở `start/`:

```powershell
docker compose up -d
```

`start/` và `solution/` dùng chung container, nên đổi thư mục thì chạy lại lệnh trên.

**Bước 0 — dựng lại một tháng.** Không ai đợi 30 ngày để biết một cảnh báo có tốt không. `Drill` tạo ra 30 ngày số liệu của ShopFlow với sáu sự cố, rồi nạp vào Prometheus (khoảng 20 giây):

```powershell
dotnet run --project src/ShopFlow.Drill -- history
```

```powershell
dotnet run --project src/ShopFlow.Drill -- backtest
```

`backtest` hỏi Prometheus: "nếu tháng trước có những luật này thì ai đã gọi, lúc nào?". Nó chạy bốn bộ luật cạnh nhau. Cột cuối là luật của bạn, lúc này đang rất tệ: 650 cuộc gọi.

Chạy test. Lúc đầu **26/37** test đỏ:

```powershell
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `Ordering/CheckoutSli.cs` | Thế nào là một câu trả lời **tốt**? |
| 2 | `Ordering/SliCounter.cs`, `Program.cs` | Bắt đầu từ số 0 |
| 3 | `Ordering/ConfirmationJudge.cs` | Lời hứa bất đồng bộ: ai đếm đơn không bao giờ xong? |
| 4 | `Slos/Slo.cs` | Budget, burn rate, thời gian phát hiện |
| 5 | `Slos/RuleWriter.cs` | Cảnh báo hai cửa sổ |
| 6 | `Slos/RuleWriter.cs` | Ban đêm ít khách |
| 7 | `Slos/RuleWriter.cs` | Service im lặng |
| 8 | `observability/alertmanager.yml` | Cảnh báo nào được đánh thức người? |
| 9 | `docs/runbooks/confirmation.md` | 3 giờ sáng, làm gì trước? |

Sửa TODO 4–7 xong thì ghi lại file luật, rồi mới chạy test:

```powershell
dotnet run --project src/ShopFlow.Drill -- rules
```

### Bước 1: thế nào là "tốt"?

[`CheckoutSli.cs`](solution/src/ShopFlow.Ordering/CheckoutSli.cs). Nhìn từ phía khách, không phải từ phía máy chủ:

| Câu trả lời | Tốt? | Vì sao |
|---|---|---|
| 202 sau 0,2 giây | ✅ | |
| 202 sau 1,5 giây | ❌ | Quá muộn. Chậm cũng là hỏng |
| 400, 409 | ✅ | Trả lời đúng cho một yêu cầu sai, hoặc hết hàng |
| 429 | ❌ | Khách không làm gì sai, mình quá nhỏ |
| Khách bỏ đi sau 0,2 giây / 9 giây | ✅ / ❌ | Đổi ý / hết kiên nhẫn |

**Điểm mù phải biết:** một bản deploy làm mọi checkout trả 400 vì kiểm tra dữ liệu sai thì SLI này vẫn xanh. Vì vậy vẫn cần nhìn số đơn/phút (Lab 20).

Đo ở đâu? Lab đo trong service cho gọn. Đo ở **gateway** thì gần khách hơn và thấy được cả lúc service chết hẳn.

### Bước 2: số 0 đầu tiên

Prometheus chỉ thấy **sự tăng** giữa hai giá trị. Một series vừa sinh ra đã mang số 50 thì với `rate()` là không tăng gì: 50 lỗi đầu tiên sau mỗi lần khởi động biến mất. Vì vậy cả bốn series phải có mặt với số 0 từ đầu.

**Bẫy: `Add(0)` rồi mà vẫn không có số 0.** Counter chưa có ai nghe thì quên ngay. `MeterProvider` chỉ được tạo khi host khởi động, muộn hơn dòng `Add(0)`. Không có lỗi nào được báo. Lab chỉ phát hiện ra vì nhìn vào dữ liệu trong Prometheus. Sửa bằng cách gọi `MeterProvider` ra **trước**, và có test đọc đúng những gì được gửi đi.

### Bước 3: lời hứa không có request nào

"Đơn được xác nhận hoặc từ chối trong 2 phút". Không có request nào kết thúc để mà đo. Cách dễ nghĩ ra nhất là đo **lúc câu trả lời tới**. Cách đó sai ở đúng chỗ quan trọng nhất: đơn kẹt mãi mãi thì không bao giờ tới lượt được đếm, nên biểu đồ vẫn đẹp.

[`ConfirmationJudge.cs`](solution/src/ShopFlow.Ordering/ConfirmationJudge.cs) quyết định **chậm nhất là lúc hết hạn**. Đến hạn mà chưa có câu trả lời thì tính là hỏng, và câu trả lời tới sau đó không được đếm lần nữa.

"Quyết định" và "đánh dấu" nằm trong **một** câu SQL (`update … for update skip locked … returning`), nên chạy bao nhiêu instance thì mỗi đơn vẫn được đếm một lần.

### Bước 4 và 5: luật burn rate hai cửa sổ

| Mức | Cửa sổ dài | Cửa sổ ngắn | Burn rate | Đã mất | Với SLO 99,9% |
|---|---|---|---|---|---|
| **page** | 1 giờ | 5 phút | 14,4 | 2% | > 1,44% lỗi |
| **page** | 6 giờ | 30 phút | 6 | 5% | > 0,6% lỗi |
| ticket | 1 ngày | 2 giờ | 3 | 10% | > 0,3% lỗi |
| ticket | 3 ngày | 6 giờ | 1 | 10% | > 0,1% lỗi |

- **Cửa sổ dài** nói: chuyện này đáng kể.
- **Cửa sổ ngắn** nói: nó **vẫn đang** xảy ra. Nhờ nó mà cảnh báo tắt sớm sau khi sửa xong.
- 14,4 không phải số bí ẩn: 2% × 720 giờ ÷ 1 giờ.

**Không dùng `for: 5m`.** `for` đợi như nhau cho lỗi 1,1% và lỗi 100%, và chỉ một phút tốt là đếm lại từ đầu.

[`RuleWriter.cs`](solution/src/ShopFlow.Slos/RuleWriter.cs) sinh ra file YAML: mỗi SLO cần 11 recording rule và 5 alert, viết tay là chép nhầm. File sinh ra nằm trong Git và đọc được, có test canh nó khớp với code.

**Bẫy: hai alert cùng tên, cùng nhãn.** Bản đầu tiên của lab không có nhãn `window`. `promtool check` nói hợp lệ. Nhưng khi hai mức `ticket` cùng kêu, Prometheus coi chúng là **một** alert và báo lỗi `duplicate sample`. Nhãn chính là danh tính của alert.

### Bước 6: ban đêm ít khách

1 lỗi trong 20 checkout là 5%, burn rate 50, và chẳng có gì đáng dậy. Nên mỗi luật đòi thêm **ít nhất 10 việc hỏng** trong cửa sổ dài. Đếm việc *hỏng* chứ không đếm tổng: đòi "ít nhất 100 checkout" thì lúc shop sập và khách bỏ đi hết, cảnh báo cũng tắt theo.

### Bước 7: im lặng không phải là khoẻ

Service chết hẳn thì không gửi lỗi nào. Tỉ lệ lỗi thành "không có giá trị", mà không có giá trị thì không lớn hơn cái gì cả. Mọi luật ở trên im lặng. `absent_over_time(…[5m])` là luật duy nhất kêu.

### Bước 8: đường tới điện thoại

[`alertmanager.yml`](solution/observability/alertmanager.yml): `page` tới điện thoại, còn lại (kể cả alert quên ghi mức) đợi tới sáng. 12 instance cùng một bệnh là **một** cuộc gọi. Khi điện thoại đang kêu vì một lời hứa thì ticket về chính lời hứa đó tạm im (`inhibit_rules`).

**Bẫy: `group_interval`.** Lúc đầu lab gộp theo `[slo]`. Một alert `NoData` vừa báo xong thì `BurnsBudget` xảy ra và **nhập vào nhóm cũ**. Alert nhập vào nhóm đã lên tiếng phải đợi `group_interval`, ở đây là 5 phút, chứ không phải 10 giây của `group_wait`. Gộp theo `[slo, alertname]` là hết: hai bệnh khác nhau là hai cuộc gọi. Thử riêng với `group_wait` 5 giây và `group_interval` 30 giây: alert thứ hai tới nơi sau 27 giây khi gộp chung, sau 5 giây khi gộp riêng.

**Bẫy: diễn tập lần hai thì điện thoại im.** Lần đầu reo, lần sau không, dù alert vẫn kêu trong Prometheus. Có hai trí nhớ:

- Alertmanager nhớ đã báo gì, **cả sau khi khởi động lại**, và chỉ nhắc lại sau `repeat_interval` (4 giờ).
- Prometheus nhắc lại trong khoảng 15 phút rằng alert cũ **đã hết**. Alertmanager lập nhóm từ lời nhắc đó, nên lần kêu mới lại là "nhập vào nhóm cũ" và đợi 5 phút.

Trên production cả hai đều đúng: nhờ vậy một alert chập chờn không làm điện thoại reo liên tục. Chỉ khi diễn tập mới phải xoá, và `Drill page` tự làm việc đó.

**Ai canh người canh?** Alert `Watchdog` luôn luôn kêu. Một dịch vụ **bên ngoài** đợi nhịp tim đó, không thấy nữa thì gọi bạn. Lab chỉ có đầu gửi.

### Bước 9: runbook

Người nghe máy lúc 3 giờ sáng có thể mới vào team. Mỗi alert dẫn tới một trang ngắn: khách đang thấy gì, làm gì **trước**, gọi thêm ai. Mẫu: [`checkout.md`](solution/docs/runbooks/checkout.md). Có test bắt lỗi alert không có runbook.

### 📏 Số đo

Đo ngày **2026-12-27**, Windows 11, Docker qua Rancher Desktop. Một tháng số liệu là **dữ liệu dựng sẵn** (12 instance, tối đa 3 checkout/giây, ban đêm 0,02/giây, nền lỗi 0,02%). Số lần CPU cao mỗi đêm được chọn cho giống ticket. Phần thật là cỗ máy phán xử: Prometheus tính từng luật mỗi 30 giây, trên 30 ngày.

| 30 ngày | Luật cũ (CPU, RAM, lỗi > 1% trong 5 phút) | Lỗi > 0,1% trong 10 phút | Burn rate một cửa sổ 1 giờ | **Luật SLO** |
|---|---|---|---|---|
| Số cuộc gọi | **1.711** | 257 | 5 | **5** |
| Trong đó không khách nào bị ảnh hưởng | 1.704 | 242 | 3 | **0** |
| Đêm tệ nhất | 71 | 3 | 3 | 0 |

Từng sự cố: *kêu sau bao lâu kể từ lúc bắt đầu → tắt sau bao lâu kể từ lúc hết*:

| Sự cố | Luật cũ | > 0,1% / 10 phút | Một cửa sổ | **Luật SLO** | Budget mất |
|---|---|---|---|---|---|
| Deploy hỏng: 3% lỗi, 2 giờ | 5 phút → 3 phút | ngay → 10,5 phút | 23,5 → 26 phút | 23,5 → 23 phút | 6,5% |
| **Âm ỉ: 0,5% lỗi, 30 giờ** | 8,2 giờ, do may | 24,5 → 6 phút | không thấy | **ticket sau 9,7 giờ** | **20,9%** |
| 3 giờ sáng: 3 lỗi, không ai khác | – | gọi dậy | gọi dậy | – | < 0,5% |
| **Sập 100%, 1 phút** | **không thấy** | ngay → 9 phút | 30 giây → 58,5 phút | **30 giây → 4 phút** | 4,0% |
| Đơn kẹt 40 phút, HTTP xanh | không thấy | không thấy | không thấy | 9 → 29 phút | 8,6% (của lời hứa xác nhận) |
| Service biến mất 20 phút | không thấy | không thấy | không thấy | 4,5 phút | không đếm được |

Đọc bảng này cho kỹ, có bốn điều không hiển nhiên:

- **Lỗi âm ỉ đắt gấp năm lần cú sập một phút.** Nhưng nó chỉ đáng một ticket, vì còn nhiều ngày để sửa.
- Một phút trên 43,2 phút là 2,3%, vậy sao lại mất 4,0%? Vì budget đếm theo **việc**, không theo phút: 15 giờ UTC đông khách hơn trung bình.
- Với deploy hỏng, **luật cũ nhanh hơn** (5 so với 23,5 phút). Luật SLO chờ tới khi mất đủ 2% budget. Đó là cái giá của việc không kêu bừa, và lý do bước deploy cần cách canh riêng (canary, Lab 30).
- 8,2 giờ của luật cũ với lỗi âm ỉ là **may mắn**: lỗi trung bình 0,5%, có lúc ngẫu nhiên vượt 1% đủ 5 phút.

"Sự cố service biến mất" gọi hai lần, một lần cho mỗi lời hứa. Vì vậy 4 sự cố mà 5 cuộc gọi.

**Diễn tập thật** (`Drill page`: 10 checkout/giây, rồi mọi checkout đều lỗi):

| | Lần 1 | Lần 2 |
|---|---|---|
| Alert kêu trong Prometheus | 10 giây | 10 giây |
| Điện thoại reo | **20 giây** | **20 giây** |

Khoảng chờ gồm: SDK gửi mỗi 5 giây, Prometheus tính luật mỗi 15 giây, Alertmanager đợi 10 giây để gộp. Lần diễn tập này cửa sổ 1 giờ gần như trống nên vượt ngưỡng ngay. Sau một ngày bình thường thì cần thêm khoảng 52 giây sập hoàn toàn mới đủ 2% budget.

## ⚖️ So sánh phương án

| | Theo nguyên nhân (CPU, RAM, disk) | **Theo triệu chứng (SLO)** |
|---|---|---|
| Câu hỏi | Máy có mệt không? | Khách có bị ảnh hưởng không? |
| Báo trước khi khách thấy? | Có thể | Không |
| Số cuộc gọi vô ích | Nhiều | Ít |
| Tìm nguyên nhân | Gần hơn | Phải dùng trace, log, dashboard |
| Nên dùng cho | Thứ **chắc chắn** sẽ hỏng: disk đầy trong 4 giờ, chứng chỉ sắp hết hạn | Mọi cuộc gọi lúc nửa đêm |

CPU vẫn có ích, **trên dashboard**. **RED** (rate, errors, duration) để nhìn service, **USE** (utilization, saturation, errors) để nhìn tài nguyên khi đi tìm nguyên nhân.

| Tạo luật SLO bằng | Mạnh | Yếu |
|---|---|---|
| **Tự viết generator** (lab) | Hiểu từng con số, thêm được luật riêng | Phải tự bảo trì |
| Sloth | Khai báo YAML, sinh ra luật chuẩn, dùng nhiều | Thêm một công cụ trong pipeline |
| Pyrra | Có giao diện, chạy tốt trên Kubernetes | Thêm một service phải chạy |
| Grafana Cloud, Datadog, Azure Monitor | Không phải làm gì | Trả tiền, khoá vào nhà cung cấp |

Ngoài lab, hãy dùng Sloth hoặc Pyrra. Bạn đã biết bên trong chúng có gì.

**Khi nào không cần:**

- **Chưa có khách, hoặc vài chục request mỗi ngày:** một lỗi là cháy hết budget. Dùng request giả định kỳ (synthetic check) và một alert "trang chủ sập".
- **Không ai được quyền dừng deploy khi hết budget:** SLO lúc đó chỉ là một biểu đồ đẹp. Thống nhất chính sách trước.
- **Mỗi service một SLO:** đừng. Bắt đầu từ 1–2 luồng ra tiền. Lab có hai lời hứa cho cả shop.
- **99,99% vì nghe oai:** còn 4,3 phút mỗi tháng, ít hơn thời gian một người tỉnh dậy và mở máy.

## 💥 Break & Fix

### Break 1: bỏ từng mảnh của luật

Làm trong `solution/`. Sau mỗi thay đổi: chạy `rules`, rồi `backtest`.

**a) Bỏ cửa sổ ngắn.** Trong `RuleWriter.Burning`, xoá dòng có `Short(alert.Short)`. Vẫn 5 cuộc gọi, nhưng nhìn cột "tắt sau bao lâu":

| | Hai cửa sổ | Chỉ cửa sổ dài |
|---|---|---|
| Sập 1 phút | 4 phút | 58,5 phút |
| Deploy hỏng | 23 phút | 4,1 giờ |
| Đơn kẹt | 29 phút | 5,4 giờ |
| Âm ỉ (ticket) | 4,9 giờ | 55 giờ |

Sửa xong rồi mà cảnh báo còn đỏ 4 giờ thì lần sau không ai tin nó. Và nếu có sự cố **mới** trong 4 giờ đó, bạn sẽ không được gọi.

**b) `FewestBadEvents = 0`.** Thêm đúng một cuộc gọi: 3 giờ sáng, vì 3 checkout hỏng.
**Fix:** trả lại cả hai. Test `A_total_outage_…_is_over_soon` và `Three_errors_in_an_empty_shop…` canh hai chỗ này.

### Break 2: chỉ đo những đơn đã xong

Trong `ConfirmationJudge`, đổi `(answered_at is not null or placed_at <= $1)` thành `(answered_at is not null or $1::timestamptz is null)`: chỉ đơn đã có câu trả lời mới được đếm. Chạy `dotnet test`: `An_order_that_never_gets_an_answer_is_bad…` đỏ.

Trên production thì không có gì đỏ cả. Đó là điều đáng sợ: Payment chết, 0% đơn được xác nhận, và SLI báo **100% tốt**.
**Fix:** trả lại điều kiện hết hạn. Với mọi luồng bất đồng bộ, hãy hỏi: "việc không bao giờ xong thì ai đếm?"

### Break 3: quên số 0

Trong `SliCounter`, xoá vòng lặp `foreach`. Ba test đỏ, trong đó có `Every_series_is_there_with_a_zero…`. Chạy `Drill page`: nó đứng ở "Waiting until Prometheus knows it…". Không có series `bad` thì tỉ lệ lỗi không phải 0% mà là **không có giá trị**, và dashboard trống đúng lúc mọi thứ đang tốt.
**Fix:** trả lại vòng lặp.

## 🔭 Quan sát

Mở <http://localhost:22100> (không cần đăng nhập, chỉ dùng cho máy cá nhân):

- **Budget left over time** là biểu đồ để mang đi họp. Mỗi bậc rơi là một sự cố. Đoạn dốc dài từ 5 tới 6 tháng 12 trên máy lúc đo là lỗi âm ỉ: rơi sâu nhất, mà không ai để ý.
- **Burn rate**: đường 5 phút nhảy loạn, đường 3 ngày hầu như phẳng. Cảnh báo cần cả hai.
- **CPU of the 12 instances**: đêm nào cũng nhọn hoắt, và chẳng khách nào bị sao.

Luật đang kêu: <http://localhost:22190/alerts>. Ai được gọi: <http://localhost:22193>. Khi không chạy service nào thì `NoData` kêu, và như vậy là **đúng**.

Diễn tập, khoảng hai phút:

```powershell
dotnet run --project src/ShopFlow.Drill -- page
```

Muốn tự phá thì chạy `Drill run`, cửa sổ đó là chiếc điện thoại. Giữ mọi câu trả lời lại để lời hứa thứ hai bị vỡ:

```powershell
Invoke-RestMethod http://localhost:5310/faults -Method Put -ContentType application/json -Body '{"holdAnswers": true}'
```

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `solution/`: 37/37 xanh.
- [ ] `backtest`: 5 cuộc gọi, 0 cuộc vô ích, và cả hai lỗi "âm ỉ" và "1 phút" đều được bắt.
- [ ] `page`: điện thoại reo trong vòng một phút.
- [ ] Bạn tự viết được runbook cho `confirmation`, và một người khác đọc hiểu.
- [ ] Bạn tính nhẩm được: 99,9% là 43 phút mỗi tháng, và vì sao là 14,4.

Dọn dẹp, xoá luôn dữ liệu của lab:

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. 99,9% cho phép hỏng bao lâu mỗi tháng? Còn 99,99%?</summary>

43 phút sập hoàn toàn trong 30 ngày. Thêm một số 9 thì chia mười: 4,3 phút. Nhưng budget thường không mất vì sập, mà vì lỗi âm ỉ. 0,5% lỗi trong 30 giờ ăn khoảng 21% budget, gấp năm lần một phút sập hoàn toàn. Tôi cũng hỏi lại: đo cái gì, và ở đâu.
</details>

<details><summary>2. Hết error budget thì làm gì?</summary>

Làm theo chính sách đã thống nhất **từ trước**: dừng các bản phát hành rủi ro, chỉ cho sửa lỗi gấp và bảo mật, dồn sức cho độ ổn định tới khi quay lại trong mục tiêu. Đây không phải hình phạt. Ngược lại, nếu budget lúc nào cũng còn nguyên thì team đang đi quá chậm, hoặc SLO quá dễ.
</details>

<details><summary>3. SLI, SLO, SLA khác nhau thế nào?</summary>

SLI là số đo: việc tốt chia tổng số việc. SLO là mục tiêu cho số đo đó trong một khoảng thời gian. SLA là hợp đồng với khách, vỡ thì đền. SLO nội bộ nên chặt hơn SLA để còn kịp phản ứng.
</details>

<details><summary>4. Vì sao không cảnh báo trên CPU?</summary>

CPU cao không có nghĩa là khách bị ảnh hưởng, và khách bị ảnh hưởng thì CPU thường không cao. Trong bài của tôi, 1.704 trên 1.711 cuộc gọi một tháng là vô ích. Hậu quả thật là không ai đọc nữa. Tôi giữ CPU trên dashboard, và chỉ cảnh báo theo nguyên nhân với thứ chắc chắn sẽ hỏng, như disk sắp đầy.
</details>

<details><summary>5. Giải thích cảnh báo burn rate nhiều cửa sổ.</summary>

Burn rate là tỉ lệ lỗi chia cho error budget. Cửa sổ dài xác nhận chuyện này đáng kể: burn rate 14,4 trong 1 giờ là mất 2% budget tháng. Cửa sổ ngắn 5 phút xác nhận nó còn đang xảy ra, để cảnh báo tắt sớm. Lỗi nhanh thì gọi người, lỗi chậm (1–3 ngày) thì tạo ticket. Tôi đo được: sập một phút, phát hiện sau 30 giây, tắt sau 4 phút. Bỏ cửa sổ ngắn thì tắt sau gần một giờ.
</details>

<details><summary>6. Đặt SLO cho luồng bất đồng bộ thế nào?</summary>

Đo từ lúc khách bắt đầu tới lúc khách biết kết quả, với một hạn chót: "xác nhận hoặc từ chối trong 2 phút". Quan trọng là phải đếm **lúc hết hạn**, không phải lúc xong. Nếu không thì đơn kẹt mãi mãi không bao giờ được đếm. Và mỗi đơn chỉ được đếm một lần, dù chạy nhiều instance.
</details>

<details><summary>7. Service ít traffic thì cảnh báo thế nào?</summary>

Một lỗi trong mười request đã là burn rate 100. Các cách: đòi một số việc hỏng tối thiểu, tạo request giả định kỳ, gộp vài service cùng luồng, hoặc hạ SLO cho đúng với thiệt hại thật. Tôi không đặt điều kiện trên tổng traffic, vì lúc sập thì traffic cũng mất theo.
</details>

<details><summary>8. Làm sao biết bộ luật cảnh báo mới tốt hơn bộ cũ?</summary>

Backtest: chạy luật trên số liệu của tháng trước, rồi so với danh sách sự cố đã biết. Tôi xem bốn thứ: bao nhiêu cuộc gọi vô ích, bỏ sót sự cố nào, phát hiện sau bao lâu, và tắt sau bao lâu. Sau đó viết test cho luật bằng `promtool` để lần sửa sau không làm hỏng.
</details>

**STAR mẫu:** *S* — mỗi đêm khoảng 60 cảnh báo CPU, người trực tắt chuông; 40 phút đơn không được xác nhận mà không ai biết. *T* — chỉ gọi người dậy khi khách bị ảnh hưởng. *A* — thống nhất hai SLO với bên sản phẩm, đếm cả đơn quá hạn chưa có câu trả lời, viết luật burn rate hai cửa sổ, chạy lại luật trên 30 ngày số liệu trước khi bật, mỗi alert có runbook. *R* — trong bản chạy lại, từ 1.711 cuộc gọi còn 5, không cuộc nào vô ích, và bắt được ba sự cố mà luật cũ bỏ sót. (Đây là số của lab, trên dữ liệu dựng sẵn. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [Alerting on SLOs – Google SRE](https://sre.google/workbook/alerting-on-slos/) — sáu cách cảnh báo, từ dở tới hay. Lab đi theo cách thứ sáu.
- ⭐ [Implementing SLOs – Google SRE](https://sre.google/workbook/implementing-slos/) — chọn SLI, chọn khoảng thời gian, từng bước.
- ⭐ [Example Error Budget Policy](https://sre.google/workbook/error-budget-policy/) — một trang, chép về sửa là dùng được.
- [Service Level Objectives](https://sre.google/sre-book/service-level-objectives/) — chuyện Chubby: quá ổn định cũng là vấn đề.
- [Monitoring Distributed Systems](https://sre.google/sre-book/monitoring-distributed-systems/) — bốn tín hiệu vàng, triệu chứng và nguyên nhân.
- [The USE Method](https://www.brendangregg.com/usemethod.html) và [The RED Method](https://grafana.com/blog/the-red-method-how-to-instrument-your-services/) — nhìn tài nguyên, nhìn service.
- [Alerting practices](https://prometheus.io/docs/practices/alerting/) và [Recording rules](https://prometheus.io/docs/practices/rules/) – Prometheus — đặt tên, và "có càng ít alert càng tốt".
- [Unit testing rules](https://prometheus.io/docs/prometheus/latest/configuration/unit_testing_rules/) — `promtool test rules`.
- [Alertmanager](https://prometheus.io/docs/alerting/latest/alertmanager/) và [cấu hình](https://prometheus.io/docs/alerting/latest/configuration/) — gộp, inhibition, silence.
- [Backfilling – Prometheus](https://prometheus.io/docs/prometheus/latest/storage/) — nạp số liệu quá khứ.
- [Sloth](https://github.com/slok/sloth) và [Pyrra](https://github.com/pyrra-dev/pyrra) — sinh luật SLO, dùng cho việc thật.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| Burn rate "No data" dù service đang chạy | Chưa có series `bad` | `Add(0)` cho mọi tổ hợp nhãn, **sau khi** `MeterProvider` đã có |
| `duplicate sample for timestamp` trong log Prometheus | Hai alert cùng tên và cùng nhãn cùng kêu | Thêm nhãn phân biệt, ví dụ `window` |
| Alert kêu trong Prometheus mà điện thoại reo rất muộn | Nó nhập vào một nhóm đã lên tiếng, phải đợi `group_interval` | Gộp theo cả `alertname` |
| Tự thử alert hai lần liền, lần sau điện thoại không reo | Hai trí nhớ ở Bước 8 | Khởi động lại cả `prometheus` và `alertmanager`, hoặc đợi hơn 15 phút |
| Test `The_file_is_valid_and_is_what_the_code_writes` đỏ | Sửa `RuleWriter` mà chưa ghi lại file | `Drill rules` |
| Nạp lịch sử xong mà Prometheus không thấy | Ghi đè `command` thì mất luôn `--storage.tsdb.path` mặc định của image | Ghi rõ `--storage.tsdb.path=/prometheus` |
| Budget của 30 ngày sai | Prometheus mặc định chỉ giữ 15 ngày | `--storage.tsdb.retention.time=45d` |
| Alert không bao giờ kêu với SLO thấp | SLO 90%: 14,4 × 10% = 144% lỗi | Test `Every_alert_can_fire_at_all`; chọn burn rate nhỏ hơn |
| `Port 5310 is taken` | Bạn đang tự chạy Ordering | Tắt nó, Drill tự bật |
| `NoData` kêu suốt khi không chạy service nào | Đúng như vậy | Không phải lỗi |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
