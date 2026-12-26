# ADR-020 — Phần lớn test dừng ở ranh giới của một service

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Minh (Ordering), Linh (Catalog), Khoa (SRE)
- **Ticket:** SF-4191

## Bối cảnh

Bộ E2E chung chạy 50 phút và đỏ ngẫu nhiên. Cả team bấm chạy lại đến khi xanh, và một lỗi thật đã lọt lên production theo cách đó.

## Quyết định

1. Mỗi service có **component test**: service thật, database thật và broker thật (Testcontainers). Hàng xóm và đồng hồ nghiệp vụ là giả.
2. Dùng chung **container**, không dùng chung **dữ liệu**: mỗi test một database và một tiền tố queue.
3. Hàng xóm giả lấy câu trả lời từ **contract** mà bên thật cũng kiểm tra. Không ai tự gõ JSON.
4. Không `Task.Delay` để chờ kết quả. Chờ **điều kiện**, có một giới hạn chung và dài.
5. Chỉ luồng ra tiền có **test toàn hệ thống** (`Aspire.Hosting.Testing`). Thêm một test ở tầng này phải nói được vì sao tầng dưới không thấy lỗi đó.
6. Không tự động chạy lại test đỏ. Test flaky vào khu cách ly, có ticket và hạn hai tuần. Hết hạn thì sửa hoặc xoá.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Giữ E2E, tự động chạy lại 3 lần | Lỗi chạy đua thật cũng được "chữa" y như vậy |
| Mock mọi thứ trong bộ nhớ | Không thấy lỗi SQL, serializer, timeout, retry |
| Môi trường tạm cho từng PR, chạy hết E2E | Bỏ được dữ liệu chung, nhưng vẫn chậm và vẫn khó tìm chỗ hỏng |

## Hệ quả

- Máy build phải có Docker.
- Contract trở thành thứ phải giữ: đổi field thì đổi contract trước.
- Lỗi chỉ xuất hiện khi nhiều service cùng chạy vẫn có thể lọt. Bù bằng test toàn hệ thống, canary (Lab 30) và cảnh báo theo SLO (Lab 21).

## Khi nào xem lại

- Test toàn hệ thống vượt 10 ca, hoặc chạy quá 5 phút.
- Một lỗi trên production mà không tầng nào có thể thấy.
