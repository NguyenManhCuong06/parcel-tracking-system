namespace Tracking.Api.Data;

public class TrackingOutboxMessage
{
    public long Id { get; set; }
    public Guid EventId { get; set; }
    public Guid ShipmentId { get; set; }
    public string TrackingCode { get; set; } = string.Empty;
    public long Sequence { get; set; }
    public string EventJson { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? PublishedAt { get; set; }
}
