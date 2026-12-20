# Kiến trúc hệ thống theo dõi bưu gửi

## 1. Phạm vi

Hệ thống ghi nhận bưu gửi và lịch sử trạng thái, cho phép khách hàng tra cứu và nhận cập nhật. Kiến trúc bắt buộc gồm Operator Client, Tracking API, cơ sở dữ liệu, RabbitMQ, Notification Service và Customer Client.

## 2. Thành phần và luồng xử lý

```text
Operator Client → Tracking API → Database (shipment + history + outbox) → RabbitMQ → Notification Service → Customer Client
```

- **Operator Client** gửi yêu cầu tạo bưu gửi hoặc cập nhật trạng thái qua REST.
- **Tracking API** xử lý bốn API tối thiểu, lưu bưu gửi, lịch sử sự kiện và outbox trong cơ sở dữ liệu. Một background worker đọc outbox theo thứ tự tạo và publish tuần tự lên RabbitMQ, chờ publisher confirmation rồi mới đánh dấu event đã gửi.
- **Database** lưu dữ liệu bưu gửi, lịch sử hành trình và outbox trong cùng cơ sở dữ liệu của Tracking API. Shipment, lịch sử và outbox event được ghi trong cùng transaction. Khi PostgreSQL chưa sẵn sàng lúc khởi động, Tracking API retry khởi tạo schema với exponential backoff và tiếp tục chạy sau khi kết nối được.
- **RabbitMQ** chuyển sự kiện thay đổi trạng thái đến Notification Service.
- **Notification Service** nhận sự kiện và gửi cập nhật thời gian thực đến Customer Client qua SignalR. Service này **không có cơ sở dữ liệu riêng**.
- **Customer Client** tra cứu trạng thái/lịch sử qua Tracking API và nhận thông báo thời gian thực từ Notification Service.

Operator Client và Customer Client có thể chạy độc lập trên host bằng `dotnet run`, hoặc chạy như các service tương tác trong Docker Compose profile `clients` bằng `docker compose run --rm operator-client` và `docker compose run --rm customer-client`. Profile này không được bật khi chạy `docker compose up` thông thường. Client trong Compose kết nối Tracking API và Notification Service bằng service name cùng cổng container; client trên host dùng URL `localhost` và host port đã cấu hình.

## 3. API tối thiểu

| Method | Endpoint | Chức năng |
|---|---|---|
| `POST` | `/shipments` | Tạo bưu gửi |
| `GET` | `/shipments/{trackingCode}` | Tra cứu trạng thái hiện tại |
| `POST` | `/shipments/{trackingCode}/events` | Cập nhật sự kiện/trạng thái |
| `GET` | `/shipments/{trackingCode}/history` | Tra cứu lịch sử hành trình |

## 4. Dữ liệu và trạng thái tối thiểu

Thông tin cần quản lý:

- Mã bưu gửi
- Người gửi và người nhận
- Vị trí
- Thời điểm ghi nhận
- Trạng thái

Mỗi lần cập nhật được lưu thành một sự kiện hành trình để phục vụ tra cứu lịch sử. Các trạng thái tối thiểu:

| Từ trạng thái | Các trạng thái tiếp theo hợp lệ |
|---|---|
| `Created` | `InTransit`, `Failed` |
| `InTransit` | `AtHub`, `Delivered`, `Failed` |
| `AtHub` | `InTransit`, `Delivered`, `Failed` |
| `Delivered` | Không có (trạng thái cuối) |
| `Failed` | Không có (trạng thái cuối) |

`InTransit` có thể chuyển trực tiếp sang `Delivered`; đi qua `AtHub` không bắt buộc. `Failed` là trạng thái kết thúc thay thế khi giao hàng thất bại.

Outbox worker retry không giới hạn khi RabbitMQ không khả dụng, dùng exponential backoff bị giới hạn bởi `TRACKING_PUBLISH_MAX_DELAY_SECONDS`. Event chưa xác nhận vẫn được giữ lại qua lần khởi động lại API hoặc RabbitMQ. Việc publish là **at-least-once**: nếu broker đã xác nhận nhưng API dừng trước khi ghi nhận đã gửi, event có thể được phát lại; consumer cần idempotent để xử lý trùng an toàn.

## 5. Mở rộng (làm sau, không bắt buộc)

- **DLQ replay:** Có thể bổ sung dead-letter queue và thao tác phát lại sự kiện lỗi.
- **Idempotent consumer:** Có thể bổ sung cơ chế chống xử lý lặp sự kiện.
- **Operators/authentication:** Có thể bổ sung tài khoản nhân viên và xác thực/phân quyền.
- **Internal API verify:** Chỉ cần nếu bổ sung xác minh đăng ký theo dõi nội bộ giữa các service.
