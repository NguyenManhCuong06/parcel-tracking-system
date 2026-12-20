using Microsoft.AspNetCore.SignalR.Client;
using Shared.Dtos;
using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;

Console.WriteLine("=== Customer Client - Parcel Tracking System ===");
Console.WriteLine();

var httpClient = new HttpClient();
var configuredBaseUrl = Environment.GetEnvironmentVariable("TRACKING_API_URL");
var baseUrl = string.IsNullOrWhiteSpace(configuredBaseUrl) ? "http://localhost:8080" : configuredBaseUrl;
if (string.IsNullOrWhiteSpace(configuredBaseUrl))
    Console.WriteLine($"[INFO] TRACKING_API_URL is not set; using default {baseUrl}");

var configuredNotificationUrl = Environment.GetEnvironmentVariable("NOTIFICATION_URL");
var notificationUrl = string.IsNullOrWhiteSpace(configuredNotificationUrl) ? "http://localhost:8081" : configuredNotificationUrl;
if (string.IsNullOrWhiteSpace(configuredNotificationUrl))
    Console.WriteLine($"[INFO] NOTIFICATION_URL is not set; using default {notificationUrl}");
httpClient.BaseAddress = new Uri(baseUrl);

var hubConnection = new HubConnectionBuilder()
    .WithUrl($"{notificationUrl}/trackinghub")
    .WithAutomaticReconnect()
    .Build();
var trackedCodes = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
var subscriptionLock = new SemaphoreSlim(1, 1);

hubConnection.On<JsonElement>("ShipmentUpdate", (update) =>
{
    var trackingCode = update.GetProperty("trackingCode").GetString();
    var status = update.GetProperty("status").GetString();
    var location = update.GetProperty("location").GetString();
    var timestamp = update.GetProperty("timestamp").GetDateTime();
    var sequence = update.GetProperty("sequence").GetInt64();

    Console.WriteLine($"\n[REALTIME] {trackingCode} -> {status} tại {location} ({timestamp:HH:mm:ss}, seq={sequence})");
});

hubConnection.Reconnecting += error =>
{
    Console.WriteLine($"[WARN] Mất kết nối Notification Service; đang kết nối lại: {error?.Message ?? "connection interrupted"}");
    return Task.CompletedTask;
};

hubConnection.Reconnected += async connectionId =>
{
    Console.WriteLine($"[INFO] Đã kết nối lại Notification Service (connectionId={connectionId}); đang đăng ký lại mã theo dõi.");
    await subscriptionLock.WaitAsync();
    try
    {
        foreach (var trackingCode in trackedCodes.Keys)
        {
            try
            {
                await hubConnection.InvokeAsync("SubscribeTrackingCode", trackingCode);
                Console.WriteLine($"[INFO] Đã đăng ký lại theo dõi realtime cho {trackingCode}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR] Không thể đăng ký lại mã {trackingCode}: {ex.Message}");
            }
        }
    }
    finally
    {
        subscriptionLock.Release();
    }
};

var initialConnectionAttempt = 0;
while (hubConnection.State != HubConnectionState.Connected)
{
    try
    {
        await hubConnection.StartAsync();
    }
    catch (HttpRequestException ex)
    {
        initialConnectionAttempt++;
        var delaySeconds = Math.Min(Math.Pow(2, initialConnectionAttempt - 1), 30);
        Console.WriteLine(
            $"[WARN] Chưa kết nối được Notification Service (lần thử {initialConnectionAttempt}): {ex.Message}");
        Console.WriteLine($"[INFO] Đang chờ {delaySeconds}s trước khi thử kết nối lại...");
        await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
        continue;
    }
}

Console.WriteLine($"[INFO] Đã kết nối Notification Service tại {notificationUrl}");

while (true)
{
    Console.WriteLine("\n1. Tra cứu trạng thái");
    Console.WriteLine("2. Xem lịch sử hành trình");
    Console.WriteLine("3. Theo dõi realtime");
    Console.WriteLine("0. Thoát");
    Console.Write("Chọn: ");

    var choice = Console.ReadLine();
    Console.WriteLine();

    switch (choice)
    {
        case "1":
            await TrackShipmentAsync(httpClient);
            break;
        case "2":
            await ViewHistoryAsync(httpClient);
            break;
        case "3":
            await SubscribeRealtimeAsync(hubConnection, trackedCodes, subscriptionLock);
            break;
        case "0":
            await hubConnection.StopAsync();
            return;
        default:
            Console.WriteLine("Lựa chọn không hợp lệ.");
            break;
    }
}

static async Task TrackShipmentAsync(HttpClient client)
{
    Console.Write("Mã theo dõi: ");
    var trackingCode = Console.ReadLine() ?? "";

    try
    {
        var response = await client.GetFromJsonAsync<ShipmentResponse>($"/shipments/{trackingCode}");
        if (response is null)
        {
            Console.WriteLine("\n[ERROR] Không tìm thấy bưu gửi.");
            return;
        }

        Console.WriteLine($"\nThông tin bưu gửi {trackingCode}:");
        Console.WriteLine($"  Trạng thái: {response.Status}");
        Console.WriteLine($"  Vị trí hiện tại: {response.CurrentLocation}");
        Console.WriteLine($"  Cập nhật lúc: {response.UpdatedAt:yyyy-MM-dd HH:mm:ss}");
        Console.WriteLine($"  Người gửi: {response.Sender.Name}");
        Console.WriteLine($"  Người nhận: {response.Receiver.Name}");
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

        Console.WriteLine($"\nLịch sử hành trình {trackingCode}:");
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

static async Task SubscribeRealtimeAsync(
    HubConnection connection,
    ConcurrentDictionary<string, byte> trackedCodes,
    SemaphoreSlim subscriptionLock)
{
    Console.Write("Mã theo dõi để nhận thông báo realtime: ");
    var trackingCode = Console.ReadLine() ?? "";

    if (string.IsNullOrWhiteSpace(trackingCode))
    {
        Console.WriteLine("[ERROR] Mã theo dõi không được để trống.");
        return;
    }

    await subscriptionLock.WaitAsync();
    try
    {
        trackedCodes.TryAdd(trackingCode, 0);
        if (connection.State == HubConnectionState.Connected)
        {
            await connection.InvokeAsync("SubscribeTrackingCode", trackingCode);
            Console.WriteLine($"[INFO] Đã đăng ký theo dõi realtime cho {trackingCode}");
        }
        else
        {
            Console.WriteLine($"[INFO] Đã lưu mã {trackingCode}; sẽ đăng ký theo dõi khi kết nối được khôi phục.");
        }
    }
    finally
    {
        subscriptionLock.Release();
    }

    Console.WriteLine("[INFO] Nhấn Enter để tiếp tục...");
    Console.ReadLine();
}