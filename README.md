# BeginMicroservices — Học microservices với .NET 10 qua 40 labs

Giáo trình thực hành **microservices** từ "có nên tách không" đến multi-region, viết cho web developer C#. Mọi lab xoay quanh **ShopFlow**, công ty
thương mại điện tử đã lớn quá một modular monolith (tiếp nối bộ BeginDDD). Mỗi lab là **một ticket thật**: sập dây chuyền, dữ liệu lệch, bán lố khi
flash sale, deploy bị 502, một vùng chết giữa Black Friday…

## Cách học một lab

1. Đọc **🎫 Ticket** và tự nghĩ cách giải trước khi đọc tiếp.
2. Đọc **🔍 Vì sao**, rồi làm **🛠️ Giải quyết** trên `start/`: tìm `TODO Lab NN`, làm cho test xanh.
3. So với `solution/`. Tự chạy phần **📏 Số đo** và **💥 Break & Fix**, ghi số của máy bạn.
4. Đọc trang Confluence của module và các link **📚** (⭐ trước).
5. Làm **🧠 QUIZ.md** (đạt ≥ 25/30) và luyện nói **🎤 Góc phỏng vấn**.

```powershell
powershell -ExecutionPolicy Bypass -File scripts/check-env.ps1
```

## Lộ trình

| Module | Labs | Nội dung |
|---|---|---|
| **0 — Nền tảng & phân rã** | 00–03 | Khi nào không nên tách, ranh giới service, tách database không downtime, Aspire |
| **1 — Giao tiếp** | 04–08 | API contract, gRPC, gateway/BFF, resilience, chuyển sang event |
| **2 — Dữ liệu phân tán** | 09–15 | Kafka, schema, CDC, CQRS, Redis, flash sale, Temporal |
| **3 — Bảo mật & kiểm thử** | 16–19 | Danh tính service, OpenFGA, Pact, chiến lược test |
| **4 — Observability & hiệu năng** | 20–23 | OpenTelemetry, SLO, k6, chẩn đoán .NET |
| **5 — Kubernetes & delivery** | 24–29 | Image, deploy không rớt request, GitOps, chuỗi cung ứng, secret, KEDA |
| **6 — Vận hành nâng cao** | 30–33 | Canary, Istio, chaos, khôi phục thảm hoạ |
| **7 — Challenge kiến trúc** | 34–39 | Federation, Dapr, multi-tenant, multi-region, AI agent, capstone Black Friday |

Lộ trình lõi 27 lab (⭐) và chi tiết: [`docs/SPEC.md`](docs/SPEC.md) §7–§8 · Tiến độ: [`docs/PROGRESS.md`](docs/PROGRESS.md) ·
Link: [`docs/resources.md`](docs/resources.md) · Thuật ngữ: [`docs/glossary.md`](docs/glossary.md) ·
Phỏng vấn: [`docs/interview-bank.md`](docs/interview-bank.md) · Sự cố: [`docs/troubleshooting.md`](docs/troubleshooting.md).

## Cấu trúc

- `labs/NN-slug/` — mỗi lab: `README.md`, `QUIZ.md`, `start/` (có TODO, test đỏ), `solution/` (test xanh).
- `system/` — ShopFlow hoàn chỉnh, lớn dần sau mỗi module.
- `scripts/` — `check-env.ps1`, `build-all.ps1`.

## Yêu cầu

**.NET SDK 10** · **Docker** (Rancher/Docker Desktop) từ Lab 00 phần đo tải, bắt buộc từ Lab 02 · IDE: Visual Studio / Rider / VS Code + C# Dev Kit.
Nên học trước BeginDDD và BeginRabbitMQ; mỗi lab ghi rõ lab cũ cần ôn.
