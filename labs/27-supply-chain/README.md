# Lab 27 — Chuỗi cung ứng: "image nào đang chạy, build từ commit nào, ai build?" 🔹

> Module 5 – Kubernetes · mở rộng · ~3,5 giờ · Yêu cầu: xong Lab 24 và 26, Docker, `kubectl`, `helm`, `git` · Jira: [`TECH-241`](https://henryit.atlassian.net/browse/TECH-241)

## 🎫 Ticket

**SF-4271** · Người yêu cầu: **Mai (Sales)** · Ưu tiên: **High** · Hạn: trước buổi ký hợp đồng

> **Mai:** khách doanh nghiệp gửi bảng câu hỏi bảo mật. Câu 14: "Hãy chứng minh phần mềm đang chạy được build từ mã nguồn đã review."
> **Hà (dev):** image đang chạy tag `latest`. Em nghĩ là bản hôm thứ Ba.
> **Khoa (SRE):** "nghĩ là" thì tôi không dám ký. Thứ Sáu trước còn có người push thẳng từ laptop để vá gấp.
> **Hà:** pipeline build cả 8 service mỗi lần sửa một chữ, 40 phút, nên ai vội là tự build.
> **Tuấn (Tech Lead):** vậy là một bài toán: pipeline phải đủ nhanh để không ai muốn đi vòng, và cluster phải từ chối ai đi vòng.

**Nhiệm vụ:** từ một pod đang chạy, trả lời được commit nào, nhánh nào, ai build. Và image không trả lời được thì không chạy được.

## 🔍 Vì sao vấn đề này xảy ra

Tag chỉ là **nhãn dán**, ai có quyền push đều bóc ra dán lại được. Hai vụ thật:

| Khi nào | Chuyện gì | Ai không sao |
|---|---|---|
| 03/2025 | Action `tj-actions/changed-files` (dùng để tìm file đã đổi, đúng việc của lab này) bị sửa; các tag cũ bị trỏ sang mã độc in secret ra log. Hơn 23.000 repo bị ảnh hưởng | Người ghim theo commit SHA có từ trước |
| 03/2026 | Kẻ tấn công đẩy lại **76 trên 77 tag** của `trivy-action`, và phát hành image Trivy độc hại; `latest` cũng trỏ vào đó | Người ghim action theo SHA, image theo digest |

Trớ trêu ở vụ thứ hai: công cụ **quét lỗ hổng** là đường vào. Pipeline cầm chìa khoá của production, nên mọi thứ chạy trong pipeline cũng cầm.

Từ code đến pod có bốn chỗ để hỏi "có đúng không?":

```mermaid
flowchart LR
  C[Commit trên main] --> P[Pipeline]
  P -->|image| R[(Registry)]
  P -->|"chữ ký + SBOM + provenance"| R
  R --> K{Kyverno}
  K -->|có bằng chứng| Pod[Pod chạy]
  K -->|không| X[Bị từ chối]
  L[Laptop] -->|image| R
```

| Thuật ngữ | Trả lời câu | Không trả lời |
|---|---|---|
| **Digest** `sha256:…` | Đúng byte nào? | Ai làm ra |
| **Chữ ký** | Ai xác nhận image này? | Build từ đâu |
| **Provenance** | Build từ commit nào, ở đâu? | Bên trong có gì |
| **SBOM** | Bên trong có thư viện gì? | Có an toàn không |

## 🛠️ Giải quyết

Lab chạy hết trên máy bạn: cluster `sf27`, một registry, Kyverno, và một monorepo nhỏ trong `.lab/`. Nếu cluster của lab trước còn chạy thì `up` sẽ nhắc bạn dừng nó. Vào `start/`:

```powershell
.\lab.ps1 up
```

```powershell
.\lab.ps1 who
```

| TODO | File | Việc |
|---|---|---|
| 1 | `src/ShopFlow.Pipeline/Affected.cs` | Chỉ build service bị ảnh hưởng, nhưng không bỏ sót |
| 2 | `src/ShopFlow.Pipeline/Provenance.cs` | Ghi lại commit và nhánh |
| 3 | `.github/workflows/release.yaml` | Bịt các đường vào pipeline |
| 4 | `policy/images.yaml` | Bịt năm đường vào cluster, thử từng đường bằng `.\lab.ps1 forge …` |

### Bước 1: build đúng những gì đã đổi

Build thừa thì chậm. Build **thiếu** thì tệ hơn: bản vá không bao giờ lên production và không có lỗi nào báo. Ba cái bẫy:

- **Thư viện chung.** Sửa `ShopFlow.Contracts` thì Ordering và Catalog đều phải build lại. Đi theo `ProjectReference`, đừng chỉ nhìn thư mục.
- **File không thuộc project nào.** `Dockerfile`, `Directory.Packages.props`: không biết thì **build hết**. Danh sách ngoại lệ là những thứ chắc chắn vô hại, không phải ngược lại.
- **So với cái gì?** Không phải `HEAD~1`. Lần chạy trước có thể đã hỏng, hoặc một lần push có mười commit. So với **commit của bản đang chạy**, riêng cho từng service.

### Bước 2: bằng chứng đi kèm image

Sau khi build, pipeline làm theo thứ tự: push → quét → SBOM → ký → deploy.

```powershell
cosign sign   --key ... image@sha256:...
cosign attest --key ... --type cyclonedx        --predicate sbom.json       image@sha256:...
cosign attest --key ... --type slsaprovenance1  --predicate provenance.json image@sha256:...
```

Quét **trước khi ký**, nên image có lỗ hổng vẫn nằm trong registry nhưng không cluster nào nhận. Ký **digest**, không ký tag: giữa lúc push và lúc ký, tag có thể đã trỏ sang image khác.

Pipeline build từ `git archive`, không từ thư mục làm việc. Thứ chưa commit thì không vào được image.

### Bước 3: pipeline là một phần của production

| Lỗ hổng | Cách bịt |
|---|---|
| `uses: …@v4`, tag dời được | Ghim commit SHA, ghi phiên bản trong comment để Dependabot cập nhật |
| `permissions: write-all` | `permissions: {}`, rồi từng job xin đúng thứ nó cần |
| `run: … ${{ github.event.head_commit.message }}` | Đưa qua biến môi trường. Commit message `"; curl …` sẽ thành lệnh |
| Mật khẩu cloud lưu trong secret | OIDC: đăng nhập bằng danh tính của chính lần chạy đó |

`release.yaml` làm cùng các bước với `lab.ps1`. Nó nằm trong thư mục con nên GitHub **không chạy**; tôi mới kiểm nó bằng `actionlint` và test, **chưa chạy thật trên GitHub**. Tên tổ chức, key vault và repo deploy trong đó là ví dụ.

### Bước 4: cluster hỏi bằng chứng

Kyverno đứng giữa API server và mọi yêu cầu tạo pod:

```yaml
matchImageReferences: [{ glob: "*" }]
variables:
  - name: images
    expression: images.containers + images.initContainers + images.ephemeralContainers
validations:
  - message: The image was not signed by the pipeline.
    expression: variables.images.all(i, verifyImageSignatures(i, [attestors.pipeline]) > 0)
```

Chi tiết quyết định là `glob: "*"`. Viết `registry.localhost:5000/*` thì trông chặt, nhưng nghĩa là *image từ chỗ khác không bị kiểm*. Kyverno cũng đổi tag thành digest trong pod, nên thứ được kiểm là thứ sẽ chạy.

Hệ quả: image của bên thứ ba (Redis, PostgreSQL) cũng phải có chữ ký của bạn. Chép về registry nội bộ, quét, rồi ký.

### 📏 Số đo

2026-12-28, một laptop, kind 0.33.0, Kubernetes 1.36.4, Kyverno 1.20.0, Cosign 3.1.7, Trivy 0.77.0. Cache của Docker và database của Trivy đã có sẵn.

| Commit | Build lại | Pipeline |
|---|---|---|
| Chỉ sửa ghi chú | không service nào | 1 giây |
| Sửa Catalog | catalog | 15 giây |
| Sửa `ShopFlow.Contracts` | cả hai | 29 giây |

Hai service thì chênh ít. Với 20 service, "chỉ build phần đổi" là khác biệt giữa vài phút và cả giờ.

**Năm cách đưa image lạ vào cluster** (`.\lab.ps1 forge …`):

| | `start/` (Audit) | `start/`, chỉ đổi sang Deny | `solution/` |
|---|---|---|---|
| `laptop`: build trên laptop | lọt | chặn | chặn |
| `own-key`: tự ký bằng khoá riêng | lọt | chặn | chặn |
| `branch`: pipeline ký, nhưng từ nhánh chưa review | lọt | **lọt** | chặn |
| `elsewhere`: lấy từ registry khác | lọt | **lọt** | chặn |
| `init`: giấu trong init container | lọt | **lọt** | chặn |

`who` và `find` trả lời cho hai image trong khoảng 2 giây.

**Khi chính Kyverno gặp sự cố** thì có hai kết cục trái ngược:

| | Pod mới | Pod đang chạy |
|---|---|---|
| Mất liên lạc (API server không gọi được) | **bị chặn hết**, kể cả image tốt | không sao |
| Tắt êm (`kubectl scale … --replicas=0`) | **cho qua hết**, kể cả image từ laptop | không sao |

Dòng hai làm tôi bất ngờ, vì policy ghi `failurePolicy: Fail`. Khi tắt êm, Kyverno tự gỡ webhook của mình (từ 8 cấu hình còn 0), nên API server không còn ai để hỏi. Bật lại, khoảng 11 giây sau mới chặn trở lại.

Dòng một cũng có dư chấn: Kyverno liên lạc lại được rồi mà Ordering vẫn `0/2` suốt **10 phút** sau đó, vì ReplicaSet thử lại thưa dần. Sau 596 giây tôi thôi chờ, chạy `kubectl rollout restart`, và 3 giây sau nó lên.

## ⚖️ So sánh phương án

**Monorepo hay nhiều repo?**

| | Monorepo | Mỗi service một repo |
|---|---|---|
| Sửa thư viện chung | Một commit, thấy ngay ai hỏng | Phát hành package, rồi nâng cấp từng repo |
| Pipeline | Phải tính "ai bị ảnh hưởng" | Đơn giản, nhưng phải giữ 20 bản giống nhau |
| Quyền | Cần `CODEOWNERS` | Tách sẵn theo repo |
| Rủi ro | Service dính nhau vì quá dễ dùng chung code | Mỗi service một phiên bản cũ khác nhau |
| Hợp với | Một công ty nhỏ hoặc vừa, công cụ chung | Team thật sự độc lập, hoặc khác ngôn ngữ |

**Ký bằng gì?**

| | Khoá trong key vault (lab này) | Keyless (Sigstore) |
|---|---|---|
| Danh tính | Ai cầm khoá | Workflow nào, repo nào, nhánh nào |
| Phải giữ | Khoá, và việc xoay khoá | Không giữ gì, chứng thư sống vài phút |
| Cần internet khi ký | Chỉ cần key vault | Fulcio và Rekor |
| Repo riêng tư | Không lộ gì | **Tên repo và workflow lên log công khai**, không xoá được |

Mã nguồn mở thì chọn keyless. Repo riêng tư trên GitHub có thêm artifact attestations dùng Sigstore riêng của GitHub, nhưng cần gói Enterprise Cloud.

**Khi nào không cần:** một team, một registry chỉ pipeline có quyền push, không khách nào hỏi. Lúc đó làm ba việc rẻ nhất: **deploy bằng digest, ghim action theo SHA, chỉ pipeline được push**. Ký và admission policy đáng công khi có kiểm toán, hoặc nhiều team chung một cluster.

## 💥 Break & Fix

1. **Image từ laptop.** `.\lab.ps1 forge laptop`. Thử ở `start/`, đổi `Audit` thành `Deny`, chạy `.\lab.ps1 policy`, thử lại cả năm kiểu.

2. **Tag `latest`.**

   ```powershell
   .\lab.ps1 latest
   ```

   Hai pod, cùng tag, **hai digest khác nhau**. Không ai deploy gì cả: chỉ là image được push lại, rồi một pod khởi động lại. Rollback về `latest` cũng vô nghĩa.

3. **Bản vá mất tích.** Trong `start/`, sửa `src/ShopFlow.Contracts/Shared.cs` rồi `.\lab.ps1 push "Fix money"`. Pipeline xanh trong một giây.

   <details><summary>Vì sao nguy hiểm?</summary>

   Không build gì, không deploy gì, không báo lỗi. Mọi người tin bản vá đã lên. Loại lỗi này chỉ lộ ra khi khách báo lại đúng lỗi cũ. Vì vậy khi không chắc thì build hết.
   </details>

4. **Kyverno biến mất.** Trong `solution/`, sau khi chạy `.\lab.ps1 policy`:

   ```powershell
   kubectl scale deployment/kyverno-admission-controller -n kyverno --replicas=0
   ```

   ```powershell
   .\lab.ps1 forge laptop
   ```

   Rồi bật lại bằng `--replicas=1`.

   <details><summary>Phòng thế nào?</summary>

   Tài liệu Kyverno khuyên tối thiểu 3 bản admission controller cho production. Alert khi số `ValidatingWebhookConfiguration` giảm. Giới hạn ai được sửa namespace `kyverno`: người scale được nó là người tắt được chính sách. Và định kỳ quét lại pod **đang chạy**, vì admission chỉ hỏi một lần lúc tạo.
   </details>

5. **Chữ ký đúng, danh tính sai.** Trivy được ký keyless. Kiểm thật, cần internet:

   ```powershell
   docker run --rm ghcr.io/sigstore/cosign/cosign:v3.1.7 verify ghcr.io/aquasecurity/trivy:0.77.0 --certificate-oidc-issuer https://token.actions.githubusercontent.com --certificate-identity-regexp "^https://github\.com/aquasecurity/trivy/\.github/workflows/"
   ```

   Đổi `aquasecurity/trivy` trong regex thành tên khác rồi chạy lại. Ai cũng ký keyless được, kể cả kẻ tấn công. "Có chữ ký" chưa nói lên gì, **phải nói rõ chờ chữ ký của ai**.

`start/` và `solution/` dùng chung một cluster. Mỗi khi chuyển sang bản kia, chạy `.\lab.ps1 policy` để đưa chính sách của bản đó lên.

## 🔭 Quan sát

```powershell
.\lab.ps1 who
```

```text
registry.localhost:5000/shopflow/catalog@sha256:f100a47e25ba…
  commit : 9b94a51 First commit, ShopFlow developer
  branch : refs/heads/main of https://git.shopflow.example/shop
  builder: https://shopflow.example/pipelines/lab.ps1, run local-20261228225426, 2026-12-28T15:54:27Z
```

Lệnh đọc `imageID` của container (thứ **đang** chạy), không đọc `image` trong spec (thứ người ta *yêu cầu*).

Sáng mai có tin "thư viện X có lỗ hổng nghiêm trọng". Không cần quét lại, hỏi SBOM:

```powershell
.\lab.ps1 find Humanizer
```

Trên production nên có alert cho: pod bị từ chối (có thể là tấn công, thường là pipeline hỏng), webhook của Kyverno biến mất, và image đang chạy quá 90 ngày chưa build lại.

## ✅ Kiểm chứng

```powershell
dotnet run --project tests/ShopFlow.Lab27.Tests
```

`solution/` **28/28** xanh trong 1 giây, không cần Docker. `start/` đỏ 19. Kiểm workflow như một pipeline thật sẽ làm:

```powershell
docker run --rm -v "${PWD}:/w" -w /w rhysd/actionlint:1.7.12 .github/workflows/release.yaml
```

Lab xong khi năm lệnh `forge` đều báo `Rejected`.

**Nói đúng mức SLSA.** Lab này là **Build L1**: có provenance, và nó được ký, nhưng do chính bước build của mình viết ra. L2 đòi *nền tảng build* tự sinh và ký provenance (`actions/attest` của GitHub làm được). L3 đòi thêm rằng bước build không chạm được vào khoá ký. Chép `release.yaml` lên GitHub cũng **chưa** thành L2.

## 🎤 Góc phỏng vấn

<details><summary>1. Thiết kế CI/CD cho 20 service?</summary>

Một workflow dùng chung, không phải 20 bản. Monorepo thì tính service bị ảnh hưởng theo đồ thị phụ thuộc, so với commit đang chạy của từng service. Mỗi service: test, build một lần, quét, ký, rồi commit digest vào repo deploy; Argo CD lo phần còn lại (Lab 26). Lên production là chép digest đã chạy ở staging. Mục tiêu tôi đặt ra là dưới 10 phút, vì pipeline chậm thì người ta đi vòng.
</details>

<details><summary>2. Làm sao biết pod đang chạy code nào?</summary>

Từ `imageID` lấy digest, từ digest lấy provenance đã ký, trong đó có commit. Tag và label cho câu trả lời nhanh nhưng ai push được image cũng ghi được, nên tôi chỉ dùng chúng để tham khảo.
</details>

<details><summary>3. Chữ ký, SBOM, provenance khác nhau thế nào?</summary>

Chữ ký: ai bảo chứng cho đúng những byte này. Provenance: build từ đâu, bằng gì. SBOM: bên trong có gì. Không cái nào nói phần mềm an toàn. Chúng giúp trả lời nhanh khi có sự cố và chặn thứ không rõ nguồn gốc.
</details>

<details><summary>4. Keyless signing là gì? Không có khoá thì ký bằng gì?</summary>

Có khoá, nhưng nó sống vài phút trong bộ nhớ. Pipeline đưa token OIDC cho Fulcio, Fulcio cấp chứng thư ngắn hạn gắn khoá với danh tính của workflow, chữ ký được ghi vào log công khai Rekor để sau này chứng minh nó được tạo lúc chứng thư còn hạn. Đổi lại, danh tính đó công khai, nên repo riêng tư phải cân nhắc.
</details>

<details><summary>5. Vì sao ghim GitHub Action theo SHA?</summary>

Tag dời được. Năm 2025 và 2026 có hai vụ kẻ tấn công trỏ lại hàng chục tag cũ sang mã độc, repo dùng tag thì chạy luôn mã đó với quyền của pipeline. SHA không đổi được. Cái giá là phải để Dependabot cập nhật, và vẫn phải đọc thay đổi trước khi merge.
</details>

<details><summary>6. Admission controller sập thì sao?</summary>

Phải chọn: đóng thì an toàn nhưng không deploy và không thay được pod chết; mở thì ngược lại. Tôi chọn đóng cho namespace production, chạy ba bản, loại trừ namespace hệ thống để cluster tự đứng dậy được. Và phải thử thật: tôi từng thấy tắt êm Kyverno làm cluster mở toang dù cấu hình ghi là đóng.
</details>

<details><summary>7. Kẻ tấn công chiếm được pipeline thì chữ ký còn ý nghĩa gì?</summary>

Gần như không, vì mã độc sẽ được ký đàng hoàng. Chữ ký chặn người đi vòng qua pipeline. Bảo vệ chính pipeline cần việc khác: ghim phụ thuộc, quyền tối thiểu, review bắt buộc, và tách khoá ký khỏi bước build, tức SLSA Build L3.
</details>

**STAR mẫu:** *S* — khách doanh nghiệp đòi bằng chứng nguồn gốc phần mềm, trong khi production chạy tag `latest` và có người push từ laptop. *T* — từ một pod truy được ra commit, và chặn mọi image không truy được. *A* — sửa pipeline để chỉ build service bị ảnh hưởng, kèm chữ ký, SBOM và provenance cho mỗi image; thêm chính sách ở cluster rồi tự tấn công nó bằng năm cách. Bật chặn xong vẫn lọt ba cách, nên siết tiếp: kiểm mọi registry, mọi loại container, và nhánh build. *R* — cả năm cách đều bị chặn, truy từ pod ra commit mất khoảng 2 giây, sửa một service chỉ build lại một service. (Đây là số của lab, trên laptop. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [SLSA: Build track](https://slsa.dev/spec/v1.2/build-track-basics) — L1, L2, L3 trong một trang.
- ⭐ [GitHub: secure use reference](https://docs.github.com/en/actions/reference/security/secure-use) — script injection, ghim SHA, quyền tối thiểu.
- ⭐ [Sigstore: signing overview](https://docs.sigstore.dev/cosign/signing/overview/) — keyless hoạt động ra sao.
- [SLSA: Build provenance](https://slsa.dev/spec/v1.2/build-provenance) và [Threats](https://slsa.dev/spec/v1.2/threats) — từng điểm tấn công từ A đến I.
- Cosign: [ký container](https://docs.sigstore.dev/cosign/signing/signing_with_containers/), [kiểm chữ ký](https://docs.sigstore.dev/cosign/verifying/verify/), và [Rekor](https://docs.sigstore.dev/logging/overview/).
- Kyverno: [ImageValidatingPolicy](https://kyverno.io/docs/policy-types/image-validating-policy/), [Security vs operability](https://kyverno.io/docs/installation/methods/), [High availability](https://kyverno.io/docs/guides/high-availability/).
- [GitHub artifact attestations](https://docs.github.com/en/actions/concepts/security/artifact-attestations) và [OpenID Connect](https://docs.github.com/en/actions/concepts/security/openid-connect).
- Hai vụ thật: [tj-actions/changed-files](https://github.com/advisories/GHSA-mrrh-fwg8-r2c3) và [Trivy](https://github.com/aquasecurity/trivy/security/advisories/GHSA-69fq-xp46-6x23).
- [Docker: provenance attestations](https://docs.docker.com/build/metadata/attestations/slsa-provenance/) — BuildKit tự ghi được, và vì sao cẩn thận với `mode=max`.
- [NuGet audit](https://learn.microsoft.com/en-us/nuget/concepts/auditing-packages) — cảnh báo package có lỗ hổng ngay lúc restore.
- [kind: local registry](https://kind.sigs.k8s.io/docs/user/local-registry/).

## 🧯 Lỗi thường gặp

| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `no signatures found`, dù vừa ký | Ký nhầm digest, hoặc ký ở tên repo khác | `cosign tree <image>@<digest>` |
| Image đúng mà vẫn bị từ chối, `failed calling webhook` | Kyverno không trả lời | Xem pod trong namespace `kyverno` |
| Kyverno đã chạy lại mà Deployment vẫn `0/2` | ReplicaSet đang chờ lùi dần | `kubectl rollout restart deployment/…` |
| `http: server gave HTTP response to HTTPS client` | Registry không có TLS | Trong lab dùng tên đuôi `.localhost`; ngoài đời dùng TLS |
| `ImagePullBackOff` từ registry của lab | containerd chưa biết registry dùng HTTP | `k8s/hosts.toml`, `lab.ps1 up` chép sẵn |
| Pipeline build lại mọi thứ mỗi lần | Checkout nông, không thấy commit cũ | `fetch-depth: 0` |
| Secret nằm trong provenance của BuildKit | Truyền bằng build arg, cộng `mode=max` | `--mount=type=secret` (Lab 24) |
| `cosign` báo cờ `--tlog-upload` đã lỗi thời | Cosign 3 đổi cách cấu hình | `cosign signing-config create`, rồi `--signing-config` |

## 🧠 Quiz

Làm [QUIZ.md](QUIZ.md) sau khi xong lab: 30 câu, đạt từ 25.

## Dọn dẹp

Nghỉ giữa chừng:

```powershell
docker stop sf27-control-plane sf27-registry
```

Xong hẳn thì xoá cluster, registry và `.lab/` của lab này, không đụng thứ khác:

```powershell
.\lab.ps1 down
```
