using Shared.Dtos;
using System.Net.Http.Json;
using System.Text.Json;

Console.WriteLine("=== Operator Client - Parcel Tracking System ===");
Console.WriteLine();

var httpClient = new HttpClient();
var configuredBaseUrl = Environment.GetEnvironmentVariable("TRACKING_API_URL");
var baseUrl = string.IsNullOrWhiteSpace(configuredBaseUrl) ? "http://localhost:8080" : configuredBaseUrl;
if (string.IsNullOrWhiteSpace(configuredBaseUrl))
    Console.WriteLine($"[INFO] TRACKING_API_URL is not set; using default {baseUrl}");
httpClient.BaseAddress = new Uri(baseUrl);

while (true)
{
    Console.WriteLine("1. Tạo bưu gửi mới");
    Console.WriteLine("2. Cập nhật trạng thái");
    Console.WriteLine("3. Xem lịch sử");
    Console.WriteLine("0. Thoát");
    Console.Write("Chọn: ");

    var choice = Console.ReadLine();
    Console.WriteLine();

    switch (choice)
    {
        case "1":
            await CreateShipmentAsync(httpClient);
            break;
        case "2":
            await UpdateStatusAsync(httpClient);
            break;
        case "3":
            await ViewHistoryAsync(httpClient);
            break;
        case "0":
            return;
        default:
            Console.WriteLine("Lựa chọn không hợp lệ.");
            break;
    }

    Console.WriteLine();
}

static async Task CreateShipmentAsync(HttpClient client)
{
    Console.Write("Tên người gửi: ");
    var senderName = Console.ReadLine() ?? "";
    Console.Write("SĐT người gửi: ");
    var senderPhone = Console.ReadLine() ?? "";
    Console.Write("Địa chỉ người gửi: ");
    var senderAddress = Console.ReadLine() ?? "";
    Console.Write("Tên người nhận: ");
    var receiverName = Console.ReadLine() ?? "";
    Console.Write("SĐT người nhận: ");
    var receiverPhone = Console.ReadLine() ?? "";
    Console.Write("Địa chỉ người nhận: ");
    var receiverAddress = Console.ReadLine() ?? "";
    Console.Write("Mô tả (tuỳ chọn): ");
    var description = Console.ReadLine();

    var request = new CreateShipmentRequest
    {
        SenderName = senderName,
        SenderPhone = senderPhone,
        SenderAddress = senderAddress,
        ReceiverName = receiverName,
        ReceiverPhone = receiverPhone,
        ReceiverAddress = receiverAddress,
        Description = description
    };

    try
    {
        var response = await client.PostAsJsonAsync("/shipments", request);
        if (response.IsSuccessStatusCode)
        {
            var result = await response.Content.ReadFromJsonAsync<CreateShipmentResponse>();
            Console.WriteLine($"\n[SUCCESS] Bưu gửi đã được tạo!");
            Console.WriteLine($"  Mã theo dõi: {result?.TrackingCode}");
            Console.WriteLine($"  Trạng thái: {result?.Status}");
            Console.WriteLine($"  Vị trí: {result?.CurrentLocation}");
            Console.WriteLine($"  Người gửi: {result?.Sender.Name}");
            Console.WriteLine($"  Người nhận: {result?.Receiver.Name}");
        }
        else
        {
            var error = await response.Content.ReadFromJsonAsync<JsonElement>();
            Console.WriteLine($"\n[ERROR] {(int)response.StatusCode}: {error}");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"\n[ERROR] {ex.Message}");
    }
}

static async Task UpdateStatusAsync(HttpClient client)
{
    Console.Write("Mã theo dõi: ");
    var trackingCode = Console.ReadLine() ?? "";

    Console.Write("Vị trí mới: ");
    var location = Console.ReadLine() ?? "";

    Console.WriteLine("Trạng thái mới (Created, InTransit, AtHub, Delivered, Failed): ");
    var status = Console.ReadLine() ?? "";

    Console.Write("Mô tả (tuỳ chọn): ");
    var description = Console.ReadLine();

    var request = new UpdateEventRequest
    {
        Location = location,
        Status = status,
        Description = description
    };

    try
    {
        var response = await client.PostAsJsonAsync($"/shipments/{trackingCode}/events", request);
        if (response.IsSuccessStatusCode)
        {
            var result = await response.Content.ReadFromJsonAsync<ShipmentEventResponse>();
            Console.WriteLine($"\n[SUCCESS] Trạng thái đã được cập nhật!");
            Console.WriteLine($"  Event ID: {result?.EventId}");
            Console.WriteLine($"  Trạng thái: {result?.Status}");
            Console.WriteLine($"  Vị trí: {result?.Location}");
            Console.WriteLine($"  Sequence: {result?.Sequence}");
        }
        else
        {
            var error = await response.Content.ReadFromJsonAsync<JsonElement>();
            Console.WriteLine($"\n[ERROR] {(int)response.StatusCode}: {error}");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"\n[ERROR] {ex.Message}");
    }
}

static async Task ViewHistoryAsync(HttpClient client)
{
    Console.Write("Mã theo dõi: ");
    var trackingCode = Console.ReadLine() ?? "";

    try
    {
        var response = await client.GetFromJsonAsync<List<ShipmentEventResponse>>($"/shipments/{trackingCode}/history");
        if (response is null || response.Count == 0)
        {
            Console.WriteLine("\nKhông có lịch sử.");
            return;
        }

        Console.WriteLine($"\nLịch sử bưu gửi {trackingCode}:");
        foreach (var evt in response)
        {
            Console.WriteLine($"  [{evt.Sequence}] {evt.Timestamp:yyyy-MM-dd HH:mm:ss} - {evt.Status} tại {evt.Location}");
            if (!string.IsNullOrEmpty(evt.Description))
                Console.WriteLine($"       {evt.Description}");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"\n[ERROR] {ex.Message}");
    }
}