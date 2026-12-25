# ADR-007: Gateway mỏng bằng YARP, web có BFF riêng, giới hạn đếm chung ở Redis

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Khoa (SRE), Linh (PO)
- **Ticket:** SF-4061

## Bối cảnh

Web giữ địa chỉ của từng service nên đổi tên service là hỏng web. Đối tác acme gửi 500 request/giây làm khách mua hàng chậm theo.
Gateway sẽ chạy 3 replica, nên bộ đếm trong RAM cho acme qua gấp 3 giới hạn.

## Quyết định

1. **YARP** làm gateway: một route cho mỗi service, nhận diện client từ API key, giới hạn theo client, ghi đè header định danh.
2. **Không có luật nghiệp vụ trong gateway.** `GatewayStaysThinTests` chặn việc đọc body và tham chiếu kiểu dữ liệu của service.
3. Web có **BFF riêng** do team web sở hữu. Đơn hàng là phần bắt buộc; tên sản phẩm và vận chuyển là phần phụ, thiếu thì trả một phần kèm `missing`.
4. Bộ đếm nằm ở **Redis**, một Lua script cho mỗi request, fixed window.
5. Redis không trả lời trong 100 ms: request đó dùng **bộ đếm tại chỗ với giới hạn / số replica**. Lỗi 3 lần liên tiếp thì nghỉ gọi Redis 1 giây.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Kong hoặc Envoy | Tốt, nhưng thêm ngôn ngữ cấu hình và runtime mới; cả công ty đang dùng .NET. Xem lại khi có nhiều nền tảng |
| Bộ đếm trong RAM, giới hạn chia 3 | Autoscale đổi số replica là sai; chỉ dùng làm đường lui |
| Redis hỏng thì cho qua hết | Đối tác ồn ào lại làm chậm mọi người đúng lúc hệ thống đang yếu |
| Redis hỏng thì từ chối hết | Bộ đếm hỏng mà đóng cửa hàng |

## Hệ quả

- Được: đổi địa chỉ service chỉ sửa cấu hình gateway; đối tác vượt giới hạn không chiếm chỗ của khách.
- Mất: thêm một chặng mạng, thêm một lượt gọi Redis mỗi request; gateway trở thành thứ phải có nhiều replica.
- Fixed window cho phép dồn cục đầu mỗi ô. Dùng ô nhỏ hơn nếu service phía sau không chịu được.

## Khi nào xem lại

- Có client thứ hai (mobile) cần trang khác hẳn: thêm BFF, không nhồi vào Web BFF.
- Cần giới hạn theo người dùng thay vì theo key (sau Lab 16).
- Endpoint đăng nhập, thanh toán: khi Redis hỏng thì **từ chối**, không dùng đường lui này.
