using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Transport;
using Spherewright.Plugin.Hosting;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private GameCallResult<PreparedNormalAction> PrepareTankValve(
        string? sessionId, PrepareConfigureBuildingRequest request, SessionState session)
    {
        if (!TankValvePolicy.ValidRequest(request))
            return InvalidPlan("Choose one built tank valve, recipeId=0 and its inspected stack.stateHash only.");
        var method = request.Mode switch
        {
            BuildingConfigurationModes.OpenTankInput => nameof(TankComponent.SetInputSwitchOpen),
            BuildingConfigurationModes.CloseTankInput => nameof(TankComponent.SetInputSwitchClose),
            BuildingConfigurationModes.OpenTankOutput => nameof(TankComponent.SetOutputSwitchOpen),
            _ => nameof(TankComponent.SetOutputSwitchClose),
        };
        NativeCompatibility.RequireMethod(typeof(TankComponent), method, false, typeof(void));
        var inspection = _reader.InspectFactoryEntityOnMainThread(sessionId,
            new InspectFactoryEntityRequest { PlanetId = request.PlanetId, ObjectId = request.EntityId });
        if (!inspection.Success || inspection.Value is null)
            return GameCallResult<PreparedNormalAction>.Failed(inspection.Error!);
        if (!TankValvePolicy.CanChange(inspection.Value.Stack, request.EntityId, request.Mode, request.ExpectedFactoryStateHash))
            return StalePlan("Require a fresh complete tank stack, matching links and a valve that needs changing.");

        var hash = CanonicalStateHash.Combine("tank-valve-v1", sessionId, request.PlanetId,
            request.EntityId, request.Mode, request.ExpectedFactoryStateHash);
        var plan = NormalActionPlanPayload.TankValve(sessionId!, request, hash);
        var prepared = AddPreparedPlan(plan, session, 1,
            "Change exactly one native valve. Preserve the player package and the complete stack's fluid, points and links at this tick.");
        if (prepared.Value is { } value)
        {
            value.TargetObjectId = request.EntityId;
            value.PlannedTankValveMode = request.Mode;
            value.PlannedTankStackHash = request.ExpectedFactoryStateHash;
        }
        return prepared;
    }

    private NativeStackSnapshot? ReadTankValve(NormalActionPlanPayload plan)
    {
        var snapshot = _reader.InspectFactoryEntityOnMainThread(plan.SessionId,
            new InspectFactoryEntityRequest { PlanetId = plan.PlanetId, ObjectId = plan.EntityId }).Value;
        return TankValvePolicy.CanChange(snapshot?.Stack, plan.EntityId, plan.ConfigureMode, plan.FactoryStateHash)
            ? snapshot!.Stack : null;
    }

    private void ExecuteTankValve(ActionRecord action)
    {
        var plan = action.Plan;
        var before = ReadTankValve(plan)
            ?? throw new StartCheckException("tank_binding", "The tank or one of its native links changed.");
        var factory = GameMain.localPlanet.factory;
        var player = GameMain.mainPlayer;
        var package = CapturePlayerPackageState(player);
        var tankId = factory.entityPool[plan.EntityId].tankId;
        ref var tank = ref factory.factoryStorage.tankPool[tankId];
        if (tank.id != tankId || tank.entityId != plan.EntityId
            || tankId != before.Layers.Single(layer => layer.ObjectId == plan.EntityId).DeviceState!.TankId)
            throw new StartCheckException("tank_identity", "The native tank identity changed.");
        switch (plan.ConfigureMode)
        {
            case BuildingConfigurationModes.OpenTankInput: tank.SetInputSwitchOpen(); break;
            case BuildingConfigurationModes.CloseTankInput: tank.SetInputSwitchClose(); break;
            case BuildingConfigurationModes.OpenTankOutput: tank.SetOutputSwitchOpen(); break;
            case BuildingConfigurationModes.CloseTankOutput: tank.SetOutputSwitchClose(); break;
            default: throw new StartCheckException("tank_mode", "The prepared valve direction is unavailable.");
        }

        var after = _reader.CaptureNativeStack(factory, plan.EntityId);
        var receipt = TankValvePolicy.Prove(before, after, plan.EntityId, plan.ConfigureMode);
        if (receipt is null || CapturePlayerPackageState(player) != package)
            throw new StartCheckException("tank_readback", "Exact valve, stack contents or package preservation is unproved.");
        action.TankValveReadback = receipt;
        action.TargetObjectId = plan.EntityId;
        Complete(action, "Verified the selected native valve and unchanged fluid, points, neighbours and player package at this tick.");
        action.AfterStateHash = after.StateHash;
    }

    private sealed partial class NormalActionPlanPayload
    {
        public static NormalActionPlanPayload TankValve(string sessionId, PrepareConfigureBuildingRequest request, string hash) => new()
            {
                ActionKind = NormalActionKinds.ConfigureBuilding, SessionId = sessionId, PlanetId = request.PlanetId,
                EntityId = request.EntityId, ConfigureMode = request.Mode, ExpectedStateHash = hash,
                FactoryStateHash = request.ExpectedFactoryStateHash,
            };
    }
}
