# Runbook: confirmation

**Lời hứa:** 99% đơn hàng được xác nhận hoặc từ chối trong 2 phút, tính trên 30 ngày. **Người giữ lời hứa:** team Ordering, cùng với Payment.

## `ConfirmationBurnsBudget`

**Khách đang thấy gì:** đặt hàng được, rồi đơn cứ "đang xử lý". Biểu đồ HTTP lúc này thường **xanh hết**. Đừng để nó đánh lừa.

1. **Đơn chờ có tăng không?** `select count(*), min(placed_at) from orders where answered_at is null;` Vẫn tăng nghĩa là không ai xử lý.
2. **Ai đang giữ hàng đợi?** Xem consumer lag của Payment (Lab 09). Consumer còn sống mà lag tăng: một message độc đang chặn đường.
3. **Khởi động lại consumer** là an toàn, vì consumer chạy lại được (idempotent, Lab 08).
4. Hết sự cố, alert còn kêu tối đa khoảng 30 phút. Đơn đã trễ thì vẫn là trễ: báo CSKH danh sách khách cần nhắn tin.

## `ConfirmationNoData`

Như `CheckoutNoData`. Hai alert này kêu cùng lúc thì là Ordering đã tắt.
