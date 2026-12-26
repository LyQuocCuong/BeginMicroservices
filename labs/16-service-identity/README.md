# Lab 16 — Danh tính service: "Service nào trong mạng nội bộ cũng gọi được Payment"

> Module 3 – Bảo mật & kiểm thử · ~4 giờ · Yêu cầu: Lab 04 (gọi service khác), Docker; nên ôn BeginAzureEntra Lab 04–06, 12–13 · Jira: [`TECH-230`](https://henryit.atlassian.net/browse/TECH-230)

## 🎫 Ticket

**SF-4161** · Người yêu cầu: **Vy (Security)**, **anh Nam (kế toán)** · Ưu tiên: **Critical**

> **Vy:** tôi thử chiếm container của Notification. Lấy token của chính nó gọi thẳng Payment thì hoàn được tiền của bất kỳ đơn nào. Notification chỉ gửi email!
> **Vy:** token của khách thì bị chuyển nguyên qua mọi service. Service nào bị lộ log là kẻ xấu có chìa khoá mở cả công ty.
> **Anh Nam:** sổ hoàn tiền chỉ ghi "Ordering yêu cầu". Người nào yêu cầu thì không ai biết.

**Nhiệm vụ:** mỗi service tự kiểm tra mọi request; token chỉ mở được đúng một service; Payment luôn biết **người nào** muốn hoàn tiền và **service nào** đang hỏi.

## 🔍 Vì sao vấn đề này xảy ra

Ở ShopFlow, mọi token đều mang `aud: shopflow`, và mọi service đều chấp nhận `shopflow`. Chữ ký đúng, còn hạn, đúng nơi phát hành: vậy là qua cửa. Nhưng "token thật" không có nghĩa là "token được cấp **cho việc này**".

**Zero trust** nghĩa là: đứng trong mạng nội bộ không chứng minh được gì. Gateway kiểm tra rồi thì service phía sau vẫn kiểm tra lại, vì kẻ đã chiếm một container không đi qua gateway.

Một request phải trả lời được ba câu hỏi, và mỗi câu nằm ở một claim khác nhau:

| Câu hỏi | Claim | Ví dụ | Sai thì |
|---|---|---|---|
| Token này làm ra **cho tôi** à? | `aud` | `payment` | 401 |
| **Service** gọi tôi được xin việc này không? | `scope` (và `azp`: service nào) | `payments.refund` | 403 |
| **Người** đứng sau được làm việc này không? | `sub`, `roles` | `accountant` | 403 |

Vậy Ordering gọi Payment bằng token nào? Token của user thì `aud` là `ordering`, Payment không nhận. Token của riêng Ordering thì mất dấu người dùng. Lối ra là **token exchange** (RFC 8693): Ordering đưa token của user cho Keycloak và đổi lấy token mới.

```mermaid
sequenceDiagram
  participant N as Nam (kế toán)
  participant O as Ordering
  participant K as Keycloak
  participant P as Payment
  N->>O: hoàn đơn SF-1002<br/>aud=ordering, sub=Nam
  O->>K: đổi token này, tôi là Ordering<br/>audience=payment, scope=payments.refund
  K-->>O: aud=payment, sub=Nam, azp=ordering
  O->>P: hoàn tiền
  P->>P: aud? scope? role của Nam?
  P-->>O: xong, ghi sổ: Nam, qua Ordering
```

## 🛠️ Giải quyết

Bật Keycloak (<http://localhost:21600>, tài khoản quản trị `admin` / `admin`), đứng ở thư mục lab. Lần đầu mất khoảng 20 giây:

```powershell
docker compose up -d
```

Realm `shopflow` được nạp sẵn từ [`keycloak/shopflow-realm.json`](keycloak/shopflow-realm.json). Mở Admin Console và xem trước khi viết code:

| Client | Xin được scope | Ghi chú |
|---|---|---|
| `shop-web` | `orders.write` | Nơi user đăng nhập |
| `ordering` | `payments.read`, `payments.refund` | Được bật **Standard token exchange** |
| `notification` | `orders.contact` | Chỉ đọc được "gửi thư cho ai" |
| `payment` | không gì cả | Chỉ nhận. Phải là client thì người khác mới xin được `audience=payment` |

Mỗi scope mang theo một *audience mapper*: xin `payments.refund` thì token có `aud: payment`. User: `lan` (khách), `nam` (kế toán), mật khẩu `demo`.

Vào `start/`, chạy test. Lúc đầu 27/38 test đỏ (cảnh báo `CS9113` về `cache` sẽ hết khi xong TODO 5):

```powershell
dotnet test
```

| TODO | File (trong `src/ShopFlow.Identity`) | Việc |
|---|---|---|
| 1 | `appsettings.json` của hai service, `ServiceAuthentication.cs` | Audience riêng, chỉ nhận access token |
| 2 | `ServiceAuthentication.cs` | Đóng mọi endpoint chưa có policy |
| 3 | `ServiceAuthentication.cs` | Kiểm tra scope |
| 4 | `ServiceAuthentication.cs` | Kiểm tra role của người |
| 5 | `TokenClient.cs` | Token cho việc của riêng mình |
| 6 | `TokenClient.cs` | Đổi token của user |
| 7 | `TokenClient.cs` | Nhớ token, nhưng không quá hạn và không lẫn người |

### 0. Xem vụ trộm trước đã

Bật hai cửa sổ trong `start/`:

```powershell
dotnet run --project src/ShopFlow.Payment
```

```powershell
dotnet run --project src/ShopFlow.Ordering
```

Cửa sổ thứ ba đóng vai kẻ đã chiếm container Notification:

```powershell
dotnet run --project src/ShopFlow.Drill -- steal
dotnet run --project src/ShopFlow.Drill -- refund lan
```

```text
no token              -> refund at Payment: 401
token of Notification -> refund at Payment: 200
token of Notification -> contact at Ordering: 200
lan -> Ordering -> Payment: 200
```

Cả Notification lẫn Lan (một khách hàng) đều hoàn được tiền. Làm xong các TODO rồi chạy lại hai lệnh này.

### 1. Audience: token này cho ai?

`Audience` trong `appsettings.json` là **tên của chính service**. ASP.NET Core kiểm tra chữ ký, issuer, hạn dùng và audience, nhưng **không** kiểm tra *loại* token. ID token cùng issuer, cùng khoá ký, mà nó chỉ nói "ai vừa đăng nhập", không phải giấy phép gọi API. RFC 9068 đặt loại `at+jwt` trong header cho access token:

```csharp
options.TokenValidationParameters.ValidTypes = ["at+jwt"];
```

Mặc định Keycloak ghi `typ: JWT`. Realm của lab đã bật *Use at+jwt as access token header type* cho từng client. Quên bật mà vẫn đặt `ValidTypes` thì mọi token đều bị 401.

### 2. Đóng theo mặc định

`AddJwtBearer` không khoá cánh cửa nào. Endpoint quên `RequireAuthorization` thì ai cũng vào được. `SetFallbackPolicy(RequireAuthenticatedUser)` đảo ngược lại: quên là **đóng**. Cửa nào cố ý mở thì ghi rõ `AllowAnonymous()`, ví dụ `/health`.
Fallback chỉ áp dụng khi endpoint **không có** policy nào, nên policy riêng phải tự đòi user đã đăng nhập.

### 3 – 4. Scope là của service, role là của người

```csharp
app.MapPost("/payments/{orderId}/refund", …).RequireScope("payments.refund").RequireUserRole("accountant");
```

Phải đủ **cả hai**. Ordering có scope nhưng không phải người, nên một mình nó không hoàn được tiền. Nam là kế toán nhưng cầm token `payments.read` thì cũng không.
Bẫy: `scope` là **một chuỗi** có dấu cách. `RequireClaim("scope", "payments.refund")` chạy đúng cho tới ngày token có hai scope.

### 5 – 6. Hai câu hỏi, hai hàm

| | `AsMyselfAsync` | `OnBehalfOfAsync` |
|---|---|---|
| Khi nào | Job chạy đêm, không ai nhờ | Có user đang chờ |
| Grant | `client_credentials` | `…:grant-type:token-exchange` |
| `sub` trong token | Service | **User** |
| `azp` trong token | `ordering` | `ordering` |

Cố tình **không** viết một hàm `GetTokenAsync` tự đoán. Tự đoán sai một lần, ví dụ không thấy user thì dùng quyền của mình, là thành confused deputy (Break 2). Chạy `who` để xem ba token cạnh nhau:

```powershell
dotnet run --project src/ShopFlow.Drill -- who
```

Ba điều chỉ thấy khi thử thật với Keycloak:

- **`scope` thêm, `audience` chỉ lọc.** Xin `scope=payments.refund` mà không có `audience` thì token ra có `aud: [payment, shopflow]`. Thêm `audience=payment` mới chỉ còn `payment`. Chỉ có `audience` mà không có scope thì bị từ chối: `Requested audience not available`.
- **Đổi token được phép xin thêm quyền.** Token của Notification (chỉ có `orders.contact`) đưa cho Ordering đổi thì ra token có `payments.refund`. Thứ chặn lại là role của người. Muốn Keycloak cấm hẳn thì dùng client policy `downscope-assertion-grant-enforcer`.
- **Token mới không sống lâu hơn token cũ** (từ Keycloak 26.8.2). Đừng nhớ cứng "5 phút", hãy đọc `expires_in`.

Token đã bị từ chối cũng là thông tin: quản trị viên kết thúc phiên của Nam thì JWT cũ vẫn đúng chữ ký, nhưng **không đổi được nữa**. Ordering trả 401.

### 7. Nhớ token

Mỗi lần gọi Payment mà hỏi Keycloak một lần thì Keycloak thành service bận nhất công ty. Bộ nhớ đệm này có bốn luật:

1. Khoá gồm **mọi thứ token phụ thuộc vào**: user, audience, scope. Thiếu user là người này dùng quyền người kia.
2. Khoá là **hash** của token, vì khoá hay lọt vào log và dump.
3. Bỏ token sớm 30 giây, để nó không hết hạn giữa đường.
4. Một trăm request cùng lúc chỉ hỏi một lần, và lỗi thì không nhớ.

### 📏 Số đo

Đo ngày 26/12/2026: Windows 11, 32 luồng CPU, bản Release, Keycloak 26.8.4 (`start-dev`) trong Docker. 400 lần gọi, 20 lần một lúc, 3 lượt sau một lượt làm nóng. Số đã gồm cả lần gọi Payment, và Payment chỉ sửa một dòng trong RAM:

```powershell
dotnet run -c Release --project src/ShopFlow.Drill -- price
```

| | p50 | p95 | Lần gọi/giây |
|---|---|---|---|
| Có sẵn token | 0,3 – 0,4 ms | 0,6 – 0,9 ms | 45.431 – 55.258 |
| **Token exchange, có nhớ** | **0,3 – 0,4 ms** | 0,5 – 0,8 ms | 46.298 – 50.075 |
| Token exchange mỗi lần gọi | 6,5 – 11,4 ms | 11,6 – 21,4 ms | 1.648 – 2.760 |

- Đổi token tốn khoảng 6 – 11 ms, và chỉ lần đầu của mỗi user. Khi đã nhớ thì không đo ra khác biệt.
- Keycloak `start-dev` dùng 854 MiB RAM sau các lần đo. File compose giới hạn 1 GB.
- Client, service và Keycloak nằm chung một máy. Ngoài đời, cộng thêm độ trễ mạng tới Keycloak cho mỗi lần đổi.

## ⚖️ So sánh phương án

| | Chuyển nguyên token | Token của riêng service | **Token exchange** | Chỉ mTLS |
|---|---|---|---|---|
| Service B biết user là ai | Có | **Không** | Có | Không |
| Service B biết service A là ai | Không (`azp` là web) | Có | Có (`azp`) | Có |
| Token bị trộm mở được gì | Mọi service cùng audience | Service B, với toàn bộ quyền của A | Service B, một scope, một user | Không có token để trộm |
| Phụ thuộc Keycloak khi chạy | Chỉ để lấy khoá | Mỗi lần hết hạn | Mỗi user mới, mỗi scope mới | Không, nhưng cần CA và xoay chứng chỉ |
| Hợp khi | Vài service cùng một nhóm, cùng độ nhạy | Job nền, không có user | Qua ranh giới nhạy cảm: tiền, dữ liệu cá nhân | Thêm vào, **không thay thế** |

mTLS trả lời "máy nào ở đầu dây bên kia". Nó không biết user nào, và không biết việc đó có được phép không. Lab 31 thêm mTLS bằng Istio mà không sửa code; hai lớp này bổ sung cho nhau.

**Khi nào không cần token exchange:**

- Các service cùng một nhóm, cùng một mức nhạy cảm: chuyển nguyên token với audience chung cho **nhóm đó** là chấp nhận được. OWASP chỉ khuyên đừng nới audience ra **chỉ để** chuyển tiếp cho tiện.
- Service B không cần biết user: token của riêng service là đủ.
- Modular monolith: không có ranh giới mạng thì không có token nào để đổi.

**Keycloak hay Entra ID?** Công ty đã dùng Microsoft 365 thì Entra ID: không phải vận hành, và *on-behalf-of* làm cùng việc này với tham số khác (`jwt-bearer`, `assertion`, `requested_token_use`). Keycloak khi cần tự host, cần đăng nhập cho khách hàng mà không trả tiền theo đầu người, hoặc không muốn khoá vào một cloud. Đổi lại bạn phải nâng cấp, sao lưu, và giữ nó luôn sống.

**Client secret** trong lab nằm ở `appsettings.Development.json`, chỉ cho máy cá nhân. Chạy thật thì dùng vault (Lab 28) hoặc bỏ hẳn secret: chứng chỉ, `private_key_jwt`, hay token của Kubernetes service account.
**Password grant** trong `Drill` và test là cách nhanh để có token của user. RFC 9700 cấm dùng nó trong ứng dụng thật: website đăng nhập bằng authorization code + PKCE.

## 💥 Break & Fix

### Break 1: một audience cho tất cả

Bước 0 ở trên chính là lỗi này. Giờ thử với code đã xong: tắt Payment, bật lại với audience cũ:

```powershell
$env:Auth__Audience = "shopflow"; dotnet run --project src/ShopFlow.Payment
```

```powershell
dotnet run --project src/ShopFlow.Drill -- steal
```

```text
no token              -> refund at Payment: 401
token of Notification -> refund at Payment: 403
```

Token của Notification giờ **qua được cửa** (hết 401) và chỉ bị scope chặn lại (403). Hai lớp thì hỏng một vẫn còn một. Nhưng endpoint nào chỉ dựa vào fallback policy thì đã mở cho cả công ty.
**Fix:** đóng cửa sổ đó (biến môi trường mất theo) và chạy lại. Cách chuyển dần trên production: thêm audience mới vào token trước, đổi từng service, cuối cùng mới xoá scope `legacy-shopflow` khỏi realm.

### Break 2: confused deputy

Trong `PaymentClient.RefundAsync`, đổi `OnBehalfOfAsync(…)` thành `AsMyselfAsync("payments.refund", ct)`. Trông gọn hơn, và Ordering đúng là có scope đó:

```powershell
dotnet run --project src/ShopFlow.Drill -- refund nam
```

Ngay cả Nam cũng bị **403**: Payment đòi một người, mà trong token không còn ai. "Cách sửa" hay gặp là bỏ `RequireUserRole` và tin Ordering. Khi đó **khách Lan cũng hoàn được tiền**, vì Payment chỉ còn thấy Ordering. Ordering là người được uỷ quyền bị lợi dụng: nó dùng quyền của mình cho kẻ không có quyền. Test `Trusting_Ordering_lets_a_customer_take_money_back` dựng đúng cảnh này.
**Fix:** có user thì dùng `OnBehalfOfAsync`, và service giữ tiền là nơi quyết định.

### Break 3: xoay khoá ký hai lần

Keycloak đổi khoá ký. Payment nhớ khoá công khai trong bộ nhớ, gặp khoá lạ thì đi hỏi lại. Bật lại Payment rồi chạy hai lần liền:

```powershell
dotnet run --project src/ShopFlow.Drill -- rotate
dotnet run --project src/ShopFlow.Drill -- rotate
```

```text
old key: 200
new key: accepted after 1 refused requests and 45 ms
old key again: 200

old key: 200
new key: still 401 after 30 seconds and 1109 requests
old key again: 200
```

- Lần một: request đầu tiên bị từ chối, vì thư viện tải khoá mới **ở nền** và trả lời request hiện tại bằng khoá cũ.
- Lần hai: **303 giây** tính từ lần xoay đầu Payment mới nhận khoá mới (đo riêng một lần, vì công cụ chỉ chờ 30 giây). `RefreshInterval` mặc định 5 phút giới hạn số lần hỏi lại, để kẻ gửi token rác không bắt Payment hỏi Keycloak liên tục. Trong lúc đó mọi token mới đều bị 401, dù hoàn toàn hợp lệ.

**Fix:** báo trước rồi mới dùng. Thêm khoá mới với priority **thấp hơn** (nó xuất hiện trong danh sách khoá công khai nhưng chưa ký gì), chờ quá 12 giờ là chu kỳ tải lại mặc định, rồi mới nâng priority. Khoá cũ giữ lại tới khi token cuối cùng ký bằng nó hết hạn.

### Break 4: Keycloak chết

```powershell
dotnet run --project src/ShopFlow.Drill -- watch
```

Khi nó đang chạy, ở cửa sổ khác (thư mục lab) chạy `docker compose stop keycloak`, đợi khoảng 10 giây rồi `docker compose start keycloak`:

```text
  0.7 s  known caller 200, new caller 200
  8.9 s  known caller 200, new caller 503
 22.0 s  known caller 200, new caller 200
```

- Người đã có token đổi sẵn thì vẫn làm việc, vì kiểm tra JWT chỉ cần khoá công khai. Hết hạn token (5 phút) thì họ cũng dừng.
- Người mới nhận **503** kèm `Retry-After`. Ordering **không** chuyển sang token của riêng nó, và không gửi token gốc: không chứng minh được thì là không.
- **Payment khởi động đúng lúc Keycloak chết** thì tệ hơn: nó chưa có khoá nào, nên trả **401 `The issuer … is invalid`** sau khoảng 4 giây cho token hợp lệ. Người gọi tưởng token của mình sai. Keycloak sống lại thì request kế tiếp qua ngay. Vì vậy đừng deploy khi Keycloak đang có sự cố.

**Fix cho hệ thống thật:** Keycloak chạy từ hai bản trở lên với database riêng. Nó là phụ thuộc của **mọi** service.

## 🔭 Quan sát

- Log của Payment ghi cả hai: `Order SF-1002 refunded for user <id>, asked by ordering`. Log id, không log tên, và **không bao giờ log token**: ai đọc được log là dùng được nó.
- Mỗi 401 của Payment nên có cảnh báo. Trong mạng nội bộ, 401 nghĩa là cấu hình sai hoặc có người đang thử cửa. Lý do nằm ở header `WWW-Authenticate`.
- Trong Admin Console: **Clients → ordering → Client scopes → Evaluate** cho xem token sẽ ra sao mà không cần viết code.
- Theo dõi số lần đổi token mỗi giây. Nó tăng đột ngột là bộ nhớ đệm đang hỏng.

## ✅ Kiểm chứng

- [ ] `dotnet test` trong `start/`: 38/38 xanh.
- [ ] `steal`: `401`, `401`, `200`. `refund lan`: `403`. `refund nam`: `200`.
- [ ] Đọc output của `who` và nói được mỗi token mở cửa nào, nhân danh ai.
- [ ] Giải thích được vì sao lần xoay khoá thứ hai lâu hơn lần đầu.
- [ ] Làm [QUIZ.md](QUIZ.md) đạt ≥ 25/30.

Dọn dẹp (xoá container và realm của lab):

```powershell
docker compose down -v
```

## 🎤 Góc phỏng vấn

<details><summary>1. Service B biết gì về user và về service A?</summary>

Với token exchange: `sub` và `roles` là user, `azp` là service đã đổi token, `aud` là chính B, `scope` là việc A được xin. B kiểm tra cả bốn. Chuyển nguyên token thì B không biết A. Client credentials thì B không biết user.
</details>

<details><summary>2. Đã có gateway kiểm tra token, sao service còn kiểm tra lại?</summary>

Vì kẻ đã vào được mạng nội bộ không đi qua gateway. Gateway chặn sớm và gọn, nhưng quyền trên từng thao tác chỉ service đó mới biết. Kiểm tra chữ ký JWT là việc trong bộ nhớ, rất rẻ.
</details>

<details><summary>3. Confused deputy là gì?</summary>

Một thành phần có quyền bị lợi dụng để làm việc cho người không có quyền. Ordering dùng token của mình để hoàn tiền theo yêu cầu của bất kỳ ai, Payment tin Ordering, thế là khách nào cũng hoàn được. Cách tránh: mang danh tính của user theo tới nơi quyết định, và giới hạn quyền của chính Ordering.
</details>

<details><summary>4. Message trong Kafka thì xác thực ra sao?</summary>

Không nhét access token vào message: nó nằm lại suốt thời gian lưu, mọi consumer đều đọc được, và thường đã hết hạn khi được xử lý. Broker xác thực **kết nối** (mTLS hoặc SASL), và ACL quyết định service nào được ghi topic nào. Trong event chỉ có id của user, như một sự kiện đã xảy ra. Consumer làm việc bằng danh tính của chính nó.
</details>

<details><summary>5. Thu hồi quyền của một user thì bao lâu có hiệu lực?</summary>

JWT được kiểm tra tại chỗ nên còn hiệu lực tới khi hết hạn, cộng 5 phút dung sai đồng hồ mặc định của .NET. Kết thúc phiên thì không đổi token mới được nữa. Cần nhanh hơn thì cho token sống ngắn, hoặc hỏi Keycloak (introspection) ở những thao tác nhạy cảm và chịu thêm độ trễ.
</details>

<details><summary>6. mTLS rồi thì có cần token không?</summary>

Cần, nếu việc đó phụ thuộc vào user hoặc vào quyền theo thao tác. mTLS chứng minh máy nào đang gọi và mã hoá đường truyền. Nó không nói gọi thay cho ai.
</details>

<details><summary>7. Keycloak chết thì hệ thống ra sao?</summary>

Token đã phát vẫn dùng được vì service giữ khoá công khai. Đăng nhập mới, client credentials và token exchange dừng. Tôi trả 503 cho phần cần token mới, không hạ mức kiểm tra. Và tôi chạy Keycloak nhiều bản, vì nó là phụ thuộc chung.
</details>

**STAR mẫu:** *S* — một audience dùng chung, nên token của service gửi email hoàn được tiền; sổ không ghi ai yêu cầu. *T* — mỗi token chỉ mở một service, và Payment phải biết người yêu cầu, không dừng hệ thống. *A* — tách audience và scope theo service, đóng endpoint theo mặc định, dùng token exchange ở ranh giới tới Payment, nhớ token theo user và scope, giữ audience cũ song song trong lúc chuyển. *R* — token bị trộm của Notification nhận 401; mỗi lần hoàn tiền ghi cả người lẫn service; bộ nhớ đệm làm chi phí 6 – 11 ms chỉ còn ở lần đầu của mỗi user.

## 📚 Đọc thêm

- ⭐ [Configuring and using token exchange – Keycloak](https://www.keycloak.org/securing-apps/token-exchange) — khác nhau giữa `scope` và `audience`, thu hồi, giới hạn hạn dùng.
- ⭐ [RFC 8693 – Token Exchange](https://datatracker.ietf.org/doc/html/rfc8693) — impersonation và delegation, claim `act`.
- ⭐ [RFC 9700 – OAuth 2.0 Security Best Current Practice](https://datatracker.ietf.org/doc/html/rfc9700) — quyền tối thiểu, audience, vì sao bỏ password grant.
- [RFC 9068 – JWT Profile for Access Tokens](https://datatracker.ietf.org/doc/html/rfc9068) — vì sao có `at+jwt`.
- ⭐ [Identity Propagation Patterns – OWASP](https://cheatsheetseries.owasp.org/cheatsheets/Identity_Propagation_Patterns_Cheat_Sheet.html) — chuyển nguyên, đổi, hay tự ký.
- [Configure JWT bearer authentication – ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0) — bốn cách gọi API phía sau.
- [Policy-based authorization – ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/policies?view=aspnetcore-10.0) — fallback policy.
- [Server Administration Guide – Keycloak](https://www.keycloak.org/docs/26.8.4/server_admin/) — audience, client scope, xoay khoá.
- [Upgrading Guide – Keycloak](https://www.keycloak.org/docs/26.8.4/upgrading/) — thay đổi của 26.8 về hạn token và Admin API.
- [Authentication using SASL – Kafka](https://kafka.apache.org/44/security/authentication-using-sasl/) — OAUTHBEARER, và bản mặc định không dùng cho production.

## 🧯 Lỗi thường gặp

| Lỗi | Nguyên nhân | Cách sửa |
|---|---|---|
| 401 `The audience 'ordering, shopflow' is invalid` | Gửi token của user thẳng tới Payment | Đổi token trước |
| Mọi token đều 401 sau khi đặt `ValidTypes` | Client chưa bật `at+jwt` | *Clients → Advanced → Use at+jwt as access token header type* |
| `invalid_request`: `Requested audience not available: payment` | Có `audience` mà thiếu `scope` mang audience đó | Gửi thêm `scope=payments.refund` |
| `invalid_client`: `Audience not found` | Chưa có client tên đó trong realm | Tạo client `payment` |
| `Standard token exchange is not enabled for the requested client` | Chưa bật công tắc cho client đi đổi | Bật *Standard token exchange* trong cài đặt của client `ordering` |
| Token của user không có `sub` | Import realm có danh sách `clientScopes` nên Keycloak không tạo scope `basic` có sẵn | Khai báo `basic` như trong file realm |
| Sửa file realm mà không thấy đổi | Realm đã có thì không import lại | `docker compose up -d --force-recreate` |
| 401 `The issuer … is invalid` ngay sau khi bật service | Keycloak chưa trả lời | Đợi Keycloak, xem Break 4 |

## 🧠 Quiz

30 câu tiếng Anh, làm sau khi xong lab và đọc link 📚: [QUIZ.md](QUIZ.md). Đạt **≥ 25/30**.
