# ADR-018 — Quyền theo quan hệ nằm trong OpenFGA, việc chặn nằm ở từng service

- **Trạng thái:** Chấp nhận · **Người quyết định:** Vy (Security), Tuấn (Tech Lead), Khoa (SRE), Hà (kho Hà Nội)
- **Ticket:** SF-4171

## Bối cảnh

Ordering chỉ kiểm tra "là quản lý kho", nên quản lý kho nào cũng xem và huỷ được đơn của mọi kho. Mỗi service có luật riêng. Thu hồi quyền có khi
hai ngày mới có hiệu lực. Đại lý cần xem đơn của mình ở mọi kho.

## Quyết định

1. Một **model OpenFGA** chung cho kho, vùng, đại lý, đơn. Có test cạnh nó, và chỉ pipeline được phát hành.
2. **Staff là nguồn sự thật.** OpenFGA giữ bản sao, được cập nhật bằng outbox: theo thứ tự, idempotent, đối soát định kỳ.
3. **Không lưu đơn trong OpenFGA.** Ordering gửi kho và đại lý của đơn kèm theo câu hỏi.
4. Danh sách: hỏi các kho và đại lý được xem, rồi lọc bằng SQL. Có test so danh sách với từng câu hỏi lẻ.
5. **Xem** được dùng câu trả lời cũ tới 10 giây. **Thay đổi** (huỷ đơn, giao việc) luôn hỏi ngay, đi qua mọi cache.
6. OpenFGA không trả lời: thao tác thay đổi trả **503**. Thao tác xem dùng câu trả lời cũ tối đa 5 phút, chưa có câu trả lời thì **503**.

Vy và Hà chấp nhận rủi ro ở mục 6: người vừa mất quyền ngay trước sự cố có thể còn **xem** được tới 5 phút.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Role cho từng kho (`manager-hanoi`) | Số role tăng theo số kho; không diễn tả được vùng và đại lý |
| OPA cạnh từng service | Phải đưa toàn bộ quan hệ tới từng service; không có "người này xem được những gì" |
| Chép mọi đơn sang OpenFGA | Thêm 100.000 sự thật phải đồng bộ, và danh sách bị cắt ở 1.000 |

## Hệ quả

- OpenFGA là phụ thuộc của mọi service: phải chạy nhiều bản, có database riêng, có xác thực.
- Câu SQL lọc danh sách lặp lại một phần luật. Đổi quyền xem đơn thì phải sửa hai chỗ; test sẽ báo.
- Người mới được cấp quyền có thể phải đợi 10 giây.

## Khi nào xem lại

- Có thứ gì đó mà người dùng chia sẻ từng cái một: khi đó phải lưu tuple cho từng cái, và cần chỉ mục riêng để tìm kiếm.
- Security cần cửa sổ dưới 10 giây cho thao tác xem: Staff phát event để các service xoá câu trả lời đã nhớ.
