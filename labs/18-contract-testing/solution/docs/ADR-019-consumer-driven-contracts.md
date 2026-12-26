# ADR-019 — Contract do consumer viết, và broker quyết định bản nào được deploy

- **Trạng thái:** Chấp nhận · **Người quyết định:** Tuấn (Tech Lead), Linh (Catalog), Minh (Ordering), Khoa (SRE)
- **Ticket:** SF-4181

## Bối cảnh

Catalog bỏ `unitsPerBox` sau khi hỏi trong kênh chat. Ordering đang dùng field đó, mọi đơn hàng lỗi 500. Test của hai bên đều xanh, vì mỗi bên
chỉ kiểm tra điều mình tự nghĩ về bên kia.

## Quyết định

1. Consumer viết **pact** cho thứ mình dùng: Ordering → Catalog (HTTP), Notification → Ordering (event).
2. Response kiểm **kiểu**. Chỉ kiểm giá trị chính xác khi code rẽ nhánh theo giá trị đó.
3. Provider kiểm tra bằng **code thật**: API trên cổng thật, event đi qua mapping và serializer của production.
4. Provider kiểm tra pact của **mọi bản đang chạy** và của nhánh main. **Pending** bật: yêu cầu chưa từng đáp ứng không làm đỏ build.
5. Không bản nào lên production nếu `can-i-deploy` không đồng ý. `record-deployment` là một phần của deploy, kể cả rollback.
6. Version gửi cho broker là commit.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Chỉ so OpenAPI | Không biết ai dùng field nào; không thấy `ForSale` đổi tên. Vẫn giữ cho API công khai |
| E2E trên staging trước mỗi lần deploy | Cần mọi service và dữ liệu; staging không chạy đúng các bản của production |
| Dùng chung một thư viện DTO | Mọi service phải nâng cấp cùng lúc; bản đang chạy vẫn là bản cũ |

## Hệ quả

- Hai team cùng phải giữ contract. Provider thêm code cho provider state.
- Broker nằm trên đường deploy: phải có sao lưu, có xác thực, và có cách deploy khẩn cấp khi nó chết.
- Pact **không** thấy thay đổi về nghĩa, ví dụ giá chuyển sang nghìn đồng. Quy ước: đổi nghĩa thì đổi tên.

## Khi nào xem lại

- Có consumer bên ngoài mà ta không biết là ai.
- Số consumer của một provider quá nhiều để nói chuyện với từng team.
