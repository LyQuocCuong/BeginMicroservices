# ADR-028 — Image phải chứng minh nó từ đâu tới, nếu không cluster từ chối

- **Trạng thái:** Chấp nhận · **Người quyết định:** Khoa (SRE), Tuấn (Tech Lead)
- **Ticket:** SF-4271

## Bối cảnh

Production chạy tag `latest`. Có người push image từ laptop, vì pipeline build cả 8 service mỗi lần sửa một chữ. Khách doanh nghiệp hỏi bằng chứng rằng phần mềm
đang chạy được build từ mã đã review, và chúng ta không trả lời được.

## Quyết định

1. **Chỉ build service bị ảnh hưởng**, tính theo `ProjectReference`, so với commit đang chạy của từng service. File không rõ thuộc về ai thì build hết.
2. **Mọi image có chữ ký, SBOM và provenance**, gắn vào digest. Quét lỗ hổng trước khi ký.
3. **Ký bằng khoá trong key vault, không ghi log công khai.** Repo là riêng tư; keyless sẽ đưa tên repo và workflow lên Rekor vĩnh viễn.
4. **Kyverno từ chối** (`Deny`, `failurePolicy: Fail`) mọi image không có chữ ký của pipeline hoặc không build từ `main`: mọi registry, mọi loại container.
   Image của bên thứ ba được chép về, quét và ký lại.
5. **Deploy bằng digest.** Tag chỉ để người đọc.
6. **Trong pipeline:** action ghim theo SHA, image công cụ ghim theo digest, quyền mặc định là rỗng, đăng nhập cloud bằng OIDC.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Chỉ hạn chế quyền push vào registry | Cần, nhưng không chặn được image từ registry khác, và không trả lời được "commit nào" |
| Policy chỉ áp dụng cho registry của mình | Thử rồi: image từ Docker Hub không bị kiểm |
| So với `HEAD~1` để tìm phần đã đổi | Lần chạy trước hỏng thì bản vá bị bỏ quên mà không ai biết |
| Keyless với Sigstore công khai | Hợp cho mã nguồn mở. Sẽ xem lại nếu có GitHub Enterprise Cloud (attestation riêng tư, đạt SLSA Build L2) |

## Hệ quả

- Hiện ở mức **SLSA Build L1**. Provenance do bước build của mình viết, nên ai chiếm được pipeline thì giả được nó.
- Không deploy khẩn cấp từ laptop được nữa. Đường khẩn cấp là pipeline đủ nhanh, và một `PolicyException` có người duyệt.
- Kyverno thành phần cứng của đường deploy: chạy 3 bản, có alert khi webhook biến mất. Tắt êm Kyverno là tắt chính sách.
- Phải có quy trình xoay khoá: policy nhận hai khoá trong thời gian chuyển.
