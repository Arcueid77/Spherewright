using Spherewright.Contracts.Actions;

namespace Spherewright.Bridge.Core.Factory;

public static class DistributorCourierSupplyPolicy
{
    public const int CourierItemId = 5003;
    public const int EvidenceVersion = 1;
    public const string NativeOperation = "PlanetFactory.EntityAutoReplenishIfNeeded";

    public static bool CountMatchesNativeFill(int count, int packageCount, int packageInc, int idle, int working, int capacity)
        => count > 0 && packageInc == 0 && capacity is >= 1 and <= 64
           && idle >= 0 && idle <= capacity && working >= 0 && working <= capacity - idle
           && count == Math.Min(packageCount, capacity - idle - working);

    public static bool HasMatchingEcho(int entityId, int itemId, int count, string stackHash, PreparedNormalAction? prepared)
        => entityId > 0 && itemId == CourierItemId && !string.IsNullOrWhiteSpace(stackHash)
           && prepared is { Prepared: true, CommitAllowedNow: true, ActionKind: NormalActionKinds.Transfer }
           && prepared.DestinationObjectId == entityId && !string.IsNullOrWhiteSpace(prepared.PlanToken)
           && prepared.DistributorCourierSupply is { EvidenceVersion: EvidenceVersion } plan
           && plan.EntityId == entityId && plan.Count == count && plan.StackStateHash == stackHash
           && plan.NativeOperation == NativeOperation && plan.CourierCapacity is >= 1 and <= 64
           && plan.IdleCouriersBefore >= 0 && plan.WorkingCouriersBefore >= 0 && count > 0
           && (long)plan.IdleCouriersBefore + plan.WorkingCouriersBefore + count <= plan.CourierCapacity
           && prepared.ItemBudget is { Count: 1 } budget && budget[0].ItemId == itemId
           && budget[0].Count == count && budget[0].Direction == TransferDirections.PlayerToDistributorCouriers;
}
