# Postmortem: bản phát hành `blue`

*Số liệu từ Drill ngày 2026-12-27: 2 CPU, heap tối đa 200 MB. "Giây" là giây của Drill.*

## Tóm tắt

Trang sản phẩm chiếm giữ một nhân viên phục vụ (thread) chỉ để **đứng chờ** service đánh giá. Khi đông khách, không còn ai rảnh để nhận câu trả lời.
Đã sửa: trang trả thread lại trong lúc chờ.

## Ảnh hưởng

Buổi chiều p99 là 210 ms. Trong vòng 15 giây sau khi khách tăng từ 30 lên 120 trang mỗi giây, gần như **100%** trang lỗi hoặc quá 10 giây. Không tự hồi phục.

## Bằng chứng

1. CPU 2 tới 6% trong lúc mọi trang đều chậm: mọi người đang đợi, không ai làm.
2. `dotnet-counters`: thread pool thêm tới 4 thread mỗi giây, hàng đợi vẫn dài thêm.
3. `dotnet-stack report`: 125 thread, **116** thread có cùng một đỉnh: `Task.InternalWait` ← `Stars.Average`.

Giả thuyết **sai** đã loại:

- *Database*: có tới 2.277 `NpgsqlException` mỗi giây và 521 trang đang chờ kết nối. Nhưng trong stack không ai đứng ở Npgsql. Kết nối không được trả lại vì
  không còn thread để chạy đoạn code trả nó. Đây là hậu quả.
- *Service đánh giá chậm*: nó luôn trả lời sau 200 ms, kể cả trong lúc sự cố.

## Nguyên nhân

`Releases/Blue.cs`: `reviews.GetStringAsync(...).Result`. Mỗi trang giữ một thread suốt 200 ms. Theo định luật Little: 30 trang/giây × 0,2 = 6 thread, còn ổn.
120 × 0,2 = 24 thread, trong khi pool bắt đầu với 2 và lớn chậm. Mỗi thread mới lại bị một trang mới chiếm, nên câu trả lời đã về mà không ai đọc.

Vì sao không ai thấy: máy dev có 32 luồng CPU, pool bắt đầu với 32 thread. Test gọi một trang mỗi lúc.

## Việc cần làm

- **Sửa:** `await` suốt đường đi, truyền luôn `CancellationToken`.
- **Phát hiện sớm:** alert khi `dotnet.thread_pool.queue.length` lớn hơn 0 kéo dài, hoặc số thread vượt 10 lần số CPU.
- **Ngăn cả loại lỗi:** analyzer cấm `.Result` và `.Wait()` thành lỗi build; load test chạy với đúng giới hạn CPU của production (Lab 22).
