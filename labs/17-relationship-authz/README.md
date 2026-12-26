# Lab 17 — Phân quyền theo quan hệ: "Quản lý kho Hà Nội xem được đơn Sài Gòn"

> Module 3 – Bảo mật & kiểm thử · ~3 giờ · Yêu cầu: Lab 08 (outbox), Lab 16 (danh tính), Docker; nên ôn BeginAzureEntra Lab 07–09 · Jira: [`TECH-231`](https://henryit.atlassian.net/browse/TECH-231)

## 🎫 Ticket

**SF-4171** · Người yêu cầu: **Hà (quản lý kho Hà Nội)**, **Vy (Security)** · Ưu tiên: **High**

> **Hà:** tôi mở danh sách đơn thì thấy cả đơn của kho Sài Gòn. Tôi còn huỷ được nữa!
> **Vy:** tháng trước một quản lý nghỉ việc, hai ngày sau vẫn huỷ được đơn. Mỗi service tự viết một kiểu phân quyền, không ai trả lời được "người này làm được những gì".
> **Đại lý Thành Công:** chúng tôi muốn xem đơn của mình, kho nào xuất cũng được.

**Nhiệm vụ:** ai xem được gì phụ thuộc vào **quan hệ** (người – kho – vùng – đại lý). Quyền viết ở một chỗ, mọi service cùng hỏi chỗ đó. Thu hồi quyền phải có hiệu lực trong một khoảng thời gian **biết trước**.

## 🔍 Vì sao vấn đề này xảy ra

Lab 16 trả lời "ai đang gọi". Lab này trả lời "người đó được làm gì **với đúng đơn này**". Ordering chỉ biết người gọi "là quản lý kho". Role không nói là kho nào.

| Kiểu | Quyền phụ thuộc vào | Ví dụ | Đuối khi |
|---|---|---|---|
| **RBAC** | Vai trò | "Quản lý kho được huỷ đơn" | Cần nói *kho nào*: phải đẻ ra role `manager-hanoi`, `manager-saigon`, … |
| **ABAC** | Thuộc tính của người, vật, hoàn cảnh | "Trước 18:00", "đơn dưới 5 triệu" | Luật dài, khó trả lời "người này xem được những gì" |
| **ReBAC** | Quan hệ | "Giám đốc của vùng chứa kho xuất đơn này" | Phải có nơi giữ quan hệ, và giữ cho nó đúng |

**OpenFGA** là một bản mã nguồn mở theo ý tưởng **Zanzibar** của Google (nền phân quyền của Drive, YouTube, Calendar). Nó gồm hai phần:

- **Tuple** là sự thật: `user:ha` là `manager` của `warehouse:hanoi`. Hàng triệu dòng, thay đổi mỗi ngày.
- **Model** là luật: quản lý thì được huỷ đơn. Vài chục dòng, nằm trong Git, có test.

```mermaid
flowchart LR
  quan([quan]) -- director --> vn[region:vietnam]
  phuong([phuong]) -- director --> north[region:north]
  vn -- parent --> north
  north -- region --> hn[warehouse:hanoi]
  ha([ha]) -- manager --> hn
  hn -- warehouse --> o[order:10]
  dl[dealer:thanhcong] -- dealer --> o2[order:1353]
  dai([dai]) -- member --> dl
```

"`quan` huỷ được `order:10` không?" trở thành "có đường đi từ `quan` tới `order:10` không?". Có: vietnam → north → hanoi → đơn 10.

**Tách quyết định khỏi thực thi:** OpenFGA trả lời được hay không. Ordering vẫn là nơi chặn, và là nơi chọn mã lỗi.

```mermaid
sequenceDiagram
  participant S as Staff (ai làm ở đâu)
  participant F as OpenFGA
  participant O as Ordering (đơn)
  S->>S: đổi việc + ghi outbox (một transaction)
  S-->>F: RelationSync: ghi hoặc xoá tuple
  O->>F: ha can_view order:10?<br/>(kèm: đơn 10 xuất từ kho hanoi)
  F-->>O: được
```

## 🛠️ Giải quyết

Đứng ở thư mục lab, bật PostgreSQL và OpenFGA (khoảng 10 giây khi đã có image):

```powershell
docker compose up -d
```

Vào `start/`, chạy test. Lúc đầu 32/66 test đỏ (cảnh báo `CS9113` về `log` sẽ hết khi xong TODO 6):

```powershell
dotnet test
```

| TODO | File | Việc |
|---|---|---|
| 1 | `openfga/model.fga` | Từ quan hệ ra quyền |
| 2 | `ShopFlow.Access/AccessClient.cs` | Hỏi OpenFGA về một đơn |
| 3 | `AccessClient.cs`, `ShopFlow.Ordering/Program.cs` | Lọc danh sách theo quyền |
| 4 | `ShopFlow.Staff/RelationSync.cs` | Chép quan hệ sang OpenFGA, lặp lại không hỏng |
| 5 | `ShopFlow.Access/Decisions.cs` | Câu trả lời được phép cũ bao nhiêu |
| 6 | `Decisions.cs` | OpenFGA không trả lời thì sao |

Các nhân vật: `quan` (giám đốc cả nước), `phuong` (giám đốc miền Bắc), `ha` (quản lý kho Hà Nội), `minh` (nhân viên kho Hà Nội), `son` (quản lý kho Sài Gòn), `thu` và `dai` (quản trị viên và nhân viên của đại lý Thành Công).
Trong lab, header `X-User` nói người gọi là ai và **không ai kiểm tra**. Danh tính thật là việc của Lab 16.

### 1. Model: luật nằm ở một file

```text
type warehouse
  relations
    define region: [region]
    define manager: [user]
    define staff: [user, user with until]
    define can_cancel_orders: manager or director from region
```

- `[user]` là quan hệ **ghi trực tiếp**. `manager or …` là quyền **suy ra**, không ai ghi được.
- `director from region`: đi theo quan hệ `region` tới một vùng, rồi hỏi ai là `director` ở đó.
- Code chỉ hỏi `can_view`, `can_cancel`, không hỏi `manager`. Đổi luật thì sửa file này, không sửa service.
- `user with until` là một chút ABAC: người trực thay tới 18:00. Hết giờ thì OpenFGA tự thôi tính, không cần job dọn dẹp.

Test của model nằm ngay cạnh nó, trong `model.tests.fga.yaml`. Lệnh sau chạy test đó bằng công cụ `fga` trong Docker, và **chỉ phát hành khi xanh**. Đây là việc của pipeline, không phải của service lúc khởi động:

```powershell
dotnet run --project src/ShopFlow.Drill -- publish
```

Model không sửa được: mỗi lần phát hành là thêm một phiên bản. Service trong lab lấy phiên bản mới nhất ở câu hỏi đầu tiên rồi giữ nguyên tới khi khởi động lại. Ngoài đời, ghim model id trong cấu hình của từng service.

### 2. Hỏi về một đơn

Có 100.000 đơn. Chép hết sang OpenFGA thì phải đồng bộ thêm 100.000 sự thật mà Ordering **đã biết sẵn**. Thay vào đó Ordering gửi kèm chúng trong câu hỏi, gọi là **contextual tuple**: "đơn 10 xuất từ kho hanoi". OpenFGA dùng chúng cho đúng câu hỏi đó rồi quên.

- Câu hỏi nào cũng phải nói **bây giờ là mấy giờ** (`now`). Quên thì không phải "không được" mà là lỗi 400, và chỉ với người có quan hệ kèm hạn. Rất dễ lọt qua test.
- Không được xem thì trả **404**, giống hệt đơn không tồn tại. Trả 403 là tiết lộ rằng đơn đó có thật. Xem được mà không huỷ được thì mới 403.

Bật hai service ở hai cửa sổ (trong `start/`), rồi xem bảng ai làm được gì:

```powershell
dotnet run --project src/ShopFlow.Staff
```

```powershell
dotnet run --project src/ShopFlow.Ordering
```

```powershell
dotnet run --project src/ShopFlow.Drill -- who
```

Kết quả khi xong TODO 3 (bớt bốn người cho gọn):

```text
          Hanoi 10              Saigon 13             Thanh Cong 1353       newest orders
quan      see 200, cancel 204   see 200, cancel 204   see 200, cancel 204   cantho 20, danang 20, haiphong 20, hanoi 20, saigon 20
ha        see 200, cancel 204   see 404, cancel 404   see 404, cancel 404   hanoi 100
minh      see 200, cancel 403   see 404, cancel 404   see 404, cancel 404   hanoi 100
dai       see 404, cancel 404   see 404, cancel 404   see 200, cancel 403   cantho 20, danang 20, haiphong 20, hanoi 20, saigon 20
```

### 3. Lọc danh sách: hỏi về **kho**, không hỏi về đơn

"20 đơn mới nhất mà tôi được xem" là câu khó nhất của phân quyền, vì đơn nằm ở một database còn quyền nằm ở chỗ khác. Ba cách:

1. Lấy một trang đơn rồi hỏi từng đơn. Trang bị thủng, phải lấy thêm trang.
2. Hỏi OpenFGA mọi **đơn** được xem (`ListObjects`), rồi `where id = any(…)`.
3. Hỏi OpenFGA mọi **kho và đại lý** được xem, rồi `where warehouse = any(…) or dealer = any(…)`.

Lab chọn cách 3: kho thì ít, còn lọc, sắp xếp và phân trang là việc PostgreSQL làm tốt. Cái giá: câu SQL lặp lại một phần luật ("qua kho **hoặc** qua đại lý"). Test `List_and_check_agree` so danh sách với từng câu hỏi lẻ, để hai bên lệch nhau là đỏ ngay.

`ListObjects` trả về nhiều nhất 1.000 tên và **không báo** khi bị cắt. Vì vậy code ném lỗi khi chạm trần, thay vì đưa ra nửa danh sách.

### 4. Đồng bộ quan hệ bằng event

Staff là **nguồn sự thật**, OpenFGA giữ bản sao. Staff ghi thay đổi và ghi outbox trong một transaction (Lab 08), `RelationSync` mang đi theo đúng thứ tự. Bốn cái bẫy, đều thử thật với OpenFGA 1.23.1:

| Tình huống | OpenFGA trả lời | Cách xử lý |
|---|---|---|
| Ghi lại tuple đã có, xoá tuple đã mất (batch được gửi lần hai) | 400, hỏng **cả batch** | `OnDuplicateWrites.Ignore`, `OnMissingDeletes.Ignore` |
| Cùng một tuple hai lần trong một request | 400 | Chỉ giữ thay đổi **cuối cùng** của mỗi tuple |
| Gia hạn 18:00 thành 20:00 khi tuple cũ còn đó | 409, kể cả đã bật `Ignore` | Xoá trước, ghi sau |
| Một dòng mà model không hiểu | 400, chặn mọi thứ phía sau | Gửi từng dòng, để riêng dòng hỏng và báo động |

Bẫy cuối là lỗi bảo mật: một event hỏng không được phép giữ chân một lệnh **thu hồi quyền**.

Ai gọi được Staff là cho được quyền. Vì vậy chính Staff cũng hỏi OpenFGA (`can_assign`): giám đốc miền Bắc giao việc được ở kho Hà Nội, không được ở Sài Gòn. Không ai tự giao việc cho mình ở kho mình quản lý.

### 5 – 6. Câu trả lời cũ, và khi không có câu trả lời

Mỗi request hỏi OpenFGA một lần thì tốn vài ms và một phụ thuộc. Nhớ câu trả lời thì nhanh, nhưng **thời gian nhớ chính là thời gian người bị thu hồi vẫn còn quyền**. Nên chia theo mức thiệt hại:

| | `Freshness.Recent` (xem) | `Freshness.Now` (huỷ đơn, giao việc) |
|---|---|---|
| Câu trả lời được cũ | 10 giây | 0, kèm `HIGHER_CONSISTENCY` để đi qua cả cache **bên trong** OpenFGA |
| OpenFGA không trả lời | Dùng câu trả lời cũ, tối đa 5 phút, có ghi log | **503** |
| Chưa từng hỏi, và OpenFGA không trả lời | **503** | **503** |

"Không biết" không phải là "được", cũng không phải là "không được". 403 sẽ làm người dùng đi xin quyền mà họ đã có, còn 503 thì nói "thử lại sau".
Chỉ mất kết nối, quá chậm, 5xx và 429 mới tính là "không trả lời". Lỗi 400 là do code của mình, phải thành 500 cho dễ thấy.

### 📏 Số đo

Đo ngày 26/12/2026: Windows 11, 32 luồng CPU, bản Release, OpenFGA 1.23.1 và PostgreSQL 18.6 trong Docker trên cùng máy, 100.000 đơn:

```powershell
dotnet run -c Release --project src/ShopFlow.Drill -- price
```

"20 đơn mới nhất được xem", trung vị của 5 lần, bốn lượt chạy:

| | Hà: 1 trong 5 đơn | Dai: 1 trong 451 đơn | Kết quả đúng? |
|---|---|---|---|
| Lấy trang rồi hỏi từng đơn (`BatchCheck` 50) | 17 – 18 ms (lượt đầu 64 ms) | 1,4 giây (lượt đầu 5,7 giây) | Đúng |
| Hỏi mọi **đơn**, rồi SQL | 25 – 27 ms | 3,2 – 3,4 ms | Hà: **chỉ 1 trong 20** |
| **Hỏi mọi kho và đại lý, rồi SQL** | **2,0 – 2,3 ms** | **2,5 – 3,0 ms** | Đúng |

| Một câu hỏi, 20 câu cùng lúc | p50 | p95 | Câu/giây |
|---|---|---|---|
| Hỏi OpenFGA mỗi lần | 3,2 – 3,7 ms | 6,0 – 13,9 ms | 4.231 – 5.682 |
| Đã có câu trả lời trong bộ nhớ | dưới 0,01 ms | dưới 0,01 ms | hơn 1 triệu |

- Chép 100.000 đơn sang OpenFGA mất 6 – 10 giây. Chép thì nhanh, **giữ cho đúng** mãi mãi mới là phần đắt.
- Lượt đầu tiên chạy ngay sau khi tạo container và chậm hơn hẳn ở dòng `BatchCheck`. Chưa rõ nguyên nhân nên chỉ ghi lại.

## ⚖️ So sánh phương án

| | Luật trong code | OPA / Cedar | **OpenFGA / SpiceDB** |
|---|---|---|---|
| Luật nằm ở | Từng service | File policy, chạy cạnh service | Một model chung |
| Dữ liệu để quyết định | Service tự tìm | Phải gửi kèm hoặc nạp sẵn | **Engine giữ quan hệ** |
| "Người này xem được những gì?" | Tự viết SQL | Khó | `ListObjects`, `ListUsers` |
| Khi engine chết | Không có engine | Chạy ngay cạnh service, ít khi | Mọi service bị ảnh hưởng |
| Hợp khi | Một service, vài luật | Luật theo thuộc tính, hạ tầng, admission của Kubernetes | Chia sẻ, phân cấp, nhiều service cùng một mô hình quyền |

Hai loại engine hay đi cùng nhau: OpenFGA cho ứng dụng, OPA cho hạ tầng.

**Khi nào không cần OpenFGA:**

- Quyền chỉ theo vai trò, hoặc chỉ là "đơn của chính tôi": một điều kiện `where customer_id = @me` là đủ, và dễ đọc hơn mọi engine.
- Một service, một database: `IAuthorizationService` với resource (resource-based authorization của ASP.NET Core) đã tách được luật khỏi endpoint.
- Quyền chỉ phụ thuộc vào thứ có sẵn trong request (giờ, số tiền, claim): OPA, hoặc vài dòng C#.

**Tập trung hay phân tán?** Tập trung **luật và quan hệ**, phân tán **việc chặn**. Mỗi service tự hỏi và tự chặn, vì chỉ nó biết đơn 10 thuộc kho nào.

## 💥 Break & Fix

### Break 1: nhớ câu trả lời 5 phút

Có người thấy OpenFGA "chậm" nên tăng thời gian nhớ. Tắt Ordering, bật lại:

```powershell
$env:Access__CacheFor = "00:05:00"; dotnet run --project src/ShopFlow.Ordering
```

`revoke` thu hồi việc của Hà, đo tới lúc quyền cũ hết tác dụng (chờ tối đa 330 giây), rồi trả việc lại:

```powershell
dotnet run --project src/ShopFlow.Drill -- revoke 330
```

```text
before: see an order 200, Hanoi orders in the list: 50
quan takes the job away from ha: 202 after 11 ms
ha can no longer cancel an order  after   0.14 s
ha can no longer see an order     after 299.82 s
ha can no longer see the list     after 299.95 s
ha gets the job back: 202
```

Với cấu hình của lab (nhớ 10 giây), ba lần đo liên tiếp cho: huỷ đơn hết sau 0,05 – 0,11 giây, xem đơn hết sau 9,98 – 9,99 giây.

- **Huỷ đơn** hết gần như ngay, vì nó không dùng câu trả lời cũ. Phần còn lại là độ trễ của outbox (hỏi lại mỗi 200 ms).
- **Xem** thì còn được tới hết thời gian nhớ. Đây là **cửa sổ rủi ro**, và bạn phải nói được con số đó cho Security.
- Chiều ngược lại cũng vậy: người vừa được cấp quyền vẫn thấy 404 cho tới khi câu "không" cũ hết hạn.

**Fix:** đóng cửa sổ đó, bật lại Ordering như thường. Muốn ngắn hơn nữa thì Staff phát event "quyền của Hà đã đổi" và các service xoá câu trả lời của Hà (Lab 13).

### Break 2: hỏi OpenFGA mọi đơn được xem

Xem lại dòng `list the orders, then page` ở bảng số đo. Hà được xem 20.000 đơn, `ListObjects` trả về 1.000 đơn **bất kỳ**, và trang đầu chỉ đúng **1 trong 20** đơn. Không lỗi, không cảnh báo, và với đại lý nhỏ (221 đơn) thì kết quả lại đúng. Lỗi này lọt qua mọi bộ test có ít dữ liệu.

**Fix:** hỏi về thứ ít hơn (kho, đại lý). Khi không có thứ nào ít hơn, ví dụ kiểu Google Drive, tài liệu OpenFGA khuyên dựng chỉ mục riêng từ API `changes`, tìm kiếm trên đó, rồi kiểm tra lại từng kết quả.

### Break 3: OpenFGA chết

```powershell
dotnet run --project src/ShopFlow.Drill -- watch
```

Ở cửa sổ khác (thư mục lab), chạy `docker compose stop openfga`, đợi 10 giây rồi `docker compose start openfga`:

```text
   0.1 s  known order 200, new order 200, list 200, cancel 403
   6.3 s  known order 200, new order 200, list 200, cancel 503
   8.6 s  known order 200, new order 503, list 200, cancel 503
  16.3 s  known order 200, new order 200, list 200, cancel 403
```

- Kho vẫn xem được đơn đang làm và danh sách. Không ai huỷ được gì.
- Giá phải trả: ai vừa bị thu hồi quyền ngay trước sự cố có thể còn xem được tới 5 phút. ADR-018 ghi rõ ai đã chấp nhận điều này.
- Mỗi câu hỏi vẫn chờ tới 1 giây rồi mới bỏ cuộc. Ngoài đời thêm circuit breaker (Lab 07).
- Thay đổi ở Staff không mất: chúng nằm trong outbox và đi tiếp khi OpenFGA sống lại. Nhưng chính API giao việc cũng cần OpenFGA, nên nó trả 503.

**Cho qua hay chặn?** Cho qua (fail open) thì tắt được OpenFGA là mở được mọi cửa. Chặn hết thì kho đứng yên. Trả lời theo từng thao tác, đừng trả lời chung cho cả hệ thống.

### Break 4: ai đó ghi thẳng vào OpenFGA

OpenFGA trong lab không đòi đăng nhập. `byhand` ghi thẳng một tuple, biến một người lạ thành giám đốc cả nước:

```powershell
dotnet run --project src/ShopFlow.Drill -- byhand
```

```text
a tuple written by hand. friend sees order 13: 200
reconcile: {"removed":["user:friend director region:vietnam"],"added":[]}
friend cancels order 13: 404
```

Outbox chỉ mang đi những gì đi qua nó, nên không bao giờ phát hiện chuyện này. **Fix:** đối soát định kỳ với nguồn sự thật và báo động khi có khác biệt. Và khoá cửa: bật xác thực cho OpenFGA (`OPENFGA_AUTHN_METHOD`), chỉ `RelationSync` được ghi.

## 🔭 Quan sát

- **Độ trễ của outbox** là một phần của cửa sổ rủi ro. Staff báo ở `/sync`:

```powershell
curl.exe -H "X-User: quan" http://localhost:5272/sync
```

- `refused` lớn hơn 0 là phải xem ngay: có thay đổi quyền chưa bao giờ tới nơi. Phát hành nhầm model là mọi thay đổi vào đây. Sửa model rồi chạy đối soát.
- Metrics của OpenFGA ở <http://localhost:21712/metrics>: `grpc_server_handled_total` theo từng method và mã lỗi.
- Xem quan hệ đang có:

```powershell
docker exec sf17-postgres psql -U postgres -d openfga -c "select _user, relation, object_type, object_id from tuple"
```

- Log mỗi lần **thay đổi** kèm người làm. Mỗi lần dùng câu trả lời cũ là một cảnh báo.
- Dùng id không lộ danh tính trong tuple (`user:7f3a…`), đừng dùng email.

**Bẫy khi bật cache của OpenFGA.** Tài liệu khuyên bật cache khi chạy thật. Thử với 1.23.1: gửi `now` khác nhau ở mỗi câu hỏi thì cache **không bao giờ trúng**, vì context là một phần của câu hỏi. Muốn có ích thì làm tròn `now`, ví dụ tới 10 giây, và chấp nhận hạn trực thay lệch chừng đó.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 66/66 xanh.
- [ ] `who`: `ha` thấy 100 đơn Hà Nội, đơn 13 là `404`; `minh` huỷ thì `403`.
- [ ] `revoke`: huỷ đơn hết trong chưa tới 1 giây, xem hết trong khoảng 10 giây.
- [ ] Nói được vì sao lab không chép đơn sang OpenFGA.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (xoá container và dữ liệu của lab):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Phân quyền tập trung hay phân tán?</summary>

Luật và quan hệ tập trung, để mọi service hiểu "quản lý kho" giống nhau và để trả lời được "ai làm được gì". Việc chặn thì ở từng service, vì chỉ nó biết tài nguyên và chỉ nó đứng trước dữ liệu. Đổi lại, dịch vụ phân quyền thành phụ thuộc của mọi request, nên cần cache có giới hạn và cách xử lý khi nó chết.
</details>

<details><summary>2. RBAC, ABAC, ReBAC khác nhau thế nào?</summary>

RBAC hỏi vai trò, ABAC hỏi thuộc tính, ReBAC hỏi quan hệ giữa người và vật. Dấu hiệu RBAC đã đuối: tên role bắt đầu chứa tên kho hoặc tên khách hàng. ReBAC bao được RBAC. Phần phụ thuộc giờ hay số tiền thì thêm điều kiện.
</details>

<details><summary>3. Thu hồi quyền bao lâu thì có hiệu lực?</summary>

Cộng các đoạn lại: độ trễ đồng bộ từ nguồn sự thật, cộng thời gian nhớ ở service, cộng cache trong engine. Ở lab là khoảng 0,1 giây cho thao tác thay đổi và 10 giây cho thao tác xem. Tôi chia theo thiệt hại, không đặt một con số cho tất cả.
</details>

<details><summary>4. Dịch vụ phân quyền chết thì cho qua hay chặn?</summary>

Thao tác thay đổi thì chặn, trả 503. Thao tác xem có thể dùng câu trả lời gần đây trong vài phút, nếu bên nghiệp vụ và Security đồng ý. Không bao giờ cho qua một câu chưa từng hỏi, và không trả 403 cho "không biết".
</details>

<details><summary>5. Hiển thị danh sách đã lọc quyền thế nào khi có hàng triệu dòng?</summary>

Tìm một cấp cha có ít phần tử (kho, thư mục, tenant), hỏi engine danh sách cha, rồi để database lọc và phân trang. Kiểm tra từng dòng sau khi lấy trang chỉ hợp khi người dùng xem được gần hết. Lấy mọi id từ engine chỉ hợp khi số id nhỏ, và phải để ý trần kết quả.
</details>

<details><summary>6. Đồng bộ quyền sang OpenFGA mà event bị mất hoặc tới hai lần?</summary>

Outbox để không mất, xử lý theo thứ tự và idempotent để tới hai lần không sao. Thêm đối soát định kỳ, vì outbox không thấy những gì đi vòng qua nó.
</details>

<details><summary>7. "New enemy problem" là gì?</summary>

Tên trong bài báo Zanzibar cho lỗi sai thứ tự: xoá An khỏi thư mục rồi thêm tài liệu mới, nhưng câu kiểm tra dùng bản quyền cũ nên An đọc được tài liệu mới. Zanzibar đưa một token (zookie) để hỏi "ít nhất mới bằng lúc này". OpenFGA hiện cho chọn `HIGHER_CONSISTENCY` ở từng câu hỏi.
</details>

**STAR mẫu:** *S* — quản lý kho xem và huỷ được đơn của mọi kho; người nghỉ việc còn quyền hai ngày. *T* — quyền theo kho, vùng, đại lý, dùng chung cho nhiều service, thu hồi trong thời gian biết trước. *A* — đưa luật vào một model OpenFGA có test trong pipeline, đồng bộ quan hệ bằng outbox, lọc danh sách theo kho, chia thao tác thành hai mức độ mới, đối soát định kỳ. *R* — thu hồi có hiệu lực sau khoảng 0,1 giây với thao tác huỷ và 10 giây với thao tác xem; trang danh sách mất khoảng 2 ms thay vì 17 ms, và với đại lý nhỏ là 3 ms thay vì 1,4 giây.

## 📚 Đọc thêm

- ⭐ [Authorization concepts – OpenFGA](https://openfga.dev/docs/authorization-concepts) — RBAC, ABAC, ReBAC, Zanzibar.
- ⭐ [Search with permissions – OpenFGA](https://openfga.dev/docs/interacting/search-with-permissions) — ba cách lọc danh sách và khi nào dùng.
- ⭐ [Query consistency – OpenFGA](https://openfga.dev/docs/interacting/consistency) — hai mức nhất quán và các cache.
- [Contextual tuples – OpenFGA](https://openfga.dev/docs/interacting/contextual-tuples) — khi nào gửi kèm thay vì lưu.
- [Conditions – OpenFGA](https://openfga.dev/docs/modeling/conditions) — quan hệ có hạn.
- [Update tuples – OpenFGA](https://openfga.dev/docs/getting-started/update-tuples) — giới hạn 100, `on_duplicate`, `on_missing`.
- [Source of truth – OpenFGA](https://openfga.dev/docs/best-practices/source-of-truth) — dữ liệu nào nên ở đâu.
- [Immutable models – OpenFGA](https://openfga.dev/docs/getting-started/immutable-models) — vì sao ghim model id.
- [Policy engines vs relationship engines – OpenFGA](https://openfga.dev/docs/learn/policy-engine) — so với OPA và Cedar (viết bởi OpenFGA).
- [Authorization Cheat Sheet – OWASP](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html) — đóng theo mặc định, kiểm tra mọi request.
- [Resource-based authorization – ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/resource-based?view=aspnetcore-10.0) — đủ dùng khi chỉ có một service.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| `Not published: the model does not do what its tests say` | TODO 1 chưa xong | Đọc tên test đỏ, sửa `model.fga` |
| Ordering trả 503, log `There is no store 'shopflow' yet` | Chưa phát hành model | Chạy `publish` |
| Đã phát hành model mới mà service vẫn theo luật cũ | Service giữ model id từ câu hỏi đầu tiên | Khởi động lại service |
| 400 `… is missing context parameters '[now]'` | Câu hỏi thiếu giờ | Gửi `Context = Now()` ở **mọi** câu hỏi, cả `ListObjects` |
| 400 `cannot write a tuple which already exists` | Ghi lại tuple đã có | `OnDuplicateWrites.Ignore` |
| 409 `already exists with a different condition` | Đổi hạn mà chưa xoá tuple cũ | Xoá trước, ghi sau, trong hai request |
| 400 `relation … not found` | Tên quan hệ sai, hoặc sai model | Xem model id trong output của `publish` |
| Cấp quyền rồi mà vẫn 404 vài giây | Câu "không" cũ còn được nhớ | Đợi 10 giây |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
