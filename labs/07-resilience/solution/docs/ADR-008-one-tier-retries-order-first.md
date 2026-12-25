# ADR-008 — Chỉ một tầng được retry, đơn hàng được lưu trước khi thu tiền

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Linh (PO), Khoa (SRE), anh Nam (kế toán)
- **Ticket:** SF-4071

## Bối cảnh

Thứ Sáu, ngân hàng trả lời mỗi giao dịch mất 5 giây. Ordering giữ transaction database trong lúc chờ Payment, nên trang chủ cũng chậm
theo. Mỗi tầng đều có retry riêng do từng team tự thêm.

## Quyết định

1. **Lưu đơn trước, trả connection, rồi mới gọi Payment.** Không bao giờ giữ connection database trong lúc chờ một service khác.
2. Web đặt **ngân sách 2,5 giây** cho cả chuỗi. Phần còn lại đi theo header `X-Budget-Ms`; service nào cũng được rút ngắn, không được kéo dài.
3. **Chỉ Ordering retry** lời gọi Payment: tối đa 3 lần, backoff có jitter, retry budget 10%. Web và Payment không retry.
4. Payment nhận `PUT /payments/{orderId}`. Mã đơn là idempotency key ở cả Payment lẫn ngân hàng.
5. Payment có hàng chờ ngắn. Đầy thì trả `503` + `Retry-After`; Ordering hiểu là "đừng gọi lại ngay".
6. Không biết kết quả thì **nhận đơn ở trạng thái "chờ thanh toán"**, worker thu tiền sau với cùng mã đơn. Thẻ bị từ chối thì vẫn là từ chối.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Tăng connection pool | 40 đơn/giây × 5 giây cần 200 connection; ngân hàng chậm 10 giây thì cần 400 |
| Retry ở Web | Web không biết tiền đã trừ chưa; gọi lại cả phần Ordering đã làm xong |
| Retry ở service mesh (Lab 31) | Mesh không biết đơn nào idempotent, không biết "chờ thanh toán" là một kết quả chấp nhận được |
| Báo lỗi cho khách | Mất đơn, trong khi tiền có thể đã bị trừ |

## Hệ quả

- Được: ngân hàng chậm thì khách vẫn xem hàng và đặt hàng được.
- Mất: có đơn chưa thu được tiền. Kho **không giao** đơn đang chờ thanh toán; anh Nam theo dõi số đơn chờ mỗi ngày.
- Đơn chờ có thể cuối cùng bị từ chối: cần báo khách và trả hàng đã giữ. Lab 15 (Temporal) làm phần này.

## Khi nào xem lại

- Bán hàng số hoặc flash sale (Lab 14): giao ngay hoặc hàng rất ít thì không nhận đơn khi chưa có tiền.
- Payment có nhiều replica sau load balancer: tính lại retry, vì lần gọi sau có thể rơi vào replica khoẻ.
