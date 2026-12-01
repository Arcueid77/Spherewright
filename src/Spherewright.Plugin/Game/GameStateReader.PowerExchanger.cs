using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Factory;

namespace Spherewright.Plugin.Game;

internal sealed partial class GameStateReader
{
    internal static int GetPowerExchangerComponentId(PlanetFactory factory, int entityId)
    {
        if (entityId <= 0 || factory.entityPool is null || entityId >= factory.entityCursor
            || entityId >= factory.entityPool.Length || factory.powerSystem?.excPool is null) return 0;
        ref var entity = ref factory.entityPool[entityId];
        var id = entity.powerExcId;
        if (entity.id != entityId || entity.protoId != 2209 || id <= 0
            || id >= factory.powerSystem.excCursor || id >= factory.powerSystem.excPool.Length) return 0;
        ref var component = ref factory.powerSystem.excPool[id];
        return component.id == id && component.entityId == entityId
            && component.emptyId == 2206 && component.fullId == 2207 ? id : 0;
    }

    private static PowerExchangerStateSnapshot? CapturePowerExchanger(PlanetFactory factory, int entityId)
    {
        var id = GetPowerExchangerComponentId(factory, entityId);
        if (id == 0) return null;
        ref var component = ref factory.powerSystem.excPool[id];
        if (component.networkId < 0 || component.targetState is not (-1f or 0f or 1f)
            || float.IsNaN(component.state) || component.state is < -1f or > 1f
            || component.emptyCount is < 0 or > 20 || component.fullCount is < 0 or > 20
            || component.emptyInc < 0 || component.fullInc < 0 || component.maxPoolEnergy <= 0
            || component.currPoolEnergy < 0 || component.currPoolEnergy > component.maxPoolEnergy) return null;
        var result = new PowerExchangerStateSnapshot
        {
            PlanetId = factory.planetId, EntityId = entityId, ComponentId = id, NetworkId = component.networkId,
            CurrentState = component.state, TargetState = (int)component.targetState,
            EmptyAccumulatorCount = component.emptyCount, FullAccumulatorCount = component.fullCount,
            EmptyAccumulatorInc = component.emptyInc, FullAccumulatorInc = component.fullInc,
            StoredEnergyJoules = component.currPoolEnergy, CapacityJoules = component.maxPoolEnergy,
            EnergyPerTick = component.currEnergyPerTick, CapturedAtGameTick = GameMain.gameTick,
        };
        result.ModeStateHash = PowerExchangerModePolicy.ModeHash(result);
        return result;
    }
}
