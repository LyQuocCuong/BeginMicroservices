# Lab 24 — Container image: "gần 1 GB, chạy root, 390 lỗ hổng"

> Module 5 – Kubernetes · ~3 giờ · Yêu cầu: Docker, khoảng 5 GB đĩa trống (image SDK và Trivy) · Jira: [`TECH-238`](https://henryit.atlassian.net/browse/TECH-238)

## 🎫 Ticket

**SF-4240** · Người yêu cầu: **Lan (Security)** · Ưu tiên: **High** · Hạn: trước khi lên Kubernetes

> **Lan:** báo cáo quét image của Catalog chặn việc lên production. Gần 1 GB, chạy bằng root, 54 lỗ hổng nghiêm trọng, cái nào cũng đã có bản vá. Và tôi đọc được token của feed NuGet ngay trong image.
> **Hà (dev):** Dockerfile có mười dòng, chạy được cả năm nay rồi mà.
> **Khoa (SRE):** tiện thể: mỗi lần deploy, pod cũ mất đúng 10 giây mới chịu tắt.
> **Hà:** em thử Native AOT rồi, 28 MB, khởi động 40 ms! Test xanh, health xanh. Lên staging luôn nhé?
> **My (Marketing):** khoan, sao staging bán nguyên giá? Đợt giảm 10% cuối năm đâu?

**Nhiệm vụ:** viết lại Dockerfile, rồi tìm ra vì sao bản AOT bán sai giá mà không ai hay.

## 🔍 Vì sao vấn đề này xảy ra

Một Dockerfile "chạy được" trả lời câu *làm sao để app chạy*. Production hỏi thêm: *trong này còn gì nữa?*

| Trong image cũ | Vì sao có | Hậu quả |
|---|---|---|
| Cả SDK, compiler, PowerShell | Build và chạy cùng một image | 329 MB phải tải, 742 gói .NET bị quét |
| Ubuntu của hơn một năm trước | `FROM sdk:10.0.100` ghim bản vá, không ai build lại | 54 lỗ hổng nghiêm trọng đã có bản vá |
| Token của feed NuGet | `ARG FEED_TOKEN` | Ai kéo được image là đọc được |
| Quyền root | Không ai viết `USER` | Kẻ xâm nhập sửa được app, cài thêm công cụ |
| `/bin/sh` làm process số 1 | `CMD dotnet …` không có ngoặc vuông | SIGTERM không tới app: chờ 10 giây rồi bị giết |

```mermaid
flowchart LR
  subgraph build["Stage build: sdk:10.0 (bỏ lại)"]
    P["csproj, props, nuget.config"] --> R["dotnet restore<br/>+ token qua secret mount"]
    R --> C["COPY src/"] --> PUB["dotnet publish"]
  end
  subgraph final["Image giao đi: aspnet chiseled-extra"]
    B["11 gói Ubuntu + runtime .NET"] --> A["/app (0,9 MB)"]
  end
  PUB -->|"chỉ /app"| A
```

**Chiseled** là Ubuntu bị đẽo chỉ còn phần .NET cần: 11 gói thay vì 97, không shell, không `apt`. **`-extra`** thêm lại dữ liệu ngôn ngữ (ICU) và múi giờ.

## 🛠️ Giải quyết

Đứng ở `start/`. `src/` đóng vai repo riêng của team Catalog. Token trong lab là giả:

```powershell
$env:FEED_TOKEN = "demo-token-do-not-ship"
```

```powershell
docker build --build-arg FEED_TOKEN -t sf24-catalog:old .
```

| TODO | File | Việc |
|---|---|---|
| 1 | `Dockerfile` | Nhiều stage, cache restore, image nhỏ, không root, không token, tắt nhanh |
| 2 | `.dockerignore` (chưa có) | Vì sao `Dockerfile.aot` build được trên CI mà hỏng trên máy bạn? |
| 3 | `ShopFlow.Catalog.csproj` | Để build báo trước đoạn code không sống nổi trong AOT |
| 4 | `Promotions/PromotionPicker.cs` | Vì sao bản AOT bán nguyên giá? Làm cho chuyện đó không thể xảy ra |

`dotnet test` lúc đầu **15/20** đỏ. Test build image thật bằng Docker nên mất vài phút.

### Bước 1: tách chỗ build khỏi chỗ chạy

Stage đầu dùng SDK. Stage cuối bắt đầu lại từ một image sạch và chỉ `COPY --from=build /app`. Mọi thứ khác ở lại.

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
...
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app .
USER 1654
ENTRYPOINT ["dotnet", "ShopFlow.Catalog.dll"]
```

- **`USER 1654` chứ không phải `USER app`.** Kubernetes với `runAsNonRoot: true` cần con số để chắc đó không phải root. Image .NET có sẵn user này, và số nằm trong biến `APP_UID`.
- **Có ngoặc vuông** (exec form) thì `dotnet` là process số 1 và tự nhận SIGTERM. Không có thì Docker chạy `/bin/sh -c`, và `sh` không chuyển tín hiệu. Chiseled thì khỏi: không có `sh`, dạng kia không chạy được.

### Bước 2: xếp thứ tự để Docker nhớ được

Docker dùng lại một layer khi lệnh và file đầu vào không đổi; một layer đổi thì mọi layer sau làm lại. Vì vậy thứ **ít đổi** đứng trước: chép `csproj`, `props`, `nuget.config` → `restore` → rồi mới chép code.

### Bước 3: token đi qua secret mount

```dockerfile
RUN --mount=type=secret,id=feed_token,env=FEED_TOKEN dotnet restore ShopFlow.Catalog
```

```powershell
docker build --secret id=feed_token,env=FEED_TOKEN -t sf24-catalog:chiseled .
```

Token chỉ tồn tại trong lúc lệnh đó chạy. So với bản cũ:

```powershell
docker history --no-trunc sf24-catalog:old
```

```
RUN |1 FEED_TOKEN=demo-token-do-not-ship /bin/sh -c dotnet publish ...
```

Token đã vào image nào thì phải **thu hồi**. Xoá image không đủ: bạn không biết ai đã kéo về.

### Bước 4: `.dockerignore` cho phép, thay vì cấm

Chặn tất cả (`*`) rồi mở đúng `src`. Danh sách cấm luôn thiếu một dòng: hôm nay là `obj/`, ngày mai là `.env` hay file dump.

<details><summary>Lời giải TODO 2</summary>

`COPY src/ ./` chép cả `obj/project.assets.json` do máy Windows của bạn tạo, đè lên file mà `restore` vừa tạo trong container. File đó chứa đường dẫn Windows:

```
Unable to find fallback package folder 'C:\Program Files (x86)\Microsoft Visual Studio\Shared\NuGetPackages'.
```

CI luôn checkout sạch nên không có `obj/`, và không bao giờ gặp lỗi này.
</details>

### Bước 5: không có shell thì debug kiểu gì?

`docker exec … sh` báo `executable file not found`. Mang dụng cụ theo trong một container khác, dùng chung process và mạng:

```powershell
docker run -d --name sf24-shop sf24-catalog:chiseled
```

```powershell
docker run --rm --pid container:sf24-shop --network container:sf24-shop alpine:3 sh -c "ps; wget -qO- localhost:8080/health"
```

Trên Kubernetes, `kubectl debug` làm đúng việc này. Xong thì dọn:

```powershell
docker rm -f sf24-shop
```

### Bước 6: bản AOT bán sai giá

```powershell
docker build --secret id=feed_token,env=FEED_TOKEN -f Dockerfile.aot -t sf24-catalog:aot .
```

```powershell
docker run --rm -p 22400:8080 sf24-catalog:aot
```

So `price` ở <http://localhost:22400/products/PHONE-15> với cùng trang của image `old`, rồi đọc kỹ log build. Tự tìm trước khi mở:

<details><summary>Lời giải TODO 3 và 4</summary>

Image cũ trả `26.991.000 ₫`, bản AOT trả `29.990.000 ₫`. Không exception, không dòng log, `/health` vẫn xanh.

```csharp
Type.GetType($"ShopFlow.Catalog.Promotions.{name}") is { } type ? ... : new NoPromotion();
```

AOT và trimming chỉ giữ code mà chúng **thấy có người dùng**. Tên class ghép từ cấu hình thì không ai thấy, nên class bị cắt, `GetType` trả `null`, và code rơi vào nhánh "không khuyến mãi". Test xanh vì chạy bằng JIT, với DLL đầy đủ.

Trình biên dịch **đã** cảnh báo (`IL2057: Unrecognized value passed to the parameter 'typeName'`), nhưng chỉ trong log của lần publish AOT, giữa hàng trăm dòng. Sửa ba lớp:

1. Bảng `tên → hàm tạo` viết trong code: trimmer thấy mọi class.
2. Tên lạ thì **app không khởi động**, thay vì lặng lẽ bán sai giá. Lỗi gõ nhầm ở bản thường cũng bị bắt luôn.
3. `IsAotCompatible` bật analyzer cho mọi lần build, và `WarningsAsErrors` biến cảnh báo thành lỗi.
</details>

### Hoặc không cần Dockerfile

SDK tự đóng gói được. Chạy ở thư mục `system/`, không sửa dòng nào của service:

```powershell
dotnet publish src/Services/ShopFlow.Ordering -c Release -r linux-x64 --self-contained false -t:PublishContainer -p:ContainerFamily=noble-chiseled-extra -p:ContainerRepository=sf24-system-ordering
```

User 1654, exec form, đúng thứ tự layer: tất cả có sẵn. Cái giá: không có lệnh `RUN`, nên cần cài gói hệ điều hành thì phải tự làm image nền.

### 📏 Số đo

2026-12-27, Docker 29.9 (Rancher Desktop, WSL2), Ryzen 9 8940HX, Trivy 0.77.0. Container bị giới hạn 1 CPU, 256 MB. Thời gian khởi động và RAM là trung vị của 5 lần, bằng `measure.ps1`:

```powershell
.\measure.ps1 old,chiseled,aot
```

| Image | Tải về | Khởi động | RAM | Gói HĐH | Gói .NET thấy được | CVE | HIGH + CRITICAL (đã có bản vá) |
|---|---|---|---|---|---|---|---|
| **Cũ** (`sdk:10.0.100`) | 329 MB | 246 ms | 70 MB | 124 | 742 | 390 | **54 (54)** |
| Ubuntu `10.0-noble` | 94 MB | 251 ms | 69 MB | 97 | 22 | 23 | 0 |
| Alpine `-extra` | 72 MB | 246 ms | 68 MB | 21 | 22 | 6 | **3 (3)** |
| Azure Linux distroless `-extra` | 77 MB | 237 ms | 69 MB | 13 | 22 | 1 | 1 (1) |
| **Chiseled `-extra`** ✅ | **70 MB** | 229 ms | 69 MB | 11 | 22 | 14 | **0** |
| Chiseled, không `-extra` | 55 MB | 245 ms | 65 MB | 8 | 22 | 13 | 0, nhưng trang sản phẩm trả 500 |
| **Native AOT** | **28 MB** | **40 ms** | **33 MB** | 11 | **0** ⚠️ | 14 | 0 ⚠️ |

- **Image nền không đổi tốc độ khởi động.** Chênh lệch giữa các dòng JIT là nhiễu. AOT mới đổi.
- **Số CVE là ảnh chụp của ngày hôm đó.** Alpine thua chỉ vì `busybox` vừa có lỗ hổng mà image chưa được build lại; tuần sau thứ tự có thể khác. Thứ bền hơn là **số gói**: ít gói thì ít tuần phải lo.
- Docker 29 hiện hai cột: `CONTENT SIZE` là phần nén phải tải, `DISK USAGE` gồm cả bản nén lẫn bản đã giải nén (image cũ: 1,29 GB). Bản cũ của Docker chỉ hiện phần giải nén, khoảng 950 MB.

| Mỗi lần sửa một dòng code | Cũ | Chiseled | AOT |
|---|---|---|---|
| Build lại (cache ấm) | 9,1–9,8 giây | 5,0–5,2 giây | 22–24 giây |
| Build từ đầu (đã có image nền) | 9,7 giây | 10,4 giây | 37,7 giây |
| Node phải tải thêm | 19,5 MB | **0,9 MB** | 7,0 MB |
| `docker stop` | 10,4 giây, exit **137** | 0,4 giây, exit 0 | – |

AOT nhỏ nhất ở lần tải đầu, nhưng mỗi bản mới là một file mới, nên deploy hằng ngày lại tốn hơn chiseled.

**9 service của `system/`** publish bằng SDK, nền chiseled-extra: 75–105 MB mỗi cái, cộng lại 800 MB. Nhưng layer nền dùng chung, nên một node chứa cả chín chỉ tải **219 MB**. Đây là lý do nên thống nhất **một** image nền trong công ty.

> ⚠️ **Bẫy khi đo:** lần đo đầu cho kết quả vô lý: image cũ khởi động nhanh hơn chiseled 100 ms. Process số 1 của container được tạo *trước* khi Docker dựng xong container, nên "giờ bắt đầu" của nó sớm hơn khoảng 100 ms. Ở image cũ, process số 1 là `sh`, nên `dotnet` thoát phần cộng thêm này. `measure.ps1` dùng `--init` cho mọi bản để so ngang nhau.

## ⚖️ So sánh phương án

| | Ubuntu/Debian đầy đủ | Alpine | **Chiseled / distroless** | Native AOT |
|---|---|---|---|---|
| Thư viện C | glibc | **musl** | glibc | glibc hoặc musl, chốt lúc build |
| Shell, trình quản lý gói | Có | Có | **Không** | Tuỳ image nền |
| Thư viện native (Kafka, Temporal) | Chạy | Phải có bản cho musl | Chạy, nếu không cần gói ngoài | Phải thử từng cái |
| Reflection, plugin, sinh code lúc chạy | Được | Được | Được | **Không** |
| Debug | `exec sh` | `exec sh` | Container phụ | Container phụ, và khó đọc stack hơn |
| Chọn khi | Cần `apt install` gói lạ | Đã quen, không có thư viện native | **Mặc định cho ASP.NET Core** | Scale từ 0, job ngắn, CLI, rất nhiều replica |

**Dockerfile hay SDK?** Nhiều service giống nhau, không cần `RUN`: dùng SDK. Cần gói hệ điều hành, hoặc build cả frontend trong image: dùng Dockerfile.

**Tag nổi hay digest?** `10.0-noble-chiseled-extra` tự nhận bản vá **nếu bạn build lại**; digest thì bất biến và truy vết được. Có bot cập nhật thì ghim digest. Không có thì dùng tag nổi cộng lịch build hằng tuần. Tệ nhất là `10.0.100`: trông như cẩn thận, thực ra là đóng băng lỗ hổng.

**Khi nào không cần:** công cụ nội bộ chạy một lần trên máy bạn thì image SDK là đủ. AOT không cần cho service chạy cả tuần với ba replica: 200 ms khởi động không ai thấy, còn mất reflection thì thấy ngay.

## 💥 Break & Fix

1. **Bản AOT bán nguyên giá.** Bước 6. Bài học: *test xanh trên thứ khác với thứ bạn giao đi*.

2. **Máy quét báo sạch vì nó mù.** Build cùng code với runtime .NET **10.0.0**, bản đã cũ một năm, theo hai cách:

   | Cùng runtime 10.0.0 | Gói .NET thấy được | HIGH + CRITICAL |
   |---|---|---|
   | Bản thường | 22 | **39** |
   | AOT | 0 | **0** |

   Lỗ hổng vẫn nằm trong file AOT. Máy quét nhận ra .NET nhờ các file `*.deps.json`, mà AOT không có file nào. NuGet thì thấy, ngay lúc build: `NU1903: Package 'Microsoft.DotNet.ILCompiler' 10.0.0 has a known high severity vulnerability`. Vậy với AOT, NuGet audit là lớp chặn chính.

3. **Bỏ `-extra` cho nhẹ 15 MB.**

   ```powershell
   docker build --secret id=feed_token,env=FEED_TOKEN --build-arg RUNTIME=mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled -t sf24-catalog:chiseled-plain .
   ```

   App khởi động, `/health` trả 200, còn trang sản phẩm trả 500: `CultureNotFoundException: Only the invariant culture is supported`. Không có ICU thì không có `vi-VN`; không có `tzdata` thì không có `Asia/Ho_Chi_Minh`.

4. **Vào vai kẻ xâm nhập.** Giả sử có lỗi cho chạy lệnh tuỳ ý trong container:

   | | Cũ (root) | Ubuntu, user 1654 | Chiseled |
   |---|---|---|---|
   | Có shell | Có | Có | **Không** |
   | Ghi đè `ShopFlow.Catalog.dll` | **Được** | `Permission denied` | – |
   | `apt-get install nmap` | **Được** | `Permission denied` | – |

5. **Thêm `HEALTHCHECK CMD curl …` vào image chiseled.** Container thành `unhealthy` dù app khoẻ: `stat /bin/sh: no such file or directory`. Kubernetes tự gọi HTTP từ bên ngoài, nên không cần dòng này.

## 🔭 Quan sát

- **Trong registry:** ngày build của image đang chạy trên production. Quá 30 ngày là dấu hiệu xấu, dù code không đổi.
- **Quét theo lịch, không chỉ lúc build:** image không đổi, danh sách lỗ hổng thì đổi mỗi ngày. Image sạch hôm nay có thể có 3 lỗ hổng vào tuần sau.
- **Máy quét cũng là phần mềm phải nghi ngờ.** Tháng 3/2026, kẻ gian phát hành Trivy 0.69.4 có mã đánh cắp thông tin đăng nhập, rồi hai image 0.69.5 và 0.69.6 trên Docker Hub. Vì vậy `measure.ps1` ghim Trivy theo digest, và lúc quét thì **không cho mạng, không cho Docker socket**: ai giữ socket là giữ cả máy.
- **`/about`** của Catalog cho biết hệ điều hành, user, có JIT không, khởi động mất bao lâu. Chỉ dành cho lab, đừng mở ra ngoài trên production.

## ✅ Kiểm chứng

```powershell
dotnet run --project tests/ShopFlow.Lab24.Tests
```

`solution/` **20/20** xanh trong 33 giây (cache ấm). Đáng đọc:

- `EveryImage` chạy **cùng một bộ test** trên bản thường và bản AOT, với `--read-only --cap-drop ALL`.
- `Does_not_give_away_the_token_of_the_feed` lục từng file của image, không chỉ `docker history`.
- `Code_that_AOT_cannot_follow_does_not_build` nhét một đoạn reflection vào bản sao của repo và đòi build phải **đỏ**.
- Không có test nào đếm CVE: test như vậy sẽ tự đỏ vào một ngày nào đó mà không ai sửa gì. Việc đó thuộc về pipeline và lịch quét.

## 🎤 Góc phỏng vấn

<details><summary>1. Vì sao không nên chạy root trong container?</summary>

Container dùng chung kernel với máy chủ, và mặc định root trong container cũng là uid 0 ngoài máy. Có lỗ hổng thoát container, hoặc một volume mount nhầm, thì kẻ xâm nhập là root thật. Ngay cả khi không thoát được, root sửa được app và cài thêm công cụ. Tôi đặt `USER` bằng số, `runAsNonRoot`, filesystem chỉ đọc và bỏ hết capability.
</details>

<details><summary>2. Multi-stage build giải quyết việc gì?</summary>

Tách thứ cần để build khỏi thứ cần để chạy. Image cuối chỉ có runtime và app, nên nhỏ hơn, ít lỗ hổng hơn, và không mang theo source hay cache. Nó **không** tự làm build nhanh: tốc độ đến từ thứ tự layer, chép file project và restore trước khi chép code.
</details>

<details><summary>3. Chiseled khác Alpine thế nào? Bạn chọn gì?</summary>

Cỡ ngang nhau. Alpine dùng musl và vẫn có shell; chiseled là Ubuntu với glibc, không shell, không trình quản lý gói. Tôi chọn chiseled vì thư viện native của Kafka hay Temporal chạy như trên máy dev, và ít gói hơn. Nếu app cần văn hoá hay múi giờ thì dùng bản `-extra`.
</details>

<details><summary>4. Native AOT đánh đổi gì?</summary>

Được: khởi động nhanh hơn khoảng sáu lần và nửa RAM trong lab của tôi. Mất: reflection không đoán trước được, sinh code lúc chạy, nhiều thư viện; build lâu hơn; mỗi bản mới phải tải lại cả file; và máy quét image không thấy runtime bên trong. Hợp với scale từ 0 và job ngắn, ít đáng với service chạy lâu.
</details>

<details><summary>5. Bí mật lúc build: vì sao ARG không được?</summary>

Giá trị của `ARG` dùng trong `RUN` hiện nguyên văn trong `docker history`. Đặt trong stage build thì không lọt vào image cuối, nhưng vẫn ở trong cache của máy build. Dùng `RUN --mount=type=secret`. Nếu đã lộ thì thu hồi token.
</details>

<details><summary>6. Máy quét báo 40 lỗ hổng. Bạn làm gì?</summary>

Lọc cái nghiêm trọng và **đã có bản vá**. Phần lớn biến mất chỉ bằng cách build lại với image nền mới, nên tôi làm việc đó trước, rồi đổi sang nền ít gói hơn. Cái chưa có bản vá thì đánh giá app có dùng tới không, ghi lại kèm ngày xem lại. Và báo 0 thì tôi hỏi thêm: máy quét có thấy hết không?
</details>

<details><summary>7. Container mất đúng 10 giây mới tắt. Vì sao?</summary>

SIGTERM không tới app. Thường vì `CMD` viết kiểu shell: process số 1 là `sh`, và nó không chuyển tín hiệu. Hết 10 giây Docker gửi SIGKILL, exit code 137, request đang chạy bị cắt. Sửa bằng exec form.
</details>

<details><summary>8. Image không có shell, production lỗi, bạn vào xem bằng gì?</summary>

`kubectl debug` gắn một container có dụng cụ vào pod, dùng chung process namespace. Nhưng thường tôi không cần: log, metric và trace nằm ngoài container. Tôi không cài shell vào image "để phòng khi cần", vì kẻ xâm nhập cũng cần nó.
</details>

**STAR mẫu:** *S* — image của một service nặng gần 1 GB, chạy root, 54 lỗ hổng nghiêm trọng, Security chặn lên production. *T* — qua được cổng kiểm mà không làm hỏng tính năng nào. *A* — tách stage, chuyển sang chiseled, đưa token sang secret mount và thu hồi token cũ, viết test chạy trên chính image với filesystem chỉ đọc; khi thử AOT, bộ test đó bắt được bản AOT bán nguyên giá vì reflection bị cắt, nên tôi biến cảnh báo trimming thành lỗi build. *R* — tải về từ 329 MB còn 70 MB, lỗ hổng nghiêm trọng từ 54 còn 0, mỗi lần deploy chỉ tải 0,9 MB, tắt trong 0,4 giây thay vì 10. (Đây là số của lab, trên laptop. Khi phỏng vấn hãy nói đúng như vậy, hoặc dùng số của bạn.)

## 📚 Đọc thêm

- ⭐ [.NET container images](https://learn.microsoft.com/en-us/dotnet/core/docker/container-images) — cách đọc tên tag, và khi nào cần `-extra`.
- ⭐ [Distroless .NET images](https://github.com/dotnet/dotnet-docker/blob/main/documentation/distroless.md) — hỏi đáp thực tế: không shell, quyền ghi file, quét lỗ hổng.
- ⭐ [Building best practices – Docker](https://docs.docker.com/build/building/best-practices/) — multi-stage, cache, ghim phiên bản.
- [Build secrets – Docker](https://docs.docker.com/build/building/secrets/) — secret mount, SSH mount.
- [Announcing .NET Chiseled Containers](https://devblogs.microsoft.com/dotnet/announcing-dotnet-chiseled-containers/) — vì sao Microsoft và Canonical làm ra nó.
- [.NET SDK container creation](https://learn.microsoft.com/en-us/dotnet/core/containers/overview) và [các thuộc tính cấu hình](https://learn.microsoft.com/en-us/dotnet/core/containers/publish-configuration) — đóng gói không cần Dockerfile.
- [Native AOT deployment](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/) và [ASP.NET Core support for Native AOT](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/native-aot?view=aspnetcore-10.0) — điều kiện, và bảng tính năng nào chạy được.
- [Fixing trim warnings](https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/fixing-warnings) — thứ tự nên thử khi gặp `IL2xxx`.
- [Trivy: vulnerability scanning](https://trivy.dev/docs/latest/scanner/vulnerability/) và [filtering](https://trivy.dev/docs/latest/guide/configuration/filtering/) — mức độ lấy từ đâu, lọc thế nào.
- [Trivy bị cài mã độc, 03/2026 (GHSA-69fq-xp46-6x23)](https://github.com/advisories/GHSA-69fq-xp46-6x23) — đọc để hiểu vì sao ghim digest.
- [Pod Security Standards](https://kubernetes.io/docs/concepts/security/pod-security-standards/) — các luật mà image này phải qua ở Lab 25.

## 🧯 Lỗi thường gặp

| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `Unable to find fallback package folder 'C:\...'` trong container | `obj/` của Windows bị chép vào | `.dockerignore` |
| `CultureNotFoundException` hoặc `TimeZoneNotFoundException`, chỉ trong container | Image không có ICU và tzdata | Tag có `-extra` |
| `exec: "sh": executable file not found` | Chiseled không có shell | Exec form; debug bằng container phụ |
| `UnauthorizedAccessException` khi ghi file | Không còn là root, hoặc filesystem chỉ đọc | Ghi vào volume riêng, không ghi cạnh app |
| App nghe cổng 80 thì hỏng, 8080 thì chạy | Image .NET từ bản 8 mặc định nghe 8080 | Dùng 8080, đổi ở Service |
| `NU1900: Unable to load the service index` của feed công ty | NuGet hỏi danh sách lỗ hổng ở mọi feed | `<auditSources>` chỉ gồm nuget.org |
| `NETSDK1047`/`NETSDK1064` khi publish `--no-restore` | Restore và publish khác `-r` hoặc khác `PublishAot` | Truyền cùng tham số cho cả hai lệnh |
| AOT: `platform linker not found` | Image SDK thường không có clang | `sdk:10.0-noble-aot` |

## 🧠 Quiz

Làm [QUIZ.md](QUIZ.md) sau khi xong lab: 30 câu, đạt từ 25.

## Dọn dẹp

```powershell
docker volume rm sf24-trivy-cache
```

```powershell
docker images "sf24-*" -q | Select-Object -Unique | ForEach-Object { docker rmi -f $_ }
```
