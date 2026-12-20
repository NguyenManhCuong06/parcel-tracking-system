using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Text.Json;
using Tracking.Api.Data;
using Shared.Models;
using Shared.Dtos;
using Shared.Events;
using Tracking.Api.Workers;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<TrackingDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddHostedService<ShipmentOutboxPublisher>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI();

await InitializeDatabaseAsync(app.Services, app.Logger);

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
    db.TrackingOutboxMessages.Add(CreateOutboxMessage(initialEvent, "Created"));

    await using var transaction = await db.Database.BeginTransactionAsync();
    await db.SaveChangesAsync();
    await transaction.CommitAsync();
    app.Logger.LogInformation("Saved shipment {TrackingCode} with status {Status}", trackingCode, shipment.CurrentStatus);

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
    db.TrackingOutboxMessages.Add(CreateOutboxMessage(shipmentEvent, previousStatus.ToString()));
    shipment.CurrentStatus = newStatus;
    shipment.CurrentLocation = request.Location;
    shipment.UpdatedAt = DateTime.UtcNow;

    await using var transaction = await db.Database.BeginTransactionAsync();
    await db.SaveChangesAsync();
    await transaction.CommitAsync();
    app.Logger.LogInformation(
        "Saved shipment event {EventId} for {TrackingCode}: {PreviousStatus} -> {NewStatus}",
        shipmentEvent.Id,
        trackingCode,
        previousStatus,
        newStatus);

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

static TrackingOutboxMessage CreateOutboxMessage(ShipmentEvent shipmentEvent, string previousStatus)
{
    var changedEvent = new ShipmentStatusChangedEvent
    {
        EventId = Guid.NewGuid(),
        EventType = "ShipmentStatusChanged",
        Timestamp = shipmentEvent.Timestamp,
        ShipmentId = shipmentEvent.ShipmentId,
        Payload = new ShipmentPayload
        {
            TrackingCode = shipmentEvent.TrackingCode,
            PreviousStatus = previousStatus,
            NewStatus = shipmentEvent.Status.ToString(),
            Location = shipmentEvent.Location,
            Description = shipmentEvent.Description,
            Sequence = shipmentEvent.Sequence
        }
    };

    return new TrackingOutboxMessage
    {
        EventId = changedEvent.EventId,
        ShipmentId = shipmentEvent.ShipmentId,
        TrackingCode = shipmentEvent.TrackingCode,
        Sequence = shipmentEvent.Sequence,
        EventJson = JsonSerializer.Serialize(changedEvent),
        CreatedAt = shipmentEvent.Timestamp
    };
}

static async Task InitializeDatabaseAsync(IServiceProvider services, ILogger logger)
{
    const int maxDelaySeconds = 30;
    var attempt = 0;

    while (true)
    {
        attempt++;
        logger.LogInformation("Initializing Tracking database, attempt {Attempt}", attempt);

        try
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TrackingDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "TrackingOutboxMessages" (
                    "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "EventId" uuid NOT NULL UNIQUE,
                    "ShipmentId" uuid NOT NULL,
                    "TrackingCode" character varying(32) NOT NULL,
                    "Sequence" bigint NOT NULL,
                    "EventJson" text NOT NULL,
                    "CreatedAt" timestamp with time zone NOT NULL,
                    "PublishedAt" timestamp with time zone NULL,
                    CONSTRAINT "IX_TrackingOutboxMessages_ShipmentId_Sequence" UNIQUE ("ShipmentId", "Sequence")
                );
                CREATE INDEX IF NOT EXISTS "IX_TrackingOutboxMessages_PublishedAt_Id"
                    ON "TrackingOutboxMessages" ("PublishedAt", "Id");
                """);
            logger.LogInformation("Tracking database initialized successfully");
            return;
        }
        catch (Exception ex) when (IsTransientDatabaseException(ex))
        {
            var delaySeconds = Math.Min(Math.Pow(2, attempt - 1), maxDelaySeconds);
            logger.LogWarning(
                ex,
                "Tracking database initialization attempt {Attempt} failed; retrying in {DelaySeconds}s",
                attempt,
                delaySeconds);
            await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
        }
    }

    static bool IsTransientDatabaseException(Exception exception)
    {
        if (exception is NpgsqlException or TimeoutException)
            return true;

        return exception.InnerException is not null &&
            IsTransientDatabaseException(exception.InnerException);
    }
}