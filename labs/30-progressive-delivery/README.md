# Lab 30 — Progressive delivery: "Bản lỗi tới 100% khách trong 2 phút"

> Module 6 – Vận hành nâng cao · ⭐ bắt buộc · ~3 giờ · Yêu cầu: xong Lab 21 và Lab 25, Docker, `kubectl`, `helm` · Jira: [`TECH-244`](https://henryit.atlassian.net/browse/TECH-244)

## 🎫 Ticket

**SF-4301** · Người yêu cầu: **Lan (Finance)** · Ưu tiên: **High**

> **Lan (Finance):** từ 10 giờ sáng thứ Ba, tiền về ít hơn 8%. Có chuyện gì với cổng thanh toán không?
> **Hà (dev):** 10 giờ là lúc mình phát hành bản kiểm tra thẻ mới. Nhưng dashboard xanh hết: không lỗi 500, không chậm.
> **Khoa (SRE):** pod nào cũng `Ready`. Rolling update xong trong chưa tới một phút, và mình mất 40 phút mới biết.
> **Mai (Product):** lần sau cho 5% khách dùng thử trước được không? Và có nút tắt không, khỏi phải chờ phát hành lại?

**Nhiệm vụ:** bản mới phải tự chứng minh mình tốt trước khi tới mọi người, và một tính năng phải tắt được mà không cần phát hành.

## 🔍 Vì sao vấn đề này xảy ra

Mở [CardCheck.cs](solution/src/ShopFlow.Checkout/CardCheck.cs) và đọc hàm `New`. Nó tìm được cả lỗi gõ nhầm số thẻ, đã qua review, test xanh. Thử tìm lỗi trước khi đọc tiếp.

<details><summary>Lỗi nằm ở đâu?</summary>

`card.Length == 16`. Nhiều thẻ nội địa có **19 số**. Cứ 12 khách thì có một khách bị từ chối, lịch sự, bằng một câu trả lời `200 OK`.
</details>

Ba điều cộng lại thành sự cố:

1. **Deploy và release là một.** Code mới tới máy chủ cũng là lúc mọi khách dùng nó.
2. **`Ready` không có nghĩa là "đúng".** Kubernetes chỉ biết pod trả lời được `/health`.
3. **HTTP không biết khách có trả tiền được không.** Từ chối thẻ là một câu trả lời hợp lệ, không phải lỗi 500.

| | Deploy | Release |
|---|---|---|
| Là gì | Đưa code tới máy chủ | Đưa hành vi mới tới khách |
| Ai quyết định | Dev | Product, hoặc một phép đo |
| Hỏng thì | Quay về bản cũ | Tắt cờ, hoặc đưa trọng số về 0 |

## 🛠️ Giải quyết

```mermaid
flowchart LR
  K[Khách] --> G[Envoy Gateway]
  G -->|"95%"| S["checkout bản cũ"]
  G -->|"5%"| C["checkout bản mới"]
  S & C -->|"đã trả / bị từ chối"| P[(Prometheus)]
  A[Argo Rollouts] -->|"3 câu hỏi"| P
  A -->|"đổi trọng số"| G
  F[flagd] -.->|"luật của cờ"| S & C
```

Lab chạy trong cluster `sf30`. Vào `start/`:

```powershell
.\lab.ps1 up
```

Rồi phát hành đúng bản lỗi của thứ Ba, trong lúc 200 khách mỗi giây đang trả tiền:

```powershell
.\lab.ps1 release decline
```

Cột `paid` để trống: **bạn đang mù**, y như Khoa hôm đó. Chỉ dòng cuối cùng, do máy giả lập khách đếm, mới nói thật. Quay về bản cũ bằng `.\lab.ps1 undo`, rồi bắt đầu sửa. Sửa xong mỗi phần thì `.\lab.ps1 deploy`.

| TODO | File | Việc |
|---|---|---|
| 1 | `src/ShopFlow.Checkout/Payments.cs` | Đếm thứ khách cần: trả được tiền hay không |
| 2 | `k8s/checkout.yaml`, `k8s/route.yaml` | Deployment thành Rollout: 5% → 25% → 100% |
| 3 | `k8s/checkout.yaml` | Sau mỗi nấc, chạy phép chấm |
| 4 | `k8s/analysis.yaml` | Chấm theo nghiệp vụ, và biết nói "chưa đủ khách để kết luận" |
| 5 | `src/ShopFlow.Checkout/Flags.cs`, `k8s/flags.yaml` | Tính năng nằm sau cờ |

### Bước 1: đếm thứ khách cần

```csharp
counter.Add(number, new("outcome", outcome), new("card_check", cardCheck));
```

Để so được bản mới với bản cũ, mỗi con số phải nói nó tới từ đâu. Argo Rollouts gắn nhãn `rollouts-pod-template-hash` lên pod; `checkout.yaml` đưa nhãn đó vào `OTEL_RESOURCE_ATTRIBUTES`; Prometheus phải được dặn giữ lại (`promote_resource_attributes`). Thiếu một mắt xích thì canary và bản cũ trộn làm một.

### Bước 2: chia khách bằng gateway

Không có gateway, muốn cho 5% khách thì phải có 20 pod: Kubernetes chia đều theo pod. Với Gateway API, một pod nhận đúng 5%:

```yaml
strategy:
  canary:
    stableService: checkout-stable
    canaryService: checkout-canary
    trafficRouting:
      plugins:
        argoproj-labs/gatewayAPI: { httpRoute: checkout, namespace: shop }
    steps:
      - setWeight: 5
      - analysis: { ... }
      - setWeight: 25
      - analysis: { ... }
```

Pod của bản cũ **vẫn chạy đủ** cho tới cuối. Tốn thêm máy, đổi lại lúc quay về chỉ là đổi trọng số, không phải chờ pod nào.

### Bước 3 và 4: hai câu hỏi

| Hỏi về bản mới | Trượt thì |
|---|---|
| Có quá 1% lỗi 5xx không? | Về bản cũ |
| Tỉ lệ trả được tiền có kém **bản cũ, cùng phút này,** quá 4% không? | Về bản cũ |

**Vì sao so với bản cũ?** Ngân hàng bảo trì thì tỉ lệ của *cả hai* bản cùng giảm. So với một con số cố định thì bản nào cũng bị trả về.

**Còn khi quá ít khách?** Với 60 lượt thanh toán mỗi phút, tôi thấy tỉ lệ nhảy từ 87% lên 100% chỉ do may rủi. Một lỗi 8% nằm lẫn trong đó, và một bản tốt cũng có thể bị trả về oan. Nên câu hỏi thứ hai chỉ trả lời khi đủ mẫu:

```text
  (tỉ lệ của bản mới / tỉ lệ của bản cũ)
and
  sum(increase(checkout_payments_total{pod_hash="<bản mới>"}[1m])) >= 300
```

Không đủ 300 thì không có câu trả lời: không đạt, cũng không trượt. Argo Rollouts gọi đó là `Inconclusive`, **dừng lại và chờ người**. "Chưa biết" khác với "tốt".

### Bước 5: cùng tính năng đó, nhưng sau một cờ

```csharp
client.GetBooleanValueAsync("new-card-check", false, EvaluationContext.Builder().SetTargetingKey(customer).Build())
```

- **`false` ở giữa** là câu trả lời khi không hỏi được ai: flagd chết, cờ bị xoá, gõ sai tên. Nó phải là hành vi của ngày hôm qua.
- **`SetTargetingKey(customer)`**: băm tên cờ cùng mã khách ra một con số, nên một khách luôn nhận một câu trả lời, trên mọi pod, không cần lưu ở đâu.
- **`["on", 10]` đứng trước `["off", 90]`**, tổng luôn là 100: tăng phần trăm thì chỉ thêm khách, không ai bị đổi qua đổi lại.
- **`remove_by`**: cờ nào cũng phải có ngày chết. Cờ quên gỡ là hai nhánh code phải nuôi mãi.

### 📏 Số đo

2026-12-29, một laptop (32 luồng CPU), kind 0.33.0, Kubernetes 1.36.4, Argo Rollouts 1.11.0, Envoy Gateway 1.10.1, flagd 0.20.0, Prometheus 3.17.0. 200 khách mỗi giây, 1 trên 12 khách có thẻ 19 số. Ngân hàng giả lập từ chối 8% số thẻ, đó là chuyện bình thường.

**Cùng một bản lỗi (từ chối thẻ 19 số), ba cách phát hành** (`.\lab.ps1 release decline`):

| | Tới bao nhiêu khách | Lượt thanh toán bị từ chối oan | Kết thúc |
|---|---|---|---|
| `start/`: rolling update | **100% trong chưa tới 40 giây** | 1.039 lượt trong hơn một phút, và vẫn đang tăng | Không ai biết |
| Canary chỉ xem HTTP | 5% → 25% → 100% | 691 lượt trong gần 3 phút, và vẫn đang tăng | `Healthy` |
| **Canary có xem thanh toán** | **5%** | **62 lượt** | Tự về bản cũ ở giây 80 |

Ở tốc độ của dòng đầu, 40 phút của thứ Ba là khoảng 37.000 lượt (tính ra từ 1.039 trên 13.320 lượt, tôi không chạy đủ 40 phút).

**Các bản khác, qua canary của `solution/`:**

| Bản phát hành | Kết quả | Khách bị ảnh hưởng |
|---|---|---|
| `good` | 100% sau 170 giây | **0 lỗi trên 39.340 lượt** |
| `crash` (5% lỗi 500) | Về bản cũ ở giây 80 | 24 lỗi trên 21.287 lượt |
| `good`, chỉ 20 khách mỗi giây | `Paused` sau khoảng một phút, chờ người | 0 |

Con số Argo Rollouts nhìn thấy khi dừng bản lỗi: tỉ lệ thanh toán bằng 0,906 rồi 0,914 lần của bản cũ, dưới mức 0,96.

**Tắt đi mất bao lâu?**

| | Từ lúc gõ lệnh tới khách cuối cùng |
|---|---|
| `.\lab.ps1 flag 0` | **0,3 giây** (bốn lần đo đều 0,3; bật lên thì 0,3–0,4) |
| `.\lab.ps1 undo`, khi canary đã dừng | 3 giây, và khách thì đã được đưa về bản cũ từ trước |
| `.\lab.ps1 undo` của rolling update | 5 giây, vì image đã có sẵn và app khởi động nhanh |

Đừng đọc bảng cuối thành "rollback chỉ mất 5 giây". Phần đắt là **40 phút trước đó**, khi chưa ai biết phải gõ lệnh.

**Một khách mở trang 40 lần** (`.\lab.ps1 customer 7`) khi canary ở nấc 25%: 30 lần bản cũ, 10 lần bản mới. Với cờ: 40 lần giống nhau.

## ⚖️ So sánh phương án

| | Rolling update | Blue/green | Canary | Feature flag |
|---|---|---|---|---|
| Khách gặp lỗi trước khi phát hiện | Tất cả | Tất cả, từ lúc chuyển | 5% | Bao nhiêu tuỳ bạn |
| Quay về | Khởi động lại pod cũ | Chuyển một service | Đổi trọng số | Đổi một giá trị |
| Pod chạy thêm | 1–2 | Gấp đôi | Tới gấp đôi | 0 |
| Cần có | Không gì cả | Hai service | Gateway chia được khách, **metric tin được**, đủ khách | Code có hai nhánh, và kỷ luật gỡ cờ |
| Cùng một khách | Gặp cả hai bản | Một bản | Gặp cả hai bản | **Luôn một bản** |
| Che được | Pod không khởi động nổi | Lỗi mà smoke test tìm ra | Mọi thay đổi trong image | Chỉ phần code nằm sau cờ |
| Worker đọc hàng đợi | Được | Được | Khó (câu 5 bên dưới) | Được |

Chúng dùng chung với nhau: **canary cho image, cờ cho tính năng.** Canary trả lời "bản này có làm hỏng gì không" trong vài phút. Cờ trả lời "khách nào được dùng, từ khi nào" trong vài ngày.

**Đang ở Azure?** Container Apps chia traffic theo revision, App Service chia theo slot. Cả hai không tự chấm điểm, bạn phải tự viết phần đó. App Configuration có feature flag riêng, dùng qua thư viện `Microsoft.FeatureManagement`.

**Khi nào không cần:** công cụ nội bộ 30 người dùng thì canary không có gì để đo; rolling update cộng một smoke test là đủ. Chưa có metric nghiệp vụ thì làm metric trước, vì canary không biết hỏi gì cũng chỉ là rolling update chậm. Và đừng đặt cờ cho mọi thứ: mỗi cờ nhân đôi số trường hợp phải kiểm.

## 💥 Break & Fix

1. **Canary chỉ xem HTTP.** Trong `solution/k8s/analysis.yaml`, xoá metric `payments`, chạy `.\lab.ps1 deploy`, rồi:

   ```powershell
   .\lab.ps1 release decline
   ```

   <details><summary>Canary có cứu được không?</summary>

   Không. Nó hỏi "có lỗi 5xx không", nhận câu trả lời "0%", và đưa bản lỗi tới 100% khách, từng nấc một, rất cẩn thận. **Canary không thông minh hơn câu hỏi bạn đặt cho nó.** Cột `paid new` nằm ở 84% suốt lúc đó, nhưng không có ai được giao việc nhìn nó.

   Quay về bằng `.\lab.ps1 undo`: 3 giây, dù bản lỗi đã "thành công". Đó là nhờ `rollbackWindow` trong `checkout.yaml`; không có nó thì *quay về* cũng phải đi qua từng nấc canary. Rồi trả metric `payments` lại.
   </details>

2. **Phát hành lúc nửa đêm.** 40 khách mỗi giây, một bản hoàn toàn tốt:

   ```powershell
   .\lab.ps1 release good 40
   ```

   <details><summary>Vì sao bản tốt mà không đi tiếp?</summary>

   5% của 40 khách mỗi giây là 120 lượt mỗi phút. Nhìn cột `paid new`: nó nhảy giữa 87% và 100% chỉ do may rủi. Phép chấm không trả lời, Rollout chuyển sang `Paused`. Giờ là việc của người: `.\lab.ps1 continue -Rate 40` để đi tiếp (ở nấc 25% có 600 lượt mỗi phút, đủ để chấm), hoặc `.\lab.ps1 undo`.
   </details>

3. **Áp lại route giữa chừng.** Bỏ hai chỗ `weight` trong `route.yaml`. Chạy `.\lab.ps1 release good`, và khi nó đang ở nấc 5% thì ở cửa sổ khác:

   ```powershell
   kubectl apply -f k8s\route.yaml
   ```

   <details><summary>Bao nhiêu khách sang bản mới?</summary>

   **Một nửa.** Hai backend không ghi trọng số thì chia đều. Lạ hơn: Argo Rollouts vẫn báo `weight 5`, vì nó chỉ ghi trọng số khi *đổi nấc*, không canh giữa hai lần đó. Trong lần đo của tôi, 50% khách ở bản mới gần 40 giây, cho tới khi lên nấc 25%. Cột `to the new one` đếm request thật nên nó thấy; cột `state` thì không.

   Với `100` và `0` ghi sẵn trong file, cùng tai nạn đó chỉ đưa mọi khách về bản cũ: canary không còn khách để đo nên dừng ở `Paused`, không ai bị hại. Trong GitOps thì đây không phải tai nạn hiếm: bật `selfHeal` thì Argo CD thấy trọng số khác Git là "sửa lại". Hãy dặn nó `ignoreDifferences` cho `backendRefs`.
   </details>

4. **flagd chết.** Bật cờ cho mọi người, rồi tắt flagd:

   ```powershell
   .\lab.ps1 flag 100
   ```

   ```powershell
   kubectl scale deployment/flagd -n shop --replicas=0
   ```

   ```powershell
   .\lab.ps1 customer 7
   ```

   Rồi xoá một pod checkout, chờ pod mới lên, và hỏi khách số 7 lần nữa.

   <details><summary>Khách số 7 thấy gì?</summary>

   Lần đầu: 40/40 vẫn là bản mới. Mỗi pod giữ luật của cờ trong bộ nhớ, nên flagd chết không ảnh hưởng ai. Lần sau: 15 lần bản cũ, 25 lần bản mới. Pod mới chưa từng gặp flagd nên dùng giá trị mặc định trong code, và khách số 7 thấy hai kiểu tuỳ trúng pod nào. Bật flagd lại (`--replicas=1`) thì pod đó tự nối lại, không cần khởi động lại.

   Vì vậy: chạy hai bản flagd, và mặc định phải là hành vi an toàn. Với cờ kill switch của lúc sự cố, bạn không muốn câu trả lời phụ thuộc vào tuổi của pod.
   </details>

## 🔭 Quan sát

```powershell
.\lab.ps1 look
```

```text
Argo Rollouts: Degraded. RolloutAborted: ... Metric "payments" assessed Failed due to failed (2) > failureLimit (1)
  errors Successful (0, 0) | payments Failed (0.906, 0.914)
Weights: checkout-stable=100 checkout-canary=0
Flag new-card-check: 0% on. team-checkout has to remove it within 33 days.
```

`Degraded` không có nghĩa là khách đang khổ: mọi khách đã về bản cũ. Nó nghĩa là *thứ bạn đòi* và *thứ đang chạy* khác nhau, và cần một người sửa bản khai báo.

Trang <http://127.0.0.1:5402/rollouts/shop> của Argo Rollouts cho thấy từng bước và có nút **Promote**, **Abort**. Nó **không có đăng nhập**: trong cluster thật thì đừng mở ra ngoài.

Trong Prometheus (<http://127.0.0.1:5401>), câu hỏi đáng nhớ nhất của lab:

```text
sum by (release) (rate(checkout_payments_total{outcome="paid"}[1m])) / sum by (release) (rate(checkout_payments_total[1m]))
```

Thay `release` bằng `card_check` thì bạn so được hai phía của **cờ**, không phải hai bản phát hành. Alert nên có:

1. Rollout `Degraded` hoặc `Paused` quá 15 phút: có người cần quyết định, và họ có thể không biết.
2. Tỉ lệ thanh toán giảm so với cùng giờ tuần trước. Canary chỉ canh vài phút đầu; cờ thì không ai canh giùm.
3. Cờ quá ngày `remove_by`.

## ✅ Kiểm chứng

```powershell
dotnet run --project tests/ShopFlow.Lab30.Tests
```

`solution/` **14/14** xanh trong khoảng 11 giây, cần Docker. `start/` đỏ 8, xanh 6. Đáng đọc nhất là `AnalysisTests`: nó lấy câu hỏi trong `k8s/analysis.yaml`, đưa cho một Prometheus thật cùng số liệu của sáu kiểu phát hành, rồi kiểm xem kết luận có đúng không. Phép chấm cũng là code, và gõ sai một nhãn là nó im lặng.

Lab xong khi `.\lab.ps1 release good` tới 100% mà không mất khách nào, còn `.\lab.ps1 release decline` tự dừng ở 5%.

## 🎤 Góc phỏng vấn

<details><summary>1. Deploy và release khác nhau thế nào?</summary>

Deploy là đưa code tới máy chủ, release là đưa hành vi tới khách. Tách ra thì deploy trở nên nhàm chán: code mới nằm đó, chưa ai dùng, còn product bật khi sẵn sàng và tắt trong một giây. Có hai cách tách: trọng số ở gateway (theo request, cho cả image) và cờ (theo khách, cho một tính năng).
</details>

<details><summary>2. Canary của bạn xanh mà doanh thu giảm. Vì sao, và sửa thế nào?</summary>

Vì nó chỉ hỏi về HTTP. Từ chối nhầm một thẻ vẫn là `200`. Tôi thêm metric nghiệp vụ, ở đây là tỉ lệ thanh toán thành công, và so bản mới với bản cũ trong cùng một phút. Trong lab, cùng một bản lỗi: canary xem HTTP cho nó tới 100%, canary có metric nghiệp vụ dừng nó ở 5%.
</details>

<details><summary>3. Đêm chỉ có vài khách. Canary còn ý nghĩa không?</summary>

Không đủ mẫu thì không kết luận được, và nguy hiểm nhất là coi "không thấy gì" là "tốt". Tôi bắt phép chấm trả lời "chưa biết" khi có ít hơn một số lượt nhất định; canary dừng lại chờ. Cách khác: tăng trọng số, chờ lâu hơn, dùng traffic giả lập, hoặc phát hành lúc đông khách vừa phải và có người trực.
</details>

<details><summary>4. Canary hay blue/green?</summary>

Blue/green khi hai bản không chạy chung được, khi là worker đọc hàng đợi, hoặc khi chưa có metric tốt: thử trên bản mới trước, rồi chuyển hết một lần. Canary khi lỗi chỉ lộ ra với khách thật và tôi có đủ khách để đo. Cái giá của canary là hai bản cùng sống, nên schema và message phải tương thích hai chiều.
</details>

<details><summary>5. Canary cho consumer Kafka làm thế nào?</summary>

Không có gateway nào đứng trước consumer, nên không chia theo phần trăm request được. Ba cách:

- **Theo pod:** consumer mới vào cùng group, chia phần theo số partition. 12 partition và 1 trên 12 pod là bản mới thì khoảng 8% message. Thô, và mỗi bước là một lần rebalance.
- **Theo cờ:** mọi pod chạy code mới, cờ quyết định cho từng message theo key. Tôi chọn cách này, vì chia mịn được, tắt được ngay, và cùng một khách luôn đi một nhánh.
- **Chạy bóng (shadow):** một group thứ hai đọc cùng topic, tính mà **không ghi**, rồi so kết quả. Hợp với logic tính toán; tuyệt đối không gửi email hay trừ tiền ở nhánh này.

Cả ba đều cần consumer idempotent, và metric theo `release`, giống như API.
</details>

<details><summary>6. Database có đổi schema thì canary sao được?</summary>

Theo expand/contract: thêm cột trước, bản nào cũng chạy được; phát hành code mới bằng canary; chờ tới khi không còn đường lui về bản cũ nữa mới xoá cột cũ. Nếu quay về mà cần chạy migration ngược thì đó không phải là quay về nhanh.
</details>

<details><summary>7. Dùng feature flag thì trả giá gì?</summary>

Hai nhánh code, hai lần kiểm thử, và một hệ thống phải sống. Tôi giữ ba luật: cờ nào cũng có chủ và ngày gỡ; tắt nghĩa là hành vi cũ, và đó cũng là giá trị mặc định trong code; đổi cờ cũng phải được review và ghi lại, vì nó đổi hành vi ở production y như một lần phát hành.
</details>

**STAR mẫu:** *S* — một bản phát hành từ chối nhầm 8% số thẻ mà vẫn trả `200`, dashboard xanh, 40 phút sau Finance mới phát hiện. *T* — bản lỗi phải tự dừng trước khi tới đông khách, và tính năng phải tắt được ngay. *A* — thêm metric tỉ lệ thanh toán, đổi rolling update thành canary 5 → 25 → 100% tự chấm bằng cách so bản mới với bản cũ trong cùng một phút, bắt nó nói "chưa biết" khi ít khách, và đặt tính năng rủi ro sau một cờ theo khách hàng. *R* — cùng bản lỗi đó dừng ở 5% sau 80 giây, 62 lượt thanh toán bị từ chối oan thay vì hàng chục nghìn; tắt cờ mất 0,3 giây. (Đây là số của lab, trên laptop. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [Argo Rollouts: Concepts](https://argo-rollouts.readthedocs.io/en/stable/concepts/) — bảng so sánh blue/green và canary.
- ⭐ [Argo Rollouts: Analysis & Progressive Delivery](https://argo-rollouts.readthedocs.io/en/stable/features/analysis/) — đọc kỹ phần Inconclusive, `failureLimit` và Dry-Run.
- ⭐ [Feature Toggles](https://martinfowler.com/articles/feature-toggles.html) (Pete Hodgson) — bốn loại cờ, và vì sao đừng quản lý chúng giống nhau.
- Argo Rollouts: [Canary](https://argo-rollouts.readthedocs.io/en/stable/features/canary/), [BlueGreen](https://argo-rollouts.readthedocs.io/en/stable/features/bluegreen/), [Best Practices](https://argo-rollouts.readthedocs.io/en/stable/best-practices/), [FAQ](https://argo-rollouts.readthedocs.io/en/stable/FAQ/), [Rollback Windows](https://argo-rollouts.readthedocs.io/en/stable/features/rollback/).
- [Plugin Gateway API cho Argo Rollouts](https://rollouts-plugin-trafficrouter-gatewayapi.readthedocs.io/en/latest/).
- [OpenFeature: Introduction](https://openfeature.dev/docs/reference/intro) và [.NET SDK](https://openfeature.dev/docs/reference/sdks/server/dotnet).
- flagd: [Flag definitions](https://flagd.dev/reference/flag-definitions/) và [Fractional](https://flagd.dev/reference/custom-operations/fractional-operation/).

## 🧯 Lỗi thường gặp

| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| Pod flagd chết ngay, log có `invalid port value for 'port': "tcp://10.96…"` | Service tên `flagd` làm Kubernetes đưa biến `FLAGD_PORT` vào mọi pod, trùng với cấu hình của chính flagd | `enableServiceLinks: false` |
| Phép chấm báo `Error` hoặc giá trị rỗng | Prometheus không có nhãn `pod_hash` | `promote_resource_attributes`; dán câu hỏi vào Prometheus trước khi tin nó |
| `The last release is not finished (Degraded)` | Canary trước đã bị trả về, nhưng bản khai báo vẫn đòi bản lỗi | `.\lab.ps1 undo` (trong GitOps: `git revert`) |
| Đang canary mà trọng số tự về 50/50 hoặc 0 | Có người `kubectl apply` HTTPRoute, hoặc Argo CD "sửa lại" | Ghi trọng số 100/0 trong file; Argo CD: `ignoreDifferences` cho `backendRefs` |
| Mọi khách nhận giá trị mặc định | flagd chết từ trước khi pod khởi động, hoặc gõ sai tên cờ | `kubectl logs -n shop deployment/flagd` |
| `The cluster of another lab is running` | Hai cluster kind cùng lúc làm hết inotify | `docker stop` cluster kia |

## 🧠 Quiz

[QUIZ.md](QUIZ.md) — 30 câu, đạt ≥ 25.

**Dọn dẹp:** `.\lab.ps1 down` chỉ xoá cluster `sf30`.
