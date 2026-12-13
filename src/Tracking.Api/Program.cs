using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using System.Text;
using System.Text.Json;
using Tracking.Api.Data;
using Shared.Models;
using Shared.Dtos;
using Shared.Events;

var builder = WebApplication.CreateBuilder(args);
var rabbitHost = builder.Configuration["RABBITMQ_HOST"]
    ?? throw new InvalidOperationException("RABBITMQ_HOST must be configured.");
var rabbitPort = int.Parse(builder.Configuration["RABBITMQ_PORT"]
    ?? throw new InvalidOperationException("RABBITMQ_PORT must be configured."));
var rabbitUser = builder.Configuration["RABBITMQ_USERNAME"]
    ?? throw new InvalidOperationException("RABBITMQ_USERNAME must be configured.");
var rabbitPass = builder.Configuration["RABBITMQ_PASSWORD"]
    ?? throw new InvalidOperationException("RABBITMQ_PASSWORD must be configured.");
var publishMaxRetries = int.Parse(builder.Configuration["TRACKING_PUBLISH_MAX_RETRIES"] ?? "8");
var publishMaxDelaySeconds = int.Parse(builder.Configuration["TRACKING_PUBLISH_MAX_DELAY_SECONDS"] ?? "30");

if (publishMaxRetries < 0)
    throw new InvalidOperationException("TRACKING_PUBLISH_MAX_RETRIES must be a non-negative integer.");
if (publishMaxDelaySeconds <= 0)
    throw new InvalidOperationException("TRACKING_PUBLISH_MAX_DELAY_SECONDS must be a positive integer.");

builder.Services.AddDbContext<TrackingDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<TrackingDbContext>();
    db.Database.EnsureCreated();
}

app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));

app.MapPost("/shipments", async (CreateShipmentRequest request, TrackingDbContext db) =>
{
    app.Logger.LogInformation("Received shipment creation request");

    if (string.IsNullOrWhiteSpace(request.SenderName) ||
        string.IsNullOrWhiteSpace(request.SenderPhone) ||
        string.IsNullOrWhiteSpace(request.SenderAddress) ||
        string.IsNullOrWhiteSpace(request.ReceiverName) ||
        string.IsNullOrWhiteSpace(request.ReceiverPhone) ||
        string.IsNullOrWhiteSpace(request.ReceiverAddress))
    {
        return Results.BadRequest(new { error = "All sender and receiver fields are required" });
    }

    var trackingCode = GenerateTrackingCode();
    var shipment = new Shipment
    {
        Id = Guid.NewGuid(),
        TrackingCode = trackingCode,
        SenderName = request.SenderName,
        SenderPhone = request.SenderPhone,
        SenderAddress = request.SenderAddress,
        ReceiverName = request.ReceiverName,
        ReceiverPhone = request.ReceiverPhone,
        ReceiverAddress = request.ReceiverAddress,
        Description = request.Description,
        CurrentStatus = ShipmentStatus.Created,
        CurrentLocation = request.SenderAddress,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow
    };

    db.Shipments.Add(shipment);

    var initialEvent = new ShipmentEvent
    {
        Id = Guid.NewGuid(),
        ShipmentId = shipment.Id,
        TrackingCode = trackingCode,
        Status = ShipmentStatus.Created,
        Location = request.SenderAddress,
        Description = "Shipment created",
        Timestamp = DateTime.UtcNow,
        Sequence = 1
    };
    db.ShipmentEvents.Add(initialEvent);

    await db.SaveChangesAsync();
    app.Logger.LogInformation("Saved shipment {TrackingCode} with status {Status}", trackingCode, shipment.CurrentStatus);

    _ = Task.Run(() => PublishEventAsync(shipment.Id, trackingCode, "Created", shipment.CurrentStatus.ToString(), shipment.CurrentLocation, "Shipment created", 1));

    return Results.Created($"/shipments/{trackingCode}", new CreateShipmentResponse
    {
        TrackingCode = trackingCode,
        Status = "Created",
        CurrentLocation = shipment.CurrentLocation,
        CreatedAt = shipment.CreatedAt,
        Sender = new SenderInfo { Name = request.SenderName },
        Receiver = new ReceiverInfo { Name = request.ReceiverName }
    });
});

app.MapGet("/shipments/{trackingCode}", async (string trackingCode, TrackingDbContext db) =>
{
    var shipment = await db.Shipments.FirstOrDefaultAsync(s => s.TrackingCode == trackingCode);
    if (shipment is null)
        return Results.NotFound(new { error = "Shipment not found" });

    return Results.Ok(new ShipmentResponse
    {
        TrackingCode = shipment.TrackingCode,
        Status = shipment.CurrentStatus.ToString(),
        CurrentLocation = shipment.CurrentLocation,
        UpdatedAt = shipment.UpdatedAt,
        Sender = new SenderInfo { Name = shipment.SenderName },
        Receiver = new ReceiverInfo { Name = shipment.ReceiverName }
    });
});

app.MapPost("/shipments/{trackingCode}/events", async (string trackingCode, UpdateEventRequest request, TrackingDbContext db) =>
{
    app.Logger.LogInformation("Received status update request for {TrackingCode}", trackingCode);

    var shipment = await db.Shipments.FirstOrDefaultAsync(s => s.TrackingCode == trackingCode);
    if (shipment is null)
        return Results.NotFound(new { error = "Shipment not found" });

    if (string.IsNullOrWhiteSpace(request.Location))
        return Results.BadRequest(new { error = "Location is required" });

    ShipmentStatus newStatus;
    try
    {
        newStatus = ShipmentStatusValidator.ParseStatus(request.Status);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }

    if (ShipmentStatusValidator.IsTerminal(shipment.CurrentStatus))
    {
        return Results.BadRequest(new { error = $"Cannot update shipment in terminal state {shipment.CurrentStatus}" });
    }

    if (!ShipmentStatusValidator.IsValidTransition(shipment.CurrentStatus, newStatus))
    {
        return Results.BadRequest(new { error = $"Invalid status transition from {shipment.CurrentStatus} to {newStatus}" });
    }

    var previousStatus = shipment.CurrentStatus;
    var maxSequence = await db.ShipmentEvents.Where(e => e.ShipmentId == shipment.Id)
        .MaxAsync(e => (long?)e.Sequence) ?? 0;
    var nextSequence = maxSequence + 1;

    var shipmentEvent = new ShipmentEvent
    {
        Id = Guid.NewGuid(),
        ShipmentId = shipment.Id,
        TrackingCode = trackingCode,
        Status = newStatus,
        Location = request.Location,
        Description = request.Description,
        Timestamp = DateTime.UtcNow,
        Sequence = nextSequence
    };

    db.ShipmentEvents.Add(shipmentEvent);
    shipment.CurrentStatus = newStatus;
    shipment.CurrentLocation = request.Location;
    shipment.UpdatedAt = DateTime.UtcNow;

    await db.SaveChangesAsync();
    app.Logger.LogInformation(
        "Saved shipment event {EventId} for {TrackingCode}: {PreviousStatus} -> {NewStatus}",
        shipmentEvent.Id,
        trackingCode,
        previousStatus,
        newStatus);

    _ = Task.Run(() => PublishEventAsync(shipment.Id, trackingCode, previousStatus.ToString(), newStatus.ToString(), request.Location, request.Description, nextSequence));

    return Results.Ok(new ShipmentEventResponse
    {
        EventId = shipmentEvent.Id.ToString(),
        TrackingCode = trackingCode,
        Location = request.Location,
        Status = newStatus.ToString(),
        Description = request.Description,
        Timestamp = shipmentEvent.Timestamp,
        Sequence = nextSequence
    });
});

app.MapGet("/shipments/{trackingCode}/history", async (string trackingCode, TrackingDbContext db) =>
{
    var shipment = await db.Shipments.FirstOrDefaultAsync(s => s.TrackingCode == trackingCode);
    if (shipment is null)
        return Results.NotFound(new { error = "Shipment not found" });

    var events = await db.ShipmentEvents
        .Where(e => e.TrackingCode == trackingCode)
        .OrderBy(e => e.Sequence)
        .Select(e => new ShipmentEventResponse
        {
            EventId = e.Id.ToString(),
            TrackingCode = e.TrackingCode,
            Location = e.Location,
            Status = e.Status.ToString(),
            Description = e.Description,
            Timestamp = e.Timestamp,
            Sequence = e.Sequence
        })
        .ToListAsync();

    return Results.Ok(events);
});

app.Run();

static string GenerateTrackingCode()
{
    var date = DateTime.UtcNow.ToString("yyyyMMdd");
    var hex = Guid.NewGuid().ToString("N")[..8].ToUpper();
    return $"PKG-{date}-{hex}";
}

async Task PublishEventAsync(Guid shipmentId, string trackingCode, string previousStatus, string newStatus, string location, string? description, long sequence)
{
    var factory = new ConnectionFactory
    {
        HostName = rabbitHost,
        Port = rabbitPort,
        UserName = rabbitUser,
        Password = rabbitPass
    };

    for (var retryCount = 0; ; retryCount++)
    {
        try
        {
            using var connection = await factory.CreateConnectionAsync();
            using var channel = await connection.CreateChannelAsync();

            await channel.ExchangeDeclareAsync("shipment.events", ExchangeType.Topic, durable: true);
            await channel.QueueDeclareAsync("notification.shipment.events", durable: true, exclusive: false, autoDelete: false);
            await channel.QueueBindAsync("notification.shipment.events", "shipment.events", "shipment.status.changed");

            var shipmentEvent = new ShipmentStatusChangedEvent
            {
                EventId = Guid.NewGuid(),
                EventType = "ShipmentStatusChanged",
                Timestamp = DateTime.UtcNow,
                ShipmentId = shipmentId,
                Payload = new ShipmentPayload
                {
                    TrackingCode = trackingCode,
                    PreviousStatus = previousStatus,
                    NewStatus = newStatus,
                    Location = location,
                    Description = description,
                    Sequence = sequence
                }
            };

            var json = JsonSerializer.Serialize(shipmentEvent);
            var body = Encoding.UTF8.GetBytes(json);

            await channel.BasicPublishAsync("shipment.events", "shipment.status.changed", body);
            Console.WriteLine($"[INFO] Published event for {trackingCode}: {previousStatus} -> {newStatus}");
            return;
        }
        catch (Exception ex)
        {
            if (retryCount >= publishMaxRetries)
            {
                Console.WriteLine($"[ERROR] Abandoning event publish for {trackingCode} after {retryCount} retries: {ex.Message}");
                return;
            }

            var delaySeconds = Math.Min(Math.Pow(2, retryCount + 1), publishMaxDelaySeconds);
            Console.WriteLine(
                $"[WARN] RabbitMQ publish failed for {trackingCode}; retry {retryCount + 1}/{publishMaxRetries} in {delaySeconds}s: {ex.Message}");
            await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
        }
    }
}