namespace Spherewright.Contracts.Progression;

public sealed class ProgressionStateSnapshot
{
    public string SessionId { get; set; } = string.Empty;

    public int PlanetId { get; set; }

    public long CapturedAtGameTick { get; set; }

    public string StateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;

    public string SelectionStateHash { get; set; } = string.Empty;

    public int SelectionStateHashVersion { get; set; } = 1;

    public int CurrentTechId { get; set; }

    public string? CurrentTechName { get; set; }

    public List<int> TechQueue { get; set; } = new List<int>();

    public List<TechStateSnapshot> Technologies { get; set; } = new List<TechStateSnapshot>();

    // A missing value is an older/unavailable reader, not an empty catalog.
    // This is prototype coverage, not proof every save state or use is complete.
    public NativeTechnologyCatalogSnapshot? NativeTechnologyCatalog { get; set; }
}

public sealed class NativeTechnologyCatalogSnapshot
{
    public bool CoverageComplete { get; set; }
    public int DeclaredPrototypeCount { get; set; }
    public List<NativeTechnologyCatalogEntry> Entries { get; set; } = new List<NativeTechnologyCatalogEntry>();
    public List<string> CoverageIssues { get; set; } = new List<string>();
}

public sealed class NativeTechnologyCatalogEntry
{
    public int TechId { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool HasSaveState { get; set; }
    public bool IsLabTech { get; set; }
}

public sealed class TechStateSnapshot
{
    public int TechId { get; set; }

    public string Name { get; set; } = string.Empty;

    public bool Unlocked { get; set; }

    public int CurrentLevel { get; set; }

    public int MaximumLevel { get; set; }

    public long HashUploaded { get; set; }

    public long HashRequired { get; set; }

    public long UnlockTick { get; set; }

    public bool IsLabTech { get; set; }

    public bool IsQueued { get; set; }

    public List<int> PrerequisiteTechIds { get; set; } = new List<int>();

    public List<int> UnlockRecipeIds { get; set; } = new List<int>();

    public List<TechMatrixRequirement> MatrixRequirements { get; set; } = new List<TechMatrixRequirement>();

    public List<TechItemRequirement> ItemRequirements { get; set; } = new List<TechItemRequirement>();

    // Native completion metadata, not a receipt. Null/missing is unknown; [] is observed no rewards.
    public List<TechCompletionItemReward>? CompletionItemRewards { get; set; }
}

public sealed class TechCompletionItemReward
{
    public int ItemId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Count { get; set; }
}

public sealed class TechMatrixRequirement
{
    public int ItemId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int PointsPerHash { get; set; }

    public long RequiredItemCount { get; set; }
}

public sealed class TechItemRequirement
{
    public int ItemId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int PointsPerHash { get; set; }

    public long RequiredItemCount { get; set; }

    public bool IsMatrix { get; set; }
}
