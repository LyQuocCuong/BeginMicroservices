# ADR-030 — Consumer co giãn theo việc đang chờ, trong một ngân sách kết nối

- **Trạng thái:** Chấp nhận · **Người quyết định:** Khoa (SRE), Tuấn (Tech Lead)
- **Ticket:** SF-4291

## Bối cảnh

Shipping chờ hãng vận chuyển phần lớn thời gian, nên CPU không nói lên điều gì: 400.000 đơn đang chờ mà HPA theo CPU vẫn giữ một pod. Ban đêm thì ngược lại,
pod chạy không công. Mặt khác, mỗi pod thêm vào là thêm kết nối tới một PostgreSQL chỉ có 100 chỗ, dùng chung với service khác.

## Quyết định

1. **Consumer co giãn theo lag của Kafka, bằng KEDA**, từ 0 tới số partition (12). API co giãn theo CPU, bằng HPA, và không bao giờ về 0.
2. **`lagThreshold` = tốc độ đo được của một pod × thời gian chờ chấp nhận được** (khoảng một phút), không phải con số mặc định.
3. **Trần số pod được tính từ database**: số pod tối đa × cỡ pool ≤ một nửa `max_connections`. Có test canh.
4. **`fallback`** với `currentReplicasIfHigher`: KEDA không thấy Kafka thì có ít nhất 3 pod, và không cắt bớt pod đang làm.
5. **Consumer phải chịu được việc bị tắt bất cứ lúc nào**: lưu xong mới commit, trả partition sạch sẽ, `Close()` khi dừng.
6. **Số pod chỉ có một chủ.** Không ghi `replicas` trong Deployment.
7. **Đợt cao điểm biết trước thì chuẩn bị trước** (nâng `minReplicas`, hoặc trigger `cron`). Autoscaler không phải là kế hoạch cho 10 giây đầu.
8. **API từ chối sớm phần vượt sức**, và readiness không đổi chỉ vì bận. Pod "chưa sẵn sàng" thì HPA không thấy CPU của nó.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Hạ ngưỡng CPU xuống 10% | CPU không tỉ lệ với việc đang chờ. Carrier chậm đi thì CPU còn giảm, đúng lúc cần thêm pod |
| 60 partition, 50 pod | Lấy hết kết nối của database, service khác không đăng nhập được. Số đo nằm trong README |
| PgBouncer để có nhiều pod hơn | Đúng hướng khi nhiều service cùng chạm trần. Hiện tại 12 pod đã xả đủ nhanh, chưa đáng thêm một thành phần |
| Luôn chạy đủ 12 pod | Đơn giản nhất, và đúng nếu tải đều cả ngày. Ở đây 20 giờ mỗi ngày không có gì để làm |

## Hệ quả

- Đơn đầu tiên trong đêm chờ thêm thời gian pod khởi động. Không dùng cách này cho việc có người đang đợi trước màn hình.
- Muốn nhanh hơn 12 pod thì phải tăng partition **và** ngân sách kết nối. Tăng partition làm đổi chỗ của key (Lab 09).
- KEDA thành phụ thuộc: cần alert khi `ScaledObject` không `Ready`, và alert theo **tuổi của đơn đang chờ**, không theo số pod.
