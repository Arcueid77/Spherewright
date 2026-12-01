using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public static class PowerExchangerModePolicy
{
    public static int? TargetState(string mode) => mode switch
    {
        BuildingConfigurationModes.PowerExchangerCharge => 1,
        BuildingConfigurationModes.PowerExchangerIdle => 0,
        BuildingConfigurationModes.PowerExchangerDischarge => -1,
        _ => null,
    };

    public static string ModeHash(PowerExchangerStateSnapshot state) => CanonicalStateHash.Combine(
        "power-exchanger-mode-v1", state.PlanetId, state.EntityId, state.ComponentId, state.NetworkId, state.TargetState);

    public static string? Validate(PrepareConfigureBuildingRequest request, FactoryEntitySnapshot entity,
        out PowerExchangerModePlan? plan)
    {
        plan = null;
        if (TargetState(request.Mode) is not { } target || request.RecipeId != 0 || request.TechId != 0
            || request.FilterItemId != 0 || request.TerrainFoundationPosition is not null || request.DysonStructure is not null
            || request.DysonSwarmOrbit is not null || !string.IsNullOrEmpty(request.StorageOperation)
            || request.StorageBannedGridCount != -1 || request.EjectorOrbitId != -1 || request.StationStorageIndex != -1
            || request.StationBeltSlotIndex != -1 || request.StationBeltStorageIndex != -1 || request.StationItemId != 0
            || request.StationMaximumCount != 0 || request.StationMaximumChargePowerWatts != 0
            || request.StationVesselDeliveryMinimumPercent != -1 || request.StationDroneDeliveryMinimumPercent != -1
            || request.StationLocalLogic != LogisticsStorageLogics.None || request.StationRemoteLogic != LogisticsStorageLogics.None
            || !string.IsNullOrEmpty(request.ExpectedStationConfigurationStateHash))
            return "power_exchanger_mode_requires_exclusive_configuration_parameters";

        var state = entity.PowerExchanger;
        if (entity.ObjectKind != FactoryObjectKinds.Entity || entity.ItemId != 2209 || entity.ObjectId != request.EntityId
            || entity.PlanetId != request.PlanetId || state is null || state.ComponentId <= 0 || state.NetworkId < 0
            || state.EntityId != entity.ObjectId || state.PlanetId != entity.PlanetId || state.TargetState is < -1 or > 1
            || state.ModeStateHash != ModeHash(state) || request.ExpectedFactoryStateHash != state.ModeStateHash)
            return "power_exchanger_identity_or_mode_changed";
        if (state.TargetState == target) return "power_exchanger_mode_unchanged";

        plan = new PowerExchangerModePlan { EntityId = state.EntityId, ComponentId = state.ComponentId,
            TargetState = target, ModeStateHash = state.ModeStateHash };
        return null;
    }

    public static bool ConfirmsPreparedEcho(PrepareConfigureBuildingRequest request, PreparedNormalAction? result) =>
        TargetState(request.Mode) is { } target && result is
            { Prepared: true, CommitAllowedNow: true, PlannedPowerExchangerMode: { } plan }
        && !string.IsNullOrEmpty(result.PlanToken) && result.ActionKind == NormalActionKinds.ConfigureBuilding
        && plan.EntityId == request.EntityId && plan.ComponentId > 0 && plan.TargetState == target
        && !string.IsNullOrEmpty(plan.ModeStateHash) && plan.ModeStateHash == request.ExpectedFactoryStateHash;
}
