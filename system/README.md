# ShopFlow: hệ thống hoàn chỉnh, lớn dần theo từng module

Mỗi lab là một lát cắt độc lập. Phần đã học được ghép vào đây ở cuối mỗi module.

| Service | Cổng khi chạy riêng | Database | Làm gì | Từ lab |
|---|---|---|---|---|
| Catalog | 5131 | `catalog` | Sản phẩm và giá | 03 |
| Inventory | 5132 | `inventory` | Tồn kho, giữ hàng | 03 |
| Ordering | 5133 | `ordering` | Nhận đơn, gọi Catalog và Inventory | 03 |

## Chạy

Cần Docker. Dashboard ở cổng 5135, link có token in ra console.

```powershell
dotnet run --project system/src/ShopFlow.AppHost
```

```powershell
dotnet run --project system/tests/ShopFlow.Platform.Tests
```

```powershell
dotnet run --project system/tests/ShopFlow.AppHost.Tests
```

`Platform.Tests` kiểm chuẩn chung và không cần Docker. `AppHost.Tests` chạy cả hệ thống thật.

## Quy tắc

- Mỗi service có database riêng, chỉ nhận connection string của mình.
- Gọi nhau bằng tên (`http://catalog`), không bằng địa chỉ.
- `/health/live` không kiểm gì; `/health/ready` chỉ kiểm thứ service sở hữu.
- `ShopFlow.ServiceDefaults` không chứa nghiệp vụ.
- Service mới: `dotnet new shopflow-service` (xem [Lab 03](../labs/03-local-platform-aspire/README.md#bước-6-service-thứ-tư-trong-vài-phút)), rồi thêm vào solution, `AppHost.cs` và `ServiceHosts.cs`.

Trạng thái hiện tại: **Module 0**. Giữ hàng bị timeout có thể để lại hàng bị trừ mà không có đơn; Lab 07, 11 và 15 xử lý.
