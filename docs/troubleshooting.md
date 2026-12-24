# Troubleshooting — lỗi thường gặp

> Bổ sung dần theo lab. Lỗi `NotImplementedException: TODO Lab NN (n)` nghĩa là bạn chưa làm TODO đó.

| Lỗi | Nguyên nhân | Cách sửa | Lab |
|---|---|---|---|
| Gọi service đã tắt mất 2–4 giây mới báo lỗi (Windows) | Kết nối bị từ chối mất ~2 giây mỗi địa chỉ, `localhost` có hai địa chỉ | Đặt timeout ngắn (Lab 07) | 00 |
| k6 trong Docker không gọi được host | Dùng `localhost` bên trong container | Dùng `host.docker.internal` (script `load/run.ps1` đã làm) | 00 |
| Hết hàng mà API trả 503 | `EnsureSuccessStatusCode` chạy trước khi xét 409 | Xét câu trả lời nghiệp vụ trước | 00 |
| Phân tích repo thật ra 100% ở mọi cặp | Commit quá to hoặc quá ít | Chọn repo commit theo ticket, chỉnh `--max-files` | 01 |
| `address already in use 127.0.0.1:5110` | Lần chạy `chatty` trước chưa tắt | Tắt process đang giữ cổng 5110 | 01 |
| Độ trễ giả lập 1 ms đo ra 10–15 ms | `Task.Delay(1)` trên Windows chờ nhịp đồng hồ kế tiếp | Dùng busy-wait cho độ trễ nhỏ | 01 |
| `git log failed … exit code 128` | Đường dẫn không phải repo git | Trỏ `--git` vào thư mục có `.git` | 01 |
| `REFUSED DualWrite -> ReadNew: … rows differ` | Chưa backfill, hoặc có lần copy bị lỗi | `backfill`, rồi `verify`, còn lệch thì `repair` | 02 |
| `The connection pool has been exhausted` khi đơn bị từ chối dồn dập | Giữ connection này lại xin connection khác từ cùng pool | Đọc trên cùng connection/transaction, hoặc trả connection trước | 02 |
| Lệnh chuyển phase chờ mãi khi có tải | Dùng `FOR SHARE`: người đọc mới liên tục chen lên trước | Dùng advisory lock | 02 |
| `verify` báo lệch khi shop đang bán, chạy lại thì hết | Đọc hai database ở hai thời điểm | Đọc lại các dòng nghi ngờ một lần nữa rồi mới kết luận | 02 |
| `port is already allocated` ở 5434 | Có PostgreSQL khác dùng cổng này | Đổi cổng trong `docker-compose.yml`; đặt `LAB02_SERVER` (Migrator) và `Database__Server` (API) | 02 |
| `ConnectionStrings:database is not configured` | Chạy service trực tiếp, không qua AppHost | Chạy AppHost hoặc đặt `ConnectionStrings__database` | 03 |
| `No such host is known (catalog)` | Thiếu `AddServiceDefaults()` hoặc `WithReference(catalog)` | Thêm phần thiếu, xem biến môi trường trong dashboard | 03 |
| `ASPIRE012`, `AddProject` obsolete | Code mẫu trước Aspire 17 | `Microsoft.NET.Sdk` + `Aspire.Hosting.Dotnet`, `AddDotnetProject` | 03 |
| `NU1903` YamlDotNet 18.1.0 | Package bắc cầu của Aspire 17.0.2 | Ghim 18.1.2 trong `Directory.Packages.props` và tham chiếu từ AppHost; bỏ khi Aspire nâng | 03 |
| Còn container `postgres-xxxxxxxx` | AppHost bị kill thay vì `Ctrl+C` | Xem `docker ps`, xoá đúng container đó | 03 |
| Số đo khởi động nhỏ vô lý | Service cũ còn chiếm cổng và trả lời thay | Tắt service cũ; script đo phải kiểm cổng trước | 03 |
