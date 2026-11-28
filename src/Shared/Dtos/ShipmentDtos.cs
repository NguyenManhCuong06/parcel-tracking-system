namespace Shared.Dtos;

public class CreateShipmentRequest
{
    public string SenderName { get; set; } = string.Empty;
    public string SenderPhone { get; set; } = string.Empty;
    public string SenderAddress { get; set; } = string.Empty;
    public string ReceiverName { get; set; } = string.Empty;
    public string ReceiverPhone { get; set; } = string.Empty;
    public string ReceiverAddress { get; set; } = string.Empty;
    public string? Description { get; set; }
}

public class CreateShipmentResponse
{
    public string TrackingCode { get; set; } = string.Empty;
    public string Status { get; set; } = "Created";
    public string CurrentLocation { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public SenderInfo Sender { get; set; } = new();
    public ReceiverInfo Receiver { get; set; } = new();
}

public class SenderInfo
{
    public string Name { get; set; } = string.Empty;
}

public class ReceiverInfo
{
    public string Name { get; set; } = string.Empty;
}

public class ShipmentResponse
{
    public string TrackingCode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string CurrentLocation { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; }
    public SenderInfo Sender { get; set; } = new();
    public ReceiverInfo Receiver { get; set; } = new();
}

public class UpdateEventRequest
{
    public string Location { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Description { get; set; }
}

public class ShipmentEventResponse
{
    public string EventId { get; set; } = string.Empty;
    public string TrackingCode { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime Timestamp { get; set; }
    public long Sequence { get; set; }
}