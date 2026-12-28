# Lab 28 — Config và secret: "password database lộ, đổi mất 3 ngày" 🔹

> Module 5 – Kubernetes · mở rộng · ~3 giờ · Yêu cầu: xong Lab 25, Docker, `kubectl`, `helm` · Ôn lại: Entra Lab 21 · Jira: [`TECH-242`](https://henryit.atlassian.net/browse/TECH-242)

## 🎫 Ticket

**SF-4281** · Người yêu cầu: **Khoa (SRE)** · Ưu tiên: **Critical**

> **Khoa:** `Summer2019!` nằm trong một ảnh chụp màn hình trên kênh chat của đối tác. Đó là password database của production.
> **Hà (dev):** đổi thì được, nhưng tám service dùng chung nó, nằm trong 11 file. Lần trước mất ba ngày, tối nào cũng có một service chết.
> **Khoa:** và tài khoản đó là superuser. Ai có nó thì xoá được cả bảng đơn hàng.
> **Tuấn (Tech Lead):** tôi không muốn một password mới. Tôi muốn lần sau có lộ thì năm phút sau nó vô dụng, và không ai phải thức.

**Nhiệm vụ:** mỗi service có tài khoản database riêng, chỉ sống vài phút, tự đổi trong lúc khách đang đặt hàng mà không khách nào thấy lỗi.

## 🔍 Vì sao vấn đề này xảy ra

**Đổi password là chuyện của nhiều bên cùng lúc.** Database chỉ nhớ một password cho mỗi tài khoản. Đổi nó xong thì mọi service chưa kịp biết đều sai, cho tới khi file cuối cùng được sửa và service cuối cùng khởi động lại.

**Mà lỗi không đến ngay.** PostgreSQL chỉ hỏi password lúc *mở kết nối*. Connection pool đang giữ kết nối cũ nên mọi thứ vẫn xanh, cho tới khi pool cần thêm một kết nối:

```mermaid
sequenceDiagram
  participant K as Khách
  participant S as Ordering (pool)
  participant D as PostgreSQL
  Note over D: đổi password
  K->>S: đặt hàng
  S->>D: kết nối cũ, vẫn chạy ✅
  Note over K,S: giờ cao điểm, cần thêm kết nối
  S->>D: kết nối mới, password cũ
  D-->>S: 28P01 password authentication failed
  S-->>K: 500 ❌
```

**Kubernetes Secret không phải mã hoá.** Nó là base64, và mặc định nằm nguyên văn trong etcd, database của cluster. Thử xem:

```powershell
.\lab.ps1 peek
```

| | Config | Secret |
|---|---|---|
| Ví dụ | Host, tên database, cỡ pool | Password, token, khoá ký |
| Lộ ra thì | Không sao | Phải đổi ngay |
| Để ở đâu | Git, ConfigMap | Kho secret |
| Đổi khi nào | Theo release, có review | Bất cứ lúc nào, không cần release |

Trộn hai thứ vào một chuỗi kết nối thì mỗi lần đổi password là một lần release.

## 🛠️ Giải quyết

```mermaid
flowchart LR
  E[External Secrets] -->|"1. xin tài khoản, nhân danh Ordering"| B[OpenBao]
  B -->|"2. CREATE ROLE … VALID UNTIL"| D[(PostgreSQL)]
  E -->|3. ghi| S[Secret]
  S -->|4. kubelet chép vào thư mục| P[Pod Ordering]
  P -->|5. thử, rồi chuyển sang| D
  B -->|"6. hết hạn: DROP ROLE"| D
```

Mẹo nằm ở chỗ: tài khoản mới ra đời **trước khi** tài khoản cũ chết. Mỗi 30 giây có một cái mới, mỗi cái sống 2 phút, nên lúc nào cũng có vài cái cùng dùng được.

Lab chạy trong cluster `sf28`. Vào `start/`:

```powershell
.\lab.ps1 up
```

```powershell
.\lab.ps1 thief
```

Lệnh thứ hai cho thấy kẻ trộm làm được gì với tài khoản của Ordering hôm nay. Sửa xong mỗi phần thì đưa lên bằng `.\lab.ps1 deploy`.

| TODO | File | Việc |
|---|---|---|
| 1, 2 | `src/ShopFlow.Database/RotatingDatabase.cs` | Đổi tài khoản khi đang chạy |
| 3 | `openbao/` | Tài khoản làm được ít nhất có thể, và tự hết hạn |
| 4 | `k8s/ordering.yaml`, `k8s/catalog.yaml` | Bỏ password khỏi Git, để External Secrets đi lấy |

### Bước 1: app đổi tài khoản mà không khởi động lại

Mỗi kết nối gắn với user đã mở nó, nên đổi tài khoản là **đổi cả pool**:

```csharp
var next = new Pool(options, account);
try { await using var connection = await next.Source.OpenConnectionAsync(ct); }   // thử trước khách
catch { await next.Source.DisposeAsync(); throw; }

var old = _current;
_current = next;          // việc mới dùng pool mới
_ = Retire(old);          // 10 giây sau mới đóng pool cũ
```

- **Thử trước.** Tài khoản hỏng thì ở lại với cái cũ và ghi cảnh báo.
- **Đóng pool cũ, nhưng không đóng ngay.** Ai đó có thể vừa cầm nó. Không đóng thì tới lúc tài khoản cũ bị xoá, các kết nối đó vẫn còn mở.
- **Đọc nội dung file theo chu kỳ**, không dùng file watcher: Kubernetes thay file bằng cách đổi một symbolic link.
- **Một file chứa cả tên và password.** Hai file thì có lúc đọc được tên mới với password cũ.

### Bước 2: tài khoản đáng giá càng ít càng tốt

```sql
CREATE ROLE "{{name}}" LOGIN PASSWORD '{{password}}' VALID UNTIL '{{expiration}}' IN ROLE ordering_app;
```

Quyền nằm ở nhóm `ordering_app`, không đăng nhập được. Tài khoản đến rồi đi, nhóm ở lại. `VALID UNTIL` để **chính database** từ chối khi hết hạn, kể cả khi OpenBao đang hỏng.

Lúc xoá thì ngắt luôn ai đang kết nối:

```sql
ALTER ROLE "{{name}}" NOLOGIN;
SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE usename = '{{name}}';
DROP ROLE "{{name}}";
```

Chỉ `DROP ROLE` thì sao? Tôi thử: phiên đang mở **vẫn sống**, chỉ mất quyền trên bảng của nhóm.

OpenBao cũng không phải superuser, chỉ được tạo tài khoản và trao hai nhóm này. Ngay sau khi cài, nó tự đổi password của chính nó (`rotate-root`), từ đó không người nào biết.

### Bước 3: ai được xin tài khoản nào

External Secrets xin **nhân danh service account của từng service**. Kubernetes xác nhận danh tính đó, OpenBao tra policy:

```hcl
path "database/creds/ordering" { capabilities = ["read"] }
```

Không có password nào để vào kho password. Đó là câu trả lời cho câu hỏi "vậy secret đầu tiên để ở đâu?".

### Bước 4: các con số phải khớp nhau

| Bước | Trong lab | Ngoài đời, ví dụ |
|---|---|---|
| Xin tài khoản mới (`refreshInterval`) | 30 giây | 20 phút |
| Kubelet chép vào pod | tới 10 giây (đã chỉnh) | tới hơn 1 phút |
| App đọc lại file | 5 giây | 5–30 giây |
| Đóng pool cũ | 10 giây | lâu hơn request chậm nhất |
| **Tài khoản sống (`default_ttl`)** | **2 phút** | **1 giờ** |

Quy tắc: **TTL > 2 × refresh + phần còn lại**, để một lần xin hỏng vẫn không sao. Token của External Secrets cũng phải sống lâu hơn tài khoản, vì token hết hạn thì OpenBao thu hồi mọi thứ token đó đã xin. Có test canh cả hai.

### 📏 Số đo

2026-12-28, một laptop, kind 0.33.0, Kubernetes 1.36.4, PostgreSQL 18.6, OpenBao 2.7.4, External Secrets 3.0.0. Khoảng 60 request mỗi giây, mỗi service hai pod.

| Tình huống | Request lỗi |
|---|---|
| `start/`: đổi password chung bằng tay (`by-hand`) | **291/3.602** (8,1%), tất cả vào lúc khách ùa tới |
| `solution/`: tự đổi mỗi 30 giây, trong 150 giây | **0/9.002** |
| Làm mới mỗi 5 phút, tài khoản sống 2 phút | **1.310/9.736** (13,5%): từ khoảng phút thứ hai, mọi đơn hàng hỏng |
| Lộ, thu hồi ngay (`leak panic`) | 169/4.472 (3,8%), mọi đơn hàng hỏng trong vài giây |
| Lộ, cấp mới rồi mới thu hồi (`leak calm`) | **0/4.500** |
| OpenBao khoá 3 phút (`seal`) | 273/10.800 (2,5%), tất cả vào lúc khách ùa tới |

Nhìn kỹ dòng đầu: password đổi ở giây 10, **20 giây sau đó không có lỗi nào**, mọi pod vẫn `Ready`. Tới giây 30 có 100 khách cùng lúc thì vỡ. Người đổi password đã đi ngủ từ lâu.

**Kẻ trộm làm được gì với tài khoản của Ordering** (`.\lab.ps1 thief`):

| | `start/` | `solution/` |
|---|---|---|
| Đọc đơn hàng | được | được |
| Xoá đơn hàng | **được** | không |
| Đọc dữ liệu Catalog | **được** | không |
| Tạo superuser mới | **được** | không |
| Dùng được bao lâu | tới khi ai đó đổi | dưới 2 phút |

Dòng đầu vẫn là "được": secret động không ngăn được trộm, nó giới hạn **bao nhiêu** và **bao lâu**.

## ⚖️ So sánh phương án

**Secret để ở đâu?**

| | Azure Key Vault | OpenBao | Sealed Secrets |
|---|---|---|---|
| Là gì | Dịch vụ cloud | Kho tự vận hành, nhánh mã nguồn mở của Vault | Secret mã hoá, để được trong Git |
| Tài khoản database tự sinh | Không, tự viết function để xoay | **Có** | Không |
| Ai lo khi nó hỏng | Microsoft | Bạn, lúc 2 giờ sáng | Gần như không có gì để hỏng |
| Thu hồi khi lộ | Đổi ở nguồn | Một lệnh | Đổi ở nguồn, rồi commit lại |
| Hợp với | Đã ở trên Azure | Nhiều database, cần audit từng tài khoản | Cluster nhỏ, GitOps, ít secret |

**Xoay bằng cách nào?**

| Cách | Có lúc nào password sai không? | Hợp với |
|---|---|---|
| Một tài khoản, đổi password | Có, giữa lúc đổi và lúc app biết | Dịch vụ chấp nhận gián đoạn |
| Hai tài khoản luân phiên | Không | Storage key, API key có hai khoá |
| Tài khoản mới mỗi lần (lab này) | Không | Database |
| Không có password (managed identity) | Không có gì để xoay | **Chọn đầu tiên nếu có** |

**App tự hỏi OpenBao, hay qua External Secrets?** Tự hỏi thì secret không nằm trong etcd và phản ứng nhanh hơn, nhưng mọi service phải có code đó. Qua External Secrets thì app chỉ đọc một file.

**Khi nào không cần:** chạy trên Azure với database hỗ trợ Entra ID thì dùng managed identity, khỏi cần kho cho password database. Vài service, một team: Key Vault cộng một tài khoản riêng cho mỗi service đã giải quyết phần lớn. OpenBao đáng công khi có nhiều database không hỗ trợ danh tính, và có người trực nó.

## 💥 Break & Fix

1. **Đổi password theo cách cũ.** Trong `start/`:

   ```powershell
   .\lab.ps1 by-hand
   ```

   <details><summary>Vì sao 20 giây đầu không ai thấy lỗi, và readiness cũng không?</summary>

   Kết nối đã mở không bị hỏi lại password. Readiness cũng dùng một kết nối có sẵn trong pool. Muốn biết ngay thì mở một kết nối **mới** bằng password mới, đúng như `RotatingDatabase` làm trước khi chuyển.
   </details>

2. **Bốn con số không khớp.** Trong `solution/`, đổi `refreshInterval: 30s` thành `5m` ở `k8s/ordering.yaml`, `.\lab.ps1 deploy`, rồi `.\lab.ps1 load 170`. Hai phút đầu hoàn hảo.

   <details><summary>Chuyện gì xảy ra ở phút thứ hai?</summary>

   OpenBao xoá tài khoản đúng hạn và ngắt mọi kết nối của nó, còn tài khoản mới thì ba phút nữa mới có. Không phần mềm nào sai cả, chỉ có hai con số ở hai file không biết nhau. Vì vậy có test đọc cả hai file.
   </details>

3. **Lộ lúc 2 giờ sáng.** Thử cả hai:

   ```powershell
   .\lab.ps1 leak panic
   ```

   ```powershell
   .\lab.ps1 leak calm
   ```

   <details><summary>Bẫy trong "calm"</summary>

   Bản đầu tiên của tôi cấp tài khoản mới, chờ mọi pod chuyển sang, rồi `bao lease revoke -prefix database/creds/ordering`. Kết quả: 190 đơn lỗi, vì prefix trúng cả tài khoản **vừa cấp**. Phải ghi lại danh sách lease *trước* khi cấp mới, rồi chỉ thu hồi đúng danh sách đó. Đổi lại, kẻ trộm có thêm khoảng 19 giây.

   Khi nào nên panic? Khi đang có người dùng nó để lấy dữ liệu. Vài giây lỗi rẻ hơn.
   </details>

4. **OpenBao hỏng.** Lệnh này mất 5–6 phút:

   ```powershell
   .\lab.ps1 seal
   ```

   Trong lúc chờ, mở cửa sổ khác và chạy `.\lab.ps1 who`.

   <details><summary>Ba điều bất ngờ</summary>

   1. Tài khoản **hết hạn rồi mà shop vẫn chạy**: `VALID UNTIL` chỉ được hỏi lúc mở kết nối. Vấn đề bị giấu tới khi khách ùa tới.
   2. OpenBao mở lại thì **mọi thứ tệ hơn**: nó lập tức xoá các tài khoản quá hạn và ngắt kết nối của chúng, mà tài khoản mới thì chưa có.
   3. External Secrets thử lại thưa dần (36, 68, rồi 128 giây), nên phải 139 giây sau cả hai service mới có tài khoản mới. Đừng chờ, thúc nó:

      ```powershell
      kubectl annotate externalsecret --all -n shop force-sync=now --overwrite
      ```

   Bài học: **TTL cũng là thời gian kho secret được phép hỏng.** TTL 2 phút thì an toàn trước kẻ trộm và mong manh trước sự cố. Một giờ là mức cân bằng hay gặp, cộng với alert khi `ExternalSecret` không `Ready`.
   </details>

## 🔭 Quan sát

```powershell
.\lab.ps1 who
```

```text
                       account                       | valid_for | connections | used_by
-----------------------------------------------------+-----------+-------------+----------
 v-kubernet-ordering-1p8YaKFehMXXjOgZxcd4-1798474979 | 00:58     |           0 |
 v-kubernet-ordering-vtNOc8w5yc1eHZ3RxGM7-1798475009 | 01:28     |           3 | ordering
 v-kubernet-ordering-bqMNLcttjKYQNgeHz9Cs-1798475039 | 01:58     |           0 |
```

Ba tài khoản cùng sống, một cái đang dùng, cái mới nhất đang trên đường tới pod. Tên tài khoản cho biết service nào và cấp lúc nào, nên một câu lệnh lạ trong log của PostgreSQL truy được về đúng người.

Alert nên có: `ExternalSecret` không `Ready` quá một chu kỳ, và **thời hạn còn lại của tài khoản đang dùng** dưới một nửa TTL. Cái thứ hai báo trước khi khách thấy.

## ✅ Kiểm chứng

```powershell
dotnet run --project tests/ShopFlow.Lab28.Tests
```

`solution/` **28/28** xanh trong khoảng 17 giây, cần Docker. `start/` đỏ 18. Test chạy đúng các file SQL của `openbao/` trên PostgreSQL thật, và đổi tài khoản năm lần dưới 20 khách song song.

Lab xong khi `.\lab.ps1 load 150` báo `0 failed` và `.\lab.ps1 thief` chỉ còn một dòng `yes`.

**Lab này chưa an toàn ở đâu:** OpenBao chạy một bản, không TLS, và khoá mở nằm trong `.lab/` trên máy bạn. Production cần ba bản, TLS, và auto-unseal bằng khoá của cloud. Secret trong etcd vẫn chưa mã hoá; hãy bật encryption at rest, và nhớ rằng thứ nằm đó chỉ còn giá trị vài phút.

## 🎤 Góc phỏng vấn

<details><summary>1. Lộ secret lúc 2 giờ sáng: làm gì trước?</summary>

Vô hiệu hoá nó, không phải đi tìm ai làm lộ, cũng không phải xoá commit. Nếu có sẵn cách cấp cái mới trước thì cấp, chờ service chuyển sang, rồi thu hồi cái cũ, và ngắt cả phiên đang mở. Nếu đang bị lấy dữ liệu thì thu hồi ngay, chấp nhận vài giây lỗi. Sau đó đọc audit log xem nó đã được dùng làm gì từ lúc lộ, rồi mới tới nguyên nhân.
</details>

<details><summary>2. Kubernetes Secret có an toàn không?</summary>

Mặc định thì nó chỉ là base64, nằm nguyên văn trong etcd. Ai tạo được pod trong namespace cũng đọc được. Cần encryption at rest, RBAC chặt (`list` cũng đọc được nội dung), và secret sống ngắn. Tôi coi nó là chỗ *đi qua*, không phải chỗ cất.
</details>

<details><summary>3. Xoay password mà không downtime thế nào?</summary>

Phải có lúc hai credential cùng dùng được: cấp mới, chuyển hết sang, rồi mới thu hồi cũ. Phía app phải đọc lại secret khi đang chạy, thử nó trước, đổi cả connection pool, và đóng pool cũ sau một khoảng chờ.
</details>

<details><summary>4. Đổi password xong mọi thứ vẫn xanh. Xong chưa?</summary>

Chưa. Pool vẫn dùng kết nối cũ, lỗi chỉ hiện khi cần kết nối mới: giờ cao điểm, hay lúc pod khởi động lại. Tôi kiểm bằng một kết nối mới, và xem `pg_stat_activity` còn ai dùng tài khoản cũ.
</details>

<details><summary>5. Secret động hơn secret tĩnh ở đâu, và giá phải trả?</summary>

Mỗi service một tài khoản, tự hết hạn, thu hồi một lệnh, audit ra đúng service. Giá là kho secret trở thành phụ thuộc sống còn: nó hỏng lâu hơn TTL thì shop dừng. TTL là thương lượng giữa hai rủi ro đó.
</details>

<details><summary>6. Service lấy secret đầu tiên để vào kho secret bằng cách nào?</summary>

Không có secret nào cả. Nền tảng chứng nhận danh tính: Kubernetes ký token cho service account, OpenBao nhờ Kubernetes xác nhận. Trên Azure là managed identity.
</details>

<details><summary>7. Secret lỡ commit vào Git thì sao?</summary>

Coi như đã lộ, đổi ngay. Viết lại lịch sử Git không cứu được vì đã có người clone. Sau đó bật secret scanning với push protection để lần sau bị chặn trước khi lên.
</details>

**STAR mẫu:** *S* — password superuser dùng chung của tám service bị lộ, lần đổi trước mất ba ngày và gây lỗi mỗi tối. *T* — lần sau lộ thì vô dụng sau vài phút, và đổi không ai thấy. *A* — dựng lại lỗi: đổi password dưới tải thì 20 giây đầu không lỗi, tới lúc đông khách mới vỡ, vì connection pool. Cho mỗi service một tài khoản riêng sống ngắn từ OpenBao, app tự đổi pool khi đang chạy, và diễn tập cả lộ secret lẫn kho secret hỏng. *R* — từ 8,1% request lỗi xuống 0 trên 9.002 request qua nhiều lần đổi; thu hồi tài khoản bị lộ trong khoảng 19 giây mà không mất đơn nào. (Đây là số của lab, trên laptop. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [Kubernetes: good practices for Secrets](https://kubernetes.io/docs/concepts/security/secrets-good-practices/) — ngắn, đọc hết.
- ⭐ [OpenBao: database secrets engine](https://openbao.org/docs/secrets/databases/) và [Lease, renew, revoke](https://openbao.org/docs/concepts/lease/).
- ⭐ [OWASP: Secrets Management Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Secrets_Management_Cheat_Sheet.html) — các kiểu xoay, và xử lý sự cố.
- External Secrets: [ExternalSecret](https://external-secrets.io/latest/api/externalsecret/), [Vault generator](https://external-secrets.io/latest/api/generator/vault/), [Security best practices](https://external-secrets.io/latest/guides/security-best-practices/).
- OpenBao: [Kubernetes auth](https://openbao.org/docs/auth/kubernetes/), [Seal/Unseal](https://openbao.org/docs/concepts/seal/), [PostgreSQL](https://openbao.org/docs/secrets/databases/postgresql/).
- [Kubernetes: Secrets](https://kubernetes.io/docs/concepts/configuration/secret/) và [Encrypting data at rest](https://kubernetes.io/docs/tasks/administer-cluster/encrypt-data/).
- [Npgsql: security](https://www.npgsql.org/doc/security.html) — password provider, khi chỉ password đổi còn tên thì không.
- [PostgreSQL: ALTER ROLE](https://www.postgresql.org/docs/18/sql-alterrole.html).
- [Azure Key Vault: xoay hai credential](https://learn.microsoft.com/en-us/azure/key-vault/secrets/tutorial-rotation-dual).
- [Sealed Secrets](https://github.com/bitnami-labs/sealed-secrets) và [GitHub secret scanning](https://docs.github.com/en/code-security/concepts/secret-security/about-secret-scanning).

## 🧯 Lỗi thường gặp

| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `28P01 password authentication failed`, lúc có lúc không | Password đã đổi, pool còn kết nối cũ | Đổi cả pool; xem `.\lab.ps1 who` |
| `57P01 terminating connection due to administrator command` | Tài khoản bị xoá khi còn kết nối | TTL quá ngắn so với refresh, hoặc pool cũ chưa đóng |
| Secret đã đổi, app vẫn dùng cái cũ | Biến môi trường, hoặc mount bằng `subPath` | Mount cả thư mục |
| `ExternalSecret` báo `SecretSyncedError` | OpenBao bị khoá, hoặc policy từ chối | `kubectl describe externalsecret -n shop` |
| Kho đã chạy lại mà vẫn `SecretSyncedError` | Đang chờ lùi dần | Annotate `force-sync` |
| Pod OpenBao `0/1` sau khi khởi động lại máy | OpenBao luôn khởi động ở trạng thái khoá | `.\lab.ps1 up` mở lại |
| Tài khoản biến mất sớm hơn TTL | Token đã xin nó hết hạn trước | `token_ttl` dài hơn `default_ttl` |
| `role … cannot be dropped because some objects depend on it` | Tài khoản tạm đã tạo bảng | Migration dùng tài khoản khác, bảng thuộc về nhóm |

## 🧠 Quiz

Làm [QUIZ.md](QUIZ.md) sau khi xong lab: 30 câu, đạt từ 25.

## Dọn dẹp

Nghỉ giữa chừng (lần sau `docker start`, rồi `.\lab.ps1 up`):

```powershell
docker stop sf28-control-plane
```

Xong hẳn thì xoá cluster và `.lab/` của lab này, không đụng thứ khác:

```powershell
.\lab.ps1 down
```
