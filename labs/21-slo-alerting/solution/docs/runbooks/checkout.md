# Runbook: checkout

**Lời hứa:** 99,9% checkout nhận câu trả lời tốt trong 1 giây, tính trên 30 ngày. **Người giữ lời hứa:** team Ordering.

## `CheckoutBurnsBudget`

**Khách đang thấy gì:** bấm "Đặt hàng" thì lỗi, hoặc phải đợi quá 1 giây.

1. **Còn đang xảy ra không?** Mở [dashboard](http://localhost:22100), xem *Burn rate*. Đường 5 phút đã xuống dưới 1 thì lỗi đã hết: đừng làm gì vội, sang bước 4.
2. **Vừa có gì thay đổi?** Có deploy hay đổi cấu hình trong 1 giờ qua thì **rollback trước, tìm nguyên nhân sau**.
3. **Không có gì thay đổi?** Lấy một checkout lỗi, mở trace của nó (Lab 20) và xem nó dừng ở service nào. Ngân hàng hỏng thì bật chế độ nhận đơn, thu tiền sau.
4. **Xong rồi:** ghi lại lúc bắt đầu, lúc hết, và phần budget đã mất. Một sự cố ăn hơn 20% budget thì phải có postmortem.

**Gọi thêm ai:** sau 30 phút chưa biết nguyên nhân thì gọi Tech Lead. Đừng chịu một mình.

## `CheckoutNoData`

Không ai gửi số liệu trong 5 phút. **Coi như checkout đã chết** cho tới khi chứng minh được điều ngược lại: tự đặt một đơn.
Đặt được thì chỉ đường gửi số liệu bị đứt: xem `http://localhost:22190` và log của Ordering.
