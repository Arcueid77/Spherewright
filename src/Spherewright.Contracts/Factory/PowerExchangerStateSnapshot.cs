namespace Spherewright.Contracts.Factory;

public sealed class PowerExchangerStateSnapshot
{
    public int PlanetId { get; set; }
    public int EntityId { get; set; }
    public int ComponentId { get; set; }
    public int NetworkId { get; set; }
    public int TargetState { get; set; }
    public float CurrentState { get; set; }
    public int EmptyAccumulatorCount { get; set; }
    public int FullAccumulatorCount { get; set; }
    public int EmptyAccumulatorInc { get; set; }
    public int FullAccumulatorInc { get; set; }
    public long StoredEnergyJoules { get; set; }
    public long CapacityJoules { get; set; }
    public long EnergyPerTick { get; set; }
    public long CapturedAtGameTick { get; set; }
    public string ModeStateHash { get; set; } = string.Empty;
}

public sealed class PowerExchangerModePlan
{
    public int EntityId { get; set; }
    public int ComponentId { get; set; }
    public int TargetState { get; set; }
    public string ModeStateHash { get; set; } = string.Empty;
}

public sealed class PowerExchangerModeReadback
{
    public int EntityId { get; set; }
    public int ComponentId { get; set; }
    public int BeforeTargetState { get; set; }
    public int AfterTargetState { get; set; }
    public bool OtherNativeFieldsPreserved { get; set; }
    public long CapturedAtGameTick { get; set; }
}
