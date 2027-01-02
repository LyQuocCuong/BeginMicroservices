# Lab 34 — GraphQL Federation: "Mỗi màn hình mới lại xin thêm một endpoint BFF"

> Module 7 – Challenge kiến trúc · 🔹 · ~3 giờ · Yêu cầu: xong Lab 06 và Lab 16, Docker · Jira: [`TECH-248`](https://henryit.atlassian.net/browse/TECH-248)

## 🎫 Ticket

**SF-4401** · Người yêu cầu: **Linh (Frontend)** · Ưu tiên: **High**

> **Linh (Frontend):** kiosk cần trang đơn hàng giống web, chỉ bớt hai field. Mình xin endpoint mới từ thứ Ba tuần trước.
> **An (BFF):** mình đang giữ 60 endpoint cho 4 client. Cái của bạn đứng thứ chín trong hàng.
> **Vy (Catalog):** hay cho client tự chọn field đi? GraphQL làm được mà.
> **Khoa (SRE):** "client tự viết query, server tự chạy"… Câu này nghe như một sự cố đang chờ tới lượt.

**Nhiệm vụ:** màn hình mới không phải chờ endpoint mới, mỗi team vẫn giữ dữ liệu của mình, và Khoa vẫn ngủ được.

## 🔍 Vì sao vấn đề này xảy ra

Mở `start/src/ShopFlow.Web.Bff/BffApp.cs`. Hai endpoint `/web/order-page` và `/mobile/order-list` gọi cùng những service, ghép cùng kiểu, chỉ khác vài field. Code đó viết tốt. Vấn đề là **ai quyết định hình dạng dữ liệu**: người cần nó là Linh, người phải viết nó là An.

GraphQL chuyển quyền đó cho client. Với nhiều service thì có thêm một câu hỏi: ai giữ schema? Nếu là một team ở giữa, ta chỉ đổi chỗ xếp hàng. **Federation** trả lời: mỗi team giữ phần của mình, một công cụ ghép lại.

```mermaid
flowchart LR
  W[Web] & M[Mobile] & K[Kiosk] & P[Đối tác] --> G["Gateway<br/>đọc gateway.far"]
  G --> C["Catalog<br/>Product: name, price"]
  G --> O["Ordering<br/>Order, Product: boughtTogether"]
  G --> I["Inventory<br/>Product: available"]
```

Cùng một `Product`, ba chủ. Client không biết điều đó.

## 🛠️ Giải quyết

Vào `start/`:

```powershell
.\lab.ps1 up
```

Cửa sổ thứ hai:

```powershell
.\lab.ps1 look
```

`look` mở mỗi trang một lần và đếm số câu SQL phía sau. Trong `start/`, danh sách đơn tốn **30** câu SQL ở Catalog, và các trang cần số tồn kho thì hỏng.

| TODO | File | Việc |
|---|---|---|
| 1 | `Catalog/ProductQueries.cs` | DataLoader: 30 sản phẩm, một câu SQL |
| 2 | `Inventory/Product.cs` | Inventory góp `available` vào `Product` |
| 3 | `Ordering/OrderTypes.cs` | Một service chết không kéo theo cả trang |
| 4 | `Ordering/OrderTypes.cs` | Không ai đọc được đơn của người khác |
| 5 | `Graph/GraphApp.cs` | Client của ta chỉ chạy query đã đăng ký |
| 6 | `Graph/GraphApp.cs`, `Ordering/OrderTypes.cs` | Giới hạn cho người được tự viết query |

Sau mỗi TODO: Ctrl+C ở cửa sổ thứ nhất rồi `up` lại. Lệnh này xuất schema của từng service và ghép lại.

### Bước 1: N+1 (TODO 1)

Gateway đưa 30 mã sản phẩm cho Catalog trong một request. Nhưng resolver chạy **cho từng sản phẩm**, nên thành 30 câu `SELECT`. Không ai viết vòng lặp nào cả; nó nằm trong cách GraphQL chạy.

**DataLoader** gom mọi mã được hỏi trong request rồi hỏi database một lần:

```csharp
[DataLoader]
public static async Task<IReadOnlyDictionary<int, Product>> GetProductByIdAsync(IReadOnlyList<int> ids, Database db, CancellationToken ct) => ...
```

### Bước 2: một kiểu, ba chủ (TODO 2)

Inventory không biết tên hay giá. Nó chỉ nói: "tôi cũng có `Product`, khoá là `id`, và tôi góp `available`".

```csharp
public sealed record Product(int Id) { public async Task<int?> GetAvailableAsync(...) => ...; }

[Lookup, Internal]
public static Product? GetProductById(int id) => new(id);
```

- `[Lookup]`: cửa để **gateway** vào, với mã mà service khác đã đưa.
- `[Internal]`: client không thấy cửa này.

Ordering cũng vậy: nó chỉ trả "đây là sản phẩm 42", không gọi ai. Gateway đi lấy phần còn lại.

### Bước 3: một ký tự giữ cả trang (TODO 3)

Dừng Catalog rồi chạy `look`:

```powershell
Stop-Process -Name ShopFlow.Catalog
```

Danh sách đơn không chỉ mất tên sản phẩm mà mất hẳn: `"data": null`. Vì schema nói `product: Product!`, tức là "không bao giờ null". Khi không lấy được tên, GraphQL phải xoá cái chứa nó, rồi cái chứa cái đó, lên tới gốc.

Đổi thành `Product?`. Quy tắc dễ nhớ: **thứ gì đến từ service khác thì nullable.**

### Bước 4: quyền nằm ở dữ liệu (TODO 4)

`orderById(id: 2)` trả đơn của người khác. Chặn ở gateway thì chỉ chặn được *một* đường. Trong graph, cùng một đơn có nhiều đường đi tới, và ngày mai có thêm đường nữa. Kiểm ở nơi đọc dữ liệu thì đường nào cũng qua.

### Bước 5: query là code của ta (TODO 5)

Web, mobile, kiosk là code của ShopFlow. Ta biết trước mọi query của chúng, vậy không có lý do gì để nhận query lạ. Mỗi màn hình là một file trong `operations/`, client chỉ gửi mã (hash) của file:

```text
POST /graphql/persisted/{hash}/OrderPage     {"variables": {"orders": 10}}
```

Đây gọi là **trusted documents** (tên cũ: persisted queries). Giờ màn hình của Linh là **một file `.graphql` trong một pull request**, không phải một endpoint.

Đối tác thì khác: họ viết query của họ. Ai có khoá mới được, và bước 6 dành cho họ.

### Bước 6: giới hạn, và giới hạn mà ta quên (TODO 6)

Có người đã tắt hết bảo vệ mặc định: "bật lên thì trang đơn hàng bị từ chối". Đúng là bị từ chối, vì một danh sách **không ghi kích thước** được tính là *vô hạn*:

```text
"The maximum allowed field cost was exceeded."   "fieldCost": "Infinity"
```

Cách sửa là nói cho gateway biết (`[ListSize]`), không phải tắt. Khi đó nó tính được giá **trước khi** gọi ai. Mỗi tầng `boughtTogether(first: 10)` nhân mười:

| Query | Chi phí | Giới hạn 1.000 |
|---|---|---|
| Trang đơn hàng của web | 660 | qua |
| 50 sản phẩm, 1 tầng | 510 | qua |
| 2 tầng | 6.010 | từ chối |
| 3 tầng | 61.010 | từ chối |

Ba giới hạn, mỗi cái canh một thứ khác nhau: **chi phí** là việc của các service, **độ sâu** là hình dạng query, và **`MaxExpandedNodes`** là việc của *chính gateway* khi nó tính xem nên hỏi ai trước. Cái thứ ba mặc định không có. Break & Fix 3 cho thấy vì sao nó đáng sợ nhất.

### 📏 Số đo

Đo ngày 2027-01-02 trên laptop. Năm process, mỗi cái bị giới hạn 512 MB heap và 2 CPU như một pod nhỏ. 2.000 sản phẩm, 20.000 đơn.

| | `start/` | `solution/` |
|---|---|---|
| SQL ở Catalog cho danh sách 10 đơn | 30 | **1** |
| Query sâu 5 tầng, 180 ký tự, mỗi giây một lần | **Ordering hết bộ nhớ và chết** (3/3 lần); khách: 0% thành công sau đó | bị từ chối trong tối đa 21 ms; khách 100% |
| Query rẻ mà khó lập kế hoạch, 1.296 ký tự | – | khách p95 10 ms (tắt giới hạn thứ ba: **3.365 ms**) |

So với BFF viết tay, cùng trang đơn hàng, 200 request mỗi giây, cả hai đều tốn 4 câu SQL:

| | p50 | p95 |
|---|---|---|
| BFF | 4,1–6,0 ms | 6,4–67,6 ms |
| Graph | 6,0–6,5 ms | 8,6–23,6 ms |

Tám lượt đo mỗi bên. Một lượt của graph bị bỏ ra ngoài bảng (p50 38,5 ms, p95 1.462 ms); lúc đó máy đang chậm, và nó không lặp lại. p95 dao động theo máy nhiều hơn theo kiến trúc, nên kết luận chỉ là: **graph chậm hơn khoảng 1–2 ms ở p50**. Đổi lại là không phải viết endpoint.

## ⚖️ So sánh phương án

| | BFF REST (Lab 06) | Một server GraphQL | Federation | OData / `?fields=` |
|---|---|---|---|---|
| Màn hình mới | chờ một endpoint | thêm một query | thêm một query | thêm tham số |
| Ai giữ schema | team BFF | một team, một lần deploy | từng team | từng service |
| Ghép nhiều service | viết tay | viết tay, một chỗ | gateway tự lo | client tự lo |
| Cache HTTP, CDN | dễ | khó, trừ khi dùng trusted documents | như bên trái | dễ |
| Kiểu tấn công mới | ít | query đắt | query đắt, kế hoạch đắt | ít |
| Phải vận hành thêm | BFF | một server | gateway, bước ghép schema, kiểm query | không |

**GraphQL và BFF không loại trừ nhau.** Đăng nhập bằng cookie cho trình duyệt (Lab 16) vẫn cần BFF. Nó đứng trước gateway, và giờ chỉ còn vài chục dòng.

**Khi nào không cần:**

- **Một hoặc hai client, do cùng một team viết.** Vài endpoint REST rẻ hơn mọi thứ trong lab này.
- **Service gọi service.** Bên gọi biết rõ mình cần gì. Dùng gRPC (Lab 05) hoặc event.
- **Một team giữ tất cả.** Dùng một server GraphQL bình thường. Federation chia việc cho *nhiều team*, không làm gì nhanh hơn.
- **Upload file, báo cáo lớn, webhook.** HTTP thường làm tốt hơn.

## 💥 Break & Fix

Làm trong `solution/`, trừ bài 1.

1. **180 ký tự.** Trong `start/` (chưa làm TODO 6), chạy `.\lab.ps1 attack deep`. 50 khách mỗi giây xem đơn, và một người gửi mỗi giây một query nhỏ. Đoán trước: ai chết, và khách thấy gì?

   <details><summary>Kết quả</summary>

   ```text
   before     250 requests, 100.0 % good, p95    16.7 ms
   attack     500 requests,  10.6 % good, p50 5,008.7 ms
   after      400 requests,   0.0 % good, p50 5,008.3 ms
   ```

   Ordering in `Out of memory.` rồi thoát. Năm tầng, mỗi tầng nhân mười: 5 triệu sản phẩm. Mỗi request của kẻ tấn công đều kết thúc sau 5 giây vì **timeout của gateway, nhưng timeout không cứu Ordering**: lúc đó nó đã ôm đủ dữ liệu để chết.

   `start/` không tự bật lại service chết. Trên Kubernetes pod sẽ lên lại, rồi chết tiếp ở giây kế.
   </details>

2. **Dòng cấu hình chỉ là lời ước.** Xoá dòng `.UsePersistedOperationPipeline()`, giữ nguyên `OnlyAllowPersistedDocuments = true`. Chạy `up`, rồi gửi một query lạ không có khoá.

   <details><summary>Kết quả</summary>

   Query lạ chạy bình thường, `200 OK`. Query *có đăng ký* thì lại bị từ chối (`HC0015`). Cấu hình ghi "chỉ cho phép…", nhưng pipeline mặc định không có bước nào đọc nó.

   Trang hướng dẫn của Fusion nói gateway không cần dòng này. Với cách ghép của lab (16.8.3, kho query tự viết, không dùng dịch vụ Nitro) thì cần. **Bài học không phải là dòng code**, mà là: một luật bảo mật chưa có test *thử vi phạm* thì coi như chưa có. Xem `A_query_that_we_do_not_know_does_not_run`.
   </details>

3. **Rẻ mà đắt.** Trong `GraphApp.cs`, đổi `1_000` của `Planner:MaxExpandedNodes` thành `int.MaxValue`, chạy `up`, rồi `.\lab.ps1 attack cheap`. Query này qua được giới hạn chi phí và độ sâu.

   <details><summary>Kết quả</summary>

   Khách: p50 từ 9,7 ms lên **1.192 ms**, p95 **3.365 ms**. Gateway ngốn 623 MB. Và **không service nào nhận được một câu SQL nào.**

   14 field cạnh nhau, mỗi field đi được qua nhiều đường giữa ba service. Gateway thử các cách kết hợp để tìm kế hoạch tốt nhất, và số cách tăng theo luỹ thừa. Kẻ tấn công đổi một con số trong mỗi query để không trúng cache kế hoạch.

   Giới hạn chi phí đo *việc của service*, nên không thấy gì. Có giới hạn thứ ba thì bị chặn sau khoảng 0,3 giây, còn mọi trang thật vẫn chạy. Trusted documents miễn nhiễm với cả bài 1 lẫn bài này.
   </details>

4. **Tối ưu một dòng.** Tài liệu có mục gộp các request giống nhau đang chạy. Nghe rất hợp lý. Bật nó trong `GraphApp.cs`:

   ```csharp
   builder.Services.AddHttpClient("fusion").AddRequestDeduplication().AddHeaderPropagation().AddServiceDiscovery();
   // và trong ModifyRequestOptions:
   o.AnnotateOperationKind = true;
   ```

   Chạy test.

   <details><summary>Kết quả và cách sửa</summary>

   `Customers_who_ask_at_the_same_moment_get_their_own_orders` đỏ. Khi tôi cho 50 khách mở danh sách đơn cùng lúc, **46 tới 48 người thấy đơn của người khác**.

   Mọi khách gửi cùng một query. Bộ gộp chỉ phân biệt người dùng bằng header `Authorization` và `Cookie`; lab này dùng `X-Customer-Id`. Cách sửa: thêm header đó vào `HashHeaders`. Chạy thử với một người thì không bao giờ thấy lỗi này.

   Đây là lỗi chung của mọi cache: **khoá phải chứa tất cả những gì làm câu trả lời khác đi.**
   </details>

5. **Hai team, một field.** Thêm `public string Name => "?";` vào `Product` của Inventory, rồi chạy `.\lab.ps1 export` và `.\lab.ps1 compose`. Sau đó bỏ nó đi, và thử *xoá* `name` khỏi `schema.graphqls` của Catalog, rồi `compose`.

   <details><summary>Kết quả</summary>

   Lần đầu bước ghép từ chối:

   ```text
   [ERR] The field 'Product.name' in schema 'Inventory' must be shareable. (INVALID_FIELD_SHARING)
   ```

   Lần thứ hai bước ghép **xanh**, và cả bốn trang đều hỏng. Graph thiếu `name` vẫn là một graph hợp lệ. Chỉ các file trong `operations/` mới biết ai đang dùng nó; đó là lý do CI kiểm từng file trên graph mới (`A_field_that_a_phone_still_uses_cannot_disappear_unseen`).

   Dọn dẹp bằng `.\lab.ps1 export`.
   </details>

6. **Catalog chết.** Khi `up` đang chạy: `Stop-Process -Name ShopFlow.Catalog`. So `http://localhost:5344/web/order-page` với danh sách đơn qua graph.

   <details><summary>Kết quả</summary>

   BFF: `500`. Graph: `200`, đủ 10 đơn, đủ trạng thái, chỉ thiếu tên sản phẩm. Không ai viết code cho trường hợp này, nó đến từ dấu `?` ở bước 3.

   Cả hai đều mất khoảng 4 giây, vì cả hai đều chờ nối tới một cổng không ai nghe. Timeout ngắn và circuit breaker của Lab 07 vẫn cần ở đây.
   </details>

## 🔭 Quan sát

Hỏi giá của một query mà không chạy nó:

```powershell
$q = '{ "query": "{ products(first: 50) { boughtTogether(first: 10) { id } } }" }'
$h = @{ 'X-Partner-Key' = 'demo-key-acme'; 'GraphQL-Cost' = 'validate' }
Invoke-RestMethod http://localhost:5340/graphql -Method Post -ContentType 'application/json' -Headers $h -Body $q | ConvertTo-Json -Depth 5
```

Những thứ khác với REST trên dashboard:

| Xem gì | Vì sao |
|---|---|
| Lỗi theo **mã trong nội dung** (`HC0047`…), không theo HTTP status | Mất một phần dữ liệu vẫn là `200 OK` |
| Độ trễ theo **tên query** | Mọi request đều là `POST /graphql`, một đường p95 chung không nói lên gì |
| Số câu SQL trên mỗi request | N+1 quay lại thì số này tăng trước khi khách thấy chậm |
| Chi phí theo đối tác | Để giới hạn theo tổng chi phí, không chỉ theo số request |

## ✅ Kiểm chứng

```powershell
dotnet run --project tests/ShopFlow.Lab34.Tests
```

`solution/`: **28/28 xanh**. `start/`: 19 đỏ, 9 xanh. Cần Docker: test chạy PostgreSQL thật, ghép graph bằng công cụ thật, mất khoảng 10 giây.

Lab xong khi `look` chỉ ra một câu SQL ở Catalog cho danh sách đơn, `attack deep` và `attack cheap` đều để khách ở 100%, và bạn thêm được một màn hình mới bằng đúng một file `.graphql`.

**Chỗ lab đơn giản hoá:** `X-Customer-Id` đóng vai một token đã được gateway kiểm (Lab 16); thật thì không bao giờ tin header này từ ngoài vào. Khoá đối tác nằm trong file cấu hình; thật thì ở Vault (Lab 28). Graph chỉ đọc, việc đặt hàng vẫn đi qua API cũ ([ADR-035](solution/docs/ADR-035-one-graph.md)).

## 🎤 Góc phỏng vấn

<details><summary>1. Khi nào GraphQL là lựa chọn sai?</summary>

Khi không có nhiều client cần nhiều hình dạng dữ liệu khác nhau. Một web, một team: REST rẻ hơn. Service gọi service: gRPC hoặc event. Cần CDN cache mạnh cho nội dung công khai: REST dễ hơn. Và khi team chưa sẵn sàng lo giới hạn chi phí, N+1 và kiểm query, vì đó là phần việc đi kèm chứ không phải tuỳ chọn.
</details>

<details><summary>2. Federation giải quyết việc gì mà một server GraphQL không làm được?</summary>

Quyền sở hữu. Nhiều team đổi và deploy phần của mình độc lập, trong khi client vẫn thấy một API. Nó không nhanh hơn: có thêm một chặng mạng và một gateway phải trực. Một team thì không cần.
</details>

<details><summary>3. N+1 trong GraphQL là gì, sửa thế nào?</summary>

Resolver chạy cho từng phần tử, nên danh sách 30 dòng thành 30 câu SQL. DataLoader gom các khoá trong cùng request rồi hỏi một lần, và bỏ khoá trùng. Trong lab: 30 xuống 1. Với federation còn một tầng nữa: gateway cũng phải gom mã khi gọi subgraph. Tôi canh nó bằng test đếm số câu SQL.
</details>

<details><summary>4. Bảo vệ một API GraphQL thế nào?</summary>

Tách hai loại khách. Client của mình: chỉ chạy query đã đăng ký, khi đó gần hết các kiểu tấn công biến mất. Bên ngoài: cần khoá, giới hạn chi phí tính trước khi chạy, độ sâu, phân trang, giới hạn việc lập kế hoạch, timeout, rồi giới hạn tốc độ theo chi phí. Timeout một mình không đủ: trong lab, service hết bộ nhớ trước khi timeout kịp có ích.
</details>

<details><summary>5. Kiểm quyền ở gateway hay ở subgraph?</summary>

Gateway kiểm *bạn là ai*. Subgraph kiểm *bạn được xem dòng này không*, vì chỉ nó biết dữ liệu, và vì một đối tượng có nhiều đường đi tới. Subgraph cũng không được mở ra ngoài; nếu không, mọi giới hạn ở gateway chỉ là lối đi vòng.
</details>

<details><summary>6. Một subgraph chết thì sao?</summary>

Tuỳ schema. Field nullable thì client nhận `null` và một lỗi kèm theo, phần còn lại vẫn dùng được. Non-null thì null lan lên tới gốc và mất cả trang. Nên nullable ở ranh giới giữa các service là quyết định về độ sẵn sàng, không phải về kiểu dữ liệu.
</details>

<details><summary>7. Xoá một field thì làm thế nào cho an toàn?</summary>

Đánh dấu deprecated, xem query nào còn dùng, chờ về 0, rồi xoá. Bước ghép schema không giúp được, vì graph thiếu field vẫn hợp lệ. Nhờ trusted documents tôi biết chính xác ai dùng field nào, kể cả app mobile bản cũ: query của các bản còn chạy phải được giữ trong danh sách.
</details>

**STAR mẫu:** *S* — bốn client, 60 endpoint BFF, mỗi màn hình mới chờ hơn một tuần. *T* — để client tự chọn dữ liệu mà không mở đường cho query phá hệ thống. *A* — ghép ba subgraph, mỗi team giữ field của mình; DataLoader; trusted documents cho client của mình, giới hạn chi phí cho đối tác; CI kiểm mọi query trên graph mới. Khi thử tấn công, tôi tìm ra một query hợp lệ làm gateway tự treo mà giới hạn chi phí không thấy. *R* — màn hình mới là một file, số câu SQL của danh sách đơn từ 30 về 1, query từng làm sập Ordering bị từ chối trong khoảng 20 ms. (Bối cảnh là của lab, số đo là thật trên laptop. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [GraphQL.org: Security](https://graphql.org/learn/security/) — các lớp bảo vệ, từ trusted documents tới chi phí. Ngắn, không gắn với hãng nào.
- ⭐ [GraphQL.org: Federation](https://graphql.org/learn/federation/) — đọc đoạn cuối "Is GraphQL Federation right for your application?". Chuẩn chung đang được viết ở [GraphQL Federation spec](https://graphql.github.io/graphql-federation-spec/draft/).
- [Fusion](https://chillicream.com/docs/fusion): [Entities and Lookups](https://chillicream.com/docs/fusion/entities-and-lookups) · [Field Ownership](https://chillicream.com/docs/fusion/field-ownership-and-sharing) · [Cost Analysis](https://chillicream.com/docs/fusion/cost-analysis) · [Request Limits](https://chillicream.com/docs/fusion/request-limits) · [First-Party API](https://chillicream.com/docs/fusion/guides/first-party-api) · [Performance Tuning](https://chillicream.com/docs/fusion/performance-tuning) (mục Security Model của phần gộp request là bài 4).
- [Hot Chocolate: DataLoader](https://chillicream.com/docs/hotchocolate/fetching-data/batching/dataloader).
- [GraphQL.org: Authorization](https://graphql.org/learn/authorization/) — vì sao quyền không nằm trong resolver.
- [OWASP: GraphQL Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/GraphQL_Cheat_Sheet.html) — danh sách để rà trước khi mở API.

## 🧯 Lỗi thường gặp

| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| Trang thật bị từ chối, `fieldCost: "Infinity"` | Một danh sách không ghi kích thước | `[ListSize]`, rồi `.\lab.ps1 export` |
| `The query request contains no document or no document id` (`HC0015`) | Thiếu `UsePersistedOperationPipeline()` | Break & Fix 2 |
| `Only persisted operations are allowed` (`HC0067`) | Query chưa đăng ký, và không có khoá đối tác | Thêm file vào `operations/`, khởi động lại gateway |
| Mã hash trên Windows khác với trên CI | Git đổi LF thành CRLF | Đổi về LF trước khi băm (`TrustedDocuments.Load`) |
| Sửa code mà graph không đổi | Gateway đọc `gateway.far`, không đọc code | `up` lại, hoặc `export` rồi `compose` |
| `Unexpected Execution Error`, không SQL nào chạy | Query vượt `MaxExpandedNodes` | Tách query, hoặc tăng giới hạn sau khi đo |
| `dotnet build` báo file bị khoá | Cửa sổ `up` còn chạy | Ctrl+C ở đó trước |

## 🧠 Quiz

[QUIZ.md](QUIZ.md) — 30 câu, đạt ≥ 25.

**Dọn dẹp:** Ctrl+C ở cửa sổ `up`, rồi `.\lab.ps1 down` xoá PostgreSQL của lab này.
