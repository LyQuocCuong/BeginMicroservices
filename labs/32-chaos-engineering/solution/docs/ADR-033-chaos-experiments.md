# ADR-033 — Đơn hàng có trước, tiền thu sau; và mỗi quý một lần chứng minh điều đó

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Khoa (SRE), Mai (Product), Lan (Finance)
- **Ticket:** SF-4321

## Bối cảnh

Checkout có hai pod, có cache, có circuit breaker, nên ai cũng tin là nó chịu lỗi. Sáu thí nghiệm cho thấy năm điểm yếu: cache chậm làm khách chờ gần 4 giây,
đồng hồ lệch một phút làm mọi đơn bị từ chối, và đĩa đầy làm 266 khách mất tiền mà không có đơn.

## Quyết định

1. **Ghi đơn `pending` trước, trừ tiền sau.** Bước sau hỏng thì một worker làm lại với cùng mã đơn.
2. **Payment không trả lời trong 0,8 giây thì vẫn nhận đơn** (`202`). Finance chấp nhận thu tiền trễ.
3. **Cache chậm là cache hỏng:** timeout 50 ms nằm *trong* circuit breaker.
4. **Giữa các service chỉ gửi khoảng thời gian, không gửi giờ.**
5. **Thí nghiệm là code:** nằm trong Git, có dự đoán viết trước, có nhãn mục tiêu, có `duration`, có nút dừng. Chaos Mesh chỉ được chạm vào namespace có annotation.
6. **Chạy ở staging sau mỗi lần đổi timeout, retry hoặc hạ tầng, và mỗi quý một game day.** Lên production khi staging không còn gì mới để học.
7. **Mỗi phát hiện thành một test chạy nhanh**, để lỗi không quay lại.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Transaction phân tán giữa đơn và tiền | Hai database, hai service. Khoá chéo làm cả hai cùng chết (Lab 08) |
| Ghi đơn vào Redis khi đĩa đầy | Thêm một đường ít ai chạy, hỏng đúng lúc cần. Alert đĩa 80% rẻ hơn |
| Chaos Monkey chạy ngẫu nhiên ngay từ đầu | Chưa có nút dừng và chưa biết trạng thái bình thường thì đó là sự cố, không phải thí nghiệm |

## Rủi ro chấp nhận

**Đĩa của database đơn hàng đầy thì không bán được.** Không ai mất tiền, và shop tự chạy lại khi có chỗ trống. Giảm rủi ro bằng alert ở 80% và 90%. Chủ: Khoa. Xem lại khi doanh thu một giờ vượt chi phí
của một database dự phòng.

## Hệ quả

- Có đơn đã nhận mà chưa thu được tiền. Cần một con số trên dashboard: bao nhiêu đơn `pending` quá 5 phút, và quy định huỷ sau bao lâu.
- Khách có thể nhận `202` rồi thẻ bị từ chối. Cần email cho họ biết.
- Worker ở cả hai pod có thể cùng trừ một đơn. Không sao, vì Payment nhận ra mã đơn.
