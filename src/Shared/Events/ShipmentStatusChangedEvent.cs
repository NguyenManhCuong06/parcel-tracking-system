namespace Shared.Events;

public class ShipmentStatusChangedEvent
{
    public Guid EventId { get; set; }
    public string EventType { get; set; } = "ShipmentStatusChanged";
    public DateTime Timestamp { get; set; }
    public Guid ShipmentId { get; set; }
    public ShipmentPayload Payload { get; set; } = new();
}

public class ShipmentPayload
{
    public string TrackingCode { get; set; } = string.Empty;
    public string PreviousStatus { get; set; } = string.Empty;
    public string NewStatus { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string? Description { get; set; }
    public long Sequence { get; set; }
}