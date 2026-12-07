using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public enum UpgradeReconciliationOutcome
{
    Unproved,
    Completed,
    NotApplied,
}

public static class UpgradeReconciliationPolicy
{
    public static UpgradeReconciliationOutcome Prove(FactoryEntitySnapshot before, FactoryEntitySnapshot after,
        FactoryEntitySnapshot current, int targetItemId, bool dispatched, bool? nativeAccepted, bool nativeErrorRetained,
        bool uniqueIdentity, bool reciprocalTopology, bool componentState, bool runtimeState, bool sameCurrentComponent,
        IReadOnlyDictionary<int, int> inventoryBefore, IReadOnlyDictionary<int, int> inventoryAfter,
        IReadOnlyDictionary<int, int> inventoryNow, bool packageUnchanged, bool packageStillMatches)
    {
        if (!uniqueIdentity || !reciprocalTopology || !componentState || !runtimeState || !sameCurrentComponent
            || !packageStillMatches || !SameCounts(inventoryAfter, inventoryNow)
            || !BuildingUpgradePolicy.ProvesSameEntity(after, current)) return UpgradeReconciliationOutcome.Unproved;

        if (dispatched && nativeAccepted == true && nativeErrorRetained
            && BuildingUpgradePolicy.ProvesPreservation(before, after, targetItemId)
            && BuildingUpgradePolicy.ProvesInventory(inventoryBefore, inventoryAfter, before.ItemId, targetItemId))
            return UpgradeReconciliationOutcome.Completed;

        if ((!dispatched && !nativeAccepted.HasValue || dispatched && nativeAccepted == false && nativeErrorRetained)
            && packageUnchanged && SameCounts(inventoryBefore, inventoryAfter)
            && BuildingUpgradePolicy.ProvesSameEntity(before, after))
            return UpgradeReconciliationOutcome.NotApplied;

        return UpgradeReconciliationOutcome.Unproved;
    }

    public static bool SameCounts(IReadOnlyDictionary<int, int> a, IReadOnlyDictionary<int, int> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var count) && pair.Value == count);
}
