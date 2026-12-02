using Spherewright.Contracts.Actions;

namespace Spherewright.Bridge.Core.Factory;

public static class DistributorStorageModePolicy
{
    public const int EvidenceVersion = 1;

    public static int? TargetMode(string mode) => mode switch
    {
        BuildingConfigurationModes.DistributorStorageOff => 0,
        BuildingConfigurationModes.DistributorStorageSupply => 1,
        BuildingConfigurationModes.DistributorStorageDemand => 2,
        _ => null,
    };

    public static bool CanSetStorageOnly(int playerMode, int storageMode, int filterItemId)
        => playerMode == 0 || playerMode is >= 1 and <= 3 && storageMode == 0 && filterItemId == 0;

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
