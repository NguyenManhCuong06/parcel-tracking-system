# Parcel Tracking System

Hệ thống quản lý và theo dõi hành trình bưu gửi qua nhiều điểm xử lý, gồm REST API, PostgreSQL, RabbitMQ, Notification Service dùng SignalR và hai console client.

## Tính năng

- Tạo bưu gửi, tra cứu trạng thái hiện tại và lịch sử hành trình qua REST API.
- Kiểm tra chuyển trạng thái; `Delivered` và `Failed` là trạng thái cuối.
- Phát sự kiện qua RabbitMQ và gửi cập nhật thời gian thực đến Customer Client qua SignalR.
- Chạy PostgreSQL, RabbitMQ, Tracking API và Notification Service bằng Docker Compose.

Xem [tài liệu kiến trúc](docs/architecture.md) để biết thành phần, luồng xử lý và quy tắc trạng thái.

## Kiến trúc hệ thống

```mermaid
graph TB
    subgraph "Operator Side"
        OC[Operator Console App]
    end

    subgraph "Customer Side"
        CC[Customer Console App]
    end

    subgraph "Tracking API Service"
        API[Tracking API<br/>Minimal API]
        DB[(PostgreSQL)]
    end

    subgraph "Message Broker"
        RMQ[RabbitMQ<br/>Exchange: shipment.events]
    end

    subgraph "Notification Service"
        NS[Notification Service<br/>Consumer + SignalR Hub]
    end

    OC -->|REST| API
    API -->|SQL| DB
    API -->|Publish Event| RMQ
    RMQ -->|Consume| NS
    NS -->|SignalR Push| CC
    CC -->|REST| API
    CC -->|SignalR WSS| NS
```

## Công nghệ

- **Ngôn ngữ/nền tảng**: C# / .NET 10
- **API**: ASP.NET Core Minimal API
- **Database**: PostgreSQL 16
- **Message Broker**: RabbitMQ 3.13
- **Real-time**: SignalR
- **Containerization**: Docker & Docker Compose

## Cấu trúc dự án

```
ParcelTrackingSystem/
├── ParcelTrackingSystem.sln
├── README.md
├── docker-compose.yml
├── .dockerignore
├── .env.example
├── .gitignore
├── docs/
│   └── architecture.md
├── src/
│   ├── Shared/                 # Models, DTOs, events
│   ├── Tracking.Api/           # Minimal API, PostgreSQL, RabbitMQ publisher
│   ├── Notification.Service/   # RabbitMQ consumer, SignalR hub
│   ├── Operator.Client/        # Console client for shipment operations
│   └── Customer.Client/        # Console client for lookup and realtime tracking
└── ...
```

## Yêu cầu môi trường

- .NET 10 SDK
- Docker & Docker Compose
- PostgreSQL 16 (chạy qua Docker)
- RabbitMQ 3.13 (chạy qua Docker)

## Cấu hình môi trường

Tạo file `.env` từ mẫu. Docker Compose tự đọc file này; `.env` được Git bỏ qua:

```powershell
Copy-Item .env.example .env
```

Trên macOS/Linux:

```bash
cp .env.example .env
```

Mở `.env`, thay các giá trị password mẫu bằng mật khẩu riêng dùng cho môi trường local. Không commit `.env`; chỉ commit `.env.example` với giá trị giả. Các cổng, địa chỉ broker, URL service và giới hạn retry publish dùng trong Compose cũng được cấu hình tại `.env`.

```env
POSTGRES_PASSWORD=replace-with-a-local-password
RABBITMQ_PASSWORD=replace-with-a-different-local-password
RABBITMQ_EXCHANGE=shipment.events
RABBITMQ_QUEUE=notification.shipment.events
RABBITMQ_ROUTING_KEY=shipment.status.changed
TRACKING_PUBLISH_MAX_DELAY_SECONDS=30
```

Tracking API lưu shipment, lịch sử và sự kiện outbox trong cùng transaction. Background worker publish lần lượt theo thứ tự outbox và chỉ đánh dấu event đã gửi sau publisher confirmation từ RabbitMQ. Khi publish lỗi, worker tiếp tục thử lại không giới hạn với exponential backoff; `TRACKING_PUBLISH_MAX_DELAY_SECONDS` đặt thời gian chờ tối đa giữa các lần thử (mặc định 30 giây). Khi chạy trực tiếp, đặt biến này trong environment của process Tracking API.

Topology RabbitMQ dùng chung cho Tracking API và Notification Service được cấu hình bằng `RABBITMQ_EXCHANGE`, `RABBITMQ_QUEUE` và `RABBITMQ_ROUTING_KEY`; mặc định lần lượt là `shipment.events`, `notification.shipment.events` và `shipment.status.changed`. Hai client đọc URL từ `TRACKING_API_URL` và `NOTIFICATION_URL`; nếu thiếu biến, client in thông báo và dùng mặc định `http://localhost:8080` hoặc `http://localhost:8081`. Compose truyền URL Docker nội bộ từ `TRACKING_API_DOCKER_URL` và `NOTIFICATION_DOCKER_URL`.

Các cổng host mặc định trong `.env.example` là PostgreSQL `5432`, RabbitMQ `5672` (Management UI `15672`), Tracking API `8080` và Notification Service `8081`. Compose ánh xạ các cổng host sang cổng trong container như sau:

| Service | Biến host port | Biến container port | Mặc định host |
|---|---|---|---|
| PostgreSQL | `POSTGRES_HOST_PORT` | `POSTGRES_PORT` | `localhost:5432` |
| RabbitMQ | `RABBITMQ_HOST_PORT` | `RABBITMQ_PORT` | `localhost:5672` |
| RabbitMQ Management UI | `RABBITMQ_MANAGEMENT_HOST_PORT` | `RABBITMQ_MANAGEMENT_CONTAINER_PORT` | `localhost:15672` |
| Tracking API | `TRACKING_API_PORT` | `TRACKING_API_CONTAINER_PORT` | `http://localhost:8080` |
| Notification Service | `NOTIFICATION_SERVICE_PORT` | `NOTIFICATION_SERVICE_CONTAINER_PORT` | `http://localhost:8081` |

Operator Client và Customer Client có thể chạy bằng Compose profile `clients` hoặc chạy trực tiếp bằng `dotnet run`. Compose profile dùng `TRACKING_API_DOCKER_URL` (`http://tracking-api:8080`) và `NOTIFICATION_DOCKER_URL` (`http://notification-service:8081`) để kết nối qua service name; chạy client trên host thì dùng `TRACKING_API_URL` (`http://localhost:8080`) và `NOTIFICATION_URL` (`http://localhost:8081`). Nếu đổi host port, cập nhật URL client host tương ứng trong `.env`; URL nội bộ Compose dùng cổng container.

## Build và chạy

### Cách 1: Docker Compose (khuyến nghị)

```bash
# Build và chạy PostgreSQL, RabbitMQ, Tracking API và Notification Service
docker compose up --build

# Chạy ở background
docker compose up -d --build

# Xem logs
docker compose logs -f
```

Lệnh `docker compose up` khởi chạy PostgreSQL, RabbitMQ, Tracking API và Notification Service. Hai client thuộc profile `clients`, nên không được khởi chạy trong lệnh `up` thông thường. Chạy một client tương tác bằng:

```bash
docker compose run --rm customer-client
docker compose run --rm operator-client
```

Compose tự khởi chạy các service phụ thuộc và kết nối client bằng service name. Có thể chạy từng client trực tiếp trên host bằng `dotnet run` theo hướng dẫn bên dưới.

### Cách 2: Chạy trực tiếp (Development)

Các lệnh `dotnet run` không tự đọc file `.env`. Khởi chạy PostgreSQL và RabbitMQ bằng Compose, sau đó cấu hình biến môi trường trong từng terminal PowerShell. Dùng `localhost` khi kết nối từ máy host (không dùng tên service `postgres`/`rabbitmq` vốn chỉ dùng trong Compose). Thay các cổng `5432`/`5672` trong ví dụ bằng `POSTGRES_HOST_PORT`/`RABBITMQ_HOST_PORT` nếu đã đổi trong `.env`; thay mật khẩu mẫu bằng các giá trị đã đặt trong `.env`.

```powershell
# Terminal 1: PostgreSQL + RabbitMQ
docker compose up -d postgres rabbitmq

# Terminal 2: Tracking API
# Từ thư mục gốc repo:
cd src/Tracking.Api
$env:ConnectionStrings__Default = "Host=localhost;Port=5432;Database=parcel_tracking;Username=parcel_app;Password=replace-with-a-local-password"
$env:RABBITMQ_HOST = "localhost"
$env:RABBITMQ_PORT = "5672"
$env:RABBITMQ_USERNAME = "parcel_app"
$env:RABBITMQ_PASSWORD = "replace-with-a-different-local-password"
$env:ASPNETCORE_URLS = "http://localhost:8080"
dotnet run --no-launch-profile

# Terminal 3: Notification Service
cd src/Notification.Service
$env:RabbitMQ__Host = "localhost"
$env:RabbitMQ__Port = "5672"
$env:RabbitMQ__Username = "parcel_app"
$env:RabbitMQ__Password = "replace-with-a-different-local-password"
$env:ASPNETCORE_URLS = "http://localhost:8081"
dotnet run --no-launch-profile

# Terminal 4: Operator Client
cd src/Operator.Client
$env:TRACKING_API_URL = "http://localhost:8080"
dotnet run

# Terminal 5: Customer Client
cd src/Customer.Client
$env:TRACKING_API_URL = "http://localhost:8080"
$env:NOTIFICATION_URL = "http://localhost:8081"
dotnet run
```

## API Endpoints

| Method | Endpoint | Mô tả | Auth |
|--------|----------|-------|------|
| POST | /shipments | Tạo bưu gửi mới | Không |
| GET | /shipments/{trackingCode} | Tra cứu trạng thái hiện tại | Không |
| POST | /shipments/{trackingCode}/events | Cập nhật sự kiện/trạng thái | Không |
| GET | /shipments/{trackingCode}/history | Tra cứu lịch sử hành trình | Không |
| GET | /health | Health check | Không |

### Ví dụ API

#### Tạo bưu gửi mới

```bash
curl -X POST http://localhost:8080/shipments \
  -H "Content-Type: application/json" \
  -d '{
    "senderName": "Nguyễn Văn A",
    "senderPhone": "0901234567",
    "senderAddress": "123 Đường ABC, Quận 1, TP.HCM",
    "receiverName": "Trần Thị B",
    "receiverPhone": "0907654321",
    "receiverAddress": "456 Đường XYZ, Quận 3, TP.HCM",
    "description": "Hàng dễ vỡ"
  }'
```

Response:
```json
{
  "trackingCode": "<trackingCode nhận được từ response>",
  "status": "Created",
  "currentLocation": "123 Đường ABC, Quận 1, TP.HCM",
  "createdAt": "2026-11-28T10:00:00Z",
  "sender": { "name": "Nguyễn Văn A" },
  "receiver": { "name": "Trần Thị B" }
}
```

Dùng `trackingCode` trong response tạo bưu gửi cho các lệnh tiếp theo:

```bash
TRACKING_CODE="<dán trackingCode từ response vào đây>"
```

#### Cập nhật trạng thái: Created → InTransit

```bash
curl -X POST "http://localhost:8080/shipments/${TRACKING_CODE}/events" \
  -H "Content-Type: application/json" \
  -d '{
    "location": "Trên đường đến hub TP.HCM",
    "status": "InTransit",
    "description": "Bưu gửi đang được vận chuyển"
  }'
```

#### Cập nhật trạng thái: InTransit → AtHub

```bash
curl -X POST "http://localhost:8080/shipments/${TRACKING_CODE}/events" \
  -H "Content-Type: application/json" \
  -d '{
    "location": "Hub TP.HCM",
    "status": "AtHub",
    "description": "Đã đến hub phân phối TP.HCM"
  }'
```

#### Cập nhật trạng thái: AtHub → Delivered

```bash
curl -X POST "http://localhost:8080/shipments/${TRACKING_CODE}/events" \
  -H "Content-Type: application/json" \
  -d '{
    "location": "Địa chỉ người nhận",
    "status": "Delivered",
    "description": "Đã giao cho người nhận"
  }'
```

#### Tra cứu trạng thái

```bash
curl "http://localhost:8080/shipments/${TRACKING_CODE}"
```

#### Tra cứu lịch sử

```bash
curl "http://localhost:8080/shipments/${TRACKING_CODE}/history"
```

## Trạng thái bưu gửi

- `Created` - Đã tạo
- `InTransit` - Đang vận chuyển
- `AtHub` - Tại trung tâm
- `Delivered` - Đã giao
- `Failed` - Thất bại

### Quy tắc chuyển trạng thái

| Từ \ Sang | Created | InTransit | AtHub | Delivered | Failed |
|-----------|---------|-----------|-------|-----------|--------|
| **Created** | - | ✅ | ❌ | ❌ | ✅ |
| **InTransit** | ❌ | - | ✅ | ✅ | ✅ |
| **AtHub** | ❌ | ✅ | - | ✅ | ✅ |
| **Delivered** | ❌ | ❌ | ❌ | - | ❌ |
| **Failed** | ❌ | ❌ | ❌ | ❌ | - |

`InTransit` có thể chuyển thẳng sang `Delivered`; trạng thái `AtHub` không bắt buộc. Chỉ chấp nhận đúng tên trạng thái (không phân biệt hoa thường), không chấp nhận giá trị số. Bưu gửi ở `Delivered` hoặc `Failed` không thể cập nhật tiếp.

## Chạy Client

### Operator Client

```bash
cd src/Operator.Client
dotnet run
```

Menu:
1. Tạo bưu gửi mới
2. Cập nhật trạng thái
3. Xem lịch sử
0. Thoát

### Customer Client

```bash
cd src/Customer.Client
dotnet run
```

Menu:
1. Tra cứu trạng thái
2. Xem lịch sử hành trình
3. Theo dõi realtime
0. Thoát

## Demo luồng chính

1. **Operator tạo bưu gửi**: Chạy Operator Client → chọn 1 → nhập thông tin → nhận mã theo dõi
2. **Customer theo dõi**: Chạy Customer Client → chọn 3 → nhập mã theo dõi → nhận realtime
3. **Operator cập nhật**: Operator Client → chọn 2 → nhập mã + trạng thái mới
4. **Customer nhận thông báo**: Customer Client tự động nhận realtime update

## Kiểm thử

### Build

```bash
dotnet build
```

### Test tắt/bật RabbitMQ

```bash
# Tắt RabbitMQ
docker compose stop rabbitmq

# Chờ vài giây, bật lại
docker compose start rabbitmq

# Hệ thống tự phục hồi (retry connection)
```

## Hạn chế và nội dung đề xuất

- **Đảm bảo phát sự kiện:** Outbox lưu bền vững cùng transaction với shipment và lịch sử; worker publish tuần tự, chờ RabbitMQ publisher confirmation, rồi mới đánh dấu event đã gửi. Lỗi publish được retry không giới hạn với backoff tối đa cấu hình bởi `TRACKING_PUBLISH_MAX_DELAY_SECONDS`. Cơ chế đảm bảo gửi ít nhất một lần; nếu tiến trình dừng sau khi broker xác nhận nhưng trước khi cập nhật outbox, event có thể được gửi trùng. Consumer hiện chưa idempotent.
- **Lỗi xử lý notification:** Notification Service ACK sau khi deserialize không lỗi và xử lý SignalR hoàn tất; deserialize ra `null` cũng được ACK. Group không có client vẫn được xem là gửi thành công và ACK. Nếu xử lý ném lỗi, service chờ 1 giây rồi NACK với `requeue: true`. Retry không giới hạn nên lỗi kéo dài có thể tạo redelivery liên tục; chưa có DLQ.
- **Schema database:** API gọi `EnsureCreated` khi khởi động và retry có exponential backoff (tối đa 30 giây) nếu PostgreSQL chưa sẵn sàng; tiến trình không thoát và chỉ bắt đầu phục vụ sau khi khởi tạo schema thành công. Chưa có migration/versioning schema.
- **Bảo vệ API:** Các endpoint hiện không yêu cầu xác thực hoặc phân quyền.
- **Tự động kiểm thử:** Chưa có test project; hiện có thể xác minh build bằng `dotnet build` và kiểm tra luồng thủ công qua client/API.
- **Khả năng chống xử lý lặp và truy vết:** Chưa có idempotent consumer hoặc correlation ID.

## Phát triển

```bash
# Khôi phục package
dotnet restore

# Build toàn solution
dotnet build

# Chạy tests (sau khi bổ sung test project)
dotnet test
```
