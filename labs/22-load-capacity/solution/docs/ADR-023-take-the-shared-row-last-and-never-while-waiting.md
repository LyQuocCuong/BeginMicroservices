# ADR-023 — Lấy dòng dùng chung sau cùng, và không bao giờ giữ nó trong lúc chờ người khác

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Ngân (Kế toán), Khoa (SRE)
- **Ticket:** SF-4221

## Bối cảnh

Checkout lấy số hoá đơn, ghi đơn và gọi ngân hàng (0,3 giây) trong **một** transaction. Số hoá đơn nằm ở một dòng duy nhất, vì cơ quan thuế không
chấp nhận số bị nhảy. Dòng đó bị khoá suốt lúc ngân hàng suy nghĩ, nên cả shop chỉ bán được khoảng 3 đơn mỗi giây, bao nhiêu replica cũng vậy.
Ngày thường không ai thấy.

## Quyết định

1. **Không gọi ra ngoài khi đang mở transaction.** Không ngân hàng, không HTTP, không broker.
2. Checkout có ba bước: ghi đơn `pending` → gọi ngân hàng, không giữ kết nối nào → một transaction ngắn lấy số hoá đơn và đổi sang `paid`.
3. Dòng dùng chung được lấy ở transaction ngắn nhất có thể. Service đo thời gian giữ dòng đó, vì không biểu đồ CPU nào thấy được nó.
4. Capacity tính bằng **số giây tài nguyên cho mỗi lượt khách**, không tính bằng "số user" hay "request mỗi giây". Mục tiêu lúc cao điểm: không gì bận quá 60%,
   và mất một replica vẫn chịu được.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Thêm replica | Đo thật: 2 replica hay 8 replica đều khoảng 3 đơn mỗi giây |
| Tăng connection pool | Chỉ thêm chỗ đứng chờ, và nhanh chạm giới hạn 100 kết nối của PostgreSQL |
| `SEQUENCE` cho số hoá đơn | Nhanh nhất, nhưng rollback để lại lỗ hổng trong dãy số. Dùng nó khi kế toán cho phép |
| Cấp số hoá đơn bằng job chạy sau | Tốt khi khách không cần thấy số ngay. Giữ làm bước kế nếu dòng này lại thành nút thắt |

## Hệ quả

- Có trạng thái mới: đơn `pending`. Nếu service chết sau khi ngân hàng đã trừ tiền, cần một job hỏi lại ngân hàng theo mã đơn (idempotency, Lab 08; saga, Lab 15).
  Lab này **chưa** có job đó.
- Số hoá đơn theo thứ tự **trả tiền xong**, không theo thứ tự đặt.
- Thứ dùng chung kế tiếp là CPU của PostgreSQL. Con số ở trong [bản tính capacity](capacity-black-friday.md), và phải đo lại sau mỗi thay đổi lớn.
