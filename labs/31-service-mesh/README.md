# Lab 31 — Service mesh: "Audit đọc được số thẻ trên mạng nội bộ"

> Module 6 – Vận hành nâng cao · 🔹 mở rộng · ~3 giờ · Yêu cầu: xong Lab 16 và Lab 25, Docker, `kubectl`, `helm` · Jira: [`TECH-245`](https://henryit.atlassian.net/browse/TECH-245)

## 🎫 Ticket

**SF-4311** · Người yêu cầu: **Hương (Security)** · Ưu tiên: **High**

> **Hương (Security):** đội audit cắm máy vào mạng nội bộ nửa tiếng và đọc được số thẻ của khách. Họ cho hai tuần để mã hoá mọi kết nối giữa các service, kể cả tới database.
> **Tuấn (Tech Lead):** tám service, mỗi cái tự lo chứng chỉ thì hai tháng cũng chưa xong. Đội Data còn viết Python.
> **Minh (Payment):** còn một chuyện. Hôm qua có một đơn bị hoàn tiền mà không ai bấm. Script của đội Data chép nhầm một dòng, gọi thẳng vào `/refunds`, và Payment trả lời bình thường.
> **Khoa (SRE):** mình cài Istio vào cluster rồi, nhưng chưa dám bật.

**Nhiệm vụ:** mã hoá mọi kết nối và chỉ cho đúng người gọi đúng việc, **không sửa một dòng code nghiệp vụ**.

## 🔍 Vì sao vấn đề này xảy ra

"Mạng nội bộ nên an toàn" là giả định của thời mọi thứ nằm trong một máy. Khi tách service, mỗi lời gọi hàm thành một gói tin đi qua mạng, và ai đứng trên mạng đó cũng đọc được.

Lab 16 đã cho mỗi service một token. Token trả lời "ai đang hỏi", nhưng **không che nội dung**, và cũng không có ở những kết nối không phải HTTP: PostgreSQL, Kafka, Redis.

| Câu hỏi | Ai trả lời |
|---|---|
| Có ai đọc trộm được không? | TLS |
| Đầu bên kia có đúng là Payment không? | TLS, chứng chỉ của server |
| Ai đang gọi tôi? | **mTLS**: client cũng có chứng chỉ |
| Người đó được làm việc này không? | Luật phân quyền |
| *Khách hàng* này được xem đơn hàng này không? | Code của bạn (Lab 16, 17). Mesh không biết |

## 🛠️ Giải quyết

**Service mesh** đưa bốn dòng đầu ra khỏi code: một proxy đứng giữa các service và nói TLS thay cho chúng. Istio có hai kiểu:

```mermaid
flowchart LR
  subgraph Máy
    O[Ordering] --> Z["ztunnel<br/>(một cái mỗi máy)<br/>mã hoá + danh tính"]
    Z -->|mTLS| W["waypoint<br/>(chỉ cho Payment)<br/>đọc HTTP"]
    W -->|mTLS| P[Payment]
    P -->|mTLS| D[(PostgreSQL)]
  end
  I[istiod] -.->|chứng chỉ, luật| Z & W
```

| | Sidecar | **Ambient** (lab này) |
|---|---|---|
| Proxy nằm ở đâu | Một Envoy trong **mỗi pod** | Một `ztunnel` **mỗi máy**, cộng `waypoint` cho service nào cần đọc HTTP |
| Để vào mesh | Khởi động lại mọi pod | Gắn một nhãn |
| Pod bị chiếm thì lộ chìa khoá mesh? | Có, chìa khoá nằm trong pod | Không |
| Proxy chết thì ai khổ | Một pod | Mọi pod trên máy đó |

Lab chạy trong cluster `sf31`. Vào `start/`:

```powershell
.\lab.ps1 up
```

Làm đội audit: ba khách trả tiền, còn bạn nghe trên mạng.

```powershell
.\lab.ps1 sniff
```

```text
Readable for everybody on this network:
  3 x  {"customer":"lan@example.com","card":"4111111111111111","amount":250}
  6 x  INSERT INTO charges (order_id, customer, last_digits, amount) VALUES (
```

Rồi hỏi: ai gọi được ai?

```powershell
.\lab.ps1 who
```

Sáu dòng `WRONG`, trong đó có đội Data hoàn tiền được. Sửa xong mỗi phần thì `.\lab.ps1 apply`.

| TODO | File | Việc |
|---|---|---|
| 1 | `k8s/mesh.yaml` | Cả namespace vào mesh. Chạy `sniff` lại |
| 2 | `k8s/mesh.yaml` | Từ chối người nói không mã hoá |
| 3 | `k8s/access.yaml` | Không ai được gọi ai, rồi tới danh sách |
| 4 | `k8s/access.yaml`, `k8s/apps.yaml` | Reports chỉ được *đọc* tổng tiền: cần một waypoint |
| 5 | `k8s/apps.yaml` | PostgreSQL tự phát hiện kết nối đã chết |

### Bước 1: một cái nhãn

```yaml
metadata:
  name: shop
  labels: { istio.io/dataplane-mode: ambient }
```

Không pod nào khởi động lại, và `Services__Payment` vẫn là `http://payment`. ztunnel chặn kết nối ngay trong mạng của pod, bọc nó trong một đường hầm mTLS ở cổng 15008, và mở ra ở đầu bên kia. Nó chuyển được mọi kết nối TCP, nên PostgreSQL cũng được mã hoá.

Hai pod **trên cùng một máy** cũng nói chuyện qua đường hầm đó.

### Bước 2: nhãn là lời mời, chưa phải luật

Chạy `who` lúc này: `stranger`, một pod **ngoài** mesh, vẫn hỏi được Payment không cần mã hoá. Mặc định của Istio là `PERMISSIVE`: mã hoá khi cả hai bên làm được, còn lại thì vẫn nhận. Tốt để dọn vào từ từ, không đạt với audit:

```yaml
kind: PeerAuthentication
metadata: { name: default, namespace: istio-system }   # namespace gốc: áp cho cả mesh
spec: { mtls: { mode: STRICT } }
```

Khách ở ngoài đi vào bằng gateway. Gateway của lab cũng do Istio chạy nên có danh tính; một Ingress ngoài mesh sẽ bị chặn ngay lúc bật `STRICT`.

### Bước 3: không ai, rồi tới danh sách

mTLS trả lời "ai", chưa trả lời "được không". Ai có chứng chỉ hợp lệ vẫn gọi được tất cả.

```yaml
kind: AuthorizationPolicy
metadata: { name: nobody, namespace: shop }
spec: {}                                   # ALLOW mà không có luật nào = không cho ai
```

Danh tính là **service account** của pod, nên mỗi service phải có một cái riêng. Dùng chung `default` thì mọi service là một người.

### Bước 4: waypoint, chỉ cho service cần nó

ztunnel biết ai nối với ai, nhưng **không đọc HTTP**. "Reports được `GET /charges/summary`, không được `POST /refunds`" cần một Envoy đứng trước Payment:

```yaml
targetRefs: [{ kind: Service, name: payment, group: "" }]     # waypoint thi hành
rules:
  - from: [{ source: { principals: [cluster.local/ns/shop/sa/reports] } }]
    to: [{ operation: { methods: [GET], paths: [/charges/summary] } }]
```

Còn một cửa sau: waypoint đứng trước *service* Payment, ai gọi thẳng **địa chỉ IP của pod** thì không đi qua nó. Khoá bằng một luật ở pod: chỉ nhận người gọi là waypoint. Sau khi có waypoint, ztunnel trước Payment cũng chỉ nhìn thấy waypoint, không thấy Ordering nữa.

### Bước 5: kết nối ma trong database

Không có trong tài liệu, tôi gặp lúc đo. Bật mesh khi pod đang chạy thì các kết nối đang mở **đứt mà không ai báo cho PostgreSQL**. Nó giữ chúng tới hai giờ:

| | Kết nối PostgreSQL đang giữ |
|---|---|
| Trước khi bật, hai pod, mỗi pod tối đa 20 | 40 |
| Bật mesh, pod không khởi động lại | **80** |
| Khởi động lại pod | Pod đã chết, 40 kết nối của nó vẫn còn |

Bật tắt vài lần là chạm trần 100: `sorry, too many clients already`, và không ai đăng nhập được, kể cả người trực. Sửa ở phía database: hỏi thăm người im lặng quá 30 giây.

```yaml
args: [-c, tcp_keepalives_idle=30, -c, tcp_keepalives_interval=5, -c, tcp_keepalives_count=3]
```

Sau đó số kết nối ma về 0 trong vòng 20 giây.

### 📏 Số đo

Đo ngày 2027-01-01 trên laptop, cluster một node, 200 đơn mỗi giây, mỗi vòng 12 giây sau khi làm nóng. Hai vòng xen kẽ; ô ghi cả hai.

| | Ordering gọi Payment, p50 | p95 | Cả đơn hàng, p50 | p95 | CPU của mesh |
|---|---|---|---|---|---|
| Không mesh | 2,68 / 2,70 ms | 3,42 / 3,45 | 3,50 / 3,56 ms | 4,54 / 4,62 | – |
| ztunnel | 3,14 / 3,08 ms | 3,91 / 3,88 | 4,18 / 4,07 ms | 5,18 / 5,33 | 0,16 nhân |
| ztunnel và waypoint | 3,62 / 3,70 ms | 4,70 / 4,73 | 4,63 / 4,75 ms | 6,14 / 6,30 | 0,18 + 0,09 nhân |

- **Thêm khoảng nửa mili giây cho mã hoá, và nửa mili giây nữa cho waypoint.** Khách không nhận ra. Một chuỗi mười lời gọi nối tiếp thì có.
- CPU không nhỏ: hai service cộng lại dùng khoảng 0,5 nhân, mesh thêm 0,27. Service càng ít việc thì mesh càng nặng so với nó.
- RAM: istiod 60 MB, istio-cni 35 MB và ztunnel 17 MB mỗi máy, waypoint 32 MB, gateway 50 MB.

Chuyện gì xảy ra với khách đang mua, cũng ở 200 đơn mỗi giây:

| Lúc đó | Đơn hỏng |
|---|---|
| Gắn nhãn `ambient` | 102 / 4.001 (một lần đo khác: 6 / 6.001) |
| Bật `STRICT`, luật và waypoint | 0 / 3.201 (lần khác: 0 / 5.001) |
| Xoá pod ztunnel, Kubernetes cho nó thời gian bàn giao | 0 / 5.001 |
| `kill -9` ztunnel | 245 / 4.001, **mọi pod trên máy cùng lúc** |

Vậy "không cần khởi động lại" không có nghĩa là "không ai thấy gì": hãy vào mesh lúc vắng khách. Tôi cũng gặp **một lần** cả 1.517 đơn hỏng ngay sau khi *rút ra* khỏi mesh; những lần rút ra sau đó không lặp lại, và tôi chưa rõ vì sao.

Tự đo trên máy bạn, khoảng hai phút:

```powershell
.\lab.ps1 measure
```

## ⚖️ So sánh phương án

| | Không làm gì | TLS trong từng app | Mã hoá ở tầng mạng (WireGuard của Cilium, Calico) | Mesh, chỉ ztunnel | Mesh có waypoint |
|---|---|---|---|---|---|
| Chống nghe trộm | Không | Có | Có, giữa các máy | Có | Có |
| Biết **service** nào đang gọi | Không | Nếu làm mTLS | Không, chỉ biết máy | **Có** | **Có** |
| Luật theo method, path | Trong code | Trong code | Không | Không | **Có** |
| Sửa code | Không | Mọi service, mọi ngôn ngữ | Không | Không | Không |
| Đổi chứng chỉ | – | Bạn tự lo | Tự động | Tự động, mỗi ngày | Tự động |
| Thứ phải vận hành thêm | – | Chứng chỉ | Có sẵn trong CNI | istiod, CNI, ztunnel; nâng cấp vài tháng một lần | Thêm một Envoy trên đường đi của tiền |

**Mesh hay thư viện (Polly)?** Chia theo ai *biết* điều gì:

- Mesh: mã hoá, danh tính, ai được gọi ai. Giống nhau ở mọi service.
- Code: retry, timeout, phải làm gì khi Payment chết. Chỉ Ordering biết lời gọi này lặp lại được.

**Đang ở Azure?** AKS có add-on Istio do Microsoft nâng cấp giúp, nhưng khi tôi kiểm tra (01/01/2027) nó **chưa hỗ trợ ambient**, chỉ có sidecar. Container Apps có sẵn mTLS giữa các app trong một environment.

**Khi nào không cần:** dưới khoảng mười service, một ngôn ngữ, một đội thì mesh là thêm một hệ thống phải nâng cấp cho thứ mà TLS ở database và một CNI có mã hoá đã lo được. Mesh bắt đầu đáng giá khi có **ít nhất hai** trong ba điều: nhiều service hoặc nhiều ngôn ngữ, yêu cầu mTLS có danh tính từ bên ngoài, và có người trực cluster.

## 💥 Break & Fix

Làm trong `solution/` (hoặc `start/` khi đã xong). Cho `kubectl` nói chuyện với cluster của lab:

```powershell
$env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)
```

Sau mỗi bài, `.\lab.ps1 apply` dọn những gì không có trong file.

1. **Retry hai tầng.** "Mesh retry giùm mọi người, khỏi viết code." Ngân hàng chết, một khách trả tiền:

   ```powershell
   .\lab.ps1 order down
   ```

   ```powershell
   kubectl apply -f k8s\experiments\retry-in-the-mesh.yaml
   ```

   ```powershell
   .\lab.ps1 order down
   ```

   <details><summary>Payment bị gọi mấy lần?</summary>

   **3 lần, rồi 9 lần.** Ordering thử 3 lần, mỗi lần mesh nhân 3. Đúng bài của Lab 07, chỉ khác là tầng thứ hai nằm trong một file YAML của đội khác, đọc code Ordering không thấy gì.

   Khách còn phải chờ lâu hơn (khoảng 390 ms thay vì 230 ms) để nhận cùng một câu "không được". Retry chỉ ở **một** nơi, và nơi đó phải biết lời gọi có lặp lại được không. `.\lab.ps1 apply` dọn thí nghiệm này.
   </details>

2. **"Cấm `/refunds`."** Ai cũng đọc là một luật đúng. Chạy `.\lab.ps1 apply` rồi:

   ```powershell
   kubectl apply -f k8s\experiments\deny-refunds.yaml
   ```

   ```powershell
   .\lab.ps1 who
   ```

   <details><summary>Chuyện gì xảy ra với khách đang mua?</summary>

   **Không ai trả tiền được nữa.** Luật dùng `selector`, nên ztunnel thi hành. Nó không đọc được `paths`, nên "cấm `/refunds`" thành "cấm". `kubectl apply` có in một dòng `Warning`, và file vẫn được nhận.

   Trang [Layer 4 policy](https://istio.io/latest/docs/ambient/usage/l4-policy/) của Istio ghi ngược lại: luật DENY chỉ có điều kiện HTTP bị *bỏ qua*, ai cũng qua được. Bản 1.32.2 tôi đo thì chặn hết. Cả hai đều không phải điều bạn viết. Bài học: luật HTTP phải có `targetRefs`, viết danh sách **cho phép** thay vì danh sách cấm, và **thử luật bằng một lời gọi thật** thay vì tin file (hay tài liệu).
   </details>

3. **Kẻ mạo danh.** Một pod lạ, image Python, không có gì của Ordering:

   ```powershell
   kubectl apply -f k8s\experiments\impostor.yaml
   ```

   ```powershell
   kubectl exec -n shop impostor -- python /lab/ask.py PUT http://payment/charges/3f2504e0-4f89-41d3-9a0c-0305e82c3301
   ```

   <details><summary>Payment có nhận ra không?</summary>

   Không. Câu trả lời là `400` (ta không gửi thẻ nào), không phải `403` như khi Reports thử: nó đã qua cửa. Gửi kèm một thẻ thì Payment trừ tiền thật. Pod này ghi `serviceAccountName: ordering`, và với mesh thì nó **là** Ordering.

   Vậy ai tạo được pod trong namespace `shop` thì mượn được danh tính của mọi service trong đó. Chặn ở chỗ khác: RBAC (chỉ GitOps được tạo pod, Lab 26) và chỉ nhận image đã ký (Lab 27). Service nhạy cảm như Payment thì nên có namespace riêng. Xoá pod: `kubectl delete pod impostor -n shop`.
   </details>

4. **Phát hành lúc istiod chết.**

   ```powershell
   kubectl scale deployment/istiod -n istio-system --replicas=0
   ```

   ```powershell
   .\lab.ps1 load 10
   ```

   ```powershell
   kubectl rollout restart deployment/ordering -n shop
   ```

   Chờ nửa phút rồi:

   ```powershell
   .\lab.ps1 order
   ```

   <details><summary>Khách có thấy gì không?</summary>

   Lúc chỉ tắt istiod: không. Ztunnel vẫn giữ chứng chỉ và luật.

   Lúc phát hành: **cửa hàng sập hẳn**, trong khi `kubectl get pods` toàn `Running`, `Ready`. Khách chờ hơn 10 giây rồi nhận `503`.

   Pod mới không được istiod cấp danh tính nên không nói chuyện được với ai. Nhưng health check của Kubernetes **đi vòng qua mesh**, nên pod vẫn báo `Ready`, và rolling update yên tâm tắt dần pod cũ. Một sự cố không ai thấy, cộng một lần phát hành bình thường, thành mất toàn bộ.

   Bật lại thì vài chục giây sau bán được, không cần làm gì thêm:

   ```powershell
   kubectl scale deployment/istiod -n istio-system --replicas=1
   ```

   Rút ra: istiod chạy từ hai bản trở lên, có alert riêng, và đừng phát hành khi nó chết. Canary chấm điểm bằng metric thật (Lab 30) cũng chặn được lỗi này, vì nó không tin `Ready`.
   </details>

5. **Payment chậm, mà không đụng vào Payment.** Bật lại istiod, rồi cho mesh làm chậm một nửa lời gọi thêm 3 giây:

   ```powershell
   kubectl apply -f k8s\experiments\slow-payment.yaml
   ```

   Gọi `.\lab.ps1 order` vài lần.

   <details><summary>Bạn sẽ thấy</summary>

   Khách chờ khoảng 0,1 giây, 1,2 giây hoặc 2,2 giây, rồi vẫn trả được tiền. Ordering bỏ cuộc sau 1 giây và thử lại, mỗi lần có một nửa cơ hội gặp lời gọi nhanh. Khoảng 1 trên 8 khách xui cả ba lần.

   Đây là *fault injection*: thử timeout và retry của bạn mà không phải sửa Payment. `VirtualService` với ambient còn là tính năng **Alpha**, nên dùng ở môi trường thử. Lab 32 làm việc này bài bản hơn.
   </details>

## 🔭 Quan sát

```powershell
.\lab.ps1 look
```

```text
ns/shop/sa/ordering -> ns/shop/sa/payment-waypoint
ns/shop/sa/payment-waypoint -> ns/shop/sa/payment
ns/shop/sa/payment -> ns/shop/sa/postgres
ns/shop/sa/reports -> ns/shop/sa/postgres   REFUSED
(nobody: plain text) ->    REFUSED
```

Log của ztunnel là bản đồ thật của hệ thống: ai nối với ai, bằng danh tính nào, ai bị từ chối. Cách dọn một hệ thống đang chạy vào mesh mà không gãy:

1. Gắn nhãn, chưa `STRICT`, chưa có luật. Chờ vài ngày.
2. Đọc log: dòng nào là `plain text` thì đó là người bạn quên (một cron job, một máy cũ).
3. Viết luật từ danh sách *có thật*, rồi mới bật `STRICT`.

Alert nên có: số kết nối bị từ chối tăng sau một lần phát hành; istiod không còn pod nào chạy; số pod ztunnel `Ready` ít hơn số máy.

## ✅ Kiểm chứng

```powershell
dotnet run --project tests/ShopFlow.Lab31.Tests
```

`solution/`: **26/26 xanh**. `start/`: 16 đỏ, 10 xanh. Test không cần cluster: nó đọc các file YAML rồi tự trả lời "người này gọi việc kia thì được không", nên chạy được ở mỗi pull request. Cái nó không biết là Istio có hiểu file giống mình không; đó là việc của `who`.

Lab xong khi `sniff` in `nothing` và `who` không còn dòng `WRONG` nào.

## 🎤 Góc phỏng vấn

<details><summary>1. Service mesh giải quyết việc gì? Bao nhiêu service thì đáng dùng?</summary>

Nó đưa những việc *giống nhau ở mọi service* ra khỏi code: mã hoá, danh tính, ai được gọi ai, số liệu về lời gọi. Tôi không trả lời bằng một con số, mà bằng ba câu hỏi: có nhiều ngôn ngữ hoặc nhiều đội không, có ai bắt buộc mTLS không, và có người vận hành nó không. Dưới mười service cùng một ngôn ngữ thì thường là chưa.
</details>

<details><summary>2. Sidecar và ambient khác nhau thế nào?</summary>

Sidecar là một Envoy trong mỗi pod: cách ly tốt, đủ tính năng, nhưng tốn RAM theo số pod, và nâng cấp mesh là khởi động lại mọi pod. Ambient tách làm hai: ztunnel mỗi máy một cái, lo mã hoá và danh tính; waypoint chỉ đặt ở service cần đọc HTTP. Nhẹ hơn, bật tắt không cần khởi động lại. Đổi lại, một ztunnel chết thì mọi pod trên máy đó mất mạng, và vài tính năng như nhiều cluster thì sidecar mới có đủ.
</details>

<details><summary>3. Có mTLS rồi, còn cần JWT không?</summary>

Cần. mTLS nói *service nào* đang gọi. JWT nói *người dùng nào* đứng sau lời gọi đó. "Ordering được gọi Payment" là việc của mesh; "khách Lan chỉ xem được đơn của Lan" là việc của code. Bỏ JWT vì đã có mesh thì ai chiếm được BFF sẽ xem được đơn của tất cả mọi người.
</details>

<details><summary>4. Retry nên để ở mesh hay trong code?</summary>

Trong code, với những lời gọi thay đổi dữ liệu, vì chỉ code biết lời gọi có id và lặp lại được. Mesh hợp với lỗi *chưa tới nơi* (không nối được). Quan trọng hơn là chỉ một nơi: trong lab, 3 lần của Ordering nhân 3 của mesh thành 9 lời gọi vào một Payment đang hấp hối.
</details>

<details><summary>5. Bật STRICT trên hệ thống đang chạy thế nào cho khỏi gãy?</summary>

Vào mesh ở chế độ nhận cả hai, đọc log để tìm người còn nói không mã hoá, kéo họ vào hoặc cho họ một đường riêng, rồi mới `STRICT`, từng namespace một. Hai thứ hay quên: gateway phải ở trong mesh, và kết nối database cũ bị đứt mà server không biết, nên bật keepalive trước.
</details>

<details><summary>6. istiod chết thì sao?</summary>

Đường dữ liệu vẫn chạy: proxy giữ chứng chỉ và luật trong bộ nhớ. Nhưng mọi thứ *mới* đều đứng: pod mới báo `Ready` mà không có mạng, luật mới không tới nơi, và chứng chỉ không được gia hạn (mặc định sống một ngày). Nên istiod cần từ hai bản trở lên, và đừng phát hành khi nó đang đỏ.
</details>

<details><summary>7. Mesh có thay được NetworkPolicy không?</summary>

Không, hai lớp bổ sung nhau. NetworkPolicy do kernel thi hành theo IP và cổng, vẫn đứng đó khi mesh bị cấu hình sai. AuthorizationPolicy biết danh tính và HTTP. Khi dùng cả hai phải mở cổng 15008, nếu không thì chính NetworkPolicy chặn đường hầm.
</details>

**STAR mẫu:** *S* — audit nghe được số thẻ trên mạng nội bộ, và một script của đội khác hoàn tiền nhầm được. *T* — hai tuần, tám service, hai ngôn ngữ, không sửa code nghiệp vụ. *A* — đưa hệ thống vào Istio ambient theo ba bước: nhãn, đọc log, rồi STRICT; viết luật "không ai" trước danh sách cho phép; chỉ đặt waypoint ở Payment; giữ retry trong code; có test so luật với service account thật. *R* — không còn gói tin nào đọc được, sáu lời gọi sai đều bị từ chối, giá phải trả là khoảng 1 mili giây mỗi lời gọi. (Đây là số của lab, trên laptop. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [Istio: Sidecar or ambient?](https://istio.io/latest/docs/overview/dataplane-modes/) — bảng so sánh, và ranh giới giữa tầng 4 và tầng 7.
- ⭐ [Istio: Configure waypoint proxies](https://istio.io/latest/docs/ambient/usage/waypoint/) — đọc kỹ "Require traffic to traverse the waypoint".
- ⭐ [Istio: Security Best Practices](https://istio.io/latest/docs/ops/best-practices/security/) — mẫu "từ chối mặc định" và chuyện chuẩn hoá đường dẫn.
- [Istio: Layer 4 security policy](https://istio.io/latest/docs/ambient/usage/l4-policy/), [Layer 7 features](https://istio.io/latest/docs/ambient/usage/l7-features/), [HBONE](https://istio.io/latest/docs/ambient/architecture/hbone/), [Traffic management](https://istio.io/latest/docs/concepts/traffic-management/).
- [Istio: Ambient và NetworkPolicy](https://istio.io/latest/docs/ambient/usage/networkpolicy/) — cổng 15008 và health check.
- [Istio: Performance and Scalability](https://istio.io/latest/docs/ops/deployment/performance-and-scalability/) — số đo trên máy thật, so với số của bạn.
- [What is a Service Mesh?](https://buoyant.io/service-mesh-manifesto) (Buoyant, hãng làm Linkerd) — vui, thẳng, và có thiên vị; đọc phần "ai cần quan tâm".
- [SPIFFE Concepts](https://spiffe.io/docs/latest/spiffe-about/spiffe-concepts/) — danh tính của một workload là gì.
- [Istio add-on cho AKS](https://learn.microsoft.com/en-us/azure/aks/istio-about) — đọc phần Limitations trước khi chọn.

## 🧯 Lỗi thường gặp

| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `Too many open files (os error 24)`, `ztunnel` hoặc `istio-cni-node` khởi động lại liên tục | Máy Docker hết inotify (128 cái cho tất cả) | Tắt cluster của lab khác: `docker stop sf30-control-plane` … |
| Sau `STRICT`, khách ở ngoài không vào được | Gateway ở ngoài mesh | Dùng gateway có danh tính, hoặc cho namespace của nó vào mesh |
| Mọi lời gọi bị từ chối sau khi thêm waypoint | Luật cũ ở pod còn ghi tên Ordering, nhưng người gọi giờ là waypoint | Luật về người gọi chuyển lên waypoint (`targetRefs`) |
| Ordering không gọi được Payment, hoặc luật HTTP không có tác dụng | Gõ sai tên trong `istio.io/use-waypoint`: lời gọi đi thẳng tới pod. Pod chỉ nhận waypoint thì từ chối; không có luật đó thì ai cũng qua, và không có gì báo lỗi | `kubectl get svc payment -n shop -o jsonpath="{.status.conditions}"` |
| Chỉ một service bị khoá ngoài cửa | Gõ sai tên service account trong luật. Istio không kiểm | Test `Every_name_in_the_rules_exists` |
| `sorry, too many clients already` sau khi bật mesh | Kết nối ma (bước 5) | `tcp_keepalives_idle` ở PostgreSQL |
| `measure` in `Forget this line` | Laptop tự giảm tốc vì nóng | Chờ máy nguội rồi đo lại |

## 🧠 Quiz

[QUIZ.md](QUIZ.md) — 30 câu, đạt ≥ 25.

**Dọn dẹp:** `.\lab.ps1 down` chỉ xoá cluster `sf31`.
