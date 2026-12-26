using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

/// <summary>Fail-closed first native upgrade slice; this is not a generic proto replacement.</summary>
public static class BuildingUpgradePolicy
{
    public static bool SupportsItem(int itemId) => IsAssembler(itemId) || itemId == 2309
        || itemId == 2011 || itemId == 2012;

    public static bool IsAssembler(int itemId) => itemId == 2303 || itemId == 2304 || itemId == 2305;

    public static bool SupportsPair(int source, int target) =>
        (IsAssembler(source) && IsAssembler(target)) || (source == 2309 && target == 2317)
        || (source == 2011 && target == 2012);

    private static bool IsUpgradeAssemblerItem(int itemId) => IsAssembler(itemId) || itemId is 2309 or 2317;

    public static bool HasChemicalPlantNativeTypeEvidence(int sourceItemId, int targetItemId,
        bool sourceIsAssembler, int sourceRecipeType, bool targetIsAssembler, int targetRecipeType,
        int chemicalRecipeType) => sourceItemId == 2309 && targetItemId == 2317
        && sourceIsAssembler && targetIsAssembler
        && sourceRecipeType == chemicalRecipeType && targetRecipeType == chemicalRecipeType;

    public static string? Validate(int sourceItemId, int targetItemId, bool nativeSameFamily,
        int sourceGrade, int targetGrade, bool unlocked, int availableCount, int emptyPackageSlots)
    {
        if (!SupportsPair(sourceItemId, targetItemId) || !nativeSameFamily
            || sourceItemId == targetItemId || sourceGrade < 1 || targetGrade <= sourceGrade)
            return BridgeErrorCodes.InvalidRequest;
        if (!unlocked) return BridgeErrorCodes.TechnologyLocked;
        if (availableCount < 1) return BridgeErrorCodes.InventoryInsufficient;
        // DoUpgradeObject may throw a refund into trash if no room exists. Reserve conservatively.
        if (emptyPackageSlots < 1) return BridgeErrorCodes.InventoryFull;
        return null;
    }

    public static bool BlocksConcurrentAction(string actionKind) => actionKind != NormalActionKinds.Handcraft;

    // Dynamic buffers/progress are deliberately not part of the plan binding: production may run
    // between prepare and commit. Live cargo is compared immediately around the synchronous call.
    public static string BindingHash(FactoryEntitySnapshot entity, bool forceAcceleration) =>
        CanonicalStateHash.Combine("upgrade-binding-v2", entity.EndpointStateHash, entity.RecipeId,
            entity.FilterItemId ?? 0, entity.PickTargetObjectId ?? 0, entity.InsertTargetObjectId ?? 0,
            forceAcceleration);

    // Cached inserter targets can survive a previously cleared factory connection. Checking only
    // the remaining connection list proves its entries, not that BOTH required ends still exist.
    public static bool HasCompleteInserterConnections(FactoryEntitySnapshot entity)
    {
        if (entity.ComponentKind != "inserter" || entity.ObjectId <= 0
            || entity.PickTargetObjectId is not > 0 || entity.InsertTargetObjectId is not > 0
            || entity.PickTargetObjectId == entity.ObjectId || entity.InsertTargetObjectId == entity.ObjectId
            || entity.Connections.Count != 2) return false;
        return entity.Connections.Count(c => c.Slot == 1 && !c.IsOutput
                && c.OtherObjectId == entity.PickTargetObjectId && c.OtherSlot >= 0 && c.OtherSlot < 16) == 1
            && entity.Connections.Count(c => c.Slot == 0 && c.IsOutput
                && c.OtherObjectId == entity.InsertTargetObjectId && c.OtherSlot >= 0 && c.OtherSlot < 16) == 1;
    }

    // Exact grade-1 -> grade-2 native timing formula; advanced stacking is intentionally excluded.
    public static bool TryGetBasicInserterTiming(int currentStt, int currentTime, int sourcePrefabStt,
        int targetPrefabStt, out int newStt, out int newTime)
    {
        newStt = newTime = 0;
        if (sourcePrefabStt <= 0 || targetPrefabStt <= 0 || currentStt <= 0 || currentTime < 0
            || currentTime > currentStt || currentStt % sourcePrefabStt != 0) return false;
        var span = currentStt / sourcePrefabStt;
        if (span < 1 || span > 3 || targetPrefabStt > int.MaxValue / span) return false;
        newStt = targetPrefabStt * span;
        var expectedTime = (double)currentTime / currentStt * newStt + 0.5;
        if (expectedTime > int.MaxValue) return false;
        newTime = (int)expectedTime;
        return true;
    }


    public static bool ProvesPreservation(FactoryEntitySnapshot before, FactoryEntitySnapshot after, int targetItemId) =>
        PreservationFailure(before, after, targetItemId) is null;

    public static UpgradeFailureReadback? PreservationFailure(FactoryEntitySnapshot before,
        FactoryEntitySnapshot after, int targetItemId) => CompareEntity(before, after, targetItemId, requireUpgrade: true);

    public static bool ProvesSameEntity(FactoryEntitySnapshot before, FactoryEntitySnapshot after) =>
        CompareEntity(before, after, before.ItemId, requireUpgrade: false) is null;

    private static UpgradeFailureReadback? CompareEntity(FactoryEntitySnapshot before,
        FactoryEntitySnapshot after, int targetItemId, bool requireUpgrade)
    {
        var check = new UpgradeCheck(UpgradeFailureStages.Preservation);
        check.Equal("sourceIsEntity", true, before.ObjectKind == FactoryObjectKinds.Entity);
        check.Equal("resultIsEntity", true, after.ObjectKind == FactoryObjectKinds.Entity);
        check.Equal("sourceHasId", true, before.ObjectId > 0);
        check.Equal("resultHasId", true, after.ObjectId > 0);
        check.Equal("sameSession", true, before.SessionId == after.SessionId);
        check.Equal("samePlanet", true, before.PlanetId == after.PlanetId);
        check.Equal("itemId", targetItemId, after.ItemId);
        if (requireUpgrade) check.Equal("supportedPair", true, SupportsPair(before.ItemId, targetItemId));
        else check.Equal("objectId", before.ObjectId, after.ObjectId);
        var kind = IsUpgradeAssemblerItem(before.ItemId) ? "assembler" : "inserter";
        check.Equal("sourceComponentKind", kind, before.ComponentKind);
        check.Equal("resultComponentKind", kind, after.ComponentKind);
        check.Equal("recipeId", before.RecipeId, after.RecipeId);
        check.Equal("powerNetworkId", before.PowerNetworkId, after.PowerNetworkId);
        check.Equal("filterItemId", before.FilterItemId, after.FilterItemId);
        check.Equal("pickTargetId", before.PickTargetObjectId, after.PickTargetObjectId);
        check.Equal("insertTargetId", before.InsertTargetObjectId, after.InsertTargetObjectId);
        check.Equal("inserterStage", before.InserterStage, after.InserterStage);
        check.Equal("inserterStackCount", before.InserterStackCount, after.InserterStackCount);
        check.Equal("samePosition", true, before.Position.X == after.Position.X
            && before.Position.Y == after.Position.Y && before.Position.Z == after.Position.Z);
        check.Equal("sameRotation", true, before.Rotation.X == after.Rotation.X
            && before.Rotation.Y == after.Rotation.Y && before.Rotation.Z == after.Rotation.Z
            && before.Rotation.W == after.Rotation.W);

        check.Equal("connections.length", before.Connections.Count, after.Connections.Count);
        var oldConnections = before.Connections.OrderBy(c => c.Slot).ToArray();
        var newConnections = after.Connections.OrderBy(c => c.Slot).ToArray();
        for (var i = 0; i < Math.Min(oldConnections.Length, newConnections.Length); i++)
        {
            var old = oldConnections[i];
            var current = newConnections[i];
            var field = $"connections[{i}]";
            check.Equal(field + ".slot", old.Slot, current.Slot);
            check.Equal(field + ".isOutput", old.IsOutput, current.IsOutput);
            check.Equal(field + ".otherObjectId",
                old.OtherObjectId == before.ObjectId ? after.ObjectId : old.OtherObjectId, current.OtherObjectId);
            check.Equal(field + ".otherSlot", old.OtherSlot, current.OtherSlot);
        }

        check.Equal("buffers.length", before.Buffers.Count, after.Buffers.Count);
        var oldBuffers = before.Buffers.OrderBy(b => b.Role, StringComparer.Ordinal).ThenBy(b => b.ItemId).ToArray();
        var newBuffers = after.Buffers.OrderBy(b => b.Role, StringComparer.Ordinal).ThenBy(b => b.ItemId).ToArray();
        for (var i = 0; i < Math.Min(oldBuffers.Length, newBuffers.Length); i++)
        {
            var old = oldBuffers[i];
            var current = newBuffers[i];
            var field = $"buffers[{i}]";
            check.Equal(field + ".role", old.Role, current.Role);
            check.Equal(field + ".itemId", old.ItemId, current.ItemId);
            check.Equal(field + ".count", old.Count, current.Count);
            check.Equal(field + ".inc", old.Inc, current.Inc);
        }
        return check.Failure;
    }

    public static bool ProvesInventory(IReadOnlyDictionary<int, int> before,
        IReadOnlyDictionary<int, int> after, int sourceItemId, int targetItemId) =>
        InventoryFailure(before, after, sourceItemId, targetItemId) is null;

    public static UpgradeFailureReadback? InventoryFailure(IReadOnlyDictionary<int, int> before,
        IReadOnlyDictionary<int, int> after, int sourceItemId, int targetItemId)
    {
        var check = new UpgradeCheck(UpgradeFailureStages.Inventory);
        check.Equal("distinctItemIds", true, sourceItemId != targetItemId);
        foreach (var id in new[] { sourceItemId, targetItemId }.Concat(before.Keys).Concat(after.Keys).Distinct())
        {
            var delta = (after.TryGetValue(id, out var countAfter) ? countAfter : 0L)
                - (before.TryGetValue(id, out var countBefore) ? countBefore : 0L);
            check.Equal($"inventoryDelta[{id}]", id == sourceItemId ? 1L : id == targetItemId ? -1L : 0L, delta);
        }

        return check.Failure;
    }
}
