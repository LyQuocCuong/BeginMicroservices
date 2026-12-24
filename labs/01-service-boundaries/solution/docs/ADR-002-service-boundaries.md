# ADR-002 — Ranh giới service của ShopFlow

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Linh (PO), đại diện 6 team
- **Đầu vào:** 70 thay đổi trong `data/git-log.txt` (dữ liệu mô phỏng của lab), luồng gọi trong `data/usecases.json`

## Bối cảnh

Bản phác đầu chia theo entity (`ProductService`, `OrderService`, `UserService`…). Chạy lại lịch sử thay đổi trên bản này:
59% thay đổi đụng từ hai service trở lên, checkout cần 10 lượt gọi.

## Quyết định

Chia theo bounded context: `Catalog`, `Ordering`, `Inventory`, `Shipping`, `Payment`, `Identity`.
**Pricing là một module bên trong Ordering**, chưa phải service.

| Tiêu chí | Theo entity | Context, tách Pricing | **Context (chọn)** |
|---|---|---|---|
| Service mỗi thay đổi | 1,87 | 1,24 | **1,11** |
| Thay đổi nằm gọn trong 1 service | 41% | 80% | **91%** |
| Service lớn nhất có mặt trong | 63% | 27% | 41% |
| Lượt gọi cho một checkout | 10 | 9 | **2** |

## Hệ quả

- Được: đa số ticket chỉ cần một team; checkout ít phụ thuộc hơn.
- Mất: Ordering là service lớn nhất (41% thay đổi). Dữ liệu sản phẩm nằm ở bốn nơi, mỗi nơi một phần.
- Chấp nhận: `Catalog` và `Inventory` vẫn đổi cùng nhau ở vài ticket (hiển thị tồn kho trên trang sản phẩm).

## Khi nào xem lại

- Có team riêng cho giá và khuyến mãi, **và** cặp Ordering–Pricing đổi cùng nhau dưới 15%.
- Hoặc Pricing cần scale khác hẳn Ordering. Khi đó tách bằng một API thô: `POST /quotes`, không phải 7 endpoint nhỏ.
- Chạy lại công cụ mỗi quý trên lịch sử thật.
