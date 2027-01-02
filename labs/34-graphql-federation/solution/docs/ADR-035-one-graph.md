# ADR-035 — Một graph cho các màn hình đọc, mỗi team giữ phần của mình; client của ta chỉ chạy query đã đăng ký

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Linh (Frontend), Vy (Catalog), Hà (Kho), Khoa (SRE)
- **Ticket:** SF-4401

## Bối cảnh

Bốn client (web, mobile, kiosk, đối tác) dùng 60 endpoint BFF. Đa số chỉ khác nhau vài field. Mỗi màn hình mới phải chờ team BFF, và mỗi endpoint là một chỗ nữa để quên timeout, quên gọi theo lô, quên kiểm quyền.

## Quyết định

1. **Một graph ghép từ ba subgraph** (Catalog, Ordering, Inventory) bằng HotChocolate Fusion. Gateway không có field hay luật nghiệp vụ nào của riêng nó.
2. **Mỗi field có đúng một team sở hữu.** `schema.graphqls` nằm trong Git; CI ghép thử cả graph, và kiểm mọi query trong `operations/` trên graph mới.
3. **Client của ta chỉ gửi mã của query đã đăng ký.** Thêm màn hình là thêm một file `.graphql`, có review.
4. **Đối tác có khoá mới được tự viết query**, và chịu giới hạn: chi phí 1.000, sâu 10 tầng, gateway xét tối đa 1.000 phương án khi lập kế hoạch, 5 giây.
5. **Quyền được kiểm trong service sở hữu dữ liệu**, không ở gateway. Một đơn hàng có nhiều đường đi tới.
6. **Field lấy từ service khác thì nullable.** Service đó chết thì mất field, không mất trang.
7. **Ghi dữ liệu vẫn đi qua API cũ.** Graph này chỉ đọc.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Giữ BFF, viết thêm endpoint | Nhanh hơn 1–2 ms, nhưng không giải quyết việc phải chờ. BFF cũ chạy tiếp, thay dần |
| Một server GraphQL cho cả công ty | Dễ chạy hơn, nhưng mọi team lại phải chung một lần deploy |
| Mở graph cho mọi người, chỉ dựa vào giới hạn | Một query 180 ký tự đã làm Ordering hết bộ nhớ. Giới hạn là lớp thứ hai, không phải lớp đầu |
| Apollo Federation | Tốt, nhưng team viết C#, và Fusion có license MIT. Hai bên đang cùng viết một chuẩn chung, nên đổi sau vẫn được |

## Hệ quả

- Gateway là điểm chung của mọi màn hình: cần ít nhất hai bản, và một team trực nó.
- Subgraph không có giới hạn riêng, nên **chỉ gateway được gọi tới** (Lab 31).
- Lỗi một phần vẫn trả `200 OK`. Dashboard phải đếm theo mã lỗi trong nội dung, không theo HTTP status.
- **Xem lại khi:** chỉ còn một client, hoặc khi một team phải sửa cả ba subgraph cho mỗi thay đổi.
