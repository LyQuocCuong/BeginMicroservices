# ADR-001 — Giữ modular monolith, chỉ tách khi có điều kiện cụ thể

- **Trạng thái:** Accepted · **Ngày:** 2026-12-23 · **Ticket:** SF-4001

## Bối cảnh

CEO muốn chuyển sang microservices trong một quý. ShopFlow đang là modular monolith. Số đo của Lab 00 (một máy, 500 request/giây):
p50 tăng 0,62 → 1,01 ms, RAM 71 → 269 MB, và khi một service chết thì 100% checkout lỗi, mỗi khách chờ khoảng 4 giây.

## Quyết định

Không tách toàn bộ. Giữ một đơn vị deploy. Một module chỉ được tách khi có **ít nhất một** điều kiện, chứng minh bằng số:

1. Team sở hữu module phải chờ team khác để deploy, nhiều hơn một lần mỗi tuần.
2. Module cần tài nguyên khác hẳn phần còn lại (đo bằng load test).
3. Module có yêu cầu bảo mật, uptime hoặc tuân thủ riêng.

**Và** đủ cả ba điều kiện nền: deploy tự động, giám sát có tracing, module đã có dữ liệu riêng (không JOIN chéo).

## Hệ quả

- Tốt: không trả phí phân tán khi chưa cần; ranh giới sai vẫn sửa rẻ.
- Xấu: các team vẫn chung lịch deploy; phải canh ranh giới bằng test kiến trúc.
- **Xem lại** khi số team vượt 3, hoặc sau mỗi 6 tháng. Lab 01–02 giả định điều kiện 1 và 3 đã xảy ra với Inventory.
