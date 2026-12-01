using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Sessions;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private GameCallResult<PreparedNormalAction> PreparePowerExchangerMode(
        string? sessionId, PrepareConfigureBuildingRequest request, SessionState session)
    {
        var inspected = _reader.InspectFactoryEntityOnMainThread(sessionId,
            new InspectFactoryEntityRequest { PlanetId = request.PlanetId, ObjectId = request.EntityId });
        if (!inspected.Success || inspected.Value is null)
            return GameCallResult<PreparedNormalAction>.Failed(inspected.Error!);
        var reason = PowerExchangerModePolicy.Validate(request, inspected.Value, out var mode);
        if (reason is not null || mode is null) return InvalidPlan(reason ?? "power_exchanger_mode_unavailable");
        if (!FactoryEntityWithinNativeBuildReach(request.EntityId)) return StalePlan("power_exchanger_outside_native_build_reach");
        var expected = CanonicalStateHash.Combine("power-exchanger-mode-plan-v1", sessionId, mode.ModeStateHash, mode.TargetState);
        var payload = NormalActionPlanPayload.Configure(sessionId!, request.PlanetId, expected, mode.ModeStateHash,
            request.EntityId, 0, request.Mode, 0, 0, string.Empty, -1, -1, -1, 0, 0, 0, "none", "none", 0);
        var prepared = AddPreparedPlan(payload, session, 1,
            "Sets the ordinary Native power exchanger target mode once and verifies its unchanged stock and stored energy at the same tick.");
        if (prepared.Success && prepared.Value is not null) prepared.Value.PlannedPowerExchangerMode = mode;
        return prepared;
    }

    private BridgeError? RevalidatePowerExchangerMode(NormalActionPlanPayload plan)
    {
        var inspected = _reader.InspectFactoryEntityOnMainThread(plan.SessionId,
            new InspectFactoryEntityRequest { PlanetId = plan.PlanetId, ObjectId = plan.EntityId });
        if (!inspected.Success || inspected.Value is null) return inspected.Error ?? Stale("power_exchanger_unavailable");
        var request = new PrepareConfigureBuildingRequest { PlanetId = plan.PlanetId, EntityId = plan.EntityId,
            Mode = plan.ConfigureMode, ExpectedFactoryStateHash = plan.FactoryStateHash };
        var reason = PowerExchangerModePolicy.Validate(request, inspected.Value, out var mode);
        return reason is null && mode is not null && FactoryEntityWithinNativeBuildReach(plan.EntityId)
            ? null : Stale(reason ?? "power_exchanger_identity_or_reach_changed");
    }

    private void ExecutePowerExchangerMode(ActionRecord action)
    {
        var plan = action.Plan;
        if (RevalidatePowerExchangerMode(plan) is { } error) throw new InvalidOperationException(error.Message);
        var factory = GameMain.localPlanet!.factory;
        var id = GameStateReader.GetPowerExchangerComponentId(factory, plan.EntityId);
        if (id == 0 || PowerExchangerModePolicy.TargetState(plan.ConfigureMode) is not { } target)
            throw new InvalidOperationException("The Native power exchanger and its planned mode are no longer bound.");
        ref var native = ref factory.powerSystem.excPool[id];
        var before = (int)native.targetState;
        var expected = native;
        expected.targetState = target;
        // UIPowerExchangerWindow.OnModeButtonClick changes only targetState.
        native.targetState = target;
        if (!native.Equals(expected))
            throw new InvalidOperationException("The Native power exchanger mode did not preserve its same-tick state.");
        action.TargetObjectId = plan.EntityId;
        action.PowerExchangerModeReadback = new PowerExchangerModeReadback
        {
            EntityId = plan.EntityId, ComponentId = id, BeforeTargetState = before, AfterTargetState = target,
            OtherNativeFieldsPreserved = true, CapturedAtGameTick = GameMain.gameTick,
        };
        Complete(action, "Native power exchanger target mode changed with stock, stored energy, connections and current state preserved.");
    }

    private sealed partial class ActionRecord
    {
        public PowerExchangerModeReadback? PowerExchangerModeReadback { get; set; }
    }
}
