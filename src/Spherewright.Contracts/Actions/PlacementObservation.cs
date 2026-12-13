using Spherewright.Contracts.Factory;

namespace Spherewright.Contracts.Actions;

public sealed class PlacementObservation
{
    public int Index { get; set; }
    public int BuildingItemId { get; set; }
    public Vector3Snapshot Requested { get; set; } = new();
    public Vector3Snapshot Position { get; set; } = new();
    public bool Accepted { get; set; }
    public string? NativeCondition { get; set; }
    public int? OccupiedObjectId { get; set; }
    public string? Rejection { get; set; }
    public int? CenterPowerNetworkId { get; set; }
    public List<int> BoundVeinIds { get; set; } = new();
    public long CapturedAtGameTick { get; set; }
}
