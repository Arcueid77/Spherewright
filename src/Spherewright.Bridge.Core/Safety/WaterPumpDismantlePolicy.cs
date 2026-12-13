using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Safety;

public static class WaterPumpDismantlePolicy
{
    public const int PumpItemId = 2306;

    // No belt/sorter detach or implicit cascade. Native mineral recovery returns
    // the complete live output with zero proliferator points.
    public static bool CanRecover(FactoryEntitySnapshot target, int productId, int productCount)
    {
        if (target.ObjectKind != FactoryObjectKinds.Entity || target.ObjectId <= 0
            || target.ItemId != PumpItemId || target.ComponentKind != "miner"
            || target.Connections.Count != 0 || target.InsertTargetObjectId is not null
            || target.ResourceNodeIds.Count != 0 || productCount is < 0 or > 1000 || productId < 0)
            return false;
        if (productId == 0) return productCount == 0 && target.Buffers.Count == 0;
        return target.Buffers.Count == 1 && target.Buffers[0].Role == "mined-output"
            && target.Buffers[0].ItemId == productId && target.Buffers[0].Count == productCount
            && target.Buffers[0].Inc == 0;
    }
}
