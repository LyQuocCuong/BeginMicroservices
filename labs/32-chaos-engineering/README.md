# Lab 32 — Chaos engineering: "Hệ thống 'chịu lỗi' trên giấy"

> Module 6 – Vận hành nâng cao · 🔥 challenge · ~3 giờ · Yêu cầu: xong Lab 07 và Lab 25, Docker, `kubectl`, `helm` · Jira: [`TECH-246`](https://henryit.atlassian.net/browse/TECH-246)

## 🎫 Ticket

**SF-4321** · Người yêu cầu: **Long (CTO)** · Ưu tiên: **High**

> **Long (CTO):** tháng sau là sale lớn. Trong tài liệu kiến trúc ghi "checkout chịu được mọi lỗi của hệ thống xung quanh". Câu đó dựa vào đâu?
> **Hà (dev Checkout):** service nào cũng có hai pod, có cache, có circuit breaker.
> **Long (CTO):** đó là những thứ các bạn đã *cài*. Tôi hỏi là nó có *chạy* không. Chứng minh đi.
> **Khoa (SRE):** mình sẽ phá thử, có kiểm soát. Mỗi người viết trước ra giấy: cái gì sẽ sập.

**Nhiệm vụ:** chạy sáu thí nghiệm, mỗi cái có dự đoán viết trước. Dự đoán nào sai thì sửa hệ thống, hoặc ghi rủi ro vào ADR.

## 🔍 Vì sao vấn đề này xảy ra

Code xử lý lỗi là phần code **ít được chạy nhất** và ít được thử nhất. Unit test kiểm tra lỗi mà bạn nghĩ ra. Hệ thống thật hỏng theo kiểu bạn không nghĩ ra:

| Trên giấy | Thật ra |
|---|---|
| "Redis chết thì breaker mở" | Redis không chết, nó **chậm** |
| "Có hai pod" | Mọi khách đang dùng **một** pod |
| "Lỗi thì trả 503" | Lỗi *giữa* hai bước: đã trừ tiền, chưa có đơn |

Hỏng hẳn thì dễ: có exception, có alert. **Hỏng một phần** mới khó, vì không ai báo lỗi gì cả.

**Chaos engineering** không phải là phá cho vui. Nó là một thí nghiệm, có bốn bước:

```mermaid
flowchart LR
  A["Trạng thái ổn định<br/>99% có đơn, p99 dưới 1 giây"] --> B["Dự đoán<br/>viết TRƯỚC"] --> C["Phá, trong phạm vi nhỏ,<br/>tay đặt trên nút dừng"] --> D["So với dự đoán"]
  D -->|đúng| A
  D -->|sai| E["Sửa, hoặc chấp nhận rủi ro"] --> A
```

## 🛠️ Giải quyết

```mermaid
flowchart LR
  G["GameDay<br/>100 khách mỗi giây"] --> C[Checkout x2]
  C -->|giá| R[(Redis)]
  C --> O[(orders-db)]
  C -->|trừ tiền| P[Payment x2] --> D[(payments-db)]
  X{{Chaos Mesh}} -.->|1 giết| P
  X -.->|2 chậm| R
  X -.->|3 mất gói| P
  X -.->|4 cắt| D
  X -.->|5 đầy đĩa| O
  X -.->|6 lệch giờ| P
```

Vào `start/`:

```powershell
.\lab.ps1 up
```

| TODO | File | Việc |
|---|---|---|
| 1 | `GameDay/SteadyState.cs` | Thế nào là "cửa hàng đang chạy tốt"? |
| 2 | `GameDay/SteadyState.cs` | Nút dừng |
| 3 | `Checkout/Prices.cs` | Thí nghiệm 2 |
| 4 | `Checkout/PaymentClient.cs`, `Checkout/Program.cs` | Thí nghiệm 3, 4, 5 |
| 5 | `Checkout/PaymentClient.cs`, `Payment/Charges.cs` | Thí nghiệm 6 |

### Bước 1: biết thế nào là bình thường, và khi nào thì dừng

Làm TODO 1 và 2 trước. Chưa có hai thứ này mà đã phá thì đó là sự cố, không phải thí nghiệm.

```csharp
// Thứ khách hàng cảm nhận được. Không phải CPU, không phải số pod.
return new(customers.Count, accepted, p99, accepted >= MinAccepted && p99 <= MaxP99);
```

Dùng p99, không dùng trung bình: 5% khách chờ 2 giây thì trung bình chỉ 110 ms, nhìn rất đẹp.

`GameDay` là một chương trình C# nhỏ. Mỗi lần chạy nó:

1. Từ chối nếu bạn chưa viết dự đoán.
2. Đo 5 giây bình thường. Không khoẻ thì không phá.
3. Phá 20 giây. Dưới nửa số khách có đơn trong 3 giây thì **tự dừng**.
4. Đo xem bao lâu thì hồi phục.
5. **Đối soát sổ sách** ở cả hai database: có ai mất tiền mà không có đơn không?

### Bước 2: viết dự đoán

Mở `predictions.txt`, viết sáu dòng, *trước khi* chạy gì:

```text
2-slow-cache | holds | there is a circuit breaker
```

Nghe thừa, nhưng đây là bước quan trọng nhất. Không viết ra thì sau khi xem kết quả, ai cũng "biết từ đầu rồi".

### Bước 3: chạy

```powershell
.\lab.ps1 run 1
```

Lần lượt tới 6, hoặc `.\lab.ps1 run all` (khoảng bốn phút rưỡi).

### 📏 Số đo

Đo ngày 2027-01-02 trên laptop, cluster một node, 100 khách mỗi giây, phá 20 giây. Lúc bình thường p99 là 10–15 ms.

| Thí nghiệm | `start/` | `solution/` |
|---|---|---|
| 1. Giết một pod Payment | 100% có đơn, p99 10–17 ms | 100%, 15 ms |
| 2. Redis chậm 2 giây | 100% có đơn, nhưng **p99 3.686 ms** | 100%, 63 ms |
| 3. Mất 30% gói tin | 99,9%, 909 ms, **2 khách mất tiền không có đơn** | 100%, 681 ms |
| 4. Payment bị cắt khỏi database | **73,9%**, 4.014 ms, tự dừng sau 3 giây | 100%, 726 ms; 2.160 đơn thu tiền sau |
| 5. Đĩa của `orders-db` đầy | 36,2%, tự dừng, **266 khách mất tiền không có đơn** | Tự dừng, nhưng sổ sách khớp |
| 6. Đồng hồ của Payment nhanh 1 phút | **6,7%**, tự dừng | 100%, 13 ms |

(Khi tự dừng, tỉ lệ tính trên vài giây đã chạy, gồm cả giây đầu lúc lỗi chưa kịp có tác dụng.)

Ở thí nghiệm 5, một giây sau khi đĩa có chỗ trống thì `start/` lại nhận đủ đơn, mọi con số đều đẹp. Chỉ đối soát mới thấy 266 khách kia.

### Vì sao từng cái hỏng, và cách sửa

**2. Chậm không phải là lỗi.** Breaker đếm exception. Redis trả lời đúng, chỉ muộn 2 giây, nên breaker thấy mọi thứ hoàn hảo. Timeout biến "chậm" thành "lỗi", và phải nằm **trong** breaker:

```csharp
.AddCircuitBreaker(...)                          // ngoài: đếm
.AddTimeout(TimeSpan.FromMilliseconds(50))       // trong: ném
```

Cache sinh ra để nhanh hơn database. Chờ nó lâu hơn database là vô nghĩa.

**4. Không lỗi, không trả lời.** Gói tin biến mất thì không có exception nào cả, chỉ có im lặng. Checkout cho mỗi lời gọi 0,35 giây, tất cả 0,8 giây, rồi **vẫn nhận đơn** với `202` và thu tiền sau. Câu "nhận đơn khi chưa thu được tiền" là quyết định của Product và Finance, không phải của Polly.

**3 và 5. Lỗi nằm giữa hai bước.** `start/` trừ tiền rồi mới ghi đơn. Bước hai hỏng vì bất cứ lý do gì là khách mất tiền. Ở thí nghiệm 3 còn không cần đĩa đầy: khách đóng trình duyệt giữa chừng, request bị huỷ, đơn không được ghi. Đảo thứ tự:

```csharp
await store.AddAsync(id, order, price, "pending", ct);      // hỏng ở đây: chưa ai mất gì
if (!await payment.ChargeAsync(id, ...)) return Accepted;   // hỏng ở đây: worker làm lại, cùng mã đơn
await store.PaidAsync(id, ct);
```

Đĩa đầy thì vẫn không bán được. Đó là **rủi ro chấp nhận**, ghi trong [ADR-033](solution/docs/ADR-033-chaos-experiments.md), kèm alert ở 80%.

**6. Hai máy không bao giờ đồng ý về giờ.** Checkout gửi "có giá trị tới 10:00:05". Với Payment thì bây giờ đã là 10:01. Gửi *khoảng thời gian* ("tôi chờ 800 ms nữa") thì đồng hồ nào cũng được. gRPC làm y như vậy với deadline của nó.

### Xanh giả: bài học đắt nhất

Lần đầu tôi chạy thí nghiệm 3, kết quả là 100%, p99 **13 ms**. Mất 30% gói tin mà không chậm đi chút nào? Chaos Mesh báo `AllInjected: True`. Kernel thì nói khác:

```text
checkout-…: loss 30% - packets that met the rule: 0, lost: 0
```

Luật viết "từ Checkout tới Payment", và Chaos Mesh ghi nó bằng IP của *pod* Payment. Nhưng Checkout gửi tới IP của *Service*; địa chỉ chỉ được đổi sau khi gói tin đã rời pod. Không gói nào khớp. Đổi `direction: to` thành `both` thì chiều về, từ Payment, mang đúng IP của pod.

**Thí nghiệm màu xanh chưa nói gì cả, cho tới khi bạn thấy lỗi đã chạm vào traffic thật.** Trong lúc một thí nghiệm đang chạy, mở cửa sổ thứ hai:

```powershell
.\lab.ps1 look
```

## ⚖️ So sánh phương án

| | Test có giả lỗi (Lab 07) | Chaos ở staging | Chaos ở production |
|---|---|---|---|
| Tìm ra | Lỗi bạn đã nghĩ tới | Lỗi giữa các phần: timeout, pool, thứ tự | Thêm: cấu hình, dữ liệu, traffic thật |
| Không thấy được | Mạng, đĩa, kernel | Những gì staging khác production | – |
| Giá của một sai lầm | Không | Staging chết một buổi | Khách thật |
| Cần có trước | – | Tải giả, trạng thái ổn định | Canary, nút dừng tự động, còn error budget (Lab 21), người trực biết trước |
| Chạy khi nào | Mỗi pull request | Mỗi lần đổi timeout, hạ tầng | Vài tháng một lần, giờ hành chính |

Đi từ trái sang phải. Mỗi phát hiện ở cột phải nên trở thành một test ở cột trái: `CheckoutTests` trong lab chính là sáu thí nghiệm này, chạy trong vài giây.

**Công cụ:** Chaos Mesh, LitmusChaos (Kubernetes); Azure Chaos Studio, AWS FIS (cả máy ảo, database, zone của cloud); Toxiproxy (một proxy chậm, dùng được trong Testcontainers). Nhỏ nhất: `kubectl delete pod` và một cái đồng hồ bấm giờ.

**Khi nào không cần:** bạn đã biết cái gì sẽ hỏng mà chưa ai sửa. Khi đó sửa trước, đừng trả tiền để chứng minh điều đã biết. Cũng chưa nên bắt đầu khi chưa có monitoring: phá mà không đo được thì chỉ còn là phá.

## 💥 Break & Fix

Làm trong `solution/`, sau `.\lab.ps1 deploy`. Cho `kubectl` nói chuyện với cluster của lab:

```powershell
$env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)
```

1. **Hai pod, mà chỉ một pod làm việc.** Trong `start/` (hoặc trước khi làm TODO 5), sửa `6-wrong-clock.yaml` thành `mode: one`: chỉ *một* trong hai pod lệch giờ. Chạy ba lần. Bạn đoán mấy phần trăm khách có đơn?

   <details><summary>Kết quả</summary>

   Nghe như 50%. Tôi chạy bốn lần: **98,9%, 29,2%, 100%, 60,9%**.

   Checkout giữ kết nối HTTP mở và dùng lại. Kết nối đã mở thì dính với một pod, nên hai pod không bao giờ nhận việc bằng nhau. Trường hợp rõ nhất, đếm trong `solution/` ngay sau thí nghiệm 1: trong 8 giây pod cũ nhận 2.571 gói tin, pod vừa được thay mới nhận 20 (cỡ health check). Kết quả tuỳ vào việc đồng hồ lệch rơi trúng pod nào.

   Hai bài học. *Một lần chạy không phải là bằng chứng*: 100% ở trên là may. Và *có hai pod không có nghĩa là pod thứ hai chạy được*: nó có thể đã hỏng từ tuần trước mà không ai biết. Giới hạn tuổi của kết nối (`PooledConnectionLifetime`) giúp chia đều hơn.
   </details>

2. **Giết cả hai.** Đổi `mode: one` thành `mode: all` trong `1-pod-kill.yaml`. Không còn pod Payment nào. Viết lại dự đoán rồi chạy.

   <details><summary>Kết quả</summary>

   Vẫn **100% khách có đơn**, p99 718 ms: 729 đơn nhận `202`, và vài giây sau đã thu đủ tiền. Đây là giá trị của "nhận đơn trước, thu tiền sau": nó không quan tâm Payment hỏng kiểu gì.

   Ngược lại, thí nghiệm 1 với một pod thì `start/` cũng qua được, dù không có retry. Một lời gọi chỉ mất vài mili giây nên hiếm khi có lời gọi nào đang dở lúc pod chết. Thí nghiệm dễ quá thì không dạy gì. Hãy tăng dần.
   </details>

3. **Người cầm nút dừng biến mất.** Chạy `.\lab.ps1 run 2`, và giữa chừng **đóng hẳn cửa sổ** PowerShell. Mở cửa sổ mới:

   ```powershell
   kubectl get networkchaos -n shop -w -o custom-columns="NAME:.metadata.name,PHASE:.status.experiment.desiredPhase"
   ```

   <details><summary>Cửa hàng có chậm mãi không?</summary>

   Không. Sau 60 giây, `PHASE` tự chuyển thành `Stop`, nhờ `duration: 60s` trong file. Thiếu dòng đó thì lỗi nằm lại cho tới khi có người nhớ ra. Vì vậy có test `It_ends_by_itself`.

   Ba lớp dừng: GameDay tự dừng, `.\lab.ps1 stop` cho người, `duration` cho lúc không còn ai.
   </details>

4. **Nhắm nhầm.** Ai đó viết `namespaces: [kube-system]` với `k8s-app: kube-dns`. Giết DNS của cả cluster?

   <details><summary>Xảy ra gì</summary>

   Không gì cả: `Failed to select targets: no pod is selected`. Lab cài Chaos Mesh với `enableFilterNamespace=true`, nên nó chỉ chạm vào namespace có annotation `chaos-mesh.org/inject: enabled`. **Mặc định là tắt**, tức là mọi namespace đều là mục tiêu.

   Trong namespace `shop` thì vẫn nhầm được: bỏ dòng `labelSelectors` là "mọi pod", gồm cả hai database. Test `It_says_exactly_what_it_breaks` chặn việc đó.
   </details>

5. **Viết thí nghiệm của bạn.** Redis *chết hẳn* thay vì chậm; `orders-db` chậm 300 ms; CPU của Checkout bị chiếm (`StressChaos`). Viết dự đoán trước, thêm một file `7-….yaml`, rồi `.\lab.ps1 run 7`.

## 🔭 Quan sát

```text
  before    100.0 % accepted, p99 13 ms
  chaos     100.0 % accepted, p99 726 ms
  each second, customers without an order: 0 0 0 0 … | 0 0 0 0
  after     steady again 0 s after the order to stop
  answers   2197 x 201, 2160 x 202
  the books agree
  => the shop HOLDS. As you said.
```

- `|` là lúc ngừng phá. Nhìn cả **bên phải** của nó: nhiều hệ thống sống sót lúc có lỗi rồi gục lúc hồi phục, vì mọi người cùng thử lại một lúc.
- `answers` cho thấy cửa hàng đã *xuống cấp* thế nào: một nửa khách được thu tiền sau.
- `kubectl describe networkchaos partition -n shop`: `Selected` và `AllInjected` phải là `True`. Cần, nhưng chưa đủ.

Câu hỏi hay nhất của một game day thật không phải "có sập không", mà là: **alert có kêu không? Kêu cho đúng người không? Runbook có dùng được không?**

## ✅ Kiểm chứng

```powershell
dotnet run --project tests/ShopFlow.Lab32.Tests
```

`solution/`: **42/42 xanh**. `start/`: 18 đỏ, 24 xanh. Test không cần cluster.

Lab xong khi `.\lab.ps1 run all` giữ được năm thí nghiệm, thí nghiệm 5 sập nhưng có dòng `the books agree`, và bạn đếm được mình đã đoán sai mấy lần.

## 🎤 Góc phỏng vấn

<details><summary>1. Bạn thuyết phục sếp cho chạy chaos thế nào?</summary>

Không bắt đầu bằng chữ "chaos", cũng không bắt đầu ở production. Tôi lấy một sự cố đã có và hỏi: "Ta đã sửa. Có ai chắc là nó không lặp lại không?" Rồi xin một buổi chiều ở staging, mang về một phát hiện cụ thể tính bằng tiền, ví dụ 266 khách mất tiền mà không có đơn. Sau đó nói về phạm vi, nút dừng, và error budget. Sự cố thì đằng nào cũng đến; ta chỉ chọn cho nó đến lúc 14 giờ thứ Ba, khi cả đội đang ngồi đây.
</details>

<details><summary>2. Chaos engineering khác gì test?</summary>

Test kiểm tra điều đã biết: đầu vào này thì đầu ra kia. Thí nghiệm hỏi điều chưa chắc, về cả hệ thống, và câu trả lời có thể làm mình bất ngờ. Hai thứ nối nhau: thí nghiệm tìm ra, test giữ lại.
</details>

<details><summary>3. Vì sao "chậm" nguy hiểm hơn "chết"?</summary>

Chết thì báo lỗi ngay, tài nguyên được trả lại, breaker mở, alert kêu. Chậm thì không ai báo lỗi, mỗi lời gọi giữ một kết nối, và mọi thứ phía trước xếp hàng. Mỗi lời gọi ra ngoài cần một timeout ngắn hơn sự kiên nhẫn của người gọi mình, và timeout đó phải được breaker đếm.
</details>

<details><summary>4. Trạng thái ổn định của hệ thống bạn là gì?</summary>

Một hai con số về kết quả cho khách: tỉ lệ đặt hàng thành công và p99. Không phải CPU hay số pod. Tôi lấy luôn SLI của SLO. Cộng thêm một điều không bao giờ được sai, ở đây là sổ sách: không ai mất tiền mà không có đơn.
</details>

<details><summary>5. Làm sao giới hạn phạm vi ảnh hưởng ở production?</summary>

Nhắm bằng nhãn, một pod trước, một phần traffic (canary), chạy giờ hành chính, báo trước cho người trực. Dừng tự động theo metric của khách, có `duration` để tự hết, và chặn từ công cụ những namespace không được chạm. Hết error budget thì không chạy.
</details>

<details><summary>6. Thí nghiệm xanh. Bạn có tin không?</summary>

Chưa. Tôi hỏi ba câu: lỗi có chạm vào traffic thật không (đếm gói tin, xem log)? Chạy lại có ra như vậy không? Lúc đó có đủ khách không? Tôi từng có một thí nghiệm "mất 30% gói tin" màu xanh mà thật ra không mất gói nào, vì luật dùng IP của pod còn traffic đi qua IP của Service.
</details>

<details><summary>7. Trừ tiền trước hay ghi đơn trước?</summary>

Ghi đơn `pending` trước. Hỏng ở bước nào cũng còn dấu vết để làm tiếp, với cùng một mã nên không trừ hai lần. Trừ tiền trước thì hỏng ở giữa là mất dấu: khách mất tiền và hệ thống của mình không biết. Đây là dạng nhỏ nhất của saga (Lab 08, 15).
</details>

**STAR mẫu:** *S* — tài liệu ghi checkout chịu lỗi, chưa ai từng thử, và sắp có đợt sale. *T* — chứng minh, hoặc tìm ra chỗ sai trước khách hàng. *A* — định nghĩa trạng thái ổn định bằng hai con số, viết công cụ chạy sáu thí nghiệm có dự đoán trước và nút dừng; phát hiện một thí nghiệm xanh giả nhờ đếm gói tin; sửa timeout của cache, đổi thứ tự ghi đơn và trừ tiền, thay giờ bằng khoảng thời gian. *R* — từ một trên sáu thí nghiệm giữ được lên năm trên sáu; số khách mất tiền không có đơn từ 266 về 0; cái còn lại là rủi ro có chủ và có alert. (Đây là số của lab, trên laptop. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [Principles of Chaos Engineering](https://principlesofchaos.org/) — một trang, đọc mười phút. Nguồn gốc của bốn bước ở trên.
- ⭐ [AWS Well-Architected: Test resiliency using chaos engineering](https://docs.aws.amazon.com/wellarchitected/latest/reliability-pillar/rel_testing_resiliency_failure_injection_resiliency.html) — các bước làm thật kỹ, có mẫu câu để viết giả thuyết.
- [Chaos Mesh: lỗi mạng](https://chaos-mesh.org/docs/simulate-network-chaos-on-kubernetes/), [lỗi đĩa](https://chaos-mesh.org/docs/simulate-io-chaos-on-kubernetes/), [lệch giờ](https://chaos-mesh.org/docs/simulate-time-chaos-on-kubernetes/), [giới hạn namespace](https://chaos-mesh.org/docs/configure-enabled-namespace/), [dọn thí nghiệm](https://chaos-mesh.org/docs/clean-up-chaos-experiments/).
- [gRPC: Deadlines](https://grpc.io/docs/guides/deadlines/) — đoạn "Deadline Propagation" nói đúng thí nghiệm 6.
- [Google SRE Book: Addressing Cascading Failures](https://sre.google/sre-book/addressing-cascading-failures/) — dài, nhưng là chương nên đọc nhất về hỏng dây chuyền.
- [Azure Well-Architected: chiến lược test độ tin cậy](https://learn.microsoft.com/en-us/azure/well-architected/reliability/testing-strategy) và [Azure Chaos Studio](https://learn.microsoft.com/en-us/azure/chaos-studio/chaos-studio-overview).

## 🧯 Lỗi thường gặp

| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `The shop is not healthy, so nobody breaks anything today` | Máy đang bận hoặc tự giảm tốc, hoặc còn sót một thí nghiệm | `.\lab.ps1 stop`, chờ một phút, chạy lại |
| `Chaos Mesh has broken nothing` | Nhãn không khớp pod nào, hoặc namespace thiếu annotation | `kubectl describe` thí nghiệm đó, xem phần Events |
| Thí nghiệm mạng xanh bất ngờ | Luật dùng IP của pod, traffic đi qua IP của Service | `.\lab.ps1 look`; dùng `direction: both` |
| `kubectl exec … date` vẫn đúng giờ trong lúc lệch giờ | TimeChaos chỉ đổi giờ của process chính, không đổi của `exec` | Tin vào log và hành vi của service |
| Xoá thí nghiệm bị treo | Chaos Mesh chưa sửa lại được thứ nó đã phá | Xem log `chaos-controller-manager`. Ép xoá có thể để lỗi nằm lại |
| `start/` in `NotImplementedException: TODO Lab 32 (1)` | Chưa có trạng thái ổn định | Làm bước 1 trước |

## 🧠 Quiz

[QUIZ.md](QUIZ.md) — 30 câu, đạt ≥ 25.

**Dọn dẹp:** `.\lab.ps1 down` chỉ xoá cluster `sf32`.
