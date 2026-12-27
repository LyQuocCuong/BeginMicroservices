# Postmortem: bản phát hành `dune`

*Số liệu từ Drill ngày 2026-12-27: 2 CPU, heap tối đa 200 MB, 20.000 giá mới mỗi giây. "Giây" là giây của Drill.*

## Tóm tắt

Để vẽ 20 lần đổi giá gần nhất, mỗi trang chép lại **toàn bộ** lịch sử giá từ lúc service khởi động. Lịch sử dài dần, nên mỗi trang nặng dần, và máy dành
gần nửa thời gian để dọn bộ nhớ. Đã sửa: chỉ giữ 20 giá cuối của mỗi sản phẩm.

## Ảnh hưởng

p50 tăng dần: 2 ms, 35 ms, 115 ms, 711 ms. Ở một lần chạy dài hơn thì lên gần 6 giây, và hơn nửa số trang lỗi. Không có thời điểm "bắt đầu sự cố" rõ ràng.

## Bằng chứng

1. RAM lên xuống kiểu răng cưa, CPU khoảng 60%. Khác với rò rỉ thuần tuý, nơi RAM chỉ đi lên.
2. `dotnet-counters`: cấp phát **3,4 GB mỗi giây**, tới **54** lần gen2 GC mỗi giây, và process dừng **0,41 giây trong mỗi giây** vì GC.
3. Heap theo thế hệ: gen0 tới gen2 chỉ khoảng 5 MB, còn **LOH 61 tới 86 MB**. Vậy phải tìm các mảng lớn, sống rất ngắn.
4. `dotnet-trace`, rồi `report topN`: `PriceHistory.Last` chiếm 17% thời gian (inclusive), bên dưới là `Buffer.Memmove` và `Monitor.Enter_Slowpath`.

Giả thuyết đã loại: *database chậm* (chờ kết nối tới 58 trang, nhưng PostgreSQL gần như rảnh; đó là hậu quả), *cần thêm RAM* (chỉ dời giờ chết).

## Nguyên nhân

`Releases/Dune.cs`: `_changes.ToArray()` chép cả danh sách, rồi mới lọc lấy 20 dòng. Sau 40 giây danh sách có 800.000 phần tử, mỗi phần tử 32 byte: khoảng
25 MB cho **mỗi trang**. Mảng trên 85.000 byte vào thẳng Large Object Heap, và chỉ gen2 GC mới dọn được. Trong lúc chép thì khoá cũng bị giữ. Bên dưới đó là lỗi
thứ hai: danh sách không bao giờ ngắn lại.

Vì sao không ai thấy: năm phút sau khi khởi động thì danh sách còn ngắn. Comment trong code còn nói bản sao là "để không ai phải chờ".

## Việc cần làm

- **Sửa:** mỗi sản phẩm một hàng đợi tối đa 20 phần tử. Bộ nhớ tối đa tính được: 1.000 × 20 × 32 byte, chưa tới 1 MB.
- **Phát hiện sớm:** alert khi thời gian GC dừng vượt 10%.
- **Ngăn cả loại lỗi:** quy tắc "mọi collection trong singleton phải có giới hạn, ghi ngay trong comment"; soak test vài giờ (Lab 22).
