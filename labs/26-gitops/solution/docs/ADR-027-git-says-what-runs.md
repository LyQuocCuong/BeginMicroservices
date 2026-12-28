# ADR-027 — Git quyết định cái gì đang chạy, và mỗi release chịu được schema của bản kế bên

- **Trạng thái:** Chấp nhận · **Người quyết định:** Khoa (SRE), Tuấn (Tech Lead)
- **Ticket:** SF-4261

## Bối cảnh

Production chạy cấu hình không có trong repo nào. Mỗi service có manifest riêng, chép từ nhau rồi lệch dần. Lần đổi tên cột trước đó làm app chết, và rollback
code không cứu được vì schema đã đổi.

## Quyết định

1. **Repo deploy tách khỏi repo code**, và Argo CD kéo từ đó. Pipeline chỉ ghi `version.yaml`, không có quyền vào cluster.
2. **Một Helm chart cho mọi service**, có `values.schema.json`. Mỗi môi trường là một thư mục, không phải một nhánh. Test kiểm staging chỉ khác production ở số pod,
   cổng, tag và hai biến môi trường.
3. **`selfHeal` và `prune` bật** cho service. **Ổ đĩa của database có `Prune=false,Delete=false`.**
4. **Migration là Job `PreSync`**, dùng cùng image với app. Hỏng thì đợt deploy dừng, pod cũ vẫn chạy.
5. **Mỗi release chạy được với schema ngay trước và ngay sau nó.** Thay đổi phá vỡ đi theo expand, migrate, contract. Test kiểm từng cặp release.
6. **Không viết migration "down".** Lùi code bằng `git revert`; sửa schema bằng một migration tiến.
7. **AppProject riêng**: chỉ repo này, chỉ hai namespace, không tài nguyên cấp cluster.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Pipeline chạy `helm upgrade` | Pipeline giữ quyền production, và không ai biết khi có người sửa tay |
| Đổi tên cột trong một release | Đo được 17% khách lỗi, 30% khi migration chạy trước, 69% sau khi rollback |
| Migration lúc app khởi động | Nhiều pod cùng chạy, app phải có quyền đổi schema |
| Mỗi môi trường một nhánh Git | Khác biệt nằm trong lịch sử merge, khó nhìn thấy |
| Nút Rollback của Argo CD | Không dùng được khi tự đồng bộ đang bật, và Git không còn nói đúng |

## Hệ quả

- Đổi một cột cần ba release. Bước contract hay bị quên, nên phải có ticket ngay từ lúc expand.
- Self-heal chỉ thấy field có khai báo trong Git. Biến môi trường hay ConfigMap thêm bằng tay vẫn lọt, nên vẫn phải thu quyền ghi.
- Argo CD là hệ thống production thứ hai phải nuôi. Nó sập thì app vẫn chạy, nhưng không ai deploy được.
- Ai ghi được vào nhánh `main` của repo deploy là có quyền trên production. Nhánh này phải được bảo vệ.
- Mật khẩu database chưa có trong Git và đang do script tạo. Lab 28 giải quyết.
