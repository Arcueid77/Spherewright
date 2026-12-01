using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Celestial;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Sessions;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private GameCallResult<PreparedNormalAction> PrepareRayReceiverModeOnMainThread(
        string? sessionId, PrepareConfigureBuildingRequest request, SessionState session)
    {
        var inspected = _reader.InspectFactoryEntityOnMainThread(sessionId,
            new InspectFactoryEntityRequest { PlanetId = request.PlanetId, ObjectId = request.EntityId });
        if (!inspected.Success || inspected.Value is null)
            return GameCallResult<PreparedNormalAction>.Failed(inspected.Error!);
        var reason = RayReceiverModePolicy.Validate(request, inspected.Value, out var mode);
        if (reason is not null || mode is null) return InvalidPlan(reason ?? "ray_receiver_mode_unavailable");
        if (!FactoryEntityWithinNativeBuildReach(request.EntityId)) return StalePlan("ray_receiver_outside_native_build_reach");
        var expected = CanonicalStateHash.Combine("ray-receiver-mode-plan-v1", sessionId, request.PlanetId,
            request.EntityId, request.Mode, mode.ModeStateHash, mode.GeneratorComponentId, mode.PhotonProductItemId);
        var payload = NormalActionPlanPayload.Configure(sessionId!, request.PlanetId, expected, mode.ModeStateHash,
            request.EntityId, 0, request.Mode, 0, 0, string.Empty, -1, -1, -1, 0, 0, 0, "none", "none", 0);
        var prepared = AddPreparedPlan(payload, session, 1,
            "Uses the native ray receiver UI mode path once with an empty product buffer and unlocked photon item; verifies same-tick identity and stock preservation. This is not photon or power production evidence.");
        if (prepared.Success && prepared.Value is not null) prepared.Value.PlannedRayReceiverMode = mode;
        return prepared;
    }

    private BridgeError? RevalidateRayReceiverModeOnMainThread(NormalActionPlanPayload plan)
    {
        var inspected = _reader.InspectFactoryEntityOnMainThread(plan.SessionId,
            new InspectFactoryEntityRequest { PlanetId = plan.PlanetId, ObjectId = plan.EntityId });
        if (!inspected.Success || inspected.Value is null) return inspected.Error ?? Stale("ray_receiver_unavailable");
        var request = new PrepareConfigureBuildingRequest { PlanetId = plan.PlanetId, EntityId = plan.EntityId,
            Mode = plan.ConfigureMode, ExpectedFactoryStateHash = plan.FactoryStateHash };
        var reason = RayReceiverModePolicy.Validate(request, inspected.Value, out var mode);
        return reason is null && mode is not null && FactoryEntityWithinNativeBuildReach(plan.EntityId)
            ? null : Stale(reason ?? "ray_receiver_identity_or_reach_changed");
    }

    private static bool FactoryEntityWithinNativeBuildReach(int entityId)
    {
        var factory = GameMain.localPlanet?.factory;
        var player = GameMain.mainPlayer;
        if (factory is null || player?.mecha is null || entityId <= 0
            || entityId >= factory.entityCursor || entityId >= factory.entityPool.Length) return false;
        var distance = (factory.entityPool[entityId].pos - player.position).magnitude;
        return !float.IsNaN(distance) && !float.IsInfinity(distance)
            && !float.IsNaN(player.mecha.buildArea) && !float.IsInfinity(player.mecha.buildArea)
            && player.mecha.buildArea > 0 && distance <= player.mecha.buildArea;
    }

    private void ExecuteRayReceiverModeOnMainThread(ActionRecord action)
    {
        var plan = action.Plan;
        if (RevalidateRayReceiverModeOnMainThread(plan) is { } error) throw new InvalidOperationException(error.Message);
        var factory = GameMain.localPlanet!.factory;
        var entity = factory.entityPool[plan.EntityId];
        ref var native = ref factory.powerSystem.genPool[entity.powerGenId];
        var before = new { native.id, native.entityId, native.gamma, native.networkId, native.productId,
            native.productCount, native.productHeat, native.catalystId, native.catalystCount, native.catalystInc,
            native.curCatalystId, native.catalystPoint, native.boost, native.capacityCurrentTick, native.generateCurrentTick };
        var photon = LDB.items.Select(entity.protoId)!.prefabDesc.powerProductId;
        // UIPowerGeneratorWindow.OnGammaMode1/2Click changes these Native fields.
        // With an exactly empty output, mode 1 cannot return or throw away cargo.
        native.productId = plan.ConfigureMode == BuildingConfigurationModes.RayReceiverPhoton ? photon : 0;
        if (plan.ConfigureMode == BuildingConfigurationModes.RayReceiverElectricity) native.productCount = 0f;
        var preserved = native.id == before.id && native.entityId == before.entityId && native.gamma == before.gamma
            && native.networkId == before.networkId && native.productCount == before.productCount
            && native.productHeat == before.productHeat && native.catalystId == before.catalystId
            && native.catalystCount == before.catalystCount && native.catalystInc == before.catalystInc
            && native.curCatalystId == before.curCatalystId && native.catalystPoint == before.catalystPoint
            && native.boost == before.boost && native.capacityCurrentTick == before.capacityCurrentTick
            && native.generateCurrentTick == before.generateCurrentTick;
        if (!preserved || native.productId != (plan.ConfigureMode == BuildingConfigurationModes.RayReceiverPhoton ? photon : 0))
            throw new InvalidOperationException("Native ray receiver mode readback did not preserve its bound state.");
        action.TargetObjectId = plan.EntityId;
        action.TargetItemId = photon;
        action.RayReceiverModeReadback = new RayReceiverModeReadback { CapturedAtGameTick = GameMain.gameTick,
            EntityId = plan.EntityId, GeneratorComponentId = native.id, BeforeProductItemId = before.productId,
            AfterProductItemId = native.productId, PhotonProductItemId = photon,
            ProductCountBefore = before.productCount, ProductCountAfter = native.productCount, NativeStatePreserved = true };
        Complete(action, "Native ray receiver mode changed once with empty product stock and preserved catalyst, heat, power-tick and identity. Observe actual output separately.");
    }

    private sealed partial class ActionRecord
    {
        public RayReceiverModeReadback? RayReceiverModeReadback { get; set; }
    }
}
