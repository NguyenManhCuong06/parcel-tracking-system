# Parcel Tracking System

Hệ thống quản lý và theo dõi hành trình bưu gửi qua nhiều điểm xử lý.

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

## Công nghệ sử dụng

- **Language**: C# / .NET 10
- **API**: ASP.NET Core Minimal API
- **Database**: PostgreSQL 16
- **Message Broker**: RabbitMQ 3.13
- **Real-time**: SignalR
- **Containerization**: Docker & Docker Compose

## Cấu trúc dự án

```
ParcelTrackingSystem/
├── src/
│   ├── Shared/                 # Shared models, DTOs, events
│   ├── Tracking.Api/           # Minimal API service
│   ├── Notification.Service/   # Notification consumer + SignalR
│   ├── Operator.Client/        # Operator Console App
│   └── Customer.Client/        # Customer Console App
├── docker-compose.yml
├── .env.example
├── .gitignore
└── README.md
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

Mở `.env`, thay các giá trị password mẫu bằng mật khẩu riêng dùng cho môi trường local. Không commit `.env`; chỉ commit `.env.example` với giá trị giả. Các cổng, địa chỉ broker và URL service dùng trong Compose cũng được cấu hình tại `.env`.

```env
POSTGRES_PASSWORD=replace-with-a-local-password
RABBITMQ_PASSWORD=replace-with-a-different-local-password
```

Khi chạy hai console client trực tiếp, URL mặc định là `http://localhost:8080` (Tracking API) và `http://localhost:8081` (Notification Service). Có thể ghi đè bằng biến môi trường `TRACKING_API_URL` và `NOTIFICATION_URL`.

## Build và chạy

### Cách 1: Docker Compose (khuyến nghị)

```bash
# Build và chạy tất cả services
docker compose up --build

# Chạy ở background
docker compose up -d --build

# Xem logs
docker compose logs -f
```

### Cách 2: Chạy trực tiếp (Development)

Các lệnh `dotnet run` không tự đọc file `.env`. Hãy nạp các biến trong `.env` vào môi trường của terminal trước khi chạy service; đặt `ConnectionStrings__Default` từ cấu hình PostgreSQL và các khóa `RabbitMQ__Host`, `RabbitMQ__Port`, `RabbitMQ__Username`, `RabbitMQ__Password` cho Notification Service.

```bash
# Terminal 1: PostgreSQL + RabbitMQ
docker compose up -d postgres rabbitmq

# Terminal 2: Tracking API
cd src/Tracking.Api
dotnet run

# Terminal 3: Notification Service
cd src/Notification.Service
dotnet run

# Terminal 4: Operator Client
cd src/Operator.Client
dotnet run

# Terminal 5: Customer Client
cd src/Customer.Client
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
  "trackingCode": "PKG-20261128-A1B2C3D4",
  "status": "Created",
  "currentLocation": "123 Đường ABC, Quận 1, TP.HCM",
  "createdAt": "2026-11-28T10:00:00Z",
  "sender": { "name": "Nguyễn Văn A" },
  "receiver": { "name": "Trần Thị B" }
}
```

#### Cập nhật trạng thái

```bash
curl -X POST http://localhost:8080/shipments/PKG-20261128-A1B2C3D4/events \
  -H "Content-Type: application/json" \
  -d '{
    "location": "Hub TP.HCM",
    "status": "AtHub",
    "description": "Đã đến hub phân phối TP.HCM"
  }'
```

#### Tra cứu trạng thái

```bash
curl http://localhost:8080/shipments/PKG-20261128-A1B2C3D4
```

#### Tra cứu lịch sử

```bash
curl http://localhost:8080/shipments/PKG-20261128-A1B2C3D4/history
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

## Hạn chế hiện tại

Tracking API thử publish event tối đa 5 lần. Nếu RabbitMQ ngừng lâu hơn thời gian retry, shipment vẫn được lưu trong PostgreSQL nhưng event có thể không được phát; hiện chưa có outbox để phát bù. Notification Service ACK sự kiện khi SignalR gửi thành công hoặc không có client nào trong group theo dõi. Nếu push SignalR lỗi hệ thống, sự kiện không được ACK và được RabbitMQ đưa lại vào hàng đợi; hiện chưa có DLQ hay cơ chế xử lý bổ sung.

## Phát triển

```bash
# Restore packages
dotnet restore

# Build solution
dotnet build

# Chạy tests (khi có)
dotnet test
```

## License

Dự án bài tập lớn môn Phát triển ứng dụng phân tán.