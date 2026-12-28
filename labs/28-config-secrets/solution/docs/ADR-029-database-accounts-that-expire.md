# ADR-029 — Tài khoản database sống ngắn, mỗi service một loại

- **Trạng thái:** Chấp nhận · **Người quyết định:** Khoa (SRE), Tuấn (Tech Lead)
- **Ticket:** SF-4281

## Bối cảnh

Tám service dùng chung một tài khoản superuser, password nằm trong 11 file trong Git và đã lộ. Đổi password theo cách cũ mất ba ngày, và lỗi chỉ hiện ra nhiều
giờ sau, khi connection pool cần kết nối mới.

## Quyết định

1. **OpenBao tạo tài khoản PostgreSQL theo yêu cầu**, tự hết hạn. Quyền nằm ở nhóm của từng service; tài khoản chỉ là thành viên.
2. **`VALID UNTIL` trong database**, để hết hạn vẫn đúng khi OpenBao hỏng. Lúc xoá thì ngắt cả phiên đang mở.
3. **External Secrets đưa tài khoản vào pod dưới dạng một file**, xin nhân danh service account của chính service đó.
4. **App đổi cả connection pool khi đang chạy**: thử tài khoản mới, chuyển sang, đóng pool cũ sau một khoảng chờ.
5. **TTL > 2 × refresh + thời gian lan truyền**, có test canh. Production: refresh 20 phút, TTL 1 giờ.
6. **Config tách khỏi secret.** Địa chỉ database ở ConfigMap và đổi theo release; secret đổi bất cứ lúc nào.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Vẫn dùng chung, đổi password nhanh hơn | Vẫn có khoảng password sai, và lộ là lộ hết |
| Static role của OpenBao (giữ tên, đổi password) | Không có lúc nào hai password cùng đúng. App phải biết ngay lập tức |
| App tự gọi OpenBao | Secret không qua etcd, nhưng mọi service phải mang code đó. Xem lại nếu cần thu hồi trong vài giây |
| Managed identity (Entra ID) | Tốt nhất khi lên Azure Database for PostgreSQL. Lúc đó ADR này được thay thế |

## Hệ quả

- OpenBao thành phụ thuộc sống còn: hỏng lâu hơn TTL thì shop dừng nhận kết nối mới. Cần ba bản, auto-unseal, và alert khi `ExternalSecret` không `Ready`.
- Sau sự cố của OpenBao phải thúc External Secrets làm mới, không chờ nó tự thử lại.
- Khi có lộ: ghi lại lease đang có, cấp mới, chờ pod chuyển, rồi thu hồi đúng các lease đã ghi. Không thu hồi theo prefix, trừ khi đang bị tấn công.
- Tài khoản tạm không được sở hữu bảng. Migration dùng tài khoản riêng.
