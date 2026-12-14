using System.Runtime.CompilerServices;
using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Factory;

namespace Spherewright.Plugin.Game;

internal sealed partial class GameStateReader
{
    // The statistics refresh writes the live ProductStat pool and suppresses
    // errors. Independently estimate a single item from this tick's equipment.
    private static FactoryRateEstimate EstimateRates(PlanetFactory f, int item, long tick)
    {
        var rates = new FactoryRateCounter(item, tick);
        try
        {
            if (f.entityCursor > FactoryRateCounter.MaxEntities + 1) return rates.Finish("entity_limit");
            if (f.entityCursor < 1 || f.entityCursor > f.entityPool.Length || !ReadConnectedRates(f, rates)
                || GameMain.gameTick != tick) return rates.Finish("incomplete_device_data");
            return rates.Finish();
        }
        catch (Exception error) when (error is MissingMemberException or TypeLoadException or InvalidOperationException
            or NullReferenceException or IndexOutOfRangeException or ArgumentException or ArithmeticException)
        {
            return rates.Finish("device_rate_interface_unavailable");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ReadConnectedRates(PlanetFactory f, FactoryRateCounter rates)
    {
        var history = GameMain.history;
        var system = f.factorySystem;
        var power = f.powerSystem;
        var traffic = f.cargoTraffic;
        var ability = 0;
        var sprays = LDB.items.Select(2313)?.prefabDesc.incItemId;
        if (sprays is null || sprays.Length > 64) return false;
        foreach (var id in sprays)
            if (history.ItemUnlocked(id)) ability = Math.Max(ability, LDB.items.Select(id).Ability);
        var speedup = 1d + Cargo.accTableMilli[ability];
        var yieldBonus = 1d + Cargo.incTableMilli[ability];
        var stack = Math.Max(history.inserterStackOutput, history.TechUnlocked(1607) ? 4 : 1);
        if (stack is < 1 or > 4 || speedup < 1 || yieldBonus < 1) return false;

        void Recipe(RecipeExecuteData data, int speed, bool sprayed, bool forceAcceleration)
        {
            var productive = sprayed && data.productive && !forceAcceleration;
            rates.Recipe(data.requires, data.requireCounts, data.products, data.productCounts,
                speed, data.timeSpend, sprayed && !productive ? speedup : 1, productive ? yieldBonus : 1);
        }

        for (var id = 1; id < f.entityCursor; id++)
        {
            ref var e = ref f.entityPool[id];
            if (e.id == 0) continue;
            if (e.id != id || e.protoId <= 0) return false;
            if (e.powerGenId > 0)
            {
                ref var gen = ref power.genPool[e.powerGenId];
                if (gen.id != e.powerGenId || gen.entityId != id) return false;
                if (gen.networkId > 0 && gen.fuelId > 0 && gen.fuelHeat > 0 && gen.productId <= 0)
                {
                    var boost = gen.fuelMask == 4 && gen.incUsed ? speedup : 1;
                    rates.Add(gen.fuelId, 3600d * gen.useFuelPerTick * boost / gen.fuelHeat, false);
                }
                else if (gen.networkId > 0 && gen.gamma)
                {
                    if (gen.productId > 0) rates.Add(gen.productId, 3600d * gen.capacityCurrentTick / gen.productHeat, true);
                    if (gen.catalystCount > 0) rates.Add(gen.catalystId, 0.1, false);
                }
            }
            if (e.stationId > 0)
            {
                var station = f.transport.stationPool[e.stationId];
                if (station?.id != e.stationId || station.entityId != id) return false;
                if (station.isCollector)
                {
                    var heat = f.planet.gasTotalHeat;
                    var load = f.transport.collectorsWorkCost;
                    var factor = heat <= load ? 1d : (heat * history.miningSpeedScale - load) / (heat - load);
                    if (station.collectionIds.Length is < 1 or > 64 || station.collectionIds.Length != station.collectionPerTick.Length)
                        return false;
                    for (var j = 0; j < station.collectionIds.Length; j++)
                        rates.Add(station.collectionIds[j], 3600d * station.collectionPerTick[j] * factor, true);
                }
            }
            if (e.assemblerId == 0 && e.labId == 0 && e.minerId == 0 && e.fractionatorId == 0
                && e.siloId == 0 && e.ejectorId == 0 && e.spraycoaterId == 0) continue;
            if (e.powerConId <= 0 || e.powerConId >= power.consumerCursor) return false;
            ref var consumer = ref power.consumerPool[e.powerConId];
            if (consumer.id != e.powerConId || consumer.entityId != id) return false;
            if (consumer.networkId <= 0) continue;

            if (e.assemblerId > 0)
            {
                ref var machine = ref system.assemblerPool[e.assemblerId];
                if (machine.id != e.assemblerId || machine.entityId != id || machine.pcId != e.powerConId) return false;
                if (machine.recipeId > 0) Recipe(machine.recipeExecuteData, machine.speed, machine.incUsed, machine.forceAccMode);
            }
            else if (e.labId > 0)
            {
                ref var lab = ref system.labPool[e.labId];
                if (lab.id != e.labId || lab.entityId != id || lab.pcId != e.powerConId) return false;
                if (lab.matrixMode) Recipe(lab.recipeExecuteData, lab.speed, lab.incUsed, lab.forceAccMode);
                if (lab.researchMode && lab.techId > 0)
                {
                    var points = LabComponent.matrixPoints;
                    if (points.Length > 64 || points.Length != LabComponent.matrixIds.Length) return false;
                    for (var j = 0; j < points.Length; j++)
                        if (points[j] > 0) rates.Add(LabComponent.matrixIds[j], (double)history.techSpeed * points[j], false);
                }
            }
            else if (e.minerId > 0)
            {
                ref var miner = ref system.minerPool[e.minerId];
                if (miner.id != e.minerId || miner.entityId != id || miner.pcId != e.powerConId || miner.period <= 0) return false;
                var extraction = 3600d * history.miningSpeedScale * miner.speed / miner.period;
                if (miner.type == EMinerType.Water) rates.Add(f.planet.waterItemId, extraction, true);
                else if (miner.type is EMinerType.Vein or EMinerType.Oil)
                {
                    if (miner.veinCount == 0) continue;
                    var current = miner.type == EMinerType.Oil ? 0 : miner.currentVeinIndex;
                    if (current < 0 || current >= miner.veinCount || miner.veinCount > miner.veins.Length) return false;
                    var node = miner.veins[current];
                    if (node <= 0 || node >= f.veinCursor || f.veinPool[node].id != node) return false;
                    ref var vein = ref f.veinPool[node];
                    var units = miner.type == EMinerType.Oil ? vein.amount * (double)VeinData.oilSpeedMultiplier : miner.veinCount;
                    rates.Add(vein.productId, extraction * units, true);
                }
                else return false;
            }
            else if (e.fractionatorId > 0)
            {
                ref var device = ref system.fractionatorPool[e.fractionatorId];
                if (device.id != e.fractionatorId || device.entityId != id || device.pcId != e.powerConId) return false;
                var flow = 1800d * stack * device.produceProb * (device.incUsed ? speedup : 1);
                if (device.fluidId > 0) rates.Add(device.fluidId, flow, false);
                if (device.productId > 0) rates.Add(device.productId, flow, true);
            }
            else if (e.spraycoaterId > 0)
            {
                ref var spray = ref traffic.spraycoaterPool[e.spraycoaterId];
                if (spray.id != e.spraycoaterId || spray.entityId != id || spray.pcId != e.powerConId) return false;
                if (spray.incItemId <= 0) continue;
                if (spray.cargoBeltId <= 0 || traffic.beltPool[spray.cargoBeltId].id != spray.cargoBeltId) return false;
                var perMinute = 360d * stack * traffic.beltPool[spray.cargoBeltId].speed;
                rates.Add(spray.incItemId, perMinute / LDB.items.Select(spray.incItemId).HpMax, false);
            }
            else if (e.siloId > 0)
            {
                ref var silo = ref system.siloPool[e.siloId];
                if (silo.id != e.siloId || silo.entityId != id || silo.pcId != e.powerConId) return false;
                if (silo.bulletId > 0)
                    rates.Add(silo.bulletId, 36_000_000d * (silo.incUsed ? speedup : 1) / (silo.chargeSpend + silo.coldSpend), false);
            }
            else if (e.ejectorId > 0)
            {
                ref var launcher = ref system.ejectorPool[e.ejectorId];
                if (launcher.id != e.ejectorId || launcher.entityId != id || launcher.pcId != e.powerConId) return false;
                if (launcher.bulletId > 0)
                    rates.Add(launcher.bulletId, 36_000_000d * (launcher.incUsed ? speedup : 1) / (launcher.chargeSpend + launcher.coldSpend), false);
            }
            else return false;
        }
        return true;
    }
}
