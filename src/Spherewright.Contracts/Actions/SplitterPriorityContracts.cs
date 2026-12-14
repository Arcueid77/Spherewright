namespace Spherewright.Contracts.Actions;

public sealed class SplitterPriorityPlan
{
    public int EntityId { get; set; }
    public int ComponentId { get; set; }
    public int InputSlot { get; set; }
    public int OutputSlot { get; set; }
    public int FilterItemId { get; set; }
    public int InputBeltObjectId { get; set; }
    public int OutputBeltObjectId { get; set; }
    public string StackStateHash { get; set; } = string.Empty;
}

public sealed class SplitterPriorityReadback
{
    public SplitterPriorityPlan Applied { get; set; } = new();
    public long CapturedAtGameTick { get; set; }
    public int VerifiedPathCount { get; set; }
    public int CargoStackCount { get; set; }
    public bool CargoAndConnectionsPreserved { get; set; }
}
