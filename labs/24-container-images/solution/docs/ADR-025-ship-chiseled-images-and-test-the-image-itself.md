# ADR-025 — Giao image chiseled, và test chính cái image đó

- **Trạng thái:** Chấp nhận · **Người quyết định:** Lan (Security), Tuấn (Tech Lead)
- **Ticket:** SF-4240

## Bối cảnh

Image của Catalog nặng gần 1 GB, chạy root, mang cả SDK lẫn token của feed NuGet, và máy quét báo 390 lỗ hổng (54 nghiêm trọng, đều đã có bản vá). Thử Native AOT
thì nhỏ và nhanh hơn hẳn, nhưng bản AOT đầu tiên bán nguyên giá suốt đợt khuyến mãi trong khi test và health check đều xanh.

## Quyết định

1. **Image nền mặc định:** `aspnet:10.0-noble-chiseled-extra`. Có `-extra` vì mọi service của ShopFlow in tiền và giờ Việt Nam.
2. **Chạy bằng user 1654**, viết bằng số; root filesystem chỉ đọc, bỏ hết capability. Không cài shell để debug: dùng container phụ dùng chung namespace.
3. **Tag nền là `10.0-…`, không ghim bản vá.** Build lại **mỗi tuần** với `--pull`, kể cả khi code không đổi. Thứ được ghim là digest của image **mình** deploy.
4. **Bí mật lúc build chỉ đi qua secret mount.** Token đã từng nằm trong `ARG` thì coi như lộ: thu hồi, không chỉ xoá image.
5. **Chặn pipeline** khi có lỗ hổng HIGH/CRITICAL **đã có bản vá**. Chưa có bản vá thì tạo ticket, không chặn.
6. **Test chạy trên image thật**, với cấu hình khoá chặt như trên cluster.
7. **AOT chỉ dùng khi thời gian khởi động là yêu cầu** (scale từ 0, job ngắn). Khi dùng: cảnh báo `IL2xxx`/`IL3xxx` là lỗi build, và NuGet audit là bắt buộc vì
   máy quét image không thấy runtime nằm trong file AOT.

## Phương án đã loại

| Phương án | Vì sao loại |
|---|---|
| Alpine | Nhỏ tương đương, nhưng dùng musl thay cho glibc, vẫn có shell, và phải thử lại từng thư viện native (Kafka, Temporal) |
| AOT cho mọi service | Wolverine và EF Core dựa nhiều vào reflection; build lâu gấp bốn; mỗi lần deploy tải lại cả file |
| Ghim digest của image nền | Build lặp lại được, nhưng không ai cập nhật thì thành image cũ đầy lỗ hổng. Xem lại khi có bot tự mở PR |

## Hệ quả

- Không `docker exec … sh` được nữa. Ca trực phải biết cách dùng container debug (README, bước 5).
- `HEALTHCHECK CMD curl …` không chạy được. Kubernetes dùng probe HTTP nên không cần (Lab 25).
- Container quan sát như `dotnet-monitor` phải chung volume `/tmp`, vì root filesystem chỉ đọc.
