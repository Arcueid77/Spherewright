using Spherewright.Contracts.Progression;

namespace Spherewright.Bridge.Core.Progression;

// Coverage attests the Native prototype identity inventory only. It does not
// classify black-fog content or prove item use, recipe operation or research.
public static class NativePrototypeCoveragePolicy
{
    public const int MaximumPrototypes = 4096;

    public static NativePrototypeCoverage Capture(int declaredCount, IReadOnlyList<int?>? nativeIds,
        IReadOnlyList<int>? capturedIds, bool nativeIdentitiesVerified)
    {
        var result = new NativePrototypeCoverage
        {
            DeclaredPrototypeCount = declaredCount,
            CapturedEntryCount = capturedIds?.Count ?? 0,
        };
        if (declaredCount < 1 || declaredCount > MaximumPrototypes || nativeIds is null || capturedIds is null
            || nativeIds.Count != declaredCount || capturedIds.Count != declaredCount)
            result.CoverageIssues.Add("native_prototype_count_unavailable_or_mismatch");
        if (nativeIds is not null && capturedIds is not null)
        {
            var native = new HashSet<int>();
            var captured = new HashSet<int>();
            if (nativeIds.Any(id => !id.HasValue || id.Value <= 0 || !native.Add(id.Value))
                || capturedIds.Any(id => id <= 0 || !captured.Add(id)) || !native.SetEquals(captured))
                result.CoverageIssues.Add("native_prototype_identity_missing_duplicate_or_mismatch");
        }
        if (!nativeIdentitiesVerified) result.CoverageIssues.Add("native_prototype_lookup_identity_unverified");
        result.CoverageComplete = result.CoverageIssues.Count == 0;
        return result;
    }
}
