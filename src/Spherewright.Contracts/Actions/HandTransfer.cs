namespace Spherewright.Contracts.Actions;

public sealed class HandTransferPlan
{
    public string Direction { get; set; } = string.Empty;
    public int Selector { get; set; }
    public string SourceHash { get; set; } = string.Empty;
    public int ItemId { get; set; }
    public int Count { get; set; }
    public int Inc { get; set; }
    public int TargetCountBefore { get; set; }
    public int TargetIncBefore { get; set; }
    public int? PackageGrid { get; set; }
}

public sealed class HandTransferReadback
{
    public long CapturedAtGameTick { get; set; }
    public HandTransferPlan Transfer { get; set; } = new();
    public int TargetCountAfter { get; set; }
    public int TargetIncAfter { get; set; }
    public int PackageCountBefore { get; set; }
    public int PackageIncBefore { get; set; }
    public int PackageCountAfter { get; set; }
    public int PackageIncAfter { get; set; }
    public bool ConservationVerified { get; set; }
    public int VerifiedTankLayers { get; set; }
    public bool PileCreated { get; set; }
    public bool PileRemoved { get; set; }
}
