# ADR-026 — Pod rời đi theo ba bước, và mọi service dùng chung một mẫu Deployment

- **Trạng thái:** Chấp nhận · **Người quyết định:** Khoa (SRE), Tuấn (Tech Lead)
- **Ticket:** SF-4251

## Bối cảnh

Mỗi lần deploy, khách nhận hàng trăm lỗi. Kubernetes báo cho load balancer và cho pod **cùng lúc**, không ai đợi ai. Pod mới nhận khách trước khi nạp xong
bảng giá; pod cũ tắt trong khi vẫn còn khách đang trên đường tới. Bảo trì một node cũng gây lỗi y như deploy.

## Quyết định

1. **Rời đi theo ba bước:** đợi mọi người biết (`preStop: sleep 10`), làm nốt việc đang dở (`ShutdownTimeout` 15 giây), rồi thoát.
   `terminationGracePeriodSeconds` (40) phải lớn hơn tổng hai số kia.
2. **Hai probe trả lời hai câu khác nhau.** `/health/ready` xét thứ pod cần để phục vụ. `/health/live` không xét gì ngoài chính process: không database, không
   service khác.
3. **`maxUnavailable: 0`, `maxSurge: 1`, `minReadySeconds: 10`.** `minReadySeconds` không được ngắn hơn `preStop`, vì container đang bị giết vẫn chạy trong lúc đó và
   có thể trông như sẵn sàng.
4. **Mỗi service có PodDisruptionBudget cho phép đúng một pod vắng mặt**, và pod được rải trên nhiều node. Envoy và controller của Envoy Gateway cũng vậy: ít nhất hai bản.
   Khi dưới nửa số pod khoẻ, Envoy vào panic mode và gửi khách tới cả pod chưa sẵn sàng; readiness probe không cứu được lúc đó.
5. **Đặt `requests` và `limits` cho RAM, chỉ đặt `requests` cho CPU.**
6. **Envoy chỉ thử lại khi chưa nối được tới pod** (`connect-failure`). Đặt đơn là POST: đã gửi đi rồi mà lỗi thì không ai biết đơn đã được nhận hay chưa (Lab 05).
7. **Đường vào dùng Gateway API**, không dùng Ingress NGINX (đã ngừng từ 03/2026).

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Chỉ bắt SIGTERM trong app | Đo được: vẫn mất 38–39 đơn mỗi lần deploy, vì khách mới còn tới sau SIGTERM |
| Ngủ trong app khi nhận SIGTERM, thay cho `preStop` | Chạy được, nhưng mỗi service phải nhớ viết. `preStop` nằm trong mẫu chung |
| Envoy thử lại mọi lỗi 5xx | Số lỗi đẹp hơn, đổi lại có thể nhận trùng đơn |
| `replicas: 1` với PDB `minAvailable: 1` | Chặn vĩnh viễn việc bảo trì node |

## Hệ quả

- Mỗi lần deploy lâu hơn: khoảng 17 giây cho mỗi pod. Service 30 pod nên tăng `maxSurge`.
- Trong lúc deploy, cluster cần chỗ trống cho thêm một pod.
- Hai phiên bản chạy cạnh nhau trong một phút. API và schema database phải chịu được điều đó (Lab 04, Lab 26).
