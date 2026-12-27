# Postmortem: bản phát hành `amber`

*Số liệu từ Drill ngày 2026-12-27: 2 CPU, heap tối đa 200 MB. "Giây" là giây của Drill.*

## Tóm tắt

Mỗi trang đã xem xong vẫn nằm lại trong bộ nhớ, và còn được gọi mỗi khi có giá mới. Bộ nhớ đầy dần cho tới khi service chết. Đã sửa: trang xong thì
thôi theo dõi giá.

## Ảnh hưởng

RAM tăng khoảng 3 MB mỗi giây từ lúc đông khách, CPU từ 1% lên 51% sau 75 giây, trong khi số khách không đổi. Khách **không thấy gì** cho tới phút cuối:
p50 vẫn 1 ms. Từ giây 85 bắt đầu có trang lỗi lác đác (0,3%, rồi 0,8%), và tới giây 97 thì process biến mất. Không alert nào theo độ trễ kịp kêu.

## Bằng chứng

1. `dotnet-counters`: `dotnet.gc.last_collection.heap.size` chỉ đi lên, qua mọi lần GC. Đây là rò rỉ thật, không phải GC lười.
2. `dotnet-gcdump report`: **4.390** mảng `System.Char[]`, mỗi cái 20.024 byte, chiếm 88 trong 91 MB. Con số này gần bằng số trang đã phục vụ.
3. `dotnet-dump`, `dumpheap -stat -type LivePrice`: **4.477** object `LivePrice`, trong khi mỗi lúc chỉ có vài request.
4. `gcroot` của một object bất kỳ, đọc từ dưới lên: `LivePrice` ← `Action<PriceChange>` ← `Object[]` ← `Action<PriceChange>` ← **`PriceFeed`**.

Giả thuyết đã loại: *cache quá lớn* (không có cache nào), *GC chưa chạy* (gcdump tự chạy gen2 trước khi đếm, mà object vẫn còn).

## Nguyên nhân

`Releases/Amber.cs`: `feed.Changed += OnChanged` mà không có `-=`. `PriceFeed` là singleton, sống cùng process. Event giữ tham chiếu tới từng `LivePrice`,
nên GC không được phép thu. CPU tăng theo vì mỗi giá mới gọi **tất cả** những object bị bỏ quên.

Vì sao không ai thấy: một test mở trang một lần thì đúng. Trong code review, dòng `+=` trông hoàn toàn bình thường, và cái thiếu thì không hiện trong diff.

## Việc cần làm

- **Sửa:** `LivePrice` implement `IDisposable` và huỷ đăng ký. Container DI tự gọi `Dispose` ở cuối request.
- **Phát hiện sớm:** alert khi heap **sau GC** tăng liên tục một giờ, thay vì alert theo RAM của container.
- **Ngăn cả loại lỗi:** quy tắc review "scoped đăng ký event của singleton thì phải có `Dispose`"; test mở 1.000 trang rồi đo bộ nhớ (`Amber_survives_the_evening`).
