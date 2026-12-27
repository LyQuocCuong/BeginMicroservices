# Black Friday cần bao nhiêu máy?

**Trả lời ngắn:** **5 replica** của shop (mỗi replica 0,5 CPU, 300 MB RAM), thay cho 2 replica ngày thường. Database giữ nguyên. Tiền phải duyệt là
**3 replica thêm × số giờ của đợt bán × giá một replica mỗi giờ**.

Điều kiện: bản sửa checkout (SF-4221) phải lên production trước. Với bản cũ thì **không số máy nào đủ**.

*Đo ngày 2026-12-27, trên laptop, với database gần như trống. Trước khi ký phải đo lại trên môi trường giống production.*

## Nhu cầu

| | Ngày thường | Black Friday | Lấy từ đâu |
|---|---|---|---|
| Lượt khách mỗi giây lúc cao điểm | 10 | 100 | Dự báo của marketing |
| Tỉ lệ khách trả tiền | 8% | 8% | Giả định, cần kiểm tra với số của năm ngoái |
| Đơn mỗi giây | 0,8 | 8 | Tính từ hai dòng trên |

## Mỗi lượt khách tốn gì

Đo ở đúng 100 khách mỗi giây, 5 replica:

| Tài nguyên | Mỗi lượt | Bận 100% ở | Thêm replica có giúp không? |
|---|---|---|---|
| CPU của shop | 10,9 ms | 46 khách/giây cho **mỗi** replica | Có |
| CPU của PostgreSQL | 1,6 ms | khoảng 640 khách/giây | Không |
| Dòng số hoá đơn | 0,2 ms (bản cũ: 23 ms) | khoảng 4.500 khách/giây (bản cũ: 44) | Không |

Quy tắc: lúc cao điểm không gì bận quá 60%, và chết một replica vẫn chịu được. 100 × 10,9 ms / 0,5 CPU / 60% = 3,6, làm tròn lên 4, cộng 1 dự phòng.
Con số này hơi thận trọng: khi thử tăng dần, mỗi replica chịu được nhiều hơn bản tính.

## Kết quả thử

100 khách mỗi giây với 5 replica: trang sản phẩm p95 5 ms, checkout p95 313 ms (ngân hàng đã chiếm 300), không lỗi, không khách nào bị bỏ sót.

## Điều có thể làm con số này sai

- **Khách khác năm ngoái.** Tỉ lệ trả tiền gấp đôi thì phải đo lại, vì checkout tốn hơn xem trang.
- **Ngân hàng cũng gặp Black Friday.** Nếu họ chậm từ 0,3 lên 3 giây thì shop vẫn chạy, nhưng khách phải đợi. Họ có giới hạn số lần gọi mỗi giây không? Phải hỏi.
- **Database thật to hơn.** Bảng nhiều triệu dòng đọc chậm hơn bảng của lab.
- **Bài thử chỉ kéo dài 40 giây.** Chưa biết gì về rò rỉ bộ nhớ hay disk đầy sau 4 giờ. Cần một bài soak test.

## Nếu khách đông hơn dự kiến

- 150 khách/giây: 7 replica. 200 khách/giây: 9 replica. Bật sẵn trước giờ G, đừng đợi autoscaling.
- Trên 380 khách/giây: thêm replica không còn đủ, phải nâng database trước.
- Vượt hơn nữa: phòng chờ (Lab 14) và từ chối bớt (Lab 07), để những khách đã vào được vẫn mua được.
