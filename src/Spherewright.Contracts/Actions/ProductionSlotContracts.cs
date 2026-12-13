namespace Spherewright.Contracts.Actions;

public sealed class ProductionSlotPlan
{
    public int EvidenceVersion { get; set; }
    public int EntityId { get; set; }
    public string Direction { get; set; } = string.Empty;
    public int RecipeId { get; set; }
    public int TechId { get; set; }
    public int ItemId { get; set; }
    public int Count { get; set; }
    public int Inc { get; set; }
    public int UnitsPerItem { get; set; }
    public int SlotCountBefore { get; set; }
    public int SlotIncBefore { get; set; }
}

public sealed class ProductionSlotReadback
{
    public long CapturedAtGameTick { get; set; }
    public ProductionSlotPlan Transfer { get; set; } = new();
    public int SlotCountAfter { get; set; }
    public int SlotIncAfter { get; set; }
    public int PackageCountBefore { get; set; }
    public int PackageCountAfter { get; set; }
    public int PackageIncBefore { get; set; }
    public int PackageIncAfter { get; set; }
    public bool OtherBuffersAndProgressPreserved { get; set; }
    public bool ConservationVerified { get; set; }
}
