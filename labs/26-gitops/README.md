# Lab 26 — GitOps: "ai đó sửa tay trên production, không ai biết"

> Module 5 – Kubernetes · ~4 giờ · Yêu cầu: xong Lab 25, Docker, `kubectl`, `helm`, `git`, khoảng 3 GB RAM và 4 GB đĩa trống · Jira: [`TECH-240`](https://henryit.atlassian.net/browse/TECH-240)

## 🎫 Ticket

**SF-4261** · Người yêu cầu: **Khoa (SRE)** · Ưu tiên: **High** · Hạn: trước khi thêm service thứ chín

> **Khoa:** production đang chạy cấu hình không có trong repo nào. Ai đó sửa bằng `kubectl` hồi tháng trước. Staging thì khác, nên test xanh mà lên production vẫn hỏng.
> **Hà (dev):** tuần này em cần đổi cột `phone` thành `contact`, khách giờ để lại được cả email. Đổi tên một cột thôi, một dòng SQL.
> **Khoa:** lần trước cũng "một dòng SQL". Rollback code xong thì app vẫn chết.
> **Tuấn (Tech Lead):** chốt: cái gì đang chạy thì phải nằm trong Git. Và đổi cột giữa giờ làm việc, khách không được biết.

**Nhiệm vụ:** hai môi trường, một chart chung, không ai cần `kubectl` để deploy. Rồi đổi tên cột trong lúc 30 khách mỗi giây vẫn đặt hàng, **0** lỗi, và lùi lại được bằng `git revert`.

## 🔍 Vì sao vấn đề này xảy ra

`kubectl apply` và `helm upgrade` là lệnh **một lần**. Chạy xong, không ai canh xem cluster còn giống file hay không. Phần lệch đó gọi là **drift**.

GitOps thay lệnh một lần bằng một vòng lặp nằm trong cluster:

```mermaid
flowchart LR
  Dev[Dev] -- code --> CI[Pipeline: build, test]
  CI -- image --> Reg[(Registry)]
  CI -- "chỉ ghi tag mới" --> Git[(Repo deploy)]
  Ops[SRE] -- pull request --> Git
  Argo[Argo CD] -- "đọc, so sánh liên tục" --> Git
  Argo -- "sửa cho giống" --> K8s[staging, production]
```

Pipeline **không có quyền vào cluster**, nó chỉ ghi vào Git. Argo CD kéo về (**pull**).

Phần database khó hơn, vì GitOps chỉ quản *cấu hình*, không quản *dữ liệu*. Khi release, bản cũ và bản mới **chạy cùng lúc trên một database**. Đổi tên cột thì luôn có một bản bị hỏng:

| Migration chạy | Ai hỏng | Trong bao lâu |
|---|---|---|
| Sau khi pod mới lên | Pod mới, vì chưa có cột mới | Từ pod mới đầu tiên đến khi migration xong |
| Trước khi pod mới lên | Pod cũ, vì mất cột cũ | Từ khi migration xong đến khi pod cũ cuối cùng đi |
| Trước, rồi rollback code | Mọi pod, vì schema không lùi theo | Đến khi có người sửa database |

## 🛠️ Giải quyết

Lab có cluster riêng tên `sf26`, kubeconfig riêng, một Git server nhỏ đóng vai GitHub và Argo CD. Cluster và context có sẵn của bạn không bị đụng tới. Nếu chưa có `kind`, chạy `.\scripts\get-kind.ps1` ở gốc repo.

Vào `start/`:

```powershell
.\lab.ps1 up
```

| Địa chỉ | Là gì |
|---|---|
| <http://localhost:22602> | Argo CD, user `admin` |
| `http://localhost:22603/orders` | Ordering, staging |
| `http://localhost:22604/orders` | Ordering, production |
| `labs/26-gitops/.deploy-repo/` | Bản clone của repo deploy. Mở `git log` ở đây để xem lịch sử deploy |

Lấy mật khẩu Argo CD (sinh ngẫu nhiên khi cài):

```powershell
$env:KUBECONFIG = (Resolve-Path ..\.kubeconfig)
```

```powershell
kubectl get secret argocd-initial-admin-secret -n argocd -o go-template="{{.data.password|base64decode}}"
```

Bạn sửa file trong `deploy/`, rồi `.\lab.ps1 publish` commit chúng vào repo deploy, giống một pull request vừa được merge.

| TODO | File | Việc |
|---|---|---|
| 1 | `deploy/argocd/apps/services.yaml` | Ai sửa tay thì kéo về; ai xoá file trong Git thì xoá trong cluster |
| 2 | `deploy/charts/service/templates/migration.yaml` | Migration chạy đúng lúc |
| 3 | `OrderStore.cs`, `Migrations/` | Đổi tên cột mà bản cũ và bản mới sống chung được |
| 4 | `deploy/databases/postgres.yaml` | TODO 1 vừa làm cho ổ đĩa chứa đơn hàng gặp nguy hiểm |

### Bước 1: một chart cho mọi service

```text
deploy/
  charts/service/               mẫu chung: probe, preStop, bảo mật, PDB (Lab 24, 25)
  envs/production/
    values.yaml                 chung cho cả môi trường
    ordering/values.yaml        do người sửa: số pod, database
    ordering/version.yaml       do pipeline sửa: chỉ có tag image
  argocd/root.yaml              thứ duy nhất phải apply bằng tay
  argocd/apps/                  root tìm thấy phần còn lại ở đây (app of apps)
```

Ba điểm đáng chép về công ty:

- **`version.yaml` tách khỏi `values.yaml`.** Pipeline và người không bao giờ sửa cùng một file, nên không conflict, và `git revert` một release không kéo theo thay đổi cấu hình.
- **`values.schema.json`.** Gõ nhầm `replica: 5` thì Helm báo lỗi ngay. Không có schema, Helm im lặng bỏ qua.
- **ApplicationSet.** Thêm service là thêm một thư mục, không sửa Argo CD.

### Bước 2: kéo về khi có người sửa tay

`automated: {}` chỉ deploy khi **Git** đổi. Hai việc còn lại tắt sẵn, vì chúng có thể phá:

```yaml
automated:
  selfHeal: true     # cluster bị sửa: sửa lại
  prune: true        # file mất trong Git: xoá trong cluster
```

### Bước 3: migration là một bước của đợt deploy

Chart có một `Job` dùng **cùng image** với app, chạy với tham số `migrate`, gắn hook `PreSync`. Job hỏng thì đợt deploy dừng ở đó và pod cũ vẫn phục vụ. Đừng gọi migration trong `Program.cs` lúc khởi động: ba pod cùng chạy, app phải có quyền đổi schema, và migration hỏng thành pod chết.

Đưa migration lên trước rồi đo lại: **vẫn lỗi, còn nhiều hơn**. Thứ tự đúng là cần, nhưng chưa đủ.

### Bước 4: expand, migrate, contract

Thay một release phá vỡ bằng ba release an toàn:

| Release | Migration | Code | Lùi về bản trước được? |
|---|---|---|---|
| 1.0 | | ghi `phone` | |
| **2.0 expand** | thêm cột `contact`, cho phép null | ghi **cả hai**, đọc `COALESCE(contact, phone)` | ✅ |
| **3.0 migrate** | chép dữ liệu cũ, `phone` cho phép null | chỉ dùng `contact` | ✅ về 2.0 |
| **4.0 contract** | xoá `phone` | như 3.0 | ✅ về 3.0, ❌ về 2.0 |

Quy tắc: **mỗi release chạy được với schema ngay trước và ngay sau nó.** `MigrationTests` kiểm đúng điều này cho từng cặp release, nên một `RENAME COLUMN` không qua nổi pull request.

Hai chi tiết trong `Migrator.cs` hay bị quên:

- **`lock_timeout = 3s`.** `ALTER TABLE` phải đợi mọi truy vấn đang chạy, và mọi truy vấn mới lại xếp hàng sau nó. Một báo cáo chạy 10 phút là đủ làm cả shop đứng 10 phút. Thà bỏ cuộc và để Job thử lại.
- **Khoá advisory phải tự nhả.** Khoá gắn với *session*, mà pool giữ session mở sau `Dispose`. Bản đầu tiên của tôi quên điều này, và test "hai job cùng lúc" đứng 30 giây rồi báo timeout.

### Bước 5: thứ không được tự xoá

```yaml
argocd.argoproj.io/sync-options: Prune=false,Delete=false
```

`Prune=false`: file biến mất khỏi Git thì ổ đĩa vẫn còn. `Delete=false`: ai đó xoá cả Application thì ổ đĩa vẫn còn.

### 📏 Số đo

2026-12-28, kind 0.33.0 với 1 node trên một laptop, Kubernetes 1.36.4, Argo CD 3.6.7, PostgreSQL 18.6. 30 khách mỗi giây trong 75 giây, mỗi khách đặt một đơn rồi xem lại đơn đó: 2.251 khách mỗi lần đo.

**Đổi tên cột trong lúc khách đặt hàng:**

| Cách làm | Khách gặp lỗi |
|---|---|
| `start/`: đổi tên cột, migration chạy **sau** | **386 (17,1%)** |
| Đổi tên cột, migration chạy **trước** | **683 (30,3%)** |
| Rồi `git revert` về 1.0 | **1.549 (68,8%)**, và không tự hết |
| `solution/`: 9 đợt (2.0, 3.0, 4.0, lùi 4.0 → 3.0 và 2.0 → 1.0, một migration hỏng, …) | **0 / 20.259** |

Phần trăm phụ thuộc thời gian đo. Riêng dòng ba thì khác về bản chất: pod báo `Healthy`, Argo CD báo `Synced`, và **mọi đơn mới đều lỗi** cho đến khi có người vào sửa database.

**Sửa tay trên cluster** (`selfHeal: true`):

| Việc | Kéo về sau |
|---|---|
| `kubectl scale`, 3 lần cách nhau 12 giây | 1,2 · 1,2 · 5,3 giây |
| `kubectl delete service`, 12 giây sau lần thứ ba | 42 giây |

Không phải Service khó tạo hơn. Argo CD **chờ lâu dần** nếu phải kéo về nhiều lần liên tiếp (2 giây, nhân 3 mỗi lần, tối đa 300), để hai bộ điều khiển không giành nhau một field mãi mãi. Vậy "tự sửa ngay lập tức" chỉ đúng cho lần đầu.

**Từ commit đến lúc cluster đổi:** không webhook thì 46 giây trong một lần đo; tài liệu ghi mặc định 2 đến 3 phút. `lab.ps1` tự báo cho Argo CD thay webhook, và một release Ordering ở production xong trong 29–44 giây.

## ⚖️ So sánh phương án

**Ai đẩy thay đổi vào cluster?**

| | Push: pipeline chạy `helm upgrade` | Pull: Argo CD, Flux |
|---|---|---|
| Quyền vào cluster | Pipeline giữ | Không ai ngoài cluster giữ |
| Có người sửa tay | Không biết, đến lần deploy sau | Thấy trong vài giây, tự kéo về |
| Kết quả deploy | Hiện ngay trong pipeline | Phải hỏi Argo CD (notification, commit status) |
| Phải nuôi thêm | Không | Argo CD: nâng cấp, quyền, giám sát |

**Viết manifest bằng gì?**

| | Hợp với |
|---|---|
| **Helm** | Nhiều service giống nhau, khác vài con số. Giá phải trả: template khó đọc, khó debug |
| **Kustomize** | Vài service, hoặc sửa nhẹ manifest của người khác. Có sẵn trong `kubectl` |
| **`aspire deploy`** | Đã dùng Aspire (Lab 03): sinh manifest và apply thẳng từ AppHost, tức là push. Muốn đi cùng GitOps thì dùng `aspire publish` để sinh ra file rồi commit |

**Khi nào không cần GitOps:** một cluster, một team, vài service. Một pipeline chạy `helm upgrade --wait`, và thu lại quyền ghi của mọi người trên production, đã giải quyết phần lớn ticket này. Argo CD đáng công khi có nhiều cluster, nhiều team, hoặc phải trả lời kiểm toán "ai đổi gì, lúc nào".

**Khi nào không cần expand/contract:** được phép dừng hệ thống 5 phút lúc nửa đêm, hoặc bảng chưa có dữ liệu. Ba release đắt hơn một, đừng trả khi không cần.

## 💥 Break & Fix

1. **Sửa tay.** Trong `solution/`, sau khi `publish`, chạy lệnh dưới và xem số pod nhảy về 3:

   ```powershell
   kubectl scale deployment/ordering -n production --replicas=1
   ```

   Giờ thử một kiểu sửa khác. Argo CD vẫn báo `Synced`, và biến này **ở lại mãi**:

   ```powershell
   kubectl set env deployment/catalog -n staging HOTFIX=1
   ```

   <details><summary>Vì sao self-heal không thấy?</summary>

   Argo CD chỉ so những field **có khai báo trong Git**. Biến `HOTFIX`, một label thêm vào, hay một ConfigMap tạo tay đều không có trong Git nên không có gì để so. GitOps không thay được phân quyền: cách chặn thật là không ai có quyền ghi trên production, trừ đường khẩn cấp có ghi log. Muốn thấy tài nguyên lạ thì bật *orphaned resources monitoring* trong AppProject.
   </details>

2. **Migration chạy sau.** Trong `start/`: `.\lab.ps1 release 2.0 production`. Đổi hook thành `PreSync`, `publish`, `reset production`, release lại. Lỗi đổi từ pod mới sang pod cũ.

3. **Rollback sau khi đổi tên cột.** `.\lab.ps1 rollback production`. Argo CD xanh hết, khách thì đỏ. `Migrator` không có đường lùi, và đó là chủ ý.

   <details><summary>Sao không viết migration "down"?</summary>

   Down của "xoá cột" không trả lại dữ liệu đã xoá. Down cũng là đoạn code ít được test nhất, lại chạy đúng lúc đang có sự cố. Lùi code thì an toàn nếu schema tương thích hai chiều; còn schema thì sửa bằng một migration **tiến** mới.
   </details>

4. **Migration hỏng.** Trong `solution/`, viết sai một từ trong `2.0.sql`, `reset production`, rồi `release 2.0 production`. Khách không thấy gì, ba pod cũ vẫn chạy, database còn nguyên vì migration nằm trong transaction. Đọc lỗi bằng `kubectl logs -n production job/ordering-migrate`, rồi `rollback production`.

5. **Dọn nhầm file.** Trong `start/`, làm TODO 1 nhưng **chưa** làm TODO 4. Xoá phần `PersistentVolumeClaim` khỏi `postgres.yaml` rồi `publish`. (Chỉ mất dữ liệu của lab.)

   <details><summary>Chuyện gì xảy ra?</summary>

   Ổ đĩa vào `Terminating` ngay, nhưng 2.251 đơn vẫn đọc được vì pod đang giữ nó. Trông như không sao. Lần khởi động lại kế tiếp, pod đứng ở `Pending` và ổ đĩa mất thật. `git revert` tạo lại một ổ đĩa **mới, rỗng**. Có `Prune=false` thì Argo CD chỉ báo `OutOfSync` và đơn còn đủ. Git giữ được cấu hình, không giữ được dữ liệu: vẫn cần backup (Lab 33).
   </details>

## 🔭 Quan sát

Hai cột trong Argo CD trả lời hai câu khác nhau:

| | Câu hỏi | Không nói gì về |
|---|---|---|
| **Sync** | Cluster có giống Git không? | App có chạy không |
| **Health** | Pod có lên đủ không? | Khách có đặt được hàng không |

Rollback ở Break & Fix 3 là bằng chứng: `Synced`, `Healthy`, 69% khách lỗi. Muốn biết khách thế nào thì phải có SLO (Lab 21).

| Muốn biết | Lệnh |
|---|---|
| Mọi app, mọi image | `.\lab.ps1 status` |
| Vì sao không sync | `kubectl describe application ordering-production -n argocd` |
| Migration nói gì | `kubectl logs -n production job/ordering-migrate` |
| Ai release gì, lúc nào | `git -C ..\.deploy-repo log --stat` |
| Chart sinh ra gì, trước khi commit | `helm template` (xem `Yaml.cs` để lấy đủ tham số) |

Alert nên có: app `OutOfSync` quá 15 phút, sync hỏng, và số lần self-heal tăng đều (hai bộ điều khiển đang giành nhau, thường là HPA và `replicas` trong Git).

## ✅ Kiểm chứng

```powershell
dotnet run --project tests/ShopFlow.Lab26.Tests
```

`solution/` **20/20** xanh trong 11 giây, cần Docker và `helm`, không cần cluster. `start/` đỏ 6 trên 18. Rồi thử thật:

```powershell
.\lab.ps1 publish
```

```powershell
.\lab.ps1 reset production
```

```powershell
.\lab.ps1 release 2.0 staging
```

```powershell
.\lab.ps1 promote
```

```powershell
.\lab.ps1 rollback production
```

Ba lệnh cuối phải báo `with an error: 0`. `promote` không build lại: production chạy **đúng image** đã thử ở staging.

## 🎤 Góc phỏng vấn

<details><summary>1. Rollback code thì dễ, rollback database thì sao?</summary>

Tôi không rollback database, tôi làm cho việc đó không cần thiết. Mỗi release phải chạy được với schema ngay trước và ngay sau nó, nên lùi code một bản luôn an toàn. Thay đổi phá vỡ thì tách thành expand, migrate, contract. Bước contract là điểm không quay lại, nên tôi để cách vài ngày. Nếu dữ liệu đã hỏng thì là chuyện của backup và point-in-time recovery, không phải của migration down.
</details>

<details><summary>2. GitOps là gì, khác CI/CD thường ở đâu?</summary>

Trạng thái mong muốn được khai báo, nằm trong Git có lịch sử, được một agent tự kéo về và liên tục so với thực tế. Khác chính là hai chữ cuối: pipeline thường đẩy một lần rồi quên. Phần CI không đổi, chỉ khác là nó kết thúc bằng một commit thay vì `kubectl apply`.
</details>

<details><summary>3. Vì sao tách repo code và repo deploy?</summary>

Pipeline commit tag mới vào cùng repo thì có thể tự kích hoạt chính nó. Quyền cũng khác: người viết code chưa chắc được đổi production. Và lịch sử repo deploy đọc được như nhật ký vận hành. Đổi lại, thay đổi cần cả code lẫn cấu hình phải đi qua hai pull request.
</details>

<details><summary>4. Có sự cố lúc 2 giờ sáng, phải sửa tay ngay. GitOps cản thì sao?</summary>

Đường nhanh nhất thường vẫn là `git revert`, trong lab khoảng nửa phút. Nếu buộc phải sửa tay thì tắt tự đồng bộ của đúng app đó, sửa, rồi đưa thay đổi về Git trước khi bật lại. Với app do ApplicationSet sinh ra thì phải tắt ở ApplicationSet, sửa trên Application không có tác dụng.
</details>

<details><summary>5. Chạy migration ở đâu: lúc app khởi động, trong pipeline, hay một Job?</summary>

Tôi chọn Job chạy trước đợt deploy, cùng image với app. Lúc khởi động thì nhiều pod cùng chạy và app phải có quyền đổi schema. Trong pipeline thì pipeline phải nối được tới database production. Job có log riêng, tài khoản riêng, và hỏng thì deploy dừng.
</details>

<details><summary>6. HPA và Argo CD giành nhau số pod, xử lý sao?</summary>

HPA đặt 8, Git ghi 3, self-heal kéo về 3, HPA lại đặt 8. Bỏ `replicas` khỏi manifest để HPA là chủ duy nhất, hoặc dùng `ignoreDifferences` cho field đó. Nguyên tắc: mỗi field một chủ.
</details>

<details><summary>7. Đưa bản từ staging lên production thế nào?</summary>

Chép tag, không build lại. Trong repo deploy đó là một commit đổi một dòng, ai duyệt thì thấy trong pull request. Tôi dùng thư mục cho mỗi môi trường, không dùng nhánh: khác biệt giữa hai môi trường nhìn thấy được bằng một lệnh diff, và không phải merge qua lại.
</details>

**STAR mẫu:** *S* — cấu hình production lệch với staging vì có người sửa tay, và lần đổi tên cột trước đó làm app chết cả sau khi rollback. *T* — mọi thay đổi đi qua Git, và đổi cột giữa giờ làm việc mà khách không biết. *A* — gộp manifest về một chart chung, đưa Argo CD vào với self-heal; tái hiện lỗi đổi cột dưới tải và đo được 17% khách lỗi, đưa migration lên trước thì thành 30%, rollback thì 69%; từ đó tách thành ba release và viết test buộc mỗi release chạy được với schema của bản kế bên. *R* — chín đợt release và rollback, 20.259 khách, không lỗi nào; sửa tay lần đầu bị kéo về sau khoảng 1 giây. (Đây là số của lab, trên laptop. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [Automated sync policy](https://argo-cd.readthedocs.io/en/stable/user-guide/auto_sync/) — những gì tắt sẵn, và vì sao.
- ⭐ [Sync phases and waves](https://argo-cd.readthedocs.io/en/stable/user-guide/sync-waves/) — `PreSync`, thứ tự, dọn Job cũ.
- ⭐ [Parallel change](https://martinfowler.com/bliki/ParallelChange.html) — expand, migrate, contract, một trang.
- [Sync options](https://argo-cd.readthedocs.io/en/stable/user-guide/sync-options/) — `Prune=false`, `Prune=confirm`, `Delete=false`.
- [Best practices](https://argo-cd.readthedocs.io/en/stable/user-guide/best_practices/) — vì sao tách repo.
- [Cluster bootstrapping](https://argo-cd.readthedocs.io/en/stable/operator-manual/cluster-bootstrapping/) và [Git generator](https://argo-cd.readthedocs.io/en/stable/operator-manual/applicationset/Generators-Git/) — app of apps, ApplicationSet.
- [Diffing customization](https://argo-cd.readthedocs.io/en/stable/user-guide/diffing/) — khi app mãi `OutOfSync`.
- [Helm trong Argo CD](https://argo-cd.readthedocs.io/en/stable/user-guide/helm/) và [Projects](https://argo-cd.readthedocs.io/en/stable/user-guide/projects/).
- [Helm: chart hooks](https://helm.sh/docs/topics/charts_hooks/) và [cách đặt values](https://helm.sh/docs/chart_best_practices/values/).
- [Bốn nguyên tắc của OpenGitOps](https://opengitops.dev/).
- PostgreSQL: [ALTER TABLE](https://www.postgresql.org/docs/current/sql-altertable.html) và [Explicit locking](https://www.postgresql.org/docs/current/explicit-locking.html).
- [Deploy với Aspire](https://aspire.dev/deployment/deploy-with-aspire/) — `publish` khác `deploy`.

## 🧯 Lỗi thường gặp

| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `field is immutable` ở Job migration | Job không sửa được, mà image vừa đổi | Hook với `BeforeHookCreation` |
| Sync đứng mãi, chờ một Job không còn | `ttlSecondsAfterFinished` xoá Job trước khi Argo CD đọc kết quả | Bỏ TTL, dùng hook delete policy |
| `application references project shop which does not exist` | ApplicationSet tạo trước AppProject, 3 phút sau mới thử lại | `sync-wave: "-1"` cho AppProject |
| App luôn `OutOfSync` ngay sau khi sync | Chart sinh giá trị ngẫu nhiên, hoặc HPA đổi `replicas` | Bỏ giá trị ngẫu nhiên; một field một chủ; `ignoreDifferences` |
| Commit rồi mà chưa thấy gì | Argo CD hỏi Git mỗi 2–3 phút | Cài webhook |
| Không dùng được nút Rollback của Argo CD | App đang tự đồng bộ | `git revert` |
| Migration báo `canceling statement due to lock timeout` | Có truy vấn dài đang giữ bảng | Để Job thử lại; tìm truy vấn trong `pg_stat_activity` |
| `git push` tới `git://` đứng mãi trên Windows | Git for Windows với sideband | `git config sendpack.sideband false` (`lab.ps1` làm sẵn) |
| Cluster mới lên mà pod nào cũng kẹt, kube-proxy báo `too many open files` | Hai cluster kind chạy cùng lúc, hết inotify | `docker stop` cluster của lab kia (`lab.ps1 up` kiểm sẵn) |
| `kind load` báo `content digest … not found` | Image đa nền tảng, Docker chỉ có phần của máy bạn | Để node tự kéo từ registry |

## 🧠 Quiz

Làm [QUIZ.md](QUIZ.md) sau khi xong lab: 30 câu, đạt từ 25.

## Dọn dẹp

Nghỉ giữa chừng thì dừng node, lần sau `docker start` lại và đợi 1–3 phút:

```powershell
docker stop sf26-control-plane
```

Xong hẳn thì xoá cluster của lab và bản clone của repo deploy, không đụng thứ khác:

```powershell
.\lab.ps1 down
```
