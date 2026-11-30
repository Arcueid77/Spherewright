using Spherewright.Bridge.Core.Celestial;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Celestial;
using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

// This selects the ordinary Native UI mode only. It never creates photons,
// supplies lenses, changes power or clears a partial output buffer.
public static class RayReceiverModePolicy
{
    public static bool IsMode(string mode) => mode is BuildingConfigurationModes.RayReceiverPhoton
        or BuildingConfigurationModes.RayReceiverElectricity;

    public static string ModeHash(RayReceiverStateSnapshot state) => CanonicalStateHash.Combine(
        "ray-receiver-mode-v1", state.PlanetId, state.StarId, state.EntityId, state.ItemId,
        state.GeneratorComponentId, state.ProductItemId, state.PhotonProductItemId, state.PhotonProductUnlocked);

    public static string? Validate(PrepareConfigureBuildingRequest request, FactoryEntitySnapshot entity,
        out RayReceiverModePlanSnapshot? plan)
    {
        plan = null;
        if (!IsMode(request.Mode) || request.RecipeId != 0 || request.TechId != 0 || request.FilterItemId != 0
            || request.DysonStructure is not null || request.DysonSwarmOrbit is not null
            || !string.IsNullOrEmpty(request.StorageOperation) || request.StorageBannedGridCount != -1
            || request.EjectorOrbitId != -1 || request.StationStorageIndex != -1
            || request.StationBeltSlotIndex != -1 || request.StationBeltStorageIndex != -1
            || request.StationItemId != 0 || request.StationMaximumCount != 0
            || request.StationMaximumChargePowerWatts != 0 || request.StationVesselDeliveryMinimumPercent != -1
            || request.StationLocalLogic != LogisticsStorageLogics.None || request.StationRemoteLogic != LogisticsStorageLogics.None
            || !string.IsNullOrEmpty(request.ExpectedStationConfigurationStateHash))
            return "ray_receiver_mode_requires_exclusive_configuration_parameters";
        var state = entity.RayReceiver;
        if (entity.ObjectKind != FactoryObjectKinds.Entity || entity.ComponentKind != "power-generator"
            || entity.ItemId != 2208 || entity.ObjectId != request.EntityId || entity.PlanetId != request.PlanetId
            || state is null || !DysonObservationPolicy.ValidReceiver(state)
            || state.EntityId != entity.ObjectId || state.PlanetId != entity.PlanetId || state.ItemId != entity.ItemId
            || state.PhotonProductItemId <= 0 || (state.ProductItemId != 0 && state.ProductItemId != state.PhotonProductItemId)
            || string.IsNullOrEmpty(state.ModeStateHash) || state.ModeStateHash != ModeHash(state)
            || request.ExpectedFactoryStateHash != state.ModeStateHash)
            return "ray_receiver_identity_or_mode_changed";
        // UI mode 1 clears productCount and may throw returned items on the
        // ground. Even a fractional count is protected; never take that path.
        if (float.IsNaN(state.ProductCount) || float.IsInfinity(state.ProductCount) || state.ProductCount != 0)
            return "ray_receiver_output_buffer_not_empty";
        var desired = request.Mode == BuildingConfigurationModes.RayReceiverPhoton ? "photon" : "electricity";
        if (desired == state.Mode) return "ray_receiver_mode_unchanged";
        if (desired == "photon" && !state.PhotonProductUnlocked) return "ray_receiver_photon_product_locked";
        plan = new RayReceiverModePlanSnapshot { EntityId = state.EntityId, GeneratorComponentId = state.GeneratorComponentId,
            Mode = desired, PhotonProductItemId = state.PhotonProductItemId, ModeStateHash = state.ModeStateHash };
        return null;
    }

    public static bool ConfirmsPreparedEcho(PrepareConfigureBuildingRequest request, PreparedNormalAction? result) =>
        IsMode(request.Mode) && result is { Prepared: true, CommitAllowedNow: true, PlannedRayReceiverMode: { } plan }
        && !string.IsNullOrEmpty(result.PlanToken) && result.ActionKind == NormalActionKinds.ConfigureBuilding
        && plan.EntityId == request.EntityId && plan.GeneratorComponentId > 0 && plan.PhotonProductItemId > 0
        && plan.ModeStateHash == request.ExpectedFactoryStateHash
        && plan.Mode == (request.Mode == BuildingConfigurationModes.RayReceiverPhoton ? "photon" : "electricity");
}
