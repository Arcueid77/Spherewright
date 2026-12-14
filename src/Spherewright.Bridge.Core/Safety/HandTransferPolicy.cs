using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Safety;

public static class HandTransferPolicy
{
    public static bool Supports(string direction) => direction is TransferDirections.GroundToPlayer or TransferDirections.PlayerToGround
        or TransferDirections.PlayerToTank or TransferDirections.TankToPlayer;

    public static bool Matches(PreparedNormalAction? p, string direction, int selector, int item, int count, string sourceHash)
        => p is { Prepared: true, ActionKind: NormalActionKinds.Transfer, HandTransfer: { } hand }
        && !string.IsNullOrEmpty(p.PlanToken) && !string.IsNullOrEmpty(p.ExpectedStateHash)
        && Supports(direction) && hand.Direction == direction && hand.Selector == selector
        && (direction == TransferDirections.PlayerToGround
            ? selector == 0 && item != 1099 && count <= 100 && hand.PackageGrid is >= 0
                && hand.TargetCountBefore == 0 && hand.TargetIncBefore == 0
            : selector > 0)
        && item > 0 && hand.ItemId == item && count > 0 && count == hand.Count
        && hand.Inc >= 0 && hand.Inc <= count * 10L && !string.IsNullOrEmpty(sourceHash) && hand.SourceHash == sourceHash
        && (direction != TransferDirections.GroundToPlayer || hand.TargetCountBefore == count && hand.TargetIncBefore == hand.Inc)
        && (direction != TransferDirections.PlayerToTank || hand.PackageGrid is >= 0);

    public static bool SamePile(int expectedItem, int actualItem,
        int expectedCount, int actualCount, int expectedInc, int actualInc,
        long observedTick, int observedLife, long currentTick, int currentLife,
        bool sameContainerAndPose, bool eligible) =>
        sameContainerAndPose && eligible
        && expectedItem > 0 && expectedItem != 1099 && expectedItem == actualItem
        && expectedCount > 0 && expectedCount == actualCount && expectedInc == actualInc
        && expectedInc >= 0 && expectedInc <= 10L * expectedCount && currentTick >= observedTick
        && (observedLife > 0 ? currentLife > 0 && currentTick - observedTick == observedLife - currentLife
            : currentLife == observedLife);

    // Native withdrawal takes two units, or one when emptying the last unit.
    // Project the native per-step rounding solely to validate the observed debit.
    public static int? WithdrawalInc(int stock, int points, int count)
    {
        if (count is < 1 or > 100 || count > stock || points < 0 || points > stock * 10L
            || (count % 2 != 0 && stock != count)) return null;
        var result = 0;
        while (count > 0)
        {
            var take = Math.Min(2, count);
            var inc = (int)((double)points / stock * take + .5);
            result += inc;
            stock -= take;
            count -= take;
            points -= inc;
        }
        return result;
    }

    public static bool CanDeposit(int fluidId, int stock, int capacity, int item, int count) =>
        item > 0 && stock >= 0 && count is >= 1 and <= 100 && (long)stock + count <= capacity
        && (fluidId == item || stock == 0 && fluidId == 0);

    public static bool PackageConserved(HandTransferPlan p,
        IReadOnlyDictionary<int, (int Count, int Inc)> before, IReadOnlyDictionary<int, (int Count, int Inc)> after)
    {
        if (!Supports(p.Direction) || p.Count <= 0 || p.ItemId <= 0 || p.Inc < 0 || p.Inc > 10L * p.Count) return false;
        var sign = p.Direction is TransferDirections.PlayerToTank or TransferDirections.PlayerToGround ? -1 : 1;
        foreach (var item in before.Keys.Union(after.Keys).Union(new[] { p.ItemId }))
        {
            before.TryGetValue(item, out var x);
            after.TryGetValue(item, out var y);
            if ((long)y.Count - x.Count != (item == p.ItemId ? sign * p.Count : 0)
                || (long)y.Inc - x.Inc != (item == p.ItemId ? sign * p.Inc : 0)) return false;
        }
        return true;
    }

    public static bool TankConserved(HandTransferPlan p, NativeStackSnapshot before, NativeStackSnapshot after)
    {
        if (p.Direction is not (TransferDirections.PlayerToTank or TransferDirections.TankToPlayer)
            || !TankValvePolicy.Observed(before, p.Selector) || !TankValvePolicy.Observed(after, p.Selector)
            || before.CapturedAtGameTick != after.CapturedAtGameTick || before.Layers.Count != after.Layers.Count
            || before.StateHash != after.StateHash || p.Count is < 1 or > 100 || p.Inc < 0 || p.Inc > 10 * p.Count) return false;
        var sign = p.Direction == TransferDirections.PlayerToTank ? 1 : -1;
        for (var i = 0; i < before.Layers.Count; i++)
        {
            var a = before.Layers[i];
            var b = after.Layers[i];
            var x = a.DeviceState!;
            var y = b.DeviceState!;
            if (a.ObjectId != b.ObjectId || a.EndpointStateHash != b.EndpointStateHash
                || x.TankId != y.TankId || x.InputEnabled != y.InputEnabled || x.OutputEnabled != y.OutputEnabled
                || x.FluidCapacity != y.FluidCapacity) return false;
            if (a.ObjectId != p.Selector)
            {
                if (a.TankFluidCount != b.TankFluidCount || x.FluidId != y.FluidId || x.FluidInc != y.FluidInc) return false;
            }
            else if (a.TankFluidCount != p.TargetCountBefore || x.FluidInc != p.TargetIncBefore
                || (a.TankFluidCount > 0 && x.FluidId != p.ItemId)
                || b.TankFluidCount - a.TankFluidCount != sign * p.Count || y.FluidInc - x.FluidInc != sign * p.Inc
                || y.FluidId != (b.TankFluidCount == 0 ? 0 : p.ItemId)) return false;
        }
        return true;
    }
}
