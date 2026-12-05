namespace Shared.Models;

public static class ShipmentStatusValidator
{
    private static readonly Dictionary<ShipmentStatus, HashSet<ShipmentStatus>> ValidTransitions = new()
    {
        [ShipmentStatus.Created] = new() { ShipmentStatus.InTransit, ShipmentStatus.Failed },
        [ShipmentStatus.InTransit] = new() { ShipmentStatus.AtHub, ShipmentStatus.Delivered, ShipmentStatus.Failed },
        [ShipmentStatus.AtHub] = new() { ShipmentStatus.InTransit, ShipmentStatus.Delivered, ShipmentStatus.Failed },
        [ShipmentStatus.Delivered] = new(),
        [ShipmentStatus.Failed] = new()
    };

    public static bool IsValidTransition(ShipmentStatus from, ShipmentStatus to)
    {
        return ValidTransitions.TryGetValue(from, out var allowed) && allowed.Contains(to);
    }

    public static bool IsTerminal(ShipmentStatus status)
    {
        return status is ShipmentStatus.Delivered or ShipmentStatus.Failed;
    }

    public static ShipmentStatus ParseStatus(string status)
    {
        if (Enum.TryParse<ShipmentStatus>(status, true, out var result) &&
            Enum.GetName(result) is { } name &&
            string.Equals(name, status, StringComparison.OrdinalIgnoreCase))
            return result;
        throw new ArgumentException($"Invalid status: {status}. Valid values: Created, InTransit, AtHub, Delivered, Failed");
    }
}