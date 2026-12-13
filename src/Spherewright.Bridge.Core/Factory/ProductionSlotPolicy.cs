using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public static class ProductionSlotPolicy
{
    public static bool IsDirection(string direction) =>
        direction is TransferDirections.ProductToPlayer or TransferDirections.PlayerToLabInput;

    public static bool MatchesMachine(FactoryEntitySnapshot current, string? expected) =>
        !string.IsNullOrEmpty(expected)
        && (expected == current.StateHash || expected == current.ProductionSlotStateHash);

    public static bool Valid(ProductionSlotPlan p)
    {
        if (!IsDirection(p.Direction) || p.EvidenceVersion != 1 || p.EntityId <= 0 || p.ItemId <= 0
            || p.Count is < 1 or > 100 || p.Inc < 0 || p.Inc > 10 * p.Count
            || p.SlotCountBefore < 0 || p.SlotIncBefore < 0 || p.SlotIncBefore > 10L * p.SlotCountBefore)
            return false;
        if (p.Direction == TransferDirections.ProductToPlayer)
            return p.UnitsPerItem == 1 && p.RecipeId > 0 && p.TechId == 0 && p.SlotCountBefore >= p.Count
                && p.Inc == 0 && p.SlotIncBefore == 0;
        return (p.TechId > 0
                ? p.UnitsPerItem == 3600 && p.RecipeId == 0 && p.ItemId is >= 6001 and <= 6006
                : p.TechId == 0 && p.UnitsPerItem == 1 && p.RecipeId > 0)
            && (long)p.SlotCountBefore + p.Count * p.UnitsPerItem <= 100 * p.UnitsPerItem;
    }

    public static bool Matches(PreparedNormalAction? prepared, string direction, int entityId, int itemId, int count) =>
        prepared is { Prepared: true, ActionKind: NormalActionKinds.Transfer, ProductionSlot: { } slot }
        && Valid(slot) && slot.Direction == direction && slot.EntityId == entityId && slot.ItemId == itemId && slot.Count == count
        && (direction == TransferDirections.ProductToPlayer ? prepared.SourceObjectId : prepared.DestinationObjectId) == entityId
        && prepared.ItemBudget.Count == 1 && prepared.ItemBudget[0].ItemId == itemId
        && prepared.ItemBudget[0].Count == count && prepared.ItemBudget[0].Direction == direction;

    public static string Role(string direction, int techId) => direction == TransferDirections.ProductToPlayer
        ? "output" : techId > 0 ? "research-matrix" : "input";

    public static bool Conserved(ProductionSlotPlan p, FactoryEntitySnapshot before, FactoryEntitySnapshot after,
        IReadOnlyDictionary<int, (int Count, int Inc)> oldPackage,
        IReadOnlyDictionary<int, (int Count, int Inc)> newPackage)
    {
        if (!Valid(p) || before.ObjectId != p.EntityId || after.ObjectId != p.EntityId
            || before.SessionId != after.SessionId || before.PlanetId != after.PlanetId
            || before.CapturedAtGameTick != after.CapturedAtGameTick
            || string.IsNullOrEmpty(before.EndpointStateHash) || before.EndpointStateHash != after.EndpointStateHash
            || before.RecipeId != p.RecipeId || after.RecipeId != p.RecipeId
            || before.Progress != after.Progress || before.ProgressRequired != after.ProgressRequired
            || before.IsWorking != after.IsWorking || before.Buffers.Count != after.Buffers.Count) return false;
        var sign = p.Direction == TransferDirections.ProductToPlayer ? -1 : 1;
        var matched = 0;
        for (var i = 0; i < before.Buffers.Count; i++)
        {
            var a = before.Buffers[i];
            var b = after.Buffers[i];
            var selected = a.Role == Role(p.Direction, p.TechId) && a.ItemId == p.ItemId;
            if (selected && (++matched != 1 || a.UnitsPerItem != p.UnitsPerItem
                || a.Count != p.SlotCountBefore || a.Inc != p.SlotIncBefore)) return false;
            var scale = selected ? sign * p.UnitsPerItem : 0;
            if (a.ItemId != b.ItemId || a.Role != b.Role || a.UnitsPerItem != b.UnitsPerItem
                || b.Count < 0 || b.Inc < 0 || (long)b.Count - a.Count != scale * p.Count
                || (long)b.Inc - a.Inc != scale * p.Inc) return false;
        }
        if (matched != 1) return false;
        foreach (var id in oldPackage.Keys.Concat(newPackage.Keys).Append(p.ItemId).Distinct())
        {
            oldPackage.TryGetValue(id, out var a);
            newPackage.TryGetValue(id, out var b);
            var scale = id == p.ItemId ? -sign : 0;
            if (a.Count < 0 || b.Count < 0 || a.Inc < 0 || b.Inc < 0 || a.Inc > 10L * a.Count || b.Inc > 10L * b.Count
                || (long)b.Count - a.Count != scale * p.Count || (long)b.Inc - a.Inc != scale * p.Inc)
                return false;
        }
        return true;
    }
}
