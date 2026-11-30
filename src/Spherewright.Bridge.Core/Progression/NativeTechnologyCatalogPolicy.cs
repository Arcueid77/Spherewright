using Spherewright.Contracts.Progression;

namespace Spherewright.Bridge.Core.Progression;

// The native prototype inventory and the per-save technology states are
// separate sources. A missing state must not disappear from a coverage ledger.
public static class NativeTechnologyCatalogPolicy
{
    public const int MaximumPrototypes = 4096;

    public static NativeTechnologyCatalogSnapshot Capture(int declaredCount,
        IReadOnlyList<NativeTechnologyCatalogEntry?>? rows, bool nativeIdentitiesVerified)
    {
        var result = new NativeTechnologyCatalogSnapshot { DeclaredPrototypeCount = declaredCount };
        if (declaredCount < 1 || declaredCount > MaximumPrototypes || rows is null || rows.Count != declaredCount)
        {
            result.CoverageIssues.Add("native_technology_catalog_unavailable_or_outside_bound");
            return result;
        }
        var ids = new HashSet<int>();
        foreach (var row in rows)
        {
            if (row is null || row.TechId <= 0 || !ids.Add(row.TechId))
            {
                if (!result.CoverageIssues.Contains("native_technology_prototype_missing_or_duplicate"))
                    result.CoverageIssues.Add("native_technology_prototype_missing_or_duplicate");
                continue;
            }
            result.Entries.Add(new NativeTechnologyCatalogEntry { TechId = row.TechId, Name = row.Name ?? string.Empty,
                HasSaveState = row.HasSaveState, IsLabTech = row.IsLabTech });
        }
        result.Entries.Sort((left, right) => left.TechId.CompareTo(right.TechId));
        if (!nativeIdentitiesVerified) result.CoverageIssues.Add("native_technology_prototype_identity_unverified");
        result.CoverageComplete = nativeIdentitiesVerified && result.CoverageIssues.Count == 0
            && result.Entries.Count == declaredCount;
        return result;
    }
}
