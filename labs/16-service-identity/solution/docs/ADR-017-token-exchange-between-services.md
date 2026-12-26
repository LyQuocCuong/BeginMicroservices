# ADR-017 — Mỗi service một audience, và token exchange khi gọi thay user

- **Trạng thái:** Chấp nhận · **Người quyết định:** Vy (Security), Tuấn (Tech Lead), Khoa (SRE), anh Nam (kế toán)
- **Ticket:** SF-4161

## Bối cảnh

Mọi token mang `aud: shopflow`, và mọi service chấp nhận nó. Chiếm được một container là gọi được tất cả, kể cả hoàn tiền. Token của user bị
chuyển nguyên qua nhiều service, và Payment không biết service nào đang gọi.

## Quyết định

1. Mỗi service có **audience riêng** và tự kiểm tra mọi request, kể cả request từ gateway. Chỉ nhận loại `at+jwt`.
2. Endpoint **đóng theo mặc định** (fallback policy). Mở thì phải ghi `AllowAnonymous`.
3. Mỗi service một client trong Keycloak, chỉ xin được những scope nó cần.
4. Có user thì dùng **token exchange** với một audience và một scope. Không có user thì dùng client credentials. Code phải chọn rõ một trong hai, không tự đoán.
5. Thao tác nhạy cảm cần **cả scope của service lẫn role của người**. Nơi giữ dữ liệu là nơi quyết định.
6. Nhớ token theo user + audience + scope, bỏ sớm 30 giây. Khoá là hash. Không log token.
7. Keycloak không trả lời thì **503**, không hạ mức kiểm tra.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Chuyển nguyên token của user | Token bị trộm ở đâu cũng mở được mọi nơi. Vẫn chấp nhận trong một nhóm service cùng độ nhạy |
| Ordering luôn dùng token của mình | Confused deputy: Payment không biết người nào yêu cầu |
| Chỉ mTLS | Biết máy, không biết người và không biết quyền. Sẽ thêm ở Lab 31, bổ sung chứ không thay |

## Hệ quả

- Keycloak nằm trên đường đi của mỗi user mới: phải chạy nhiều bản, và phải theo dõi số lần đổi token.
- Đổi khoá ký phải làm hai bước (công bố trước, dùng sau), nếu không service từ chối token hợp lệ tới 5 phút.
- `legacy-shopflow` còn trong realm tới khi service cuối cùng chuyển xong. Phải có người chịu trách nhiệm xoá nó.
- Thêm service mới là thêm client, scope và audience mapper: cấu hình realm cần được review như code.

## Khi nào xem lại

- Keycloak hỗ trợ chính thức delegation (`act`, đang là preview ở 26.8): Payment sẽ thấy cả chuỗi service.
- Chuyển sang Entra ID: thay `TokenClient` bằng on-behalf-of, phần kiểm tra ở mỗi service giữ nguyên.
