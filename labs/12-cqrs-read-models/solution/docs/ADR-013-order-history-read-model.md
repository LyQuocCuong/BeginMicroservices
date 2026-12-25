# ADR-013 — Lịch sử đơn là read model dựng từ `orders.v1`, có thế hệ và xoá được dữ liệu cá nhân

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Linh (PO), Khoa (SRE), Vy (Security)
- **Ticket:** SF-4121

## Bối cảnh

Trang lịch sử đơn gọi 5 service, hơn 80 lượt, mất 3 giây. Gộp lượt gọi thì trang này đủ nhanh, nhưng CSKH còn cần lọc theo cách trả tiền
**và** hãng giao, sắp theo ngày giao, xem tổng số, và tìm theo tên không dấu. Không service nào có đủ dữ liệu để trả lời.

## Quyết định

1. Service `OrderHistory` đọc `orders.v1` và ghi **một document mỗi đơn** vào MongoDB (trang của khách, bảng lọc), rồi ghi Elasticsearch (tìm kiếm).
2. Commit offset sau khi **cả hai** kho đã nhận. Ghi lại một lô là vô hại ở cả hai kho.
3. Ordering đánh số event theo từng đơn. Projection áp dụng **đúng thứ tự số đó**; event đến sớm thì nằm chờ trong document, không hiển thị.
4. Mỗi lần dựng là một **thế hệ** (`v1`, `v2`) có collection, index và consumer group riêng. Đổi thế hệ bằng con trỏ và alias, chỉ khi so khớp bằng 0.
5. `orders.v1` giữ event **vô thời hạn** để dựng lại được. Đổi lại, tên, số điện thoại, địa chỉ trong event được mã hoá bằng khoá riêng từng khách.
6. Ghi xong trả về mã đơn và version. Trang lịch sử chờ tối đa 0,5 giây để có version đó, không kịp thì nói rõ là đang xử lý.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Chỉ API composition | Đủ cho trang của khách; bảng lọc phải kéo 13.000 dòng để hiện 20 |
| Chỉ Elasticsearch | Làm được cả hai việc, nhưng tài liệu mới hiện sau tối đa 1 giây; trang của khách cần đọc ngay |
| "Version cao nhất thắng", bỏ event đến muộn | Event chỉ chứa phần thay đổi, bỏ `OrderPaid` là mất cách trả tiền |
| Retention 30 ngày như Lab 09 | Dựng lại là mất đơn cũ hơn 30 ngày |
| Tombstone + compaction để xoá người | Topic key theo mã đơn, và compaction làm mất lịch sử |

## Hệ quả

- Được: trang và bảng lọc trả lời vài mili-giây, vẫn chạy khi 5 service kia hỏng. Đổi analyzer hay model đọc không phải dừng.
- Mất: thêm hai kho phải vận hành; dữ liệu trễ vài chục mili-giây; mọi thế hệ đều là một bản sao dữ liệu cá nhân phải xoá.
- Hai bước đổi (alias, con trỏ) không cùng lúc: trong vài mili-giây hai màn hình ở hai thế hệ. Chấp nhận được vì hai thế hệ giống nhau.
- Mất kho khoá là mất tên của mọi khách trong event cũ: phải sao lưu, và bản sao lưu cũng phải xoá khoá đúng hạn.

## Khi nào xem lại

- Dựng lại mất quá lâu: dựng từ snapshot của Ordering, rồi đọc tiếp topic.
- Cần báo cáo tổng hợp nhiều năm: đưa vào kho dữ liệu, không nhồi thêm vào read model này.
