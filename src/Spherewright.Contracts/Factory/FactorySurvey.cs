namespace Spherewright.Contracts.Factory;

public static class FactoryViews
{
    public const string Production = "production";
    public const string BeltLines = "belt-lines";
    public const string PrebuildCount = "prebuild-count";

    public static bool Valid(ListFactoryEntitiesRequest r) =>
        r.View is Production or BeltLines or PrebuildCount && r.Area is null && !r.WarningsOnly && !r.Compact
        && string.IsNullOrWhiteSpace(r.ObjectKind) && string.IsNullOrWhiteSpace(r.ComponentKind)
        && (r.ItemId is null || (r.View == Production && r.ItemId > 0))
        && (r.View != PrebuildCount || string.IsNullOrWhiteSpace(r.Cursor));
}

// Observed independently of the statistics UI, including for items without a ProductStat.
public sealed class FactoryItemStock
{
    public int ItemId { get; set; }
    public long CapturedAtGameTick { get; set; }
    public long? WarehousesAndTanks { get; set; }
    public long? StationSlots { get; set; }
    public long? BeltCargo { get; set; }
    public long? PlayerPackage { get; set; }
    public List<string> UnavailableReasons { get; set; } = new();
}

/// <summary>Read-only capacity estimate from connected devices. Not measured throughput or a UI cache.</summary>
public sealed class FactoryRateEstimate
{
    public int ItemId { get; set; }
    public long CapturedAtGameTick { get; set; }
    public double? ProductionPerMinute { get; set; }
    public double? ConsumptionPerMinute { get; set; }
    public string? UnavailableReason { get; set; }
}

public sealed class FactoryProductionRow
{
    public int ItemId { get; set; }
    public long CapturedAtGameTick { get; set; }
    public List<FactoryProductionWindow> Windows { get; set; } = new();
    public int? PlayerPackageCount { get; set; }
    public CachedStatisticsExtras? NativeUiCache { get; set; }
}

public sealed class FactoryProductionWindow
{
    public int Minutes { get; set; }
    public long EndGameTick { get; set; }
    public bool WarmingUp { get; set; }
    public long Produced { get; set; }
    public long Consumed { get; set; }
    public double ProducedPerMinute { get; set; }
    public double ConsumedPerMinute { get; set; }
}

public sealed class CachedStatisticsExtras
{
    public string Freshness => "unverified";
    public float ReferenceProductionPerMinute { get; set; }
    public float ReferenceConsumptionPerMinute { get; set; }
    public long Storage { get; set; }
    public long Stations { get; set; }
    public long Belts { get; set; }
    public long Other { get; set; }
}

public sealed class BeltLineRow
{
    public int PathId { get; set; }
    public string? UnavailableReason { get; set; }
    public MaterialCargoPathSnapshot? Line { get; set; }
    public List<FactoryConnectionSnapshot>? FirstBeltExternalConnections { get; set; }
    public List<FactoryConnectionSnapshot>? LastBeltExternalConnections { get; set; }
}
