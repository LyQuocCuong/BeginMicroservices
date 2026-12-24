# Lab 01 — Tìm ranh giới service: "Sửa một tính năng phải deploy 5 service"

> Module 0 – Nền tảng & phân rã · ~2 giờ · Yêu cầu: Lab 00; nên ôn BeginDDD Lab 02–04 · Jira: `TECH-215`

## 🎫 Ticket

**SF-4011** · Người yêu cầu: **Tuấn (Tech Lead)** · Ưu tiên: **High**

> Bản phác tách service đầu tiên chia theo bảng dữ liệu: `ProductService`, `OrderService`, `UserService`, `PaymentService`,
> `WarehouseService`. Team thử lại 3 tháng ticket cũ trên giấy: ticket "khuyến mãi thứ Sáu" cần sửa và deploy ba service, ba
> team phải họp. Trước khi viết dòng code nào, tôi cần một bản chia **có số liệu chứng minh**, và một ADR.

**Nhiệm vụ:** hoàn thiện công cụ đo coupling, thiết kế lại bản đồ service cho đạt tiêu chí, viết ADR-002.

> ⚠️ Lịch sử commit trong `data/git-log.txt` là **dữ liệu mô phỏng**, sinh ra để minh hoạ bài học. Nó cho thấy *cách đo*,
> không chứng minh chia theo context luôn thắng. Bước 4 dạy cách chạy trên repo thật.

## 🔍 Vì sao vấn đề này xảy ra

Chia theo entity trông rất tự nhiên vì nó giống sơ đồ bảng. Nhưng một thay đổi nghiệp vụ hiếm khi đi theo bảng:

| Ticket "Khuyến mãi thứ Sáu" cần | Theo entity thuộc | Theo bounded context thuộc |
|---|---|---|
| Quy tắc khuyến mãi (`Promotion`) | ProductService | Ordering |
| Hạng thành viên (`UserTier`) | UserService | Ordering |
| Tính tổng tiền (`OrderPricing`) | OrderService | Ordering |

Nguyên tắc: **những thứ thay đổi cùng nhau, vì cùng một lý do, nên nằm cùng một chỗ.**

Coupling có nhiều loại. Lab này đo hai loại đầu:

| Loại | Câu hỏi | Đo bằng |
|---|---|---|
| **Thay đổi / deploy** | Sửa A có phải sửa và deploy B không? | Lịch sử commit |
| **Runtime** | Một request cần bao nhiêu service sống cùng lúc? | Số lượt gọi, số service |
| Dữ liệu | Ai đọc bảng của ai? | Lab 00, Lab 02 |
| Thời gian | A có phải chờ B trả lời ngay không? | Lab 08 |

**Service to cỡ nào?** Không tính bằng số dòng code. Đủ nhỏ để một team tự làm chủ, đủ lớn để phần lớn thay đổi nằm gọn bên
trong. Khi phân vân, **chọn thô hơn**: tách tiếp một service dễ hơn nhiều so với gom lại logic đã rải ra nhiều nơi.

```mermaid
flowchart LR
  subgraph entity["Theo entity: 1 ticket = 3 service"]
    P[ProductService<br/>Promotion]; U[UserService<br/>UserTier]; O[OrderService<br/>OrderPricing]
    O --- P; O --- U
  end
  subgraph context["Theo context: 1 ticket = 1 service"]
    Ord[Ordering<br/>Promotion + UserTier + OrderPricing]
  end
  entity ==> context
```

## 🛠️ Giải quyết

Làm trong `start/`. Chạy test bằng:

```powershell
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `ServiceMap.cs` | File thuộc service nào: prefix **dài nhất** thắng |
| 2 | `CouplingReport.cs` | Tính 3 chỉ số và độ mạnh của từng cặp service |
| 3 | `Pricing.cs` | `CoarsePricing`: một lượt gọi thay cho bảy |
| 4 | `data/map-by-context.json` + `docs/ADR-002…` | Thiết kế lại bản đồ, rồi viết ADR |

### 1. Chạy lại quá khứ trên kiến trúc tương lai

Mỗi commit cho biết những file **phải** đổi cùng nhau. Bản đồ service cho biết file thuộc về ai. Ghép hai thứ lại là biết ticket
cũ sẽ tốn bao nhiêu service nếu ta đã tách như vậy.

```powershell
dotnet run --project src/ShopFlow.Coupling -- coupling
```

Ba chỉ số, và vì sao cần cả ba:

- **Service mỗi thay đổi** (càng gần 1 càng tốt).
- **Tỉ lệ thay đổi nằm gọn trong một service.**
- **Service lớn nhất có mặt trong bao nhiêu % thay đổi.** Đây là chốt chống gian lận: gom tất cả vào một service thì hai chỉ số
  trên đạt điểm tuyệt đối, và ta quay về monolith.

Commit trên 30 file (format lại toàn bộ code) bị bỏ qua vì không nói gì về nghiệp vụ.

### 2. Độ mạnh của một cặp

`độ mạnh = số thay đổi đụng cả A và B ÷ số thay đổi đụng A hoặc B`

Chỉ đếm "đụng cả hai" thì cặp nào có service hay đổi cũng đứng đầu. Chia cho tổng để so công bằng.

### 3. Thiết kế lại bản đồ

Bản `map-by-context.json` trong `start/` mới sửa được một nửa. Đọc phần "changes together most often", mở các ticket của cặp đó
trong `git-log.txt`, rồi hỏi: *hai phần này đổi vì cùng một lý do phải không?* Đạt khi `BoundaryDecisionTests` xanh.

Đáp án không duy nhất. Bản đồ khác của bạn mà qua test **và** bảo vệ được trong ADR thì vẫn đúng.

### 4. Chạy trên repo thật của bạn

Công cụ chỉ chạy `git log`, không ghi gì vào repo. `auto:2` coi hai cấp thư mục đầu là "service":

```powershell
dotnet run --project src/ShopFlow.Coupling -- coupling --git "C:\duong-dan\repo" --map auto:2
```

Kết quả chỉ đáng tin khi commit nhỏ và theo từng ticket. Repo gộp cả tuần vào một commit sẽ cho kết quả vô nghĩa.

## ⚖️ So sánh phương án

| Cách chia | Hợp khi | Cái giá |
|---|---|---|
| Theo entity / bảng | Gần như không bao giờ | Service chỉ còn là CRUD, nghiệp vụ nằm rải rác |
| Theo tầng kỹ thuật (UI, logic, DB) | Không nên | Mọi tính năng đều đi qua mọi team |
| Theo use case (`CheckoutService`) | Workflow lớn, nhiều bước | Dễ thành "service điều phối tất cả" |
| **Theo bounded context / subdomain** | Mặc định | Phải hiểu nghiệp vụ; phải chấp nhận nhiều model cho một khái niệm |
| Tách tiếp vì tải, bảo mật, độ sẵn sàng | Có số đo chứng minh nhu cầu khác nhau | Thêm lượt gọi mạng |

**Khi nào không cần:** một team, một nhịp release thì chỉ cần **module** với ranh giới rõ trong modular monolith (BeginDDD Lab 27).
Công cụ này vẫn dùng được để kiểm tra ranh giới module.

## 💥 Break & Fix

### Break: tách Pricing khỏi Ordering quá sớm

Lý do nghe hợp lý: "giá là domain quan trọng, phải là service riêng". Chạy trong `solution/`:

```powershell
dotnet run --project src/ShopFlow.Coupling -- coupling --map data/map-pricing-split.json
```

Cặp Ordering–Pricing có độ mạnh **31%**, cao gấp ba cặp kế tiếp. Về runtime, mỗi lời gọi method cũ trở thành một lời gọi HTTP:
3 dòng hàng + khuyến mãi + hạng + coupon + phí ship = **7 lượt gọi cho một tổng tiền**.

```powershell
dotnet run -c Release --project src/ShopFlow.Coupling -- chatty --delay 1
```

### 📏 Số đo

Coupling theo lịch sử mô phỏng, 70 thay đổi:

| Bản đồ | Service / thay đổi | Gọn trong 1 service | Service lớn nhất |
|---|---|---|---|
| Theo entity | 1,87 | 41% | 63% |
| Context, tách Pricing | 1,24 | 80% | 27% |
| **Context (ADR-002)** | **1,11** | **91%** | 41% |

Tính tiền một giỏ hàng, đo thật 2.000 lần trên máy này (Kestrel và client trong cùng process, gọi nối tiếp):

| Thiết kế | Lượt gọi | p50 loopback | p50 với 1 ms mạng giả lập | p99 với 1 ms |
|---|---|---|---|---|
| Tách, 7 lượt gọi | 7 | 0,98 ms | **7,55 ms** | 7,91 ms |
| Tách, 1 lượt gọi thô | 1 | 0,18 ms | 1,11 ms | 1,33 ms |
| Gộp vào Ordering | 0 | < 0,01 ms | < 0,01 ms | < 0,01 ms |

Độ trễ mạng cộng dồn theo **số lượt gọi**, không theo lượng dữ liệu. Trên loopback mọi thứ trông ổn, nên lỗi này thường chỉ lộ
ra khi lên môi trường thật.

### Fix

1. **Gộp lại** (đã chọn): giá, coupon và hạng là một phần của quyết định đặt hàng.
2. Nếu thật sự phải tách: API thô `POST /quotes` nhận cả giỏ hàng. Runtime đỡ hẳn, nhưng **coupling khi thay đổi vẫn 31%**. API
   tốt không chữa được ranh giới sai.

## 🔭 Quan sát

- `coupling`: nhìn cặp đứng đầu, không nhìn trung bình. Một cặp mạnh là ứng viên để gộp hoặc vẽ lại đường biên.
- `calls`: số lượt gọi, số service và độ sẵn sàng **ước tính** của từng luồng (giả định mỗi service 99,9%, 1 ms mỗi lượt gọi).

| Checkout | Lượt gọi | Service cần sống | Độ sẵn sàng ước tính |
|---|---|---|---|
| Theo entity | 10 | 5 | 99,50% |
| Tách Pricing | 9 | 4 | 99,60% |
| ADR-002 | 2 | 3 | 99,70% |

- Trên hệ thật: đếm số PR phải merge cùng lúc ở nhiều repo, và số span con của một trace checkout (Lab 20).

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 13/13 xanh.
- [ ] Giải thích được vì sao cần chỉ số "service lớn nhất".
- [ ] Bản đồ của bạn đạt ≥ 90% thay đổi gọn trong một service và không cặp nào từ 15% trở lên.
- [ ] Đo được 7 lượt gọi so với 1 lượt gọi trên máy mình.
- [ ] ADR-002 có mục "mất gì" và "khi nào xem lại".
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

## 🎤 Góc phỏng vấn

<details><summary>1. Bạn quyết định ranh giới service thế nào?</summary>

Bắt đầu từ nghiệp vụ: subdomain và bounded context (Event Storming). Sau đó kiểm chứng bằng dữ liệu: lịch sử commit cho biết phần nào
đổi cùng nhau, trace cho biết phần nào gọi nhau nhiều. Cuối cùng xét yếu tố phi chức năng: team, tải, bảo mật. Phân vân thì chọn thô.
</details>

<details><summary>2. Một microservice nên to cỡ nào?</summary>

Đủ nhỏ cho một team tự xây, test, deploy; đủ lớn để đa số thay đổi không ra khỏi nó. Dấu hiệu quá nhỏ: hai service luôn deploy cùng
nhau, hoặc gọi nhau nhiều lần trong một request. Số dòng code không phải tiêu chí.
</details>

<details><summary>3. Khi nào nên gộp hai service?</summary>

Khi chúng đổi cùng nhau thường xuyên, gọi nhau dồn dập, cần transaction chung, và cùng một team sở hữu. Gộp là sửa thiết kế, không
phải thất bại.
</details>

<details><summary>4. Hai service gọi nhau 7 lần mỗi request. Bạn sửa thế nào?</summary>

Trước hết hỏi ranh giới có đúng không: nếu chúng cũng hay đổi cùng nhau thì gộp. Nếu ranh giới đúng thì đổi sang API thô, gửi cả ngữ
cảnh trong một lần, hoặc cho bên gọi giữ bản sao dữ liệu ít đổi qua event.
</details>

<details><summary>5. "Product" nên thuộc service nào?</summary>

Không một service nào sở hữu cả khái niệm. Catalog giữ mô tả và ảnh, Inventory giữ tồn kho, Shipping giữ cân nặng, Ordering giữ giá
bán. Chúng nối với nhau bằng mã SKU.
</details>

**STAR mẫu:** *S* — bản tách theo entity khiến 59% ticket cũ đụng từ hai service. *T* — tìm ranh giới để đa số ticket chỉ cần một
team. *A* — viết công cụ chạy lại lịch sử commit trên từng bản đồ, vẽ lại theo bounded context, thử rồi loại phương án tách Pricing vì
cặp đó đổi cùng nhau 31% và cần 7 lượt gọi. *R* — 91% thay đổi gọn trong một service, checkout từ 10 còn 2 lượt gọi, quyết định ghi
trong ADR. *(Khi kể trong phỏng vấn, hãy thay bằng số liệu từ dự án thật của bạn.)*

## 📚 Đọc thêm

- ⭐ [Identify microservice boundaries](https://learn.microsoft.com/en-us/azure/architecture/microservices/model/microservice-boundaries) — đi từ bounded context, aggregate tới service, và danh sách tiêu chí kiểm tra.
- ⭐ [Decompose by subdomain](https://microservices.io/patterns/decomposition/decompose-by-subdomain.html) — vì sao chia theo subdomain thì ổn định; nguyên tắc Common Closure.
- [Microservices – Fowler & Lewis](https://martinfowler.com/articles/microservices.html) — đọc mục "Organized around Business Capabilities" và "Smart endpoints and dumb pipes".

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `NotImplementedException: TODO Lab 01 (n)` | Chưa làm TODO | Theo bảng ở 🛠️ |
| `ProductPrice.cs` vẫn thuộc Catalog | Lấy prefix khớp **đầu tiên** | Sắp theo độ dài giảm dần rồi mới lấy |
| Test "không gian lận" đỏ | Gom quá nhiều vào một service | Tách phần ít đổi cùng nhau ra |
| Repo thật ra 100% ở mọi cặp | Commit quá to hoặc quá ít commit | Chọn repo có commit theo ticket, chỉnh `--max-files` |
| `address already in use` khi chạy `chatty` | Cổng 5110 đang bận | Tắt lần chạy trước |
| Độ trễ giả lập 1 ms đo ra 10–15 ms | `Task.Delay(1)` trên Windows chờ tới nhịp đồng hồ kế tiếp | Lab dùng busy-wait; đừng dùng `Task.Delay` để giả lập độ trễ nhỏ |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
