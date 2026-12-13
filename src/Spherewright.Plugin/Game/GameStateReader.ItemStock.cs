using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Logistics;
using Spherewright.Contracts.Factory;
using StockCounter = Spherewright.Bridge.Core.Factory.FactorySurveyPolicy.StockCounter;

namespace Spherewright.Plugin.Game;

internal sealed partial class GameStateReader
{
    // Only for a single selected item. Never refresh native UI counters or
    // report a partial subtotal as the stock of an entire location.
    private static FactoryItemStock ObserveItemStock(PlanetFactory f, int selected, long tick)
    {
        var result = new FactoryItemStock { ItemId = selected, CapturedAtGameTick = tick };
        var player = GameMain.mainPlayer;
        var package = new StockCounter(selected);
        if (player is not null && ReferenceEquals(player.factory, f) && AddGrids(package, player.package))
            result.PlayerPackage = package.Total;
        else result.UnavailableReasons.Add("package_unavailable");

        result.WarehousesAndTanks = Storage();
        result.StationSlots = Stations();
        result.BeltCargo = Belts();
        if (!result.WarehousesAndTanks.HasValue) result.UnavailableReasons.Add("storage_incomplete_or_over_limit");
        if (!result.StationSlots.HasValue) result.UnavailableReasons.Add("station_slots_incomplete_or_over_limit");
        if (!result.BeltCargo.HasValue) result.UnavailableReasons.Add("belt_paths_incomplete_or_over_limit");
        return result;

        bool Entity(int id) => id > 0 && id < f.entityCursor && id < f.entityPool.Length && f.entityPool[id].id == id;
        static bool Pool(int cursor, int capacity) => cursor >= 1 && cursor <= capacity && cursor - 1 <= StockCounter.Limit;

        static bool AddGrids(StockCounter counter, StorageComponent? box)
        {
            if (box?.grids is null || box.size < 1 || box.size > box.grids.Length) return false;
            for (var j = 0; j < box.size; j++)
                if (!counter.Add(box.grids[j].itemId, box.grids[j].count)) return false;
            return true;
        }

        long? Storage()
        {
            var fs = f.factoryStorage;
            if (fs?.storagePool is null || fs.tankPool is null
                || !Pool(fs.storageCursor, fs.storagePool.Length) || !Pool(fs.tankCursor, fs.tankPool.Length)) return null;
            var counter = new StockCounter(selected);
            for (var i = 1; i < fs.storageCursor; i++)
            {
                var box = fs.storagePool[i];
                if (box is null || box.id == 0) continue;
                if (box.id != i || !Entity(box.entityId) || f.entityPool[box.entityId].storageId != i
                    || !AddGrids(counter, box)) return null;
            }
            for (var i = 1; i < fs.tankCursor; i++)
            {
                ref var tank = ref fs.tankPool[i];
                if (tank.id == 0) continue;
                if (tank.id != i || !Entity(tank.entityId) || f.entityPool[tank.entityId].tankId != i
                    || !counter.Add(tank.fluidId, tank.fluidCount)) return null;
            }
            return counter.Total;
        }

        long? Stations()
        {
            var transport = f.transport;
            if (transport?.stationPool is null || !Pool(transport.stationCursor, transport.stationPool.Length)) return null;
            var counter = new StockCounter(selected);
            for (var i = 1; i < transport.stationCursor; i++)
            {
                var station = transport.stationPool[i];
                if (station is null || station.id == 0) continue;
                if (station.id != i || !Entity(station.entityId) || f.entityPool[station.entityId].stationId != i
                    || !LogisticsStationIdentityPolicy.MatchesLocalPlanet(station.isStellar, station.planetId, f.planetId)
                    || station.storage is null) return null;
                foreach (var slot in station.storage)
                    if (!counter.Add(slot.itemId, slot.count)) return null;
            }
            return counter.Total;
        }

        long? Belts()
        {
            var traffic = f.cargoTraffic;
            if (traffic?.pathPool is null || traffic.beltPool is null
                || !Pool(traffic.pathCursor, traffic.pathPool.Length) || !Pool(traffic.beltCursor, traffic.beltPool.Length))
                return null;
            var budget = new MaterialInventoryCutPolicy();
            var captured = new Dictionary<int, MaterialCargoPathSnapshot>();
            var members = new HashSet<int>();
            var counter = new StockCounter(selected);
            for (var i = 1; i < traffic.pathCursor; i++)
            {
                var path = traffic.pathPool[i];
                if (path is null || path.id == 0) continue;
                if (path.id != i || path.belts is not { Count: > 0 }) return null;
                var anchor = path.belts[0];
                if (anchor <= 0 || anchor >= traffic.beltCursor || traffic.beltPool[anchor].segPathId != i) return null;
                var entity = traffic.beltPool[anchor].entityId;
                if (!Entity(entity) || f.entityPool[entity].beltId != anchor
                    || !TryCaptureMaterialCargoPath(f, entity, budget, captured, out _)
                    || !captured.TryGetValue(i, out var line) || line.CapturedAtGameTick != tick) return null;
                foreach (var id in line.BeltObjectIds)
                    if (!members.Add(id)) return null;
                foreach (var item in line.Items)
                    if (!counter.Add(item.ItemId, item.Count)) return null;
            }
            for (var i = 1; i < traffic.beltCursor; i++)
            {
                ref var belt = ref traffic.beltPool[i];
                if (belt.id != 0 && (belt.id != i || !members.Remove(belt.entityId))) return null;
            }
            return members.Count == 0 ? counter.Total : null;
        }
    }
}
