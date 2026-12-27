# CLAUDE.md — BeginMicroservices Labs

Bộ labs học **microservices** từ cơ bản đến nâng cao bằng **C# / .NET 10**, kết hợp Kafka, Redis, gRPC, YARP, Keycloak, Temporal,
OpenTelemetry + Grafana, Kubernetes, Argo CD, KEDA, Istio. Bối cảnh xuyên suốt: công ty thương mại điện tử **ShopFlow**, tiếp nối
BeginDDD. Mục tiêu của người học (web developer C#): hiểu sâu để **làm thực tế và đi phỏng vấn**.

## Đọc gì khi bắt đầu session mới (theo thứ tự, KHÔNG quét toàn bộ code)

1. `docs/PROGRESS.md` — đang ở lab nào, quyết định đã chốt, việc còn mở, ID Jira/Confluence. **Luôn đọc trước.**
2. `docs/SPEC.md` — thiết kế 40 labs. Chỉ đọc §6 (quy ước) + phần của lab đang làm ở §8.
3. `docs/resources.md` — link đã kiểm tra, dùng cho mục 📚 của từng lab.
4. Chỉ mở code trong `labs/<lab-đang-làm>/` và `system/` khi thật sự cần.

## Quy ước bắt buộc

- **Ngôn ngữ:** README và docs viết **tiếng Việt**; `QUIZ.md`, code, tên biến, comment, log viết **tiếng Anh**.
- **Mỗi lab là một ticket thực tế** (mã `SF-4xxx`). README theo thứ tự: 🎫 Ticket → 🔍 Vì sao → 🛠️ Giải quyết (kèm 📏 Số đo) →
  ⚖️ So sánh phương án → 💥 Break & Fix → 🔭 Quan sát → ✅ Kiểm chứng → 🎤 Góc phỏng vấn (có STAR) → 📚 Đọc thêm →
  🧯 Lỗi thường gặp → 🧠 Quiz.
- **⚖️ bắt buộc ở mọi lab**, luôn có "khi nào không cần".
- **📏 Số đo phải đo thật** trên máy, ghi ngày và điều kiện đo. Không bịa, không làm tròn cho đẹp.
- **Mỗi lab là lát cắt độc lập** (1–3 service) với `start/` và `solution/`. `solution/` build + test xanh; `start/` build được, có
  `TODO Lab NN (n)` và test đỏ. Phần đã học ghép vào `system/` cuối mỗi module.
- **QUIZ 30 câu**: Part A 18 câu kiến thức lab, Part B 12 câu từ link 📚 **đã đọc thật**, đạt ≥ 25/30. Vị trí đáp án đúng chia đều A–D;
  đáp án đúng **không** được thường xuyên là câu dài nhất (tối đa 12/30).
- **ADR** nửa trang trong `solution/docs/` cho mỗi quyết định kiến trúc.
- **License:** không dùng thư viện cần license key (MassTransit ≥ 9, MediatR ≥ 13). Dùng Wolverine **6.68.x**: bản 7 kéo Npgsql 11, lệch EF Core 10.
- **Không dùng Ingress NGINX** (ngừng 03/2026) → Gateway API + Envoy Gateway.
- Không hard-code secret. Mật khẩu demo trong `docker-compose.yml` chỉ chạy local là chấp nhận được.
- **Kiểm chứng thông tin dễ thay đổi** (phiên bản, license, trạng thái GA) bằng web trước khi viết. Link mới phải sống, rồi thêm vào `docs/resources.md`.
- Script PowerShell chạy được trên **Windows PowerShell 5.1**, chỉ dùng ký tự ASCII; chỉ tắt process/container do chính nó bật.
- Không đụng container, cluster (`rancher-desktop`) hay volume có sẵn của người học.

## Quy trình

- Làm **theo module**: code + README + QUIZ → cập nhật docs → commit → trang Confluence module → **dừng, chờ người học duyệt** module kế.
- Sau mỗi lab cập nhật `docs/PROGRESS.md`; `docs/SPEC.md` nếu thiết kế đổi; `docs/resources.md`, `glossary.md`, `interview-bank.md`,
  `troubleshooting.md` nếu có nội dung mới.

## Git

- Nhánh làm việc **`develop`**, remote `origin` = `https://github.com/LyQuocCuong/BeginMicroservices` (riêng tư). Commit + push sau mỗi module.
- Commit message tiếng Anh, kết thúc bằng dòng Co-Authored-By theo hướng dẫn hệ thống.

## Jira & Confluence (Atlassian MCP)

Site `henryit.atlassian.net`, cloudId `92c1001b-bcfa-49c1-ba09-80f0d1ce60ac`. **ID chi tiết ở `docs/PROGRESS.md` § Atlassian.**

- Nội dung viết bằng **tiếng Anh**. Không render nội dung trong chat, chỉ báo key/link. Không tạo trùng (kiểm PROGRESS trước).
- **Jira:** project `TECH`, 1 Epic **"Microservices"**, mỗi lab 1 Story, labels chỉ `Microservices`, `Labs`, `DotNet`. Story ngắn: Ticket · Learn ·
  Break & Fix · Acceptance Criteria · Code. **Claude KHÔNG chuyển trạng thái** story.
- **Confluence:** space `TECH`, trang cha **"Microservices Labs"**, mỗi module 1 trang con `Microservices Module N – <Name>`, mỗi lab 1 H2. Template ở
  BeginDDD `docs/SPEC.md` §6b. Người học tự thêm ghi chú → **đọc bản hiện tại trước khi sửa và giữ phần họ viết**.

## Môi trường máy người học (kiểm tra 2026-12-23)

- Windows 11, PowerShell 5.1. SDK 10.0.400 và 11.0.101 → pin **.NET 10 LTS** bằng `global.json`. Node 24, Python 3.15, Azure CLI.
- Docker 29.9 qua **Rancher Desktop** (~23 GB RAM). Rancher có thể tắt khi app Claude thoát → mở lại
  `%LOCALAPPDATA%\Programs\Rancher Desktop\Rancher Desktop.exe`.
- kubectl 1.36, Helm 4.3. Chưa cài `k6` (lab dùng image `grafana/k6:2.4.0`). `kind` nằm ở `.tools/`, tải bằng `scripts/get-kind.ps1`.
