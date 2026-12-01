using Spherewright.Contracts.Factory;

namespace Spherewright.Contracts.Actions;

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
    public bool OtherTilePaintPreserved { get; set; }
    public bool OtherPackageStockPreserved { get; set; }
    public long CapturedAtGameTick { get; set; }
}
