using Spherewright.Contracts.Factory;

namespace Spherewright.Contracts.Actions;

public sealed class PrepareUpgradeRequest
{
    public int PlanetId { get; set; }
    public int ObjectId { get; set; }
    public int TargetItemId { get; set; }
    public int ExpectedRecipeId { get; set; }
    public int ExpectedFilterItemId { get; set; }
    public string ExpectedEndpointStateHash { get; set; } = string.Empty;
    public string ExpectedPlayerStateHash { get; set; } = string.Empty;
    public int StateHashVersion { get; set; } = 1;
}

// Immutable-in-practice terminal evidence copied from the immediate native-call boundary,
// not from a later poll after the upgraded machine has continued producing or carrying items.
public sealed class UpgradeReadback
{
    public long CapturedAtGameTick { get; set; }
    public int SourceObjectId { get; set; }
    public int ResultObjectId { get; set; }
    public int SourceItemId { get; set; }
    public int TargetItemId { get; set; }
    public int RecipeId { get; set; }
    public int FilterItemId { get; set; }
    public int VerifiedConnectionCount { get; set; }
    public string NativeTimingPolicy { get; set; } = string.Empty;
    public int ProgressBefore { get; set; }
    public int ProgressAfter { get; set; }
    public int ProgressRequiredBefore { get; set; }
    public int ProgressRequiredAfter { get; set; }
    public List<FactoryBufferSnapshot> BuffersBefore { get; set; } = new List<FactoryBufferSnapshot>();
    public List<FactoryBufferSnapshot> BuffersAfter { get; set; } = new List<FactoryBufferSnapshot>();
}

/// <summary>Optional diagnostic for an upgrade whose original outcome is still unknown.</summary>
public sealed class UpgradeFailureReadback
{
    public string Stage { get; set; } = string.Empty;
    public List<UpgradeFieldDifference> Differences { get; set; } = new List<UpgradeFieldDifference>();
}

public sealed class UpgradeFieldDifference
{
    public string Field { get; set; } = string.Empty;
    public string Expected { get; set; } = string.Empty;
    public string Actual { get; set; } = string.Empty;
}

public static class UpgradeFailureStages
{
    public const string BeforeReadback = "upgrade_before_readback";
    public const string SorterTiming = "upgrade_sorter_timing";
    public const string NativeRejected = "upgrade_native_rejected";
    public const string ResultIdentity = "upgrade_result_identity";
    public const string ResultReadback = "upgrade_result_readback";
    public const string Preservation = "upgrade_preservation";
    public const string Component = "upgrade_component";
    public const string Topology = "upgrade_topology";
    public const string Runtime = "upgrade_runtime";
    public const string Inventory = "upgrade_inventory";
    public const string Unexpected = "upgrade_unexpected";
}
