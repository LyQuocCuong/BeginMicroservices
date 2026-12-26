# ADR-016 — Quy trình giao hàng trả góp chạy bằng Temporal

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Khoa (SRE), Linh (PO), anh Nam (kế toán)
- **Ticket:** SF-4151

## Bối cảnh

Đơn trả góp đi qua nhiều service, chờ người duyệt tới 3 ngày, có nhắc, có hạn chót, và phải hoàn tác khi dở dang. Saga tự viết giữ trạng thái
trong RAM ở vài chỗ: deploy là mất. Quy trình còn đổi thường xuyên, trong khi luôn có đơn đang chờ.

## Quyết định

1. Quy trình nằm trong **một workflow Temporal** tại service `Fulfilment`. Các service khác không biết Temporal tồn tại.
2. Mọi việc chạm ra ngoài là **activity**, gửi **khoá idempotency lấy từ mã đơn**. Lời từ chối của nghiệp vụ là lỗi không retry; mất trả lời thì retry không giới hạn.
3. Đăng ký hoàn tác **trước** khi làm bước đó, chạy ngược, với `CancellationToken.None`.
4. Mã workflow = `fulfilment-{mã đơn}`, `UseExisting` + `RejectDuplicate`.
5. Đổi thứ tự hoặc thêm bước: bắt buộc `Workflow.Patched`, và CI phải có **replay test** với history của bản đang chạy.
6. Dữ liệu cá nhân không nằm trong input, kết quả activity hay mã workflow, vì tất cả nằm trong history và hiện trên UI.
7. Thời hạn (nhắc, hạn chót) là một phần của input: đổi chính sách không ảnh hưởng đơn đang chờ.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Event nối nhau (choreography, Lab 08) | Hợp với 2–3 bước. Ở đây không nơi nào trả lời được "đơn này đang ở đâu" |
| Saga của Wolverine | Không thêm hạ tầng, có hẹn giờ; hợp nếu quy trình ngắn. Không có lịch sử từng bước để xem và replay |
| Bảng + vòng lặp tự viết | Số dòng code tương đương (xem README), nhưng phải tự lo lease, hẹn giờ, đổi phiên bản, giao diện xem |

## Hệ quả

- Thêm một cụm Temporal và database của nó phải vận hành: backup, nâng cấp từng bản minor, theo dõi.
- Temporal ngừng thì không đơn nào đi tiếp, nhưng cũng không mất đơn nào đã nhận.
- Mỗi đơn chậm hơn gọi thẳng; không đặt trên đường khách đang chờ câu trả lời.
- Người viết workflow phải biết luật tất định. .NET **không** chặn `DateTime.UtcNow` lúc biên dịch lẫn lúc chạy.

## Khi nào xem lại

- Chỉ còn một, hai quy trình ngắn dùng nó: không đáng một cụm riêng, quay về Wolverine.
- Deploy nhiều phiên bản song song được (Kubernetes, Lab 25): chuyển từ `Patched` sang Worker Versioning.
