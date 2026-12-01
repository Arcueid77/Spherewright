using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

// This identifies only an already completed sorter from the same approved
// full-site plan. The caller must independently verify its Native identity,
// pose and actual collider clearance before exempting the centre heuristic.
public static class BlueprintKnownSorterPolicy
{
    public static bool TryFind(BlueprintBuildState? build, int nextIndex, int existingEntityId,
        int existingItemId, out int completedIndex)
    {
        completedIndex = -1;
        if (build?.Site is null || !build.Site.NativeCheckPerformed || !build.Site.NativeCheckPassed
            || build.Site.Objects is null || build.Objects is null || build.Site.Objects.Count != build.Objects.Count
            || nextIndex < 0 || nextIndex >= build.Objects.Count || existingEntityId <= 0
            || !IsSorter(existingItemId) || build.Site.Objects[nextIndex] is not { } next
            || next.Index != nextIndex || !IsSorter(next.ItemId)) return false;
        for (var i = 0; i < build.Objects.Count; i++)
        {
            var progress = build.Objects[i];
            if (progress is null || progress.State != BlueprintObjectStates.Completed || progress.EntityId != existingEntityId) continue;
            var spec = build.Site.Objects[i];
            if (completedIndex >= 0 || i == nextIndex || progress.Index != i || spec is null || spec.Index != i
                || spec.ItemId != existingItemId || !IsSorter(spec.ItemId))
            { completedIndex = -1; return false; }
            completedIndex = i;
        }
        return completedIndex >= 0;
    }

    private static bool IsSorter(int itemId) => itemId is >= 2011 and <= 2013;
}
