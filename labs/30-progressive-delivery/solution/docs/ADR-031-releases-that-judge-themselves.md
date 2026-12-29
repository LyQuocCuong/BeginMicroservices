# ADR-031 — Bản mới đi qua canary tự chấm điểm; hành vi rủi ro nằm sau cờ

- **Trạng thái:** Chấp nhận · **Người quyết định:** Khoa (SRE), Tuấn (Tech Lead), Mai (Product)
- **Ticket:** SF-4301

## Bối cảnh

Rolling update đưa một bản lỗi tới 100% khách trong chưa đầy một phút. Mọi pod đều `Ready`, HTTP trả 200, nên không dashboard nào đỏ. Bốn mươi phút sau, bộ phận
kế toán mới là người phát hiện tỉ lệ thanh toán giảm 8%.

## Quyết định

1. **Checkout phát hành bằng canary của Argo Rollouts**: 5% → 25% → 100%, gateway chia khách qua HTTPRoute.
2. **Mỗi nấc có một phép chấm tự động.** Trượt thì quay về bản cũ, không chờ người.
3. **Luôn có ít nhất một metric nghiệp vụ** (`checkout.payments`), so bản mới với bản cũ **trong cùng một phút**, không so với con số cố định.
4. **Ít khách quá thì câu trả lời là "chưa biết"**: canary dừng lại chờ người, không tự đi tiếp.
5. **Hành vi rủi ro nằm sau một cờ**, mặc định tắt, mở theo *khách hàng* chứ không theo request. Cờ hỏi qua OpenFeature; flagd chỉ là một provider.
6. **Mỗi cờ có chủ và ngày phải gỡ.** Giá trị mặc định trong code là hành vi đang chạy tốt.
7. **Bản cũ và bản mới phải chạy song song được**: schema theo expand/contract (Lab 26), message theo quy tắc tương thích (Lab 14).

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Rolling update, theo dõi kỹ hơn | Người nhìn dashboard chậm hơn máy, và lúc 2 giờ sáng thì không có ai nhìn |
| Blue/green | Đơn giản hơn, quay về cũng nhanh. Nhưng lúc chuyển là chuyển 100% khách, nên lỗi chỉ lộ ra với khách thật thì tất cả cùng gặp. Vẫn là lựa chọn cho worker đọc hàng đợi |
| Chỉ dùng cờ, không canary | Cờ không che được phần không nằm sau cờ: nâng cấp thư viện, .NET, cấu hình |
| Chỉ so với ngưỡng cố định 92% | Ngân hàng bảo trì là mọi bản phát hành đều bị trả về |

## Hệ quả

- Một lần phát hành mất vài phút thay vì vài chục giây. Bản vá khẩn có thể bỏ qua canary bằng `promote --full`, và phải ghi lại vì sao.
- Trong lúc phát hành, cùng một khách có thể gặp cả hai bản. API không được đòi hỏi khách ở yên một bản.
- Argo Rollouts không ghi vào Git. Sau khi nó trả về bản cũ, Rollout ở trạng thái `Degraded` cho tới khi có người revert trong Git.
- Prometheus thành phụ thuộc của việc phát hành. Nó chết thì không phát hành được, và như vậy là đúng.
