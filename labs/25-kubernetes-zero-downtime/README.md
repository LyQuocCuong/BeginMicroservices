# Lab 25 — Kubernetes: "mỗi lần deploy có vài trăm lỗi 502"

> Module 5 – Kubernetes · ~3,5 giờ · Yêu cầu: Docker, `kubectl`, `helm`, khoảng 2 GB đĩa trống · Jira: [`TECH-239`](https://henryit.atlassian.net/browse/TECH-239)

## 🎫 Ticket

**SF-4251** · Người yêu cầu: **Khoa (SRE)** · Ưu tiên: **High** · Hạn: trước đợt sale đầu năm

> **Khoa:** từ ngày lên Kubernetes, cứ mỗi lần release Ordering là có vài trăm khách đặt hàng bị lỗi. Tôi đang phải deploy lúc 3 giờ sáng.
> **Hà (dev):** nhưng Kubernetes tự rolling update mà, có tắt hết cùng lúc đâu?
> **Khoa:** đêm qua còn lạ hơn: không ai deploy, team hạ tầng chỉ vá một node, mà vẫn mất đơn.
> **Tuấn (Tech Lead):** chốt nhé: deploy giữa trưa, và không khách nào biết.

**Nhiệm vụ:** release và bảo trì node trong lúc khách vẫn đặt 100 đơn mỗi giây, mất **0** đơn.

## 🔍 Vì sao vấn đề này xảy ra

Rolling update chỉ hứa thay pod *từng cái một*. Nó không biết khi nào app của bạn nhận khách được, cũng không biết app còn đang làm dở việc gì. Có ba khe hở:

| Khe hở | Chuyện gì xảy ra | Khách thấy |
|---|---|---|
| **Pod mới vào quá sớm** | Container chạy là được tính sẵn sàng, trong khi app còn nạp bảng giá 6 giây | `500` |
| **Pod cũ bỏ dở việc** | Process thoát khi đơn còn đang chờ cổng thanh toán | `connection reset` |
| **Khách đến sau khi cửa đóng** | Load balancer chưa kịp biết pod đã đi | `connection refused` |

Khe thứ ba khó thấy nhất, vì Kubernetes làm hai việc **cùng lúc** và không việc nào đợi việc nào:

```mermaid
sequenceDiagram
  participant K as API server
  participant L as kube-proxy, Envoy
  participant P as Pod cũ
  K->>P: pod bị xoá
  K->>L: bỏ pod khỏi danh sách
  rect rgba(255,160,0,0.15)
  Note over L,P: preStop: ngủ 10 giây, app vẫn phục vụ như thường
  L->>P: đơn mới vẫn tới vì chưa kịp cập nhật
  L->>L: cập nhật xong, không gửi nữa
  end
  K->>P: SIGTERM
  P->>P: làm nốt đơn dở (tối đa 15 giây), rồi thoát
```

> Ticket ghi 502, còn lab này bạn sẽ thấy **503**. Envoy trả 503 khi không nói chuyện được với pod; nhiều proxy khác trả 502. Cùng một bệnh.

## 🛠️ Giải quyết

Lab có **cluster riêng** tên `sf25` (kind: mỗi node là một container Docker) và file kubeconfig riêng. Cluster và context `kubectl` có sẵn của bạn không bị đụng tới.

Tải `kind` một lần (11 MB, có kiểm SHA-256, nằm trong `.tools/` của repo). Đứng ở gốc repo:

```powershell
.\scripts\get-kind.ps1
```

Rồi vào `start/`:

```powershell
.\lab.ps1 up
```

```powershell
.\lab.ps1 deploy
```

```powershell
.\lab.ps1 rollout
```

`up` tải thêm image của node (385 MB) và Envoy Gateway. `rollout` cho khách đặt hàng liên tục bằng k6, một nửa qua gateway, một nửa gọi thẳng Service như một service khác trong cluster, rồi khởi động lại toàn bộ pod giữa chừng.

| TODO | File | Việc |
|---|---|---|
| 1 | `Program.cs` | Tách hai câu hỏi: "nhận khách được chưa?" và "có cần khởi động lại không?" |
| 2 | `PriceList.cs` | Cho app thời gian làm nốt việc |
| 3 | `k8s/ordering.yaml` | Bịt từng khe hở, sửa một cái thì đo lại một lần |
| 4 | `k8s/ordering.yaml` | `.\lab.ps1 drain`: vá node mà không mất đơn |

### Bước 1: readiness, "nhận khách được chưa?"

```yaml
readinessProbe:
  httpGet: { path: /health/ready, port: http }
  periodSeconds: 1
livenessProbe:
  httpGet: { path: /health/live, port: http }
```

- **Readiness hỏng:** ngừng gửi khách, pod vẫn sống. Hỏi về thứ app *cần để phục vụ*, ở đây là bảng giá.
- **Liveness hỏng:** giết và khởi động lại. Chỉ hỏi *process có bị treo không*. Đừng hỏi database: database chậm 30 giây thì mọi pod cùng bị khởi động lại, và sự cố nhỏ thành sự cố lớn.

### Bước 2: làm nốt việc đang dở

Khi nhận SIGTERM, ASP.NET Core ngừng nhận kết nối mới và đợi request đang chạy, tối đa `HostOptions.ShutdownTimeout`. Đặt số này dài hơn request chậm nhất.

### Bước 3: `preStop`, đợi mọi người biết mình sắp đi

```yaml
terminationGracePeriodSeconds: 40     # > 10 + 15
lifecycle:
  preStop: { sleep: { seconds: 10 } }
```

SIGTERM chỉ tới **sau** khi `preStop` xong. Trong 10 giây đó app chưa biết gì và vẫn phục vụ, còn kube-proxy và Envoy kịp bỏ pod khỏi danh sách. Kiểu `sleep` do kubelet làm nên image chiseled không có shell (Lab 24) vẫn dùng được.

Cẩn thận phép cộng: `terminationGracePeriodSeconds` tính **cả** `preStop`. Mặc định của Kubernetes là 30 giây và của .NET cũng 30 giây, nên thêm `preStop` mà quên tăng số này là app bị cắt ngang.

### Bước 4: pod mới phải chứng tỏ mình ổn

```yaml
minReadySeconds: 10
strategy:
  rollingUpdate: { maxUnavailable: 0, maxSurge: 1 }
```

Với 3 replica, mặc định 25% cũng ra đúng 0 và 1 (một cái làm tròn xuống, một cái làm tròn lên). Từ 4 replica trở đi thì mặc định cho phép mất một pod, nên cứ ghi rõ ra.

### Bước 5: bảo trì node

`kubectl drain` không biết rolling update là gì: nó đuổi mọi pod trên node đi **cùng lúc**. Hai thứ giữ lại:

- **PodDisruptionBudget** `minAvailable: 2`: đuổi một pod, đợi pod thay thế sẵn sàng rồi mới đuổi tiếp.
- **`topologySpreadConstraints`**: ngay từ đầu không xếp cả ba pod lên một node.

**Đừng quên thứ đứng trước app.** Khi soạn lab, Ordering đã đủ cả năm bước mà một lần drain vẫn mất 160 đơn. Thủ phạm là **controller của Envoy Gateway**, vốn chỉ có một bản: nó cũng bị đuổi đi, và trong lúc đó Envoy tiếp tục gửi đơn tới pod đã biến mất. Vì vậy `lab.ps1` cài hai controller và hai Envoy, đều có PDB. Ngoài ra Envoy được phép thử pod khác, nhưng **chỉ khi chưa nối được** (`connect-failure`): lúc đó đơn chưa rời Envoy nên thử lại là an toàn, kể cả với POST.

### Gateway API trong ba dòng

`GatewayClass` (nhà cung cấp nào) → `Gateway` (cửa vào, cổng nào; team nền tảng giữ) → `HTTPRoute` (đường dẫn nào về service nào; team Ordering giữ). Nó thay cho Ingress. Riêng **Ingress NGINX** đã ngừng từ tháng 3/2026, không còn bản vá bảo mật.

### 📏 Số đo

2026-12-27, kind 0.33.0 với 3 node trên một laptop, Kubernetes 1.36.4, Envoy Gateway 1.10.1, kube-proxy chế độ iptables. 100 đơn mỗi giây, mỗi đơn mất 0,3–1,5 giây.

**Release** (`.\lab.ps1 rollout`), thêm dần từng bước:

| Cấu hình | Số đơn | Mất | Lỗi chính |
|---|---|---|---|
| `start/` (2 lần) | 5.002 / 7.502 | **716 / 733** (14,3% / 9,8%) | khoảng 600 lỗi `500`, còn lại là `refused`, `reset`, `503` |
| + readiness, `minReadySeconds: 5` | 5.002 | **66 (1,3%)** | `connection reset`, `503 connection termination` |
| + graceful shutdown | 5.002 | **1** | `connection refused` |
| Như trên, bỏ `minReadySeconds` (2 lần) | 5.001 / 5.000 | **39 / 38** | `connection refused` |
| + `preStop`, vẫn không `minReadySeconds` | 5.001 | **0** | |
| `solution/` (4 lần) | 30.008 | **0** | |

Hãy nhìn **số đơn mất**, đừng nhìn phần trăm: một lần deploy mất chừng ấy đơn dù đo 50 hay 75 giây, đo càng lâu phần trăm càng đẹp. `lab.ps1` hiện đo 75 giây.

Dòng 3 và 4 đáng nghĩ. Không có `preStop` mà chỉ mất 1 đơn, trông như đã xong. Thật ra `minReadySeconds` **che** lỗi: kube-proxy gom thay đổi trong 1 giây, và khi các thay đổi cách xa nhau thì nó cập nhật gần như ngay. Đó là may mắn về thời điểm, không phải cách sửa. Cách sửa là `preStop`.

**Bảo trì một node** (`.\lab.ps1 drain`):

| Cấu hình | Số đơn | Mất |
|---|---|---|
| `start/`, cả 3 pod chung một node | 7.501 | **774 (10,3%)** |
| `solution/` bỏ PDB, cả 3 pod chung một node (2 lần) | 7.502 / 7.501 | **225 / 224 (3,0%)**, chỉ ở lối qua gateway |
| `solution/`, 8 lần | 60.013 | **0** |

Tám lần 0 lỗi không chứng minh được là *không bao giờ* lỗi. Với `preStop` 5 giây, tôi gặp 1 đơn mất trong 3 lần drain; đó là lý do chọn 10. Cluster lớn hơn thì tin đi chậm hơn, hãy đo ở chỗ của bạn.

**Vì sao thiếu PDB thì chỉ khách qua gateway bị lỗi?** Ba pod cũ cùng rời đi, ba pod mới chưa nạp xong bảng giá: trong khoảng 6 giây **không pod nào sẵn sàng**. kube-proxy khi đó dùng tạm các pod đang rời đi nhưng còn trả lời được, nên không mất đơn nào. Envoy thì rơi vào **panic mode**: khi dưới 50% pod khoẻ, nó bỏ qua tình trạng sức khoẻ và chia đều cho *mọi* pod, kể cả pod chưa sẵn sàng (bộ đếm `lb_healthy_panic` nhảy lên 347 và 372 ở hai Envoy). Lỗi khách thấy là `500 The price list is not loaded yet.`, **dù readiness probe đã đúng**. Panic mode có lý do tồn tại: nếu nhiều pod cùng bị coi là yếu, dồn hết khách vào pod cuối cùng sẽ giết luôn nó. Đừng tắt vội; hãy giữ để không bao giờ rơi vào đó, tức là đặt PDB.

**Cái giá:** mỗi pod mất khoảng 17 giây để thay, và lúc deploy cần chỗ cho thêm một pod.

## ⚖️ So sánh phương án

| | Kubernetes (AKS) | Azure Container Apps | App Service |
|---|---|---|---|
| Hợp với | Nhiều service, nhiều team, cần kiểm soát | Vài đến vài chục container, team nhỏ | Một web app hoặc API |
| Deploy không gián đoạn | Tự cấu hình như lab này | Revision, chia traffic | Deployment slot, swap |
| Scale về 0 | Cần thêm KEDA | Có sẵn | Không |
| Truy cập Kubernetes API, operator, Istio, Argo CD | Có | **Không** | Không |
| Bạn phải lo | Nâng cấp cluster, node, mạng, add-on (AKS Automatic lo bớt) | Gần như chỉ container | Gần như chỉ code |

**Khi nào không cần Kubernetes:** một đến năm service, một team, không ai trực hạ tầng. Chọn Container Apps hoặc App Service. Nhưng **bài học của lab vẫn dùng nguyên**: nền tảng nào cũng gửi SIGTERM và cũng cần biết app sẵn sàng chưa.

**Khi nào không cần đủ bộ này:** công cụ nội bộ có 5 người dùng thì readiness probe và graceful shutdown là đủ. Consumer Kafka không nhận request từ load balancer nên không cần `preStop`, nhưng rất cần graceful shutdown (commit offset, Lab 09).

## 💥 Break & Fix

Sửa `solution/k8s/ordering.yaml`, chạy `.\lab.ps1 deploy` rồi `.\lab.ps1 rollout`. **Đọc triệu chứng trước**, đoán, rồi mới xem lời giải.

1. **Bỏ `readinessProbe`.** `rollout` báo hàng trăm `500`, dồn vào vài giây sau mỗi pod mới. `kubectl get pods` cho thấy mọi pod `1/1 Running` và 0 restart: Kubernetes nghĩ mọi thứ đều ổn.

2. **Bỏ `preStop` và đặt `SHUTDOWNSECONDS` bằng `0`.** Lỗi là `connection reset by peer` và `503 … connection termination`: đơn **đang làm dở** bị cắt. Loại này nguy hiểm nhất, vì có thể tiền đã trừ mà khách thấy lỗi.

3. **Đặt cả request lẫn limit RAM là `64Mi`.** App cần khoảng 100 MB. Pod mới `CrashLoopBackOff`, exit code **137**, trong khi khách **không thấy gì**: pod cũ chưa bị thay vì pod mới chưa từng sẵn sàng. Đúng 120 giây sau, `rollout status` báo `exceeded its progress deadline`, và pipeline đỏ.

   <details><summary>Đọc 137 cho đúng</summary>

   137 = 128 + 9: bị SIGKILL. **Không** tự động là hết RAM; hết grace period cũng ra 137. Thường Kubernetes ghi lý do `OOMKilled`, nhưng trên máy tôi nó chỉ ghi `Error`. Log của app thì không có gì, vì SIGKILL không cho app nói lời cuối. Bằng chứng nằm ở kernel của node:

   ```powershell
   docker exec sf25-worker dmesg | Select-String "Memory cgroup out of memory"
   ```

   (Pod có thể nằm ở `sf25-worker2`.) Trong dòng ngay trước đó, kernel ghi cgroup chạm trần là của **pod**, không phải của container. Có lẽ vì vậy mà lý do hiện là `Error`; tôi chưa kiểm chứng điều này trong mã nguồn.
   </details>

4. **Cho `livenessProbe` hỏi `/health/ready`, `periodSeconds: 1`.** Bảng giá cần 6 giây, probe mất kiên nhẫn sau 3 giây: pod bị giết mãi mà không bao giờ sẵn sàng. Giờ đổi thêm `minReadySeconds: 5` và xem **cả 3 pod tốt lần lượt bị thay bằng pod hỏng**.

   <details><summary>Vì sao minReadySeconds: 5 không cản được?</summary>

   Bị giết vì liveness thì `preStop` vẫn chạy: container sống thêm 10 giây. Trong lúc đó bảng giá nạp xong, readiness xanh hơn 5 giây, và Kubernetes tính pod là "đạt". Với `minReadySeconds: 10` đợt deploy dừng ở pod đầu tiên và 3 pod cũ vẫn phục vụ. Quy tắc: **`minReadySeconds` không ngắn hơn `preStop`**.
   </details>

5. **Đặt PDB `minAvailable: 3`.** `.\lab.ps1 drain` cứ thử lại rồi hết giờ sau 100 giây, với dòng `Cannot evict pod as it would violate the pod's disruption budget`. Ngoài đời, team hạ tầng sẽ gọi cho bạn, hoặc xoá PDB của bạn.

## 🔭 Quan sát

Để `kubectl` trong cửa sổ này trỏ vào cluster của lab:

```powershell
$env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)
```

Trong lúc `rollout` chạy ở cửa sổ khác, xem danh sách mà load balancer nhận được:

```powershell
kubectl get endpointslices -n shop -l kubernetes.io/service-name=ordering -o yaml
```

Pod đang rời đi có `ready: false`, `serving: true`, `terminating: true`: *đừng gửi khách mới, nhưng tôi vẫn trả lời được*.

| Muốn biết | Lệnh |
|---|---|
| Vì sao pod chết | `kubectl describe pod <tên> -n shop`, xem `Last State` và `Events` |
| App nói gì trước khi chết | `kubectl logs <tên> -n shop --previous` |
| Đợt deploy kẹt ở đâu | `kubectl rollout status deployment/ordering -n shop` |
| Có được phép đuổi pod không | `kubectl get pdb -A`, cột `ALLOWED DISRUPTIONS` |

Trên production nên có alert cho: số lần restart, RAM so với limit, đợt deploy quá hạn, và PDB có `ALLOWED DISRUPTIONS` bằng 0 suốt một ngày.

## ✅ Kiểm chứng

```powershell
dotnet run --project tests/ShopFlow.Lab25.Tests
```

`solution/` **13/13** xanh trong 7 giây, không cần cluster: `OrderingTests` chạy app thật và tắt nó giữa lúc 20 đơn đang dở; `ManifestTests` đọc YAML và kiểm các con số có khớp nhau không. Test không thay được phép đo, nên lab chỉ xong khi hai lệnh này báo `lost: 0`:

```powershell
.\lab.ps1 rollout
```

```powershell
.\lab.ps1 drain
```

## 🎤 Góc phỏng vấn

<details><summary>1. Từ lúc kubectl apply đến lúc pod nhận request, chuyện gì xảy ra?</summary>

API server kiểm tra và lưu vào etcd. Deployment controller tạo ReplicaSet mới, ReplicaSet tạo Pod. Scheduler chọn node theo `requests` và các ràng buộc. Kubelet trên node đó kéo image, tạo container, chạy probe. Khi readiness xanh, pod vào EndpointSlice; kube-proxy và gateway đọc được và bắt đầu gửi khách. Mỗi bước là một vòng lặp riêng nhìn vào API server, không ai gọi trực tiếp ai.
</details>

<details><summary>2. Làm sao deploy mà không rớt request?</summary>

Ba khe hở, ba cách bịt. Pod mới vào sớm: readiness probe hỏi đúng thứ app cần. Pod cũ bỏ dở việc: graceful shutdown dài hơn request chậm nhất. Khách tới sau khi đóng cửa: `preStop` ngủ vài giây, vì endpoint được gỡ song song với SIGTERM. Rồi grace period lớn hơn tổng hai số, và đo dưới tải để chứng minh.
</details>

<details><summary>3. Readiness khác liveness thế nào? Sai lầm hay gặp?</summary>

Readiness hỏng thì ngừng gửi khách; liveness hỏng thì khởi động lại. Sai lầm hay gặp là cho liveness kiểm tra database: database chậm một lúc thì mọi pod cùng khởi động lại. Sai lầm thứ hai là dùng liveness cho app khởi động chậm; lúc đó cần startup probe.
</details>

<details><summary>4. Pod bị OOMKilled thì xem gì?</summary>

`describe pod` để lấy lý do và exit code, 137 là SIGKILL. Rồi xem biểu đồ RAM so với limit: tăng đều mãi là rò rỉ, lấy gcdump (Lab 23); vọt lên lúc khởi động hay lúc cao điểm là limit quá thấp. .NET tự đọc limit của container để giới hạn heap, nhưng process còn dùng RAM ngoài heap. Tôi không tăng limit trước khi biết là loại nào.
</details>

<details><summary>5. Request và limit nên đặt thế nào?</summary>

Request là phần scheduler giữ chỗ, đặt theo mức dùng thật đo được. RAM thì có limit, vì một pod rò rỉ không được kéo chết cả node. CPU tôi thường không đặt limit: vượt limit là bị ghìm lại dù node đang rảnh, và nó hiện ra thành độ trễ khó hiểu. Ngoại lệ là cluster dùng chung nhiều khách hàng.
</details>

<details><summary>6. PodDisruptionBudget bảo vệ khỏi cái gì, và không bảo vệ khỏi cái gì?</summary>

Bảo vệ khi có người *xin* đuổi pod qua Eviction API: drain, nâng cấp cluster, autoscaler thu nhỏ. Không bảo vệ khi node chết, khi ai đó `kubectl delete pod`, và rolling update có luật riêng của nó. Một replica với `minAvailable: 1` thì chặn luôn việc bảo trì.
</details>

<details><summary>7. Công ty có 4 service, có nên dùng Kubernetes?</summary>

Thường là chưa. Tôi hỏi: ai trực cluster, có cần operator hay service mesh không, có chạy nhiều cloud không. Nếu đều không thì Azure Container Apps cho revision, chia traffic và scale về 0 mà không phải nuôi cluster. App vẫn là container nên sau này chuyển sang AKS không khó.
</details>

**STAR mẫu:** *S* — mỗi lần release service đặt hàng trên Kubernetes, mất hơn 700 đơn dù tải chỉ 100 đơn mỗi giây, nên team phải deploy ban đêm. *T* — release giữa ngày, không mất đơn nào. *A* — dựng tải k6 chạy song song với deploy để tái hiện, phân loại lỗi thành ba nhóm theo thông báo, bịt từng nhóm bằng readiness, graceful shutdown và `preStop`, mỗi bước đo lại một lần; sau đó thử cả bảo trì node và phát hiện controller của gateway chỉ có một bản. *R* — từ hơn 700 đơn mất mỗi lần release xuống 0 trong bốn lần release (30.008 đơn), và 0 trên 60.013 qua tám lần bảo trì node. (Đây là số của lab, trên laptop. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [Pod lifecycle: termination of Pods](https://kubernetes.io/docs/concepts/workloads/pods/pod-lifecycle/#pod-termination) — thứ tự tắt, đọc kỹ từng bước.
- ⭐ [Termination behavior for Pods and their endpoints](https://kubernetes.io/docs/tutorials/services/pods-and-endpoint-termination-flow/) — tự xem `ready`, `serving`, `terminating`.
- ⭐ [Deployment](https://kubernetes.io/docs/concepts/workloads/controllers/deployment/) — `maxSurge`, `minReadySeconds`, `progressDeadlineSeconds`.
- [Liveness, readiness và startup probe](https://kubernetes.io/docs/tasks/configure-pod-container/configure-liveness-readiness-startup-probes/) và [Health checks trong ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/health-checks?view=aspnetcore-10.0).
- [Disruptions và PodDisruptionBudget](https://kubernetes.io/docs/concepts/workloads/pods/disruptions/).
- [Resource management](https://kubernetes.io/docs/concepts/configuration/manage-resources-containers/) — request, limit, và khi nào kernel giết container.
- [Virtual IPs and Service proxies](https://kubernetes.io/docs/reference/networking/virtual-ips/) — kube-proxy và `minSyncPeriod`.
- [Gateway API](https://kubernetes.io/docs/concepts/services-networking/gateway/) và [trang chủ dự án](https://gateway-api.sigs.k8s.io/); [Ingress NGINX retirement](https://kubernetes.io/blog/2025/11/11/ingress-nginx-retirement/).
- [Envoy: panic threshold](https://www.envoyproxy.io/docs/envoy/latest/intro/arch_overview/upstream/load_balancing/panic_threshold) — vì sao Envoy có lúc gửi khách tới pod chưa sẵn sàng.
- Envoy Gateway: [graceful shutdown](https://gateway.envoyproxy.io/docs/tasks/operations/graceful-shutdown/) và [retry](https://gateway.envoyproxy.io/docs/tasks/traffic/retry/).
- [So sánh Container Apps với các lựa chọn khác trên Azure](https://learn.microsoft.com/en-us/azure/container-apps/compare-options).
- [kind: quick start](https://kind.sigs.k8s.io/docs/user/quick-start/).

## 🧯 Lỗi thường gặp

| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `ImagePullBackOff` với image vừa build | Node của kind không thấy image trên máy bạn | `kind load docker-image`, và tránh tag `:latest` |
| Sửa code, deploy, vẫn chạy bản cũ | Tag image không đổi nên Kubernetes thấy không có gì khác | Mỗi lần build một tag (`lab.ps1` làm sẵn) |
| `preStop` báo lỗi, pod bị cắt ngang | `exec: sleep` trong image không có shell | Dùng `preStop.sleep` |
| Exit code 137 mà RAM vẫn thấp | Hết grace period | `terminationGracePeriodSeconds` > `preStop` + shutdown |
| Biến `VERSION` trong app là `10.0.16` | Image .NET đặt `DOTNET_VERSION`, và tiền tố `DOTNET_` bị bỏ khi đọc cấu hình | Đặt tên khác, ở đây là `Release` |
| `violates PodSecurity "restricted"` | Namespace từ chối pod nhiều quyền | `runAsNonRoot`, `drop: [ALL]`, `seccompProfile` |
| Khách nhận lỗi từ pod chưa sẵn sàng, dù có readiness probe | Dưới 50% pod khoẻ, Envoy vào panic mode | PDB, đủ replica; xem `lb_healthy_panic` |
| `drain` đứng mãi | PDB không cho phép ai vắng mặt | `kubectl get pdb -A` |
| `lab.ps1 up` báo cổng 22500 hoặc 22501 bận | Chương trình khác đang dùng | Đổi `hostPort` hoặc `apiServerPort` trong `k8s/cluster.yaml` |
| Khởi động lại máy, node vẫn chạy mà `kubectl` báo `connection refused` | kind chọn cổng API ngẫu nhiên trên 49152, Windows giữ chỗ dải đó (`netsh int ipv4 show excludedportrange tcp`) | Ghim `apiServerPort` ở cổng thấp, như lab này |

## 🧠 Quiz

Làm [QUIZ.md](QUIZ.md) sau khi xong lab: 30 câu, đạt từ 25.

## Dọn dẹp

Nghỉ giữa chừng thì dừng ba node, lần sau `docker start` lại. Đợi 1–3 phút, tới khi `curl.exe -X POST http://localhost:22500/orders` trả lời:

```powershell
docker stop sf25-control-plane sf25-worker sf25-worker2
```

Xong hẳn thì xoá cluster của lab, và chỉ cluster này:

```powershell
.\lab.ps1 down
```
