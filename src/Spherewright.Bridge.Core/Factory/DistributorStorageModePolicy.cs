using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public static class DistributorStorageModePolicy
{
    public const int EvidenceVersion = 1;

    private const int PlayerDeliveryBoth = 2;
    private const int StorageDeliverySupply = 1;
    private const int StorageDeliveryDemand = 2;

    public static int? TargetMode(string mode) => mode switch
    {
        BuildingConfigurationModes.DistributorStorageOff => 0,
        BuildingConfigurationModes.DistributorStorageSupply => StorageDeliverySupply,
        BuildingConfigurationModes.DistributorStorageDemand => StorageDeliveryDemand,
        _ => null,
    };

    public static bool CanSetStorageOnly(int playerMode, int storageMode, int filterItemId)
        => playerMode == 0 || playerMode is >= 1 and <= 3 && storageMode == 0 && filterItemId == 0;

    public static bool CanSetStorageOnly(NativeDispenserSnapshot state, NativeStackSnapshot stack, int target, int filterItemId)
    {
        if (CanSetStorageOnly(state.PlayerMode, state.StorageMode, state.FilterItemId)) return true;
        if (state.PlayerMode != PlayerDeliveryBoth || state.StorageMode != 0
            || target is not (StorageDeliverySupply or StorageDeliveryDemand)
            || filterItemId <= 0 || state.IdleCouriers != 0
            || state.WorkingCouriers != 0 || state.AutoReplenishCouriers || !stack.Complete || stack.State != "observed")
            return false;

        var host = stack.Layers.SingleOrDefault(layer => layer.ObjectId == stack.TopObjectId);
        if (host is not { ItemId: 2101 or 2102 }
            || host.Buffers.Any(buffer => buffer.CountUnit != "items" || buffer.UnitsPerItem != 1 || buffer.Count < 0))
            return false;

        if (host.Buffers.All(buffer => buffer.Count == 0 && buffer.Inc == 0))
            return true;

        return target == StorageDeliverySupply && state.FilterItemId == filterItemId
            && host.Buffers.Any(buffer => buffer.Count > 0)
            && host.Buffers.All(buffer => buffer.Count == 0 || buffer.ItemId == filterItemId);
    }

    public static bool HasExclusiveParameters(PrepareConfigureBuildingRequest request)
        => TargetMode(request.Mode) is { } target && request.RecipeId == 0 && request.TechId == 0
           && (target == 0 ? request.FilterItemId == 0 : request.FilterItemId > 0 && request.FilterItemId != 1099)
           && request.TerrainFoundationPosition is null && request.DysonStructure is null && request.DysonSwarmOrbit is null
           && request.EjectorOrbitId == -1 && string.IsNullOrEmpty(request.StorageOperation) && request.StorageBannedGridCount == -1
           && request.StationStorageIndex == -1 && request.StationBeltSlotIndex == -1 && request.StationBeltStorageIndex == -1
           && request.StationItemId == 0 && request.StationMaximumCount == 0 && request.StationMaximumChargePowerWatts == 0
           && request.StationVesselDeliveryMinimumPercent == -1 && request.StationDroneDeliveryMinimumPercent == -1
           && request.StationLocalLogic == LogisticsStorageLogics.None && request.StationRemoteLogic == LogisticsStorageLogics.None
           && string.IsNullOrEmpty(request.ExpectedStationConfigurationStateHash);

    public static bool ConfirmsPreparedEcho(PrepareConfigureBuildingRequest request, PreparedNormalAction? result)
        => HasExclusiveParameters(request) && TargetMode(request.Mode) is { } target && request.EntityId > 0
           && result is { Prepared: true, CommitAllowedNow: true, ActionKind: NormalActionKinds.ConfigureBuilding }
           && !string.IsNullOrWhiteSpace(result.PlanToken)
           && result.PlannedDistributorStorageMode is { EvidenceVersion: EvidenceVersion, ComponentId: > 0 } plan
           && plan.EntityId == request.EntityId && plan.StorageMode == target && plan.FilterItemId == request.FilterItemId
           && plan.PlayerModeBefore is >= 0 and <= 3 && plan.PlayerModeAfter == 0
           && !string.IsNullOrWhiteSpace(plan.StackStateHash) && plan.StackStateHash == request.ExpectedFactoryStateHash;
}
