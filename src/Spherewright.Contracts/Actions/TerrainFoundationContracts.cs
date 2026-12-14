using Spherewright.Contracts.Factory;

namespace Spherewright.Contracts.Actions;

public sealed class FoundationVein
{
    public int NodeId { get; set; }
    public int ProductItemId { get; set; }
    public string ResourceType { get; set; } = string.Empty;
    public int GroupIndex { get; set; }
    public int Amount { get; set; }
    public Vector3Snapshot Position { get; set; } = new();
    public Vector3Snapshot ExpectedPosition { get; set; } = new();
    public bool WillBury { get; set; }
}

public sealed class TerrainFoundationPlan
{
    public string SessionId { get; set; } = string.Empty;
    public int PlanetId { get; set; }
    public Vector3Snapshot RequestedPosition { get; set; } = new();
    public Vector3Snapshot SnappedPosition { get; set; } = new();
    public int TileIndex { get; set; }
    public int BeforeReformType { get; set; }
    public int FoundationItemId { get; set; }
    public int FoundationCount { get; set; }
    public long SoilPileBefore { get; set; }
    public int SoilPileCost { get; set; }
    public float AffectedRadiusMetres { get; set; }
    public bool BuryVeins { get; set; }
    public List<FoundationVein> AffectedVeins { get; set; } = new();
    public string BindingHash { get; set; } = string.Empty;
}

public sealed class TerrainFoundationReadback
{
    public Vector3Snapshot SnappedPosition { get; set; } = new();
    public int TileIndex { get; set; }
    public int BeforeReformType { get; set; }
    public int AfterReformType { get; set; }
    public int FoundationCountBefore { get; set; }
    public int FoundationCountAfter { get; set; }
    public long SoilPileBefore { get; set; }
    public long SoilPileAfter { get; set; }
    public List<int> BuriedVeinIds { get; set; } = new();
    public bool? VeinAmountsPreserved { get; set; }
    public bool OtherTilePaintPreserved { get; set; }
    public bool OtherPackageStockPreserved { get; set; }
    public long CapturedAtGameTick { get; set; }
}
