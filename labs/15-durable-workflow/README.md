# Lab 15 — Durable workflow: "Đơn trả góp chờ duyệt 3 ngày, deploy là mất trạng thái"

> Module 2 – Dữ liệu phân tán · ~5 giờ · Yêu cầu: Lab 04 (idempotency), Lab 08 (saga, event), Docker; nên ôn BeginDDD Lab 31 · Jira: [`TECH-229`](https://henryit.atlassian.net/browse/TECH-229)

## 🎫 Ticket

**SF-4151** · Người yêu cầu: **Linh (PO)**, **Khoa (SRE)**, **anh Nam (kế toán)** · Ưu tiên: **High**

> **Linh:** đơn trả góp phải có người duyệt. Khách đợi được 3 ngày, sau 1 ngày thì nhắc người duyệt, quá hạn thì huỷ và trả hàng về kho.
> **Khoa:** saga đang chạy giữ vài thứ trong RAM. Hôm qua deploy hai lần, 14 đơn đứng im, không ai biết chúng đang ở bước nào.
> **Anh Nam:** có đơn bị trừ tiền cọc hai lần. Có đơn hãng vận chuyển từ chối mà tiền không được hoàn.

**Nhiệm vụ:** viết quy trình giao hàng trả góp sống qua được deploy, qua lần process chết, và qua chính lần **sửa quy trình** khi còn đơn đang chờ.

## 🔍 Vì sao vấn đề này xảy ra

Code dễ đọc nhất cho quy trình này là một hàm đi từ trên xuống. Nhưng hàm bình thường sống trong RAM của một process:

```csharp
await ReserveStock();
await WaitForApproval(TimeSpan.FromDays(3));   // process phải sống 3 ngày
await Charge();                                // chết ở đây: đã trừ tiền chưa?
```

Vì vậy người ta tách nó thành bảng trạng thái, job quét, job nhắc, job hết hạn, và handler cho từng event. Mỗi mảnh đều đúng, nhưng không chỗ nào cho thấy cả quy trình.

**Durable execution** giữ nguyên hàm từ trên xuống. Temporal ghi lại **kết quả của từng bước** (event history). Process chết thì worker khác chạy lại hàm **từ dòng đầu**, và những bước đã có kết quả được trả lời từ history, không làm lại:

```mermaid
sequenceDiagram
  participant W1 as Worker 1
  participant T as Temporal (PostgreSQL)
  participant W2 as Worker 2
  W1->>T: giữ hàng xong
  W1->>T: bắt đầu hẹn giờ 1 ngày
  Note over W1: deploy, process tắt
  Note over T: timer nằm trong database
  T->>W2: có người duyệt, đây là history
  Note over W2: chạy lại từ dòng đầu:<br/>giữ hàng → đọc kết quả cũ<br/>chờ → đã có câu trả lời
  W2->>T: trừ tiền
```

Hai phần có luật khác hẳn nhau:

| | Workflow | Activity |
|---|---|---|
| Làm gì | Quyết định bước nào kế tiếp | Chạm ra ngoài: HTTP, database, email |
| Chạy mấy lần | Chạy lại bất cứ lúc nào, phải ra **cùng quyết định** | **Ít nhất một lần** |
| Cấm | Đồng hồ máy, random, I/O, `Task.Delay` | Không cấm, nhưng phải chịu được lặp |

## 🛠️ Giải quyết

Bật Temporal (gRPC 21510, giao diện web <http://localhost:21511>) và PostgreSQL (21512), đứng ở thư mục lab:

```powershell
docker compose up -d --wait
```

Vào `start/`, chạy test. Lúc đầu 25/37 test đỏ:

```powershell
dotnet test
```

| TODO | File (trong `src/ShopFlow.Fulfilment`) | Việc |
|---|---|---|
| 1 | `FulfilmentActivities.cs` | Khoá idempotency; "không" thì đừng hỏi lại |
| 2 | `FulfilmentActivities.cs` | Đặt giao hàng, có heartbeat |
| 3, 3b | `FulfilmentWorkflow.cs` | Quy trình và hoàn tác |
| 4a – 4d | `FulfilmentWorkflow.cs` | Duyệt, huỷ, nhắc, hết hạn |
| 5 | `FulfilmentWorkflow.cs` | Lỗi đồng hồ (code cho sẵn, đang sai) |
| 6 | `FulfilmentWorkflow.cs` | Thêm bước kiểm tra gian lận khi đang có đơn chờ |
| 7 | `FulfilmentDesk.cs` | Một đơn đến hai lần |

`ShopFlow.Shop` (cổng 5251) đóng vai Inventory, Payment, Shipping, chống gian lận và email, và làm hỏng được theo ý muốn. `ShopFlow.Fulfilment` (5250) vừa là API vừa là worker. `ShopFlow.ByHand` là cùng quy trình viết tay để so sánh.

### 1. Activity: ít nhất một lần

Payment trừ tiền xong, câu trả lời rơi mất, Temporal gọi lại. Chỉ **khoá giống nhau ở mọi lần thử** mới cứu được: `{orderId}/down-payment`. `Guid.NewGuid()` hay số lần thử thì mỗi lần một khác, coi như không có khoá.

Còn "thẻ bị từ chối" là **câu trả lời**, không phải sự cố. Mặc định Temporal thử lại mãi mãi, nên phải nói rõ: `new ApplicationFailureException(reason, errorType: "Refused", nonRetryable: true)`.

### 2. Heartbeat: "tôi còn sống"

Hãng vận chuyển có thể mất cả phút mới xác nhận. Server **không nhìn thấy** worker chết; nó chỉ thấy hết giờ. Chỉ có `StartToCloseTimeout` 60 giây thì mất tới 60 giây mới biết. Thêm `HeartbeatTimeout` 5 giây và gọi `Heartbeat()` trong vòng lặp thì khoảng 5 giây là biết. Lệnh huỷ workflow cũng đi vào activity **qua đường heartbeat**.

### 3. Quy trình và hoàn tác

```csharp
_undo.Push(() => UndoAsync(a => a.RefundAsync(order.OrderId)));                     // đăng ký TRƯỚC
await Workflow.ExecuteActivityAsync((FulfilmentActivities a) => a.ChargeAsync(…), Quick);
```

- **Đăng ký hoàn tác trước khi làm.** Bước "lỗi" có thể đã xảy ra rồi. Vì vậy hoàn tác phải chạy được cả khi chưa có gì để hoàn.
- **Hoàn tác ngược thứ tự**, và với `CancellationToken.None`. Người trực bấm Cancel trên giao diện thì token mặc định đã bị huỷ: hoàn tác dùng token đó sẽ bị huỷ theo, tiền nằm lại.
- **Chỉ hoàn tác với lỗi mình hiểu.** Lỗi lạ (ví dụ `NullReferenceException`) không được phép hoàn tiền ai; Temporal giữ đơn lại và thử tiếp tới khi bạn sửa bug.

### 4. Nói chuyện với quy trình đang chạy

| | Dùng cho | Có trả lời | Cần worker đang chạy |
|---|---|---|---|
| **Update** + validator | Người duyệt bấm nút, phải biết ngay "trễ rồi" | Có | Có |
| **Signal** | Khách xin huỷ: gửi là xong, quy trình tự xét còn kịp không | Không | Không, server cất hộ |
| **Query** | Màn hình "đơn đang ở đâu" | Có, chỉ đọc | Có |

Validator từ chối thì history không có dấu vết nào. Việc chờ là một dòng: `await Workflow.WaitConditionAsync(Answered, order.Policy.RemindAfter)`. Ba ngày chờ là một timer trong database: không thread, không RAM.

### 5. Đồng hồ

Hàm chạy lại vào tuần sau phải thấy **cùng giờ với lần trước**. `Workflow.UtcNow` lấy giờ từ history. `DateTimeOffset.UtcNow` thì không, và .NET **không chặn** bạn: không lỗi biên dịch, không cảnh báo, chạy trơn tru tới lần deploy (Break 2).

| Đừng dùng trong workflow | Thay bằng |
|---|---|
| `DateTime.UtcNow`, `Random`, `Guid.NewGuid()` | `Workflow.UtcNow`, `Workflow.Random`, `Workflow.NewGuid()` |
| `Task.Delay`, `Task.Run`, `Task.WhenAny` | `Workflow.DelayAsync`, `Workflow.RunTaskAsync`, `Workflow.WhenAnyAsync` |
| `HttpClient`, `DbContext`, đọc file, đọc cấu hình | Một activity, hoặc đưa vào input |

Thời hạn nhắc và hết hạn cũng nằm trong **input**: Linh đổi 3 ngày thành 1 ngày thì đơn đang chờ vẫn theo luật cũ.

### 6. Sửa quy trình khi còn đơn đang chờ

Thêm bước kiểm tra gian lận ở giữa: đơn cũ đã đi qua chỗ đó mà không có bước này. `Workflow.Patched("fraud-check")` trả `false` khi đang chạy lại một đoạn history cũ **đã đi qua** chỗ đó, và `true` cho mọi trường hợp còn lại.

Lưới an toàn trong CI là **replay test**: lấy history thật dạng JSON, chạy lại bằng code mới, không cần server. File `tests/…/Histories/release1-approved.json` được ghi bằng bản 1. Dọn dẹp về sau: khi mọi đơn cũ đã **ra khỏi thời gian lưu** (retention), đổi thành `Workflow.DeprecatePatch`, rồi mới xoá hẳn.

### 7. Một đơn đến hai lần

Mã workflow là khoá idempotency: `fulfilment-{orderId}`. Đang chạy thì `UseExisting` trả lại quy trình đang có; đã xong thì `RejectDuplicate` từ chối. Nhưng Temporal chỉ nhớ đơn đã xong trong thời gian retention (lab đặt 7 ngày). Cần "một lần duy nhất mãi mãi" thì phải có khoá trong database của bạn.

### 8. Tự tay thử

Bật hai cửa sổ:

```powershell
dotnet run --project src/ShopFlow.Shop
```

```powershell
dotnet run --project src/ShopFlow.Fulfilment
```

Cửa sổ thứ ba: đặt đơn trả góp, xem nó chờ, rồi **tắt Fulfilment (Ctrl+C) và bật lại**. Đơn vẫn chờ. Duyệt, xem sổ:

```powershell
Invoke-RestMethod -Method Post http://localhost:5250/orders -ContentType application/json -Body '{"orderId":"SO-1","sku":"PHONE","quantity":1,"downPayment":500,"months":12}'
Invoke-RestMethod http://localhost:5250/orders/SO-1
Invoke-RestMethod -Method Post http://localhost:5250/orders/SO-1/decision -ContentType application/json -Body '{"approved":true,"by":"Hoa"}'
Invoke-RestMethod http://localhost:5251/lab/ledger/SO-1
```

Mã đơn có chữ `no-money`, `fraud` hoặc `no-address` thì bị từ chối ở bước tương ứng: thử `SO-2-no-address` và xem tiền được hoàn. Mở giao diện web, chọn `fulfilment-SO-1` để đọc từng event. Xong thì Ctrl+C cả hai cửa sổ.

### 📏 Số đo

Đo ngày 26/12/2026: Windows 11, bản Release, Temporal server 1.33.0 với 512 shard trên PostgreSQL 17, tất cả trong Docker (Rancher Desktop) trên một máy đang mở nhiều ứng dụng khác. Mỗi phép đo 3 lần.

**Một đơn tốn thêm bao nhiêu?** Đơn trả thẳng, năm bước, các service hàng xóm trả lời ngay. Công cụ chạy trong cùng mạng Docker với server, nên build bản Release trước (đứng ở thư mục lab; dùng code trong `start/` thì đặt `$env:LAB15_FOLDER = "start"`):

```powershell
dotnet build solution/ShopFlow.Lab15.slnx -c Release
docker compose run --rm drill price
```

| | 1 đơn một lúc, p50 | p95 | 20 đơn một lúc, p50 | p95 | Đơn/giây (20 một lúc) |
|---|---|---|---|---|---|
| Gọi thẳng, không lưu gì | 1,3 – 1,4 ms | 1,8 – 1,9 ms | 1,2 – 1,6 ms | 2,2 – 3,6 ms | 9.653 – 13.081 |
| Bảng + vòng lặp viết tay | 51,5 – 52,1 ms | 60,9 – 68,6 ms | 75,8 – 83,5 ms | 84,5 – 96,1 ms | 242 – 266 |
| **Temporal** | **176 – 188 ms** | 198 – 219 ms | 390 – 415 ms | 527 – 619 ms | **46 – 50** |

- Mỗi đơn để lại 37 event, khoảng 4,4 KB. Mỗi bước là vài lần ghi xuống đĩa, và đó là cái giá của "không bao giờ quên". Với quy trình chờ 3 ngày thì 0,2 giây không đáng gì. Với nút mà khách đang nhìn thì đáng.
- Bản viết tay chủ yếu tốn thời gian ngủ: vòng lặp rảnh hỏi bảng mỗi 50 ms.
- 46 – 50 đơn/giây là của **một** server trên máy cá nhân, không phải giới hạn của Temporal.
- **Đo ở đâu quan trọng ngang đo cái gì.** Cùng chương trình này chạy từ Windows, đi qua lớp chuyển cổng của Docker, thì p50 là 701 ms (đo 1 lần): mỗi lần gọi server chậm thêm khoảng 40 ms.

**1.000 đơn cùng chờ người duyệt thì tốn gì?** Gửi 1.000 đơn, giết worker, bật worker mới, rồi duyệt hết (khoảng một phút mỗi lần):

```powershell
dotnet run -c Release --project src/ShopFlow.Drill -- wait
```

| | Kết quả (3 lần) |
|---|---|
| RAM của worker khi chưa có đơn | 42 – 43 MB |
| RAM của worker vừa nhận 1.000 đơn | 140 – 144 MB |
| RAM của **worker mới bật**, 1.000 đơn vẫn chờ | **42 – 43 MB**, CPU 0 – 4,4 % một nhân |
| Duyệt xong 1.000 đơn / giao xong hết | 17 – 32 giây / 29 – 56 giây, trừ tiền đúng 1.000 lần |
| Server Temporal / PostgreSQL sau mỗi lần chạy | 542 – 718 MiB / 662 – 688 MiB |

- **Đơn đang chờ không tốn gì ở worker.** 100 MB kia là sticky cache: worker nhớ sẵn đơn để khỏi chạy lại từ đầu, và mất nó thì không sao cả.
- **Cái giá nằm ở server.** Lần đo đầu, container server chỉ được 1 GB. Sau vài nghìn đơn nó chạm đúng giới hạn, và lệnh duyệt bắt đầu hết giờ chờ (`context deadline exceeded`). Tăng lên 2 GB thì hết. Phải theo dõi RAM và độ trễ database của Temporal như một service thật.

## ⚖️ So sánh phương án

| | Choreography (Lab 08) | Saga của Wolverine | Bảng + vòng lặp tự viết | **Temporal** |
|---|---|---|---|---|
| Quy trình nằm ở đâu | Rải trong các service | Một class, mỗi message một hàm | Một `switch` | Một hàm, đọc từ trên xuống |
| Chờ 3 ngày | Job riêng | Message hẹn giờ | Cột `run_at` | Một dòng `WaitConditionAsync` |
| Hỏi "đơn ở đâu" | Phải ghép log | Đọc bảng saga | Đọc bảng | Query, và lịch sử từng bước trên web |
| Đổi quy trình khi đơn đang chạy | Mỗi service tự lo | Tự lo, không có replay test | Tự lo | `Patched`, Worker Versioning, replay test |
| Hạ tầng thêm | Không (đã có broker) | Không | Không | Server + database + giao diện, tự vận hành |
| Hợp khi | 2 – 3 bước, các nhóm độc lập | Quy trình ngắn, đã dùng Wolverine | Một quy trình đơn giản | Nhiều bước, chờ lâu, hoàn tác, hay thay đổi |

**Temporal không tiết kiệm dòng code ở cỡ này.** Đếm dòng có nghĩa (bỏ dòng trống, chú thích, ngoặc, `using`): Temporal **122** (workflow 79, activity 25, desk 18), viết tay **111** (bảng 54, vòng lặp 57); hai bên cùng làm một việc và cùng qua một bộ kịch bản chính. Hai cột còn lại lab không đo. Thứ mua được là phần không ai viết: lịch sử từng đơn, giao diện, chạy lại được, đổi phiên bản có kiểm tra. Bản viết tay phải tự nghĩ ra lease, `SKIP LOCKED`, cờ `wake` để không bỏ lỡ quyết định đến đúng lúc đang ghi.

**Khi nào không cần Temporal:**

- Một transaction rồi gửi một email: dùng **outbox** (Lab 08).
- Hai, ba bước ngắn, không chờ người: event nối nhau, hoặc saga Wolverine.
- Khách đang chờ câu trả lời trong vài chục mili giây: xem số đo ở trên.
- Cả công ty chỉ có một quy trình như vậy: một cụm phải vận hành, sao lưu, nâng cấp từng bản minor là quá đắt.

**Temporal khác message queue ở đâu?** Queue giao *một* message rồi quên. Temporal nhớ *cả quy trình*: đang ở bước nào, đã có kết quả gì, đang chờ gì.

**Dữ liệu cá nhân:** input, kết quả activity và mã workflow nằm trong history, đọc được trên giao diện, server **không** mã hoá. Số CCCD để ở service sở hữu nó; workflow chỉ mang mã đơn. Nếu bắt buộc phải mang thì viết `IPayloadCodec` để mã hoá, và nhớ rằng mã workflow không đi qua codec.

**Chạy thật:** file compose của lab theo mẫu "small self-hosted" trong tài liệu Temporal: một server, PostgreSQL, giao diện web. Server chết thì quy trình **dừng lại**, không mất. `NUM_HISTORY_SHARDS` phải chọn trước lần bật đầu tiên và không đổi được nữa. Lệnh `temporal server start-dev` lưu bằng SQLite, chỉ cho dev và test; image `temporalio/auto-setup` đã ngừng bảo trì. Quyết định đầy đủ: [ADR-016](solution/docs/ADR-016-temporal-for-fulfilment.md).

## 💥 Break & Fix

Các công cụ dưới đây tự bật `Shop` và worker (cổng 5250, 5251) rồi tự tắt. Đứng ở `solution/`, hoặc `start/` sau khi xong các TODO.

### Break 1: thêm một bước, đơn đang chờ đứng im

Một đơn trả thẳng đang đợi ngân hàng mở cửa. Bản 2 thêm bước kiểm tra gian lận **trước** chỗ nó đang đứng, và quên `Patched`:

```powershell
dotnet run -c Release --project src/ShopFlow.Drill -- deploy
```

```text
release 1 stopped, the order waits for the bank
  NonDeterministicError: [TMPRL1100] Nondeterminism error: … HistoryEvent(id: 11, TimerStarted)
  3 s later the order is still Running, charged 0 times
release 2 with Patched(): SHIP-SO-115451-deploy-1, charged 1 times, fraud checks 0
```

Đọc kỹ dòng thứ ba: không ai báo đơn này hỏng. Nó vẫn **Running**, Temporal thử lại mãi, và trên màn hình của Linh nó trông như đang chờ bình thường. Tiền thì chưa bị trừ sai: khi history và code không khớp, Temporal thà đứng yên.
**Fix:** `if (!Workflow.Patched("fraud-check")) return;`. Deploy bản đúng là đơn tự chạy tiếp, không cần sửa dữ liệu. Đơn cũ đi qua mà không có bước mới (`fraud checks 0`); đơn mới thì có.

### Break 2: không sửa dòng nào, deploy vẫn hỏng

Bước "chờ ngân hàng mở cửa" viết bằng đồng hồ máy: `if (DateTimeOffset.UtcNow < opening) …`. Đơn chờ, worker tắt để deploy, ngân hàng mở cửa, **cùng code đó** bật lại:

```powershell
dotnet run -c Release --project src/ShopFlow.Drill -- clock
```

```text
worker stopped (a normal deploy, no code change), the order waits for the bank
the bank is open now, the same code starts again
  NonDeterministicError: [TMPRL1100] Nondeterminism error: … HistoryEvent(id: 19, TimerStarted)
  3 s later the order is still Running, charged 0 times
the version with Workflow.UtcNow: SHIP-SO-115507-clock-1, charged 1 times, fraud checks 1
```

Lần đầu điều kiện đúng nên code xin một timer. Chạy lại sau giờ mở cửa thì điều kiện sai, không xin timer nữa, trong khi history ghi là có.
**Vì sao test bình thường không thấy?** Worker giữ workflow đang chạy trong bộ nhớ (sticky cache), nên chưa ai chạy lại từ đầu. Chỉ deploy, chết, hoặc đầy cache mới lộ ra.
**Fix:** `Workflow.UtcNow` và `Workflow.DelayAsync`. Test `The_clock_of_the_machine_works_until_the_first_replay` bắt lỗi này bằng replay, không cần đợi deploy.

### Break 3: giết worker khi 50 đơn đang trên đường

Hãng vận chuyển cần 3 giây để xác nhận. Công cụ gửi 50 đơn, **giết process** giữa chừng, rồi bật worker mới. Chạy có và không có heartbeat:

```powershell
dotnet run -c Release --project src/ShopFlow.Drill -- crash
dotnet run -c Release --project src/ShopFlow.Drill -- crash --heartbeat no
```

| 3 lần mỗi loại | Xong hết sau khi bật lại | Giao | Trừ tiền |
|---|---|---|---|
| Heartbeat 5 giây | **17,1 – 19,4 giây** | 50/50 | 50 lần |
| Không heartbeat | **61,0 – 61,3 giây** | 50/50 | 50 lần |

Lúc process chết, 25 – 36 đơn đã trừ tiền mà chưa xong. Không đơn nào mất, không đơn nào trừ hai lần: đó là nhờ khoá idempotency, không phải nhờ Temporal.
Không có heartbeat thì server ngồi đợi hết `StartToCloseTimeout` 60 giây. Có heartbeat vẫn cần 17 – 19 giây chứ không phải 5: bước ngắn đang dở (trừ tiền, gửi mail) không có heartbeat nên phải chờ hết 10 giây của chính nó, rồi hãng vận chuyển mất thêm 3 giây.
**Fix:** `StartToCloseTimeout` sát với thời gian thật của bước, và heartbeat cho mọi bước dài.

## 🔭 Quan sát

- Giao diện <http://localhost:21511>: danh sách đơn, history từng đơn, activity đang thử lại lần mấy và vì lỗi gì. Lọc bằng ``ExecutionStatus="Running"``.
- Đơn kẹt vì lỗi non-determinism vẫn mang trạng thái **Running**. Đừng chỉ đếm đơn `Failed`: hãy đặt cảnh báo cho *workflow task failed* và cho đơn đứng quá lâu ở một bước.
- Mỗi đơn có giới hạn: cảnh báo ở 10.240 event hoặc 10 MB, bị dừng ở 51.200 event hoặc 50 MB. Vòng lặp dài thì dùng *continue-as-new*.
- Xem từ dòng lệnh:

```powershell
docker run --rm --network sf15-fulfilment_default --entrypoint temporal temporalio/admin-tools:1.33.0 workflow list --address server:7233 --limit 5
```

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 37/37 xanh.
- [ ] Tắt và bật lại `Fulfilment` khi đơn đang chờ: đơn vẫn chờ, duyệt vẫn chạy tiếp.
- [ ] `crash`: 50 đơn giao đủ, trừ tiền đúng 50 lần.
- [ ] `deploy` và `clock`: giải thích được dòng `TMPRL1100`, và vì sao đơn vẫn `Running`.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (xoá container **và** dữ liệu của lab):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Temporal khác message queue ở đâu?</summary>

Queue giao một message và quên nó khi được xác nhận. Trạng thái của quy trình nhiều bước phải tự giữ ở chỗ khác. Temporal giữ lịch sử từng bước, hẹn giờ, thử lại và dựng lại đúng chỗ đang dừng. Bên trong nó cũng dùng hàng đợi (task queue) để giao việc cho worker. Hai thứ không thay nhau: báo "đơn đã giao" cho năm service vẫn là việc của Kafka.
</details>

<details><summary>2. Khi nào Temporal quá nặng?</summary>

Khi chỉ có một transaction và một event, khi quy trình có hai ba bước ngắn, khi khách đang chờ câu trả lời, hoặc khi không có ai vận hành thêm một cụm. Tôi bắt đầu bằng outbox; chuyển sang Temporal khi có chờ lâu, hoàn tác nhiều bước và quy trình hay đổi.
</details>

<details><summary>3. "Chạy lại từ đầu" mà sao không trừ tiền hai lần?</summary>

Bước đã có kết quả trong history thì không chạy lại. Khoảng hở còn lại: activity làm xong nhưng worker chết trước khi báo. Lần đó Temporal chạy lại thật, nên activity phải gửi khoá idempotency không đổi và Payment phải tôn trọng khoá đó. Temporal không cho "exactly once" với thế giới bên ngoài.
</details>

<details><summary>4. Vì sao code workflow phải tất định?</summary>

Vì trạng thái được dựng lại bằng cách chạy lại code và so từng lệnh với history. Đồng hồ máy, random, hay đổi thứ tự bước làm lần chạy lại đi đường khác, và Temporal dừng đơn đó. Trong .NET không có sandbox, nên lưới an toàn là replay test trong CI.
</details>

<details><summary>5. Sửa một quy trình khi còn 2.000 đơn đang chạy?</summary>

Đổi thời hạn hay nội dung activity thì an toàn. Thêm, bớt, đảo bước thì dùng `Patched`, hoặc Worker Versioning để đơn cũ ở lại với worker bản cũ. Trước khi deploy: chạy replay test với history thật. Lỡ deploy hỏng thì đơn đứng yên chứ không mất, quay lại bản cũ hoặc ra bản sửa là chạy tiếp.
</details>

<details><summary>6. Signal, update hay query?</summary>

Query để đọc. Signal khi chỉ cần chắc chắn đã gửi, kể cả lúc không có worker. Update khi người gọi cần biết được hay không, và validator từ chối thì không để lại gì trong history.
</details>

**STAR mẫu:** *S* — đơn trả góp chờ duyệt tới 3 ngày; saga tự viết giữ trạng thái trong RAM, deploy là đơn đứng im, có đơn bị trừ tiền hai lần. *T* — quy trình phải sống qua deploy, qua lần chết của process, và qua lần đổi quy trình. *A* — đưa quy trình vào một workflow Temporal, mỗi bước là activity có khoá idempotency, đăng ký hoàn tác trước khi làm, thêm replay test vào CI; viết lại bằng tay cùng quy trình để so giá. *R* — giết worker khi 50 đơn đang chạy: giao đủ 50, trừ tiền đúng 50 lần; 1.000 đơn chờ duyệt không tốn thêm RAM ở worker mới bật; đổi lại mỗi đơn mất thêm khoảng 0,18 giây và phải vận hành thêm một cụm. *(Khi kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [Workflow Definition](https://docs.temporal.io/workflow-definition) — lệnh nào không được đổi. Trang này viết rằng lệch history làm *execution* thất bại; mặc định thật ra chỉ *workflow task* thất bại rồi thử lại, như Break 1 cho thấy.
- ⭐ [Event History – .NET SDK](https://docs.temporal.io/encyclopedia/event-history/event-history-dotnet) — đi từng event của một lần replay.
- ⭐ [Detecting Activity failures](https://docs.temporal.io/encyclopedia/detecting-activity-failures) — bốn loại timeout và heartbeat.
- ⭐ [Versioning – .NET SDK](https://docs.temporal.io/develop/dotnet/workflows/versioning) và [Patching](https://docs.temporal.io/patching) — ba bước của một patch, và khi có nhiều patch.
- [Workflow basics – .NET SDK](https://docs.temporal.io/develop/dotnet/workflows/basics) — API không được dùng trong workflow.
- [Workflow message passing – .NET SDK](https://docs.temporal.io/develop/dotnet/workflows/message-passing) — signal, query, update.
- [Workflow Id and Run Id](https://docs.temporal.io/workflow-execution/workflowid-runid) — chống trùng, và vì sao retention giới hạn nó.
- [Continue-As-New – .NET SDK](https://docs.temporal.io/develop/dotnet/workflows/continue-as-new) — cho quy trình rất dài.
- [Temporalio README](https://github.com/temporalio/sdk-dotnet/blob/main/src/Temporalio/README.md) — luật tất định của .NET, replay test, giới hạn của server tua thời gian.
- [Saga pattern](https://docs.temporal.io/design-patterns/saga-pattern) — hoàn tác, và khi nào không dùng.
- [Worker Versioning](https://docs.temporal.io/production-deployment/worker-deployments/worker-versioning) — chạy nhiều phiên bản song song thay cho patch.
- [Small self-hosted deployment](https://docs.temporal.io/self-hosted-guide/small-deployment) — mẫu của file compose trong lab.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| Test đỏ với `TODO Lab 15 (n)` | Chưa làm TODO | Theo bảng ở 🛠️ |
| Đơn đứng im ở `Running`, không có lỗi trong log của bạn | Code workflow ném lỗi lạ, hoặc non-determinism: Temporal thử lại mãi | Mở history trên giao diện, đọc `WorkflowTaskFailed` |
| `[TMPRL1100] Nondeterminism error` | Đổi thứ tự lệnh, hoặc dùng đồng hồ máy trong workflow | `Patched`, `Workflow.UtcNow` |
| Workflow task lỗi `ArgumentException` về timeout | Thiếu cả `StartToCloseTimeout` lẫn `ScheduleToCloseTimeout` | Đặt `StartToCloseTimeout` |
| Activity nào cũng `heartbeat timeout` | Đặt `HeartbeatTimeout` mà không gọi `Heartbeat()` | Gọi trong vòng lặp, thưa nhất vài giây một lần |
| `sf15-server` thoát ngay, log nhắc `dynamicconfig/docker.yaml` | Image `temporalio/server` không tự kèm file cấu hình động | Đặt `DYNAMIC_CONFIG_FILE_PATH` như trong compose |
| `address already in use` ở 5250 hoặc 5251 | `Shop` hoặc `Fulfilment` bật bằng tay còn chạy khi gọi công cụ | Ctrl+C ở cửa sổ đó |
| Mỗi đơn chậm khoảng 0,7 giây | Gọi từ Windows vào container qua lớp chuyển cổng của Docker | Đo bằng `docker compose run --rm drill price` |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
