# Lab 29 — Autoscale: "CPU 20% nhưng 400.000 message đang chờ"

> Module 5 – Kubernetes · ⭐ bắt buộc · ~2,5 giờ · Yêu cầu: xong Lab 09 và Lab 25, Docker, `kubectl`, `helm` · Ôn lại: Rabbit Lab 16 · Jira: [`TECH-243`](https://henryit.atlassian.net/browse/TECH-243)

## 🎫 Ticket

**SF-4291** · Người yêu cầu: **Khoa (SRE)** · Ưu tiên: **High**

> **Hà (dev):** khách hỏi vì sao đặt hàng hôm qua mà chưa có mã vận đơn. Trong Kafka có 400.000 đơn đang chờ in nhãn.
> **Khoa:** tôi có đặt autoscale rồi, tối đa 50 pod. Nhưng CPU mới 20% nên nó để nguyên một pod. Dashboard xanh hết.
> **Lan (Finance):** còn ban đêm thì ngược lại: không có đơn nào mà vẫn trả tiền cho pod ngồi chơi.
> **Hà:** thì cứ cho 50 pod chạy luôn.
> **Tuấn (Tech Lead):** khoan. Cả 50 pod đó đều nói chuyện với một database.

**Nhiệm vụ:** số pod đi theo *việc đang chờ*, về 0 khi không có việc, và không bao giờ nhiều hơn mức database chịu được.

## 🔍 Vì sao vấn đề này xảy ra

**CPU đo sự bận rộn, không đo việc còn tồn.** Với mỗi đơn, Shipping chờ hãng vận chuyển 20 ms rồi ghi một dòng vào database. Chờ thì không tốn CPU:

```mermaid
flowchart LR
  K[("Kafka: 400.000 đơn")] --> S["Shipping: 1 pod<br/>CPU 20%"]
  S -->|"chờ 20 ms"| C[Hãng vận chuyển]
  S --> D[(PostgreSQL)]
  H["HPA: mục tiêu CPU 70%"] -.->|"20% < 70%, không cần thêm"| S
```

HPA tính rất đơn giản: `số pod muốn có = số pod hiện tại × giá trị đo ÷ mục tiêu`, làm tròn lên. Với 20 ÷ 70 thì nó còn muốn bớt pod. Tệ hơn: hãng vận chuyển chậm đi thì CPU **giảm**, đúng lúc cần thêm pod.

**Vậy đo gì?** Đo thứ mà người dùng đang chờ:

| Service làm gì | Nên co giãn theo |
|---|---|
| Tính toán (Catalog tìm kiếm) | CPU |
| Lấy việc từ hàng đợi (Shipping) | Số việc đang chờ (lag) |
| Chờ service khác trả lời, qua HTTP | Số request đang xử lý |
| Cao điểm có giờ cố định | Lịch |

**Thêm pod không phải lúc nào cũng thêm sức.** Có hai cái trần, và không cái nào nằm trong file autoscaler:

1. **Số partition.** Trong một group, mỗi partition chỉ có một người đọc (Lab 09). 12 partition thì pod thứ 13 ngồi không.
2. **Thứ đứng sau.** Pod × cỡ connection pool phải nhỏ hơn số kết nối database còn chỗ.

## 🛠️ Giải quyết

```mermaid
flowchart LR
  K[("Kafka")] -->|"lag"| E[KEDA]
  E -->|"0 ↔ 1 pod"| S[Shipping]
  E -->|"metric"| H[HPA] -->|"1 ↔ 12 pod"| S
  M[metrics-server] -->|"CPU"| H2[HPA] -->|"2 ↔ 8 pod"| C[Catalog]
```

KEDA không thay HPA. Nó **tạo ra** một HPA và đưa số liệu cho HPA đó, tự mình chỉ lo khoảng giữa 0 và 1 pod.

Lab chạy trong cluster `sf29`. Vào `start/`:

```powershell
.\lab.ps1 up
```

```powershell
.\lab.ps1 backlog
```

Lệnh thứ hai cho 400.000 đơn vào Kafka rồi báo cáo mỗi 10 giây. Ở `start/` nó tự dừng khi thấy còn phải chờ hàng chục phút. Sửa xong mỗi phần thì đưa lên bằng `.\lab.ps1 deploy`.

| TODO | File | Việc |
|---|---|---|
| 1 | `k8s/shipping.yaml` | Thay HPA theo CPU bằng ScaledObject theo lag |
| 2 | `k8s/shipping.yaml` | Giới hạn kết nối database của mỗi pod |
| 3 | `src/ShopFlow.Shipping/LabelPrinter.cs` | Consumer chịu được việc bị tắt bất cứ lúc nào |
| 4 | `k8s/catalog.yaml` | HPA của Catalog báo `<unknown>` |
| 5 | `k8s/catalog.yaml`, `src/ShopFlow.Catalog/Program.cs` | Sống sót qua đợt sóng cho tới khi pod mới tới |

### Bước 1: co giãn theo việc đang chờ

```yaml
minReplicaCount: 0
maxReplicaCount: 12          # một pod cho một partition
triggers:
  - type: kafka
    metadata:
      consumerGroup: shipping
      topic: orders
      lagThreshold: "10000"
      offsetResetPolicy: earliest
```

**Con số 10.000 từ đâu ra?** Một pod xử lý khoảng 160 đơn mỗi giây (đo bằng `backlog`). Chấp nhận mỗi pod còn khoảng một phút việc trước mặt: 160 × 60 ≈ 10.000. Mặc định của KEDA là **10**, tức là 120 đơn đang chờ đã gọi đủ 12 pod.

- `offsetResetPolicy` phải giống consumer. Mặc định là `latest`: với một group mới, KEDA coi như gần như không có gì đang chờ, trong khi consumer thì định đọc từ đầu.
- **Không ghi `replicas` trong Deployment.** Con số đó giờ có chủ khác. Để lại thì mỗi lần `kubectl apply` giữa cao điểm là mất 11 pod.
- **`fallback`**: KEDA không kết nối được Kafka thì nó *không biết gì*, và "không biết" không được hiểu là "không có việc".

### Bước 2: ngân sách kết nối

```text
12 pod × 4 kết nối = 48   ≤   một nửa của max_connections = 100
```

Nửa kia để cho service khác và cho bạn. Phép nhân này nằm rải ở hai file, và không ai báo khi nó sai, nên có test canh. Không ghi `Maximum Pool Size` thì Npgsql cho mỗi pod tới 100.

### Bước 3: bị tắt là chuyện thường

Autoscaler tắt pod cả ngày. Consumer trong `start/` được viết cho một pod chạy mãi:

| Trong `start/` | Chuyện xảy ra khi pod bị tắt | Sửa |
|---|---|---|
| Tự động commit mỗi 5 giây | Đơn đã đọc mà chưa có nhãn: **mất luôn** | Lưu xong mới commit |
| Không làm gì khi trả partition | Pod kế tiếp làm lại | Làm nốt và commit trong `SetPartitionsRevokedHandler` |
| Không gọi `Close()` | Kafka vẫn giữ chỗ cho pod đã chết **45 giây** | `finally { consumer.Close(); }` |

### Bước 4: 70% của cái gì?

`averageUtilization: 70` là 70% **của CPU request**. Container không có request thì HPA báo `<unknown>` và đứng yên, không có lỗi nào khác.

Request cũng nên đo rồi mới viết. Shipping đang xin 1 CPU mà chỉ dùng 0,18: 12 pod như vậy giữ chỗ của 12 CPU trên node, và bạn trả tiền cho phần giữ chỗ.

### Bước 5: sống sót tới khi đồng đội đến

Pod mới cần khoảng nửa phút mới tới. Trong nửa phút đó, pod cũ phải còn sống, và phải để autoscaler **nhìn thấy** mình đang bận:

- **Nói "không" sớm.** Tối đa 2 lượt tìm cùng lúc, 20 lượt xếp hàng, còn lại trả `503` ngay. Không có nó, pod cặm cụi làm cho những khách đã bỏ đi.
- **Readiness kiên nhẫn.** Mặc định probe chỉ chờ 1 giây. Pod quá tải trả lời chậm, bị coi là chưa sẵn sàng, và HPA **bỏ qua CPU của pod chưa sẵn sàng**. Tôi gặp đúng cảnh đó: `did not receive metrics for targeted pods (pods might be unready)`, rồi đứng yên ở 2 pod.

### 📏 Số đo

2026-12-29, một laptop (32 luồng CPU), kind 0.33.0, Kubernetes 1.36.4, KEDA 2.21.2, metrics-server 0.9.0, Kafka 4.4.0, PostgreSQL 18.6 giới hạn 2 CPU và 100 kết nối. "Hãng vận chuyển" là 20 ms chờ giả lập.

**Xả 400.000 đơn** (`.\lab.ps1 backlog`, `.\lab.ps1 crowd`):

| | Xả hết | Pod chết và khởi động lại | Ordering xin 4 kết nối |
|---|---|---|---|
| `start/`: 1 pod, HPA theo CPU | 168 đơn mỗi giây, tức khoảng **40 phút** (tính ra, tôi không chờ hết) | không | đủ |
| **`solution/`: tới 12 pod** | **257 giây**, 0 đơn làm hai lần | không | đủ |
| `solution/`, 60 partition và 50 pod (`crowd`) | **258 giây**, 0 đơn làm hai lần | liên tục | **chỉ được 1**, trong khoảng 100 giây |
| Consumer cũ (chưa làm TODO 3), 12 pod | 659 đơn cuối kẹt thêm hơn một phút | không | đủ |
| Consumer cũ, 50 pod | Sau 2 phút còn 355.119 đơn, có lúc **hơn 30 giây không xong đơn nào** | liên tục | chỉ được 1 |

Ba điều đáng nhớ trong bảng này:

- **CPU của mỗi pod ở `solution/` cũng chỉ khoảng 0,18.** Không hề có pod nào bận hơn trước. Chỉ là có nhiều pod cùng chờ.
- **Gấp bốn số pod, nhanh hơn đúng 0%.** Khi tôi bỏ giới hạn 2 CPU của database thì 50 pod nhanh hơn 17% (205 giây so với 246), vẫn với cái giá là hàng xóm mất chỗ.
- **Autoscaler tốt làm lộ consumer viết ẩu.** Với một pod chạy mãi, consumer cũ không có vấn đề gì.

**Đợt sóng 200 lượt tìm mỗi giây** (`.\lab.ps1 spike`), hai pod có sẵn trừ khi ghi khác. "Hỏng" là lỗi hoặc chậm hơn 1 giây:

| | Hỏng | Pod mới tới lúc nào |
|---|---|---|
| Sóng 10 giây | **73%** | Không kịp, sóng đã qua |
| Sóng 10 giây, 8 pod chuẩn bị trước (`prepared`) | **0 trên 2.402** | Không cần |
| Sóng 60 giây, chưa từ chối sớm | **95,6%** | Kẹt ở 4 pod, có lúc tụt về 2 |
| Sóng 60 giây, có từ chối sớm (bước 5) | **39%** | 5 pod sau 15 giây, 8 pod sau 45 giây, rồi hết lỗi |

**Đơn đầu tiên trong đêm** (`.\lab.ps1 first`), từ lúc vào Kafka tới lúc có nhãn, khi không có pod nào: **3,8 giây**. Image đã nằm sẵn trên node; phải tải image thì lâu hơn nhiều.

## ⚖️ So sánh phương án

| | Theo CPU | Theo lag | Theo lịch | Dự phòng sẵn |
|---|---|---|---|---|
| Thấy được gì | Service đang bận | Việc đang chờ | Không nhìn, chỉ xem giờ | Không nhìn |
| Phản ứng | 15–25 giây trong lab | khoảng 10 giây tới 12 pod trong lab | Trước khi khách tới | Tức thì |
| Sai khi | Service chỉ ngồi chờ I/O | Nút thắt nằm ở database | Cao điểm không báo trước | Không bao giờ sai, chỉ tốn tiền |
| Về 0 được không | Không | **Có** | Có | Không |
| Hợp với | API tính toán | Consumer | Flash sale, giờ hành chính | Đợt tăng ngắn hơn thời gian phản ứng |

Chúng không loại trừ nhau. Một ScaledObject nhận nhiều trigger và lấy con số **lớn nhất**, nên `cron` cộng với `cpu` là "ít nhất 8 pod từ 19:55 đến 21:00, còn lại theo tải":

```yaml
triggers:
  - type: cpu
    metricType: Utilization
    metadata: { value: "70" }
  - type: cron
    metadata: { timezone: Asia/Ho_Chi_Minh, start: 55 19 * * *, end: 0 21 * * *, desiredReplicas: "8" }
```

**KEDA hay HPA thường?** HPA thường đủ cho CPU. Từ Kubernetes 1.37, nó còn tự về 0 được với metric bên ngoài (beta, bật sẵn). Nhưng nó cần ai đó đưa lag vào API metric, và đó chính là phần KEDA làm sẵn cho hơn 70 nguồn.

**Đang ở Azure?** Container Apps và Functions dùng chính ý tưởng này; quy tắc co giãn của Container Apps *là* KEDA.

**Khi nào không cần:** tải đều cả ngày thì cố định số pod, dễ hiểu và dễ đoán hơn. Hàng đợi chỉ vài nghìn việc mỗi ngày: một pod chạy mãi rẻ hơn công cài và nuôi KEDA. Và nếu một pod đang xử lý từng việc một, hãy cho nó làm song song vài việc trước đã; đó là "autoscale" rẻ nhất.

## 💥 Break & Fix

1. **50 pod.** Trong `solution/`, sau khi đã thấy `backlog` chạy với 12 pod:

   ```powershell
   .\lab.ps1 crowd
   ```

   Lệnh này tạm dùng 60 partition và tối đa 50 pod. Nhìn cột `restarts` và `Ordering`.

   <details><summary>Vì sao gấp bốn số pod mà không nhanh hơn?</summary>

   Database hết chỗ ở pod thứ 24 (24 × 4 = 96 kết nối). Từ đó, mỗi pod mới lên đều bị từ chối, chết, và khởi động lại. Còn 24 pod kia thì tranh nhau 2 CPU của database. Ordering không đụng gì tới Kafka, nhưng chỉ xin được 1 trong 4 kết nối: **khách không đặt hàng được, vì chúng ta đang in nhãn cho nhanh**.
   </details>

2. **50 pod với consumer cũ.** Làm TODO 1 mà chưa làm TODO 2 và 3 (chỉ cài KEDA rồi nâng trần), rồi `.\lab.ps1 crowd`.

   <details><summary>Chuyện gì xảy ra?</summary>

   Hàng đợi gần như **đứng yên**. Pod không vào được database thì chết mà không chào Kafka, nên partition của nó bị giữ 45 giây. Giao thức rebalance cũ lại bắt *cả group* dừng lại mỗi khi có người vào hoặc ra. Mười mấy pod chết đi sống lại nghĩa là lúc nào cũng có ai đó vào ra: trong 2 phút chỉ xong 45.000 đơn, chưa bằng một phần tư của 12 pod. Đây là lúc "thêm pod" làm hệ thống chậm hơn thật.
   </details>

3. **KEDA bị mù.** Trong `solution/k8s/kafka.yaml`, đổi `kafka.shop:9092` thành `kafka:9092`, bỏ dòng `fallback` trong `shipping.yaml`, chạy `.\lab.ps1 up` rồi `.\lab.ps1 backlog`.

   <details><summary>Vì sao Kafka chạy tốt mà KEDA không thấy gì?</summary>

   Đây là lỗi thật của tôi khi làm lab này. KEDA hỏi `kafka.shop:9092` và được trả lời "hãy nói chuyện với tôi ở `kafka:9092`". Cái tên đó chỉ có nghĩa trong namespace `shop`, mà KEDA ở namespace khác. 400.000 đơn chờ, không có pod nào, và không có alert nào.

   Đặt `fallback` lại: sau ba lần hỏi không được, KEDA cho 3 pod chạy. `currentReplicasIfHigher` để nó không cắt 12 pod đang làm xuống còn 3.
   </details>

4. **Đợt sóng 10 giây.**

   ```powershell
   .\lab.ps1 spike 10
   ```

   ```powershell
   .\lab.ps1 spike 10 prepared
   ```

   <details><summary>Có chỉnh cho autoscaler nhanh hơn được không?</summary>

   Được chút ít: đo dày hơn, image nhỏ hơn, ngưỡng CPU thấp hơn. Nhưng ngưỡng thấp hơn *chính là* trả tiền cho dự phòng sẵn. 10 giây thì không chuỗi nào kịp. Nếu biết trước giờ mở bán, hãy chuẩn bị trước; nếu không, hãy từ chối sớm và xin lỗi khách tử tế.
   </details>

## 🔭 Quan sát

```powershell
.\lab.ps1 look
```

```text
NAME                       READY   UP-TO-DATE   AVAILABLE
deployment.apps/catalog    2/2     2            2
deployment.apps/shipping   12/12   12           12

NAME                                                    REFERENCE             TARGETS         MINPODS   MAXPODS   REPLICAS
horizontalpodautoscaler.autoscaling/catalog             Deployment/catalog    cpu: 0%/70%     2         8         2
horizontalpodautoscaler.autoscaling/keda-hpa-shipping   Deployment/shipping   10k/10k (avg)   1         12        12
```

`10k/10k (avg)` là lag chia cho số pod, so với ngưỡng. KEDA ghi `MINPODS` là 1 vì phần 0 không thuộc về HPA.

Muốn biết *vì sao* autoscaler chọn con số đó:

```powershell
kubectl describe hpa keda-hpa-shipping -n shop
```

Phần `Events` ghi từng lần đổi số pod và lý do. Phần `Conditions` nói nó đang bị chặn bởi trần nào (`ScalingLimited`).

Alert nên có, theo thứ tự quan trọng:

1. **Tuổi của việc chờ lâu nhất**, không phải số việc. 400.000 đơn xả trong 4 phút là bình thường; một đơn chờ 2 giờ thì không.
2. **Số pod đứng ở trần quá 15 phút.** Autoscaler đã hết cách.
3. `ScaledObject` không `Ready`: KEDA đang mù.

## ✅ Kiểm chứng

```powershell
dotnet run --project tests/ShopFlow.Lab29.Tests
```

`solution/` **13/13** xanh trong khoảng 27 giây, cần Docker. `start/` đỏ cả 13. Ba test chạy consumer trên Kafka và PostgreSQL thật: thêm và bớt pod giữa chừng, một pod rời đi, một pod chết khi chưa lưu. Mười test còn lại đọc `k8s/` và canh các con số phải khớp nhau. TODO 5 không có test, hãy kiểm bằng `.\lab.ps1 spike 60`.

Lab xong khi `.\lab.ps1 backlog` xả hết 400.000 đơn trong khoảng 4 phút với `0 orders were shipped twice`, rồi một phút sau `.\lab.ps1 look` cho thấy Shipping còn 0 pod.

## 🎤 Góc phỏng vấn

<details><summary>1. Vì sao autoscale không cứu được đợt tăng tải trong 10 giây?</summary>

Vì nó là một chuỗi chờ: đo CPU (15 giây một lần), HPA tính (15 giây một lần), xếp pod vào node, khởi động, readiness. Trong lab, pod mới đầu tiên nhận khách sau 15 tới 25 giây, nên một đợt 10 giây hỏng 73%. Nếu phải thêm cả node thì tính bằng phút. Mười giây đầu do những gì **đang chạy sẵn** gánh. Vì vậy: dự phòng sẵn một khoảng, đưa việc vào hàng đợi nếu được, từ chối sớm phần vượt sức, và nâng `minReplicas` trước giờ mở bán nếu biết trước.
</details>

<details><summary>2. Consumer CPU 20% mà lag tăng. Bạn làm gì?</summary>

CPU thấp nghĩa là nó đang *chờ*. Tôi xem chờ gì: gọi ra ngoài, database, hay ít partition. Trước hết tăng việc làm song song trong một pod, vì rẻ nhất. Sau đó co giãn theo lag, với ngưỡng tính từ tốc độ đo được của một pod. Và kiểm tra thứ đứng sau chịu nổi không trước khi nâng trần.
</details>

<details><summary>3. Cho 50 pod chạy có nhanh gấp 4 lần 12 pod không?</summary>

Chỉ khi nút thắt là số pod. Trong lab: 12 pod xả hết trong 257 giây, 50 pod trong 258 giây. Từ pod thứ 25, database hết kết nối, pod mới chết rồi khởi động lại, và service khác mất chỗ. Tôi tính trần từ thứ đứng sau: số pod × cỡ pool ≤ phần `max_connections` của mình. Muốn hơn nữa thì ghi theo lô, hoặc PgBouncer, trước khi thêm pod.
</details>

<details><summary>4. Chọn <code>lagThreshold</code> thế nào?</summary>

Tốc độ một pod × thời gian chờ tôi chấp nhận được. Pod làm 160 đơn mỗi giây, chấp nhận một phút, thì khoảng 10.000. Quá thấp thì vài trăm message đã gọi mọi pod, rồi lại cho về, mỗi lần là một rebalance. Quá cao thì pod tới khi đã muộn.
</details>

<details><summary>5. Khi nào không nên scale về 0?</summary>

Khi có người đang đợi trước màn hình, vì yêu cầu đầu tiên phải chờ pod khởi động (3,8 giây trong lab). Và khi không có `fallback`: autoscaler mù thì không còn ai làm việc. Hợp với việc nền: in nhãn, gửi email, báo cáo.
</details>

<details><summary>6. HPA và KEDA khác nhau chỗ nào? Dùng cả hai cho một Deployment được không?</summary>

KEDA tạo ra một HPA và cấp metric cho nó, tự lo thêm phần 0 ↔ 1. Vì vậy đặt thêm một HPA nữa là hai người giành một tay lái; webhook của KEDA từ chối luôn. Muốn vừa CPU vừa lag thì khai nhiều trigger trong một ScaledObject, con số lớn nhất thắng.
</details>

<details><summary>7. Autoscaler tắt một consumer giữa chừng. Message có mất không?</summary>

Tuỳ consumer. Commit sau khi lưu thì không mất, tệ nhất là làm lại, nên phía ghi phải idempotent. Tự động commit thì mất những gì đã đọc mà chưa lưu. Và nhớ `Close()`, không thì partition đứng yên tới 45 giây.
</details>

**STAR mẫu:** *S* — 400.000 đơn chờ in nhãn mà autoscaler không làm gì, vì CPU chỉ 20%. *T* — xả nhanh, ban đêm không trả tiền cho pod rảnh, và không làm sập database dùng chung. *A* — đo tốc độ một pod (168 đơn mỗi giây) rồi đặt ngưỡng lag bằng một phút việc, giới hạn số pod theo số partition và số kết nối, sửa consumer để bị tắt giữa chừng cũng không mất việc, rồi thử cả phương án 50 pod mà đồng nghiệp đề nghị. *R* — từ khoảng 40 phút xuống 257 giây, 0 đơn làm hai lần, 0 pod ban đêm; 50 pod không nhanh hơn mà làm service đặt hàng mất kết nối, nên trần là 12. (Đây là số của lab, trên laptop. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [Kubernetes: Horizontal Pod Autoscaling](https://kubernetes.io/docs/concepts/workloads/autoscaling/horizontal-pod-autoscale/) — công thức, độ dung sai, `behavior`.
- ⭐ [KEDA: Scaling Deployments](https://keda.sh/docs/2.21/concepts/scaling-deployments/) — hai giai đoạn: kích hoạt và co giãn; cách tạm dừng.
- ⭐ [KEDA: Apache Kafka scaler](https://keda.sh/docs/2.21/scalers/apache-kafka/) — đọc kỹ `offsetResetPolicy` và `allowIdleConsumers`.
- KEDA: [ScaledObject](https://keda.sh/docs/2.21/reference/scaledobject-spec/), [Cron](https://keda.sh/docs/2.21/scalers/cron/), [Scaling Jobs](https://keda.sh/docs/2.21/concepts/scaling-jobs/), [Admission webhooks](https://keda.sh/docs/2.21/concepts/admission-webhooks/), [FAQ](https://keda.sh/docs/2.21/reference/faq/).
- [Kafka: Consumer Rebalance Protocol](https://kafka.apache.org/44/operations/consumer-rebalance-protocol/).
- [Azure Architecture Center: Autoscaling](https://learn.microsoft.com/en-us/azure/architecture/best-practices/auto-scaling) — gồm cả những thứ autoscale không giải quyết được.
- [Amazon: Using load shedding to avoid overload](https://aws.amazon.com/builders-library/using-load-shedding-to-avoid-overload/) — việc cần làm trong lúc pod mới chưa tới.
- [PgBouncer: Features](https://www.pgbouncer.org/features.html) và [PostgreSQL: Connections](https://www.postgresql.org/docs/18/runtime-config-connection.html).
- [metrics-server](https://kubernetes-sigs.github.io/metrics-server/) — chỉ dành cho autoscale, không phải để giám sát.

## 🧯 Lỗi thường gặp

| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `kubectl get hpa` báo `<unknown>/70%` | Thiếu CPU request, hoặc metrics-server chưa có số liệu (khoảng một phút đầu) | Thêm request; `kubectl top pod -n shop` |
| ScaledObject `Ready: False`, log KEDA có `lookup kafka … no such host` | Kafka quảng bá một tên chỉ dùng được trong namespace của nó | `KAFKA_ADVERTISED_LISTENERS` dùng `kafka.shop:9092` |
| `the workload … is already managed by the hpa` | Còn HPA cũ trên cùng Deployment | Xoá HPA cũ trước (`deploy` tự làm) |
| Có việc chờ mà không có pod nào | KEDA mù, hoặc `offsetResetPolicy: latest` với group mới | `kubectl describe scaledobject -n shop`; thêm `fallback` |
| Pod nhảy lên nhảy xuống | `lagThreshold` quá thấp, `stabilizationWindowSeconds` quá ngắn | Tính ngưỡng từ tốc độ của một pod |
| `53300: too many clients already`, hoặc `remaining connection slots are reserved` | Số pod × cỡ pool vượt `max_connections` | Hạ trần pod hoặc cỡ pool; nhiều service cùng chạm trần thì PgBouncer |
| Đủ pod mà vài partition đứng yên gần một phút | Pod cũ bị tắt mà không `Close()` | TODO 3 |
| Thêm pod mà không nhanh hơn | Hết partition, key bị lệch, hoặc nút thắt ở phía sau | `.\lab.ps1 look`; xem lag từng partition |

## 🧠 Quiz

Làm [QUIZ.md](QUIZ.md) sau khi xong lab: 30 câu, đạt từ 25.

## Dọn dẹp

Nghỉ giữa chừng (lần sau `docker start`, rồi `.\lab.ps1 up`):

```powershell
docker stop sf29-control-plane
```

Xong hẳn thì xoá cluster của lab này, không đụng thứ khác:

```powershell
.\lab.ps1 down
```
