using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Logistics;
using Spherewright.Contracts.Players;
using Spherewright.Contracts.Progression;
using Spherewright.Contracts.Resources;

namespace Spherewright.Bridge.Core.Safety;

public static class CanonicalStateHash
{
    public const int Version = 1;

    public static string Player(PlayerStateSnapshot snapshot)
    {
        var value = new StringBuilder();
        Append(value, "player-v1", snapshot.SessionId, snapshot.PlanetId, snapshot.IsAlive, snapshot.IsOnPlanet,
            snapshot.MovementState, F(snapshot.Position.X), F(snapshot.Position.Y), F(snapshot.Position.Z),
            F(snapshot.CoreEnergy), F(snapshot.CoreEnergyCapacity), snapshot.InventorySlotCount,
            snapshot.InventoryOccupiedSlotCount, F(snapshot.ReactorEnergy), snapshot.ReactorItemId,
            snapshot.ReactorItemInc, snapshot.AutoReplenishFuel, snapshot.FuelStorageSlotCount,
            snapshot.FuelStorageOccupiedSlotCount);
        foreach (var item in snapshot.Inventory.OrderBy(item => item.ItemId))
        {
            Append(value, "inventory", item.ItemId, item.Count, item.Inc, item.SlotCount);
        }

        foreach (var item in snapshot.FuelStorage.OrderBy(item => item.ItemId))
        {
            Append(value, "fuel", item.ItemId, item.Count, item.Inc, item.SlotCount);
        }

        if (snapshot.InHandItem is not null)
        {
            Append(value, "hand", snapshot.InHandItem.ItemId, snapshot.InHandItem.Count,
                snapshot.InHandItem.Inc, snapshot.InHandItem.SlotCount);
        }

        foreach (var task in snapshot.HandcraftQueue.OrderBy(task => task.QueueIndex))
        {
            Append(value, "forge", task.QueueIndex, task.RecipeId, task.RemainingCraftCount,
                task.Progress, task.ProgressRequired, task.ParentTaskIndex, task.IngredientsReserved);
            foreach (var item in task.Inputs.OrderBy(item => item.ItemId))
            {
                Append(value, "forge-in", item.ItemId, item.Count, item.BufferedCount);
            }

            foreach (var item in task.Outputs.OrderBy(item => item.ItemId))
            {
                Append(value, "forge-out", item.ItemId, item.Count, item.BufferedCount);
            }
        }

        Append(value, "drones", snapshot.ConstructionDrones.Enabled,
            snapshot.ConstructionDrones.ConstructionEnabled, snapshot.ConstructionDrones.Total,
            snapshot.ConstructionDrones.Alive, snapshot.ConstructionDrones.Idle,
            snapshot.ConstructionDrones.PendingBuildTargets, snapshot.ConstructionDrones.PendingRepairTargets);
        AppendSpaceTransit(value,snapshot);
        return Hash(value);
    }

    public static string PlayerAction(PlayerStateSnapshot snapshot) =>
        PlayerActionAtObservedPosition(snapshot, snapshot.Position);

    public static string OrdinaryMove(PlayerStateSnapshot snapshot) =>
        Combine("ordinary-move-player-v1", snapshot.SessionId, snapshot.PlanetId, snapshot.IsAlive, snapshot.IsOnPlanet,
            snapshot.MovementState, snapshot.IsSailing, Q(snapshot.Position.X), Q(snapshot.Position.Y), Q(snapshot.Position.Z),
            snapshot.CoreEnergy > 0d);

    public static string UpgradePlayer(PlayerStateSnapshot snapshot) =>
        Combine("upgrade-player-v1", snapshot.SessionId, snapshot.PlanetId, snapshot.IsAlive, snapshot.IsOnPlanet,
            snapshot.MovementState, snapshot.Speed >= 0f && snapshot.Speed <= 0.1f,
            Q(snapshot.Position.X), Q(snapshot.Position.Y), Q(snapshot.Position.Z), F(snapshot.BuildArea));

    // This projection is not admission by itself. The passive-drift Move guard
    // supplies a server-recorded position and separately bounds age, speed and
    // displacement; every other PlayerAction field stays bound to the same hash.
    public static string PlayerActionAtObservedPosition(
        PlayerStateSnapshot snapshot,
        Vector3Snapshot observedPosition) => ActionProjection(snapshot, observedPosition, work: false);

    public static string WorkPlayer(PlayerStateSnapshot snapshot) =>
        ActionProjection(snapshot, snapshot.Position, work: true);

    private static string ActionProjection(PlayerStateSnapshot snapshot, Vector3Snapshot observedPosition, bool work)
    {
        var value = new StringBuilder();
        Append(value, work ? "work-player-v1" : "player-action-v1", snapshot.SessionId, snapshot.PlanetId,
            snapshot.IsAlive, snapshot.IsOnPlanet, snapshot.MovementState,
            Q(observedPosition.X), Q(observedPosition.Y), Q(observedPosition.Z),
            snapshot.CoreEnergy > 0d, snapshot.CoreEnergyCapacity > 0d,
            snapshot.InventorySlotCount, snapshot.InventoryOccupiedSlotCount,
            snapshot.ReactorEnergy > 0d, snapshot.ReactorItemId, snapshot.ReactorItemInc,
            snapshot.AutoReplenishFuel, snapshot.FuelStorageSlotCount,
            snapshot.FuelStorageOccupiedSlotCount);
        foreach (var item in snapshot.Inventory.OrderBy(item => item.ItemId))
        {
            Append(value, "inventory", item.ItemId, item.Count, item.Inc, item.SlotCount);
        }

        foreach (var item in snapshot.FuelStorage.OrderBy(item => item.ItemId))
        {
            Append(value, "fuel", item.ItemId, item.Count, item.Inc, item.SlotCount);
        }

        if (snapshot.InHandItem is not null)
        {
            Append(value, "hand", snapshot.InHandItem.ItemId, snapshot.InHandItem.Count,
                snapshot.InHandItem.Inc, snapshot.InHandItem.SlotCount);
        }

        foreach (var task in snapshot.HandcraftQueue.OrderBy(task => task.QueueIndex))
        {
            Append(value, "forge", task.QueueIndex, task.RecipeId, task.RemainingCraftCount,
                work ? 0 : task.Progress, task.ProgressRequired, task.ParentTaskIndex, task.IngredientsReserved);
            if (work)
            {
                foreach (var input in task.Inputs)
                    Append(value, "ingredient", input.ItemId, input.Count, input.BufferedCount);
                foreach (var output in task.Outputs)
                    Append(value, "product", output.ItemId, output.Count, output.BufferedCount);
            }
        }

        var drones = snapshot.ConstructionDrones;
        if (work)
        {
            Append(value, "work", F(snapshot.BuildArea), snapshot.IsSailing,
                drones.Enabled, drones.ConstructionEnabled, drones.Total, drones.Alive);
        }
        else
        {
            Append(value, "drones", drones.Enabled, drones.ConstructionEnabled, drones.Total,
                drones.Alive, drones.Idle, drones.PendingBuildTargets, drones.PendingRepairTargets);
        }
        AppendSpaceTransit(value,snapshot);
        return Hash(value);
    }

    private static void AppendSpaceTransit(StringBuilder value,PlayerStateSnapshot snapshot)
    {
        if(snapshot.SpaceTransit is {} space)
            Append(value,"owned-space-v1",space.StarId,space.NativePaused,space.FrozenSavedPoseVerified,space.UniverseX,space.UniverseY,space.UniverseZ,
                space.VelocityX,space.VelocityY,space.VelocityZ,space.Speed,space.WarpState,space.WarpCommand,space.Warping);
    }

    public static string Resource(ResourceNodeSnapshot snapshot)
    {
        var value = new StringBuilder();
        Append(value, "resource-v1", snapshot.SessionId, snapshot.PlanetId, snapshot.Kind,
            snapshot.NodeId, snapshot.ResourceType, snapshot.ProtoId, snapshot.RemainingAmount,
            snapshot.GroupIndex, snapshot.MinerCount, F(snapshot.Position.X), F(snapshot.Position.Y),
            F(snapshot.Position.Z));
        foreach (var yield in snapshot.Yields.OrderBy(item => item.ItemId))
        {
            Append(value, "yield", yield.ItemId, yield.Count, F(yield.Chance));
        }

        return Hash(value);
    }

    public static string Progression(ProgressionStateSnapshot snapshot)
    {
        var value = new StringBuilder();
        Append(value, "progression-v1", snapshot.SessionId, snapshot.PlanetId, snapshot.CurrentTechId);
        foreach (var queued in snapshot.TechQueue)
        {
            Append(value, "queue", queued);
        }

        foreach (var tech in snapshot.Technologies.OrderBy(tech => tech.TechId))
        {
            Append(value, "tech", tech.TechId, tech.Unlocked, tech.CurrentLevel, tech.MaximumLevel,
                tech.HashUploaded, tech.HashRequired, tech.IsLabTech, tech.IsQueued);
        }

        return Hash(value);
    }

    public static string Factory(FactoryEntitySnapshot snapshot) => FactoryProjection(snapshot, null);

    // Separate domain for production transfers. Exclude only the advancing cycle counter
    // between calls. The same-tick native readback still proves exact progress.
    public static string ProductionSlot(FactoryEntitySnapshot snapshot, int componentId) =>
        FactoryProjection(snapshot, componentId);

    private static string FactoryProjection(FactoryEntitySnapshot snapshot, int? slotComponentId)
    {
        var value = new StringBuilder();
        if (slotComponentId.HasValue)
        {
            Append(value, "production-slot-inspection-v1", slotComponentId, snapshot.ModelIndex,
                F(snapshot.Rotation.X), F(snapshot.Rotation.Y), F(snapshot.Rotation.Z), F(snapshot.Rotation.W),
                snapshot.Stack?.StateHash);
            foreach (var buffer in snapshot.Buffers)
                Append(value, buffer.Role, buffer.ItemId, buffer.UnitsPerItem);
        }
        Append(value, "factory-v1", snapshot.SessionId, snapshot.PlanetId, snapshot.ObjectId,
            snapshot.ObjectKind, snapshot.ItemId, snapshot.ComponentKind, F(snapshot.Position.X),
            F(snapshot.Position.Y), F(snapshot.Position.Z), snapshot.RecipeId, snapshot.IsWorking,
            slotComponentId.HasValue ? 0 : snapshot.Progress, snapshot.ProgressRequired, snapshot.PowerNetworkId,
            snapshot.PickTargetObjectId, snapshot.InsertTargetObjectId,
            snapshot.FilterItemId, snapshot.InserterStage, snapshot.InserterStackCount,
            snapshot.RequiredBuildItemCount, snapshot.ConstructionProgress.HasValue ? F(snapshot.ConstructionProgress.Value) : string.Empty);
        foreach (var connection in snapshot.Connections.OrderBy(connection => connection.Slot))
        {
            Append(value, "connection", connection.Slot, connection.IsOutput,
                connection.OtherObjectId, connection.OtherSlot);
        }

        foreach (var buffer in snapshot.Buffers.OrderBy(buffer => buffer.Role, StringComparer.Ordinal).ThenBy(buffer => buffer.ItemId))
        {
            Append(value, "buffer", buffer.Role, buffer.ItemId, buffer.Count, buffer.Inc);
        }

        foreach (var nodeId in snapshot.ResourceNodeIds.OrderBy(id => id))
        {
            Append(value, "node", nodeId);
        }

        AppendStorageConfiguration(value, snapshot.StorageConfiguration);
        AppendBlueprintSettings(value, snapshot);
        return Hash(value);
    }

    public static string FactoryEndpoint(FactoryEntitySnapshot snapshot)
    {
        var value = new StringBuilder();
        Append(value, "factory-endpoint-v1", snapshot.SessionId, snapshot.PlanetId,
            snapshot.ObjectId, snapshot.ObjectKind, snapshot.ItemId, snapshot.ComponentKind,
            F(snapshot.Position.X), F(snapshot.Position.Y), F(snapshot.Position.Z),
            F(snapshot.Rotation.X), F(snapshot.Rotation.Y), F(snapshot.Rotation.Z),
            F(snapshot.Rotation.W));
        foreach (var connection in snapshot.Connections.OrderBy(connection => connection.Slot))
        {
            Append(value, "connection", connection.Slot, connection.IsOutput,
                connection.OtherObjectId, connection.OtherSlot);
        }

        AppendStorageConfiguration(value, snapshot.StorageConfiguration);
        AppendBlueprintSettings(value, snapshot);
        return Hash(value);
    }

    public static string FactoryConfiguration(FactoryEntitySnapshot snapshot)
    {
        var value = new StringBuilder();
        Append(value, "factory-configuration-v1", snapshot.SessionId, snapshot.PlanetId,
            snapshot.ObjectId, snapshot.ObjectKind, snapshot.ItemId, snapshot.ComponentKind,
            F(snapshot.Position.X), F(snapshot.Position.Y), F(snapshot.Position.Z),
            F(snapshot.Rotation.X), F(snapshot.Rotation.Y), F(snapshot.Rotation.Z),
            F(snapshot.Rotation.W), snapshot.RecipeId, snapshot.PickTargetObjectId,
            snapshot.InsertTargetObjectId, snapshot.FilterItemId, snapshot.InserterStackCount);
        foreach (var connection in snapshot.Connections.OrderBy(connection => connection.Slot))
        {
            Append(value, "connection", connection.Slot, connection.IsOutput,
                connection.OtherObjectId, connection.OtherSlot);
        }

        foreach (var buffer in snapshot.Buffers
                     .OrderBy(buffer => buffer.Role, StringComparer.Ordinal)
                     .ThenBy(buffer => buffer.ItemId))
        {
            Append(value, "buffer", buffer.Role, buffer.ItemId, buffer.Count, buffer.Inc);
        }

        AppendStorageConfiguration(value, snapshot.StorageConfiguration);
        AppendBlueprintSettings(value, snapshot);
        return Hash(value);
    }

    private static void AppendBlueprintSettings(StringBuilder value, FactoryEntitySnapshot snapshot)
    {
        if (snapshot.ForceAccelerationMode.HasValue)
            Append(value, "assembler-acceleration-v1", snapshot.ForceAccelerationMode.Value);
        if (snapshot.ComponentKind == "inserter")
            Append(value, "inserter-filter-v1", snapshot.FilterItemId.GetValueOrDefault());
    }

    private static void AppendStorageConfiguration(StringBuilder value, StorageConfigurationSnapshot? storage)
    {
        if (storage is null) return; // Preserve the existing non-storage encoding.
        Append(value, "storage-configuration-v1", storage.GridCount, storage.BannedGridCount, storage.Mode);
        for (var i = 0; i < storage.GridFilterItemIds.Count; i++)
            Append(value, "storage-filter", i, storage.GridFilterItemIds[i]);
    }

    public static string ProgressionSelection(ProgressionStateSnapshot snapshot)
    {
        var value = new StringBuilder();
        Append(value, "progression-selection-v1", snapshot.SessionId, snapshot.PlanetId, snapshot.CurrentTechId);
        foreach (var queued in snapshot.TechQueue)
        {
            Append(value, "queue", queued);
        }

        foreach (var tech in snapshot.Technologies.OrderBy(tech => tech.TechId))
        {
            Append(value, "tech", tech.TechId, tech.Unlocked, tech.CurrentLevel, tech.MaximumLevel,
                tech.HashRequired, tech.IsLabTech, tech.IsQueued);
            foreach (var prerequisiteTechId in tech.PrerequisiteTechIds.OrderBy(id => id))
            {
                Append(value, "prerequisite", tech.TechId, prerequisiteTechId);
            }
        }

        return Hash(value);
    }

    public static string LogisticsStation(LogisticsStationSnapshot snapshot)
    {
        var value = new StringBuilder();
        AppendLogisticsStationConfiguration(value, snapshot, "logistics-station-v1");
        Append(value, "live", snapshot.PowerServeRatio, snapshot.Energy,
            snapshot.RequestedChargeEnergyPerTick, snapshot.RequestedChargePowerWatts,
            snapshot.WarperCount, snapshot.IdleDroneCount, snapshot.WorkingDroneCount,
            snapshot.IdleVesselCount, snapshot.WorkingVesselCount);
        foreach (var slot in snapshot.StorageSlots.OrderBy(slot => slot.Index))
        {
            Append(value, "storage-live", slot.Index, slot.Count, slot.Inc, slot.LocalOrder,
                slot.RemoteOrder, slot.TotalOrdered, slot.LocalSupplyCount, slot.LocalDemandCount,
                slot.RemoteSupplyCount, slot.RemoteDemandCount);
        }

        foreach (var itemId in snapshot.NeededItemIds.OrderBy(itemId => itemId))
        {
            Append(value, "need", itemId);
        }

        foreach (var slot in snapshot.BeltSlots.OrderBy(slot => slot.Index))
        {
            Append(value, "belt-live", slot.Index, slot.Counter);
        }

        return Hash(value);
    }

    public static string LogisticsStationConfiguration(LogisticsStationSnapshot snapshot)
    {
        var value = new StringBuilder();
        AppendLogisticsStationConfiguration(value, snapshot, "logistics-station-config-v1");
        return Hash(value);
    }

    /// <summary>
    /// Binds one inspected Native station belt port to its entity pose, complete
    /// endpoint topology, station configuration and exact world endpoint. Live
    /// inventory counts are deliberately excluded.
    /// </summary>
    public static string LogisticsStationBeltPort(FactoryEntitySnapshot entity,
        LogisticsStationBeltSlotSnapshot port)
    {
        if (entity is null || port is null || entity.LogisticsStation is not { } station
            || string.IsNullOrWhiteSpace(entity.EndpointStateHash)
            || string.IsNullOrWhiteSpace(station.ConfigurationStateHash)
            || port.NativePortIndex is not { } nativeIndex
            || port.NativeConnectionSlotIndex is not { } connectionIndex
            || nativeIndex != port.Index || connectionIndex != port.Index
            || port.NativeWorldPosition is null || port.NativeWorldRotation is null
            || port.NativeConnectionIsOutput is null || port.ConnectedObjectId is null)
            return string.Empty;

        return Combine("logistics-station-native-port-v1",
            entity.SessionId, entity.PlanetId, entity.ObjectId, entity.ItemId,
            entity.EndpointStateHash, station.ConfigurationStateHash,
            port.Index, nativeIndex, connectionIndex, port.NativePortState,
            F(port.NativeWorldPosition.X), F(port.NativeWorldPosition.Y), F(port.NativeWorldPosition.Z),
            F(port.NativeWorldRotation.X), F(port.NativeWorldRotation.Y),
            F(port.NativeWorldRotation.Z), F(port.NativeWorldRotation.W),
            port.Direction, port.NativeConnectionIsOutput.Value,
            port.ConnectedObjectId.Value, port.ConnectedSlot, port.BeltComponentId,
            port.BeltEntityId, port.StorageIndex);
    }

    /// <summary>
    /// Stable station binding for commit and terminal readback. The selected
    /// port's connection/direction/belt identity is excluded so exactly that
    /// one edge can transition from free to the newly built path. Its selector
    /// and Native pose remain bound; all other ports and storage configuration
    /// remain in the fingerprint. Dynamic counts/counters are excluded.
    /// </summary>
    public static string LogisticsStationBeltPortTopology(FactoryEntitySnapshot entity, int selectedPortIndex)
    {
        if (entity is null || entity.LogisticsStation is not { } station || selectedPortIndex < 0
            || selectedPortIndex >= 16 || station.SessionId != entity.SessionId
            || station.PlanetId != entity.PlanetId || station.EntityId != entity.ObjectId
            || station.BeltSlots is null || station.StorageSlots is null
            || station.BeltSlots.Count == 0
            || station.BeltSlots.Count(port => port.Index == selectedPortIndex) != 1
            || entity.Connections is null || entity.Connections.Count != 16
            || entity.Connections.Select((connection, index) => connection is not null && connection.Slot == index).Any(valid => !valid))
            return string.Empty;

        var value = new StringBuilder();
        Append(value, "logistics-station-port-topology-v1", entity.SessionId, entity.PlanetId,
            entity.ObjectId, entity.ItemId, entity.ComponentKind,
            F(entity.Position.X), F(entity.Position.Y), F(entity.Position.Z),
            F(entity.Rotation.X), F(entity.Rotation.Y), F(entity.Rotation.Z), F(entity.Rotation.W),
            station.SessionId, station.PlanetId, station.EntityId, station.StationId,
            station.GalacticStationId, station.BuildingItemId,
            station.IsInterstellar, station.IsCollector, station.IsVeinCollector,
            station.PowerNetworkId, station.EnergyCapacity,
            station.MaximumChargeEnergyPerTick, station.MaximumChargePowerWatts,
            station.WarperCapacity, F(station.DroneTripRangeRaw), F(station.VesselTripRangeRaw),
            station.IncludeOrbitCollectors, F(station.WarpEnableDistanceRaw), station.WarpersRequired,
            station.DroneDeliverySetting, station.VesselDeliverySetting, station.PilerCount,
            station.DroneAutoReplenish, station.VesselAutoReplenish, station.RemoteGroupMask,
            station.RemoteRoutePriority,
            station.BeltSlots.Count, station.StorageSlots.Count);
        foreach (var storage in station.StorageSlots.OrderBy(slot => slot.Index))
        {
            Append(value, "station-storage-config", storage.Index, storage.ItemId, storage.MaximumCount,
                storage.LocalLogic, storage.RemoteLogic, storage.KeepMode, F(storage.KeepIncRatio));
        }

        foreach (var port in station.BeltSlots.OrderBy(slot => slot.Index))
        {
            if (port.Index == selectedPortIndex)
            {
                // This one port is intentionally allowed to transition from free
                // to the newly built output. Bind its Native geometry and selector,
                // but not its derived occupancy/direction/neighbor readback.
                Append(value, "selected-station-port", port.Index, port.NativePortIndex,
                    port.NativeConnectionSlotIndex,
                    port.NativeWorldPosition is null ? null : F(port.NativeWorldPosition.X),
                    port.NativeWorldPosition is null ? null : F(port.NativeWorldPosition.Y),
                    port.NativeWorldPosition is null ? null : F(port.NativeWorldPosition.Z),
                    port.NativeWorldRotation is null ? null : F(port.NativeWorldRotation.X),
                    port.NativeWorldRotation is null ? null : F(port.NativeWorldRotation.Y),
                    port.NativeWorldRotation is null ? null : F(port.NativeWorldRotation.Z),
                    port.NativeWorldRotation is null ? null : F(port.NativeWorldRotation.W),
                    port.StorageIndex);
            }
            else
            {
                Append(value, "other-station-port", port.Index, port.NativePortIndex,
                    port.NativeConnectionSlotIndex, port.NativePortState,
                    port.NativeWorldPosition is null ? null : F(port.NativeWorldPosition.X),
                    port.NativeWorldPosition is null ? null : F(port.NativeWorldPosition.Y),
                    port.NativeWorldPosition is null ? null : F(port.NativeWorldPosition.Z),
                    port.NativeWorldRotation is null ? null : F(port.NativeWorldRotation.X),
                    port.NativeWorldRotation is null ? null : F(port.NativeWorldRotation.Y),
                    port.NativeWorldRotation is null ? null : F(port.NativeWorldRotation.Z),
                    port.NativeWorldRotation is null ? null : F(port.NativeWorldRotation.W),
                    port.Direction, port.NativeConnectionIsOutput, port.ConnectedObjectId,
                    port.ConnectedSlot, port.BeltComponentId, port.BeltEntityId, port.StorageIndex);
            }
        }

        foreach (var connection in entity.Connections.OrderBy(connection => connection.Slot))
        {
            if (connection.Slot == selectedPortIndex) continue;
            Append(value, "station-connection", connection.Slot, connection.IsOutput,
                connection.OtherObjectId, connection.OtherSlot);
        }

        return Hash(value);
    }

    public static string LogisticsStationFleet(LogisticsStationSnapshot snapshot)
    {
        var value = new StringBuilder();
        Append(value, "logistics-station-fleet-v1", snapshot.SessionId, snapshot.PlanetId,
            snapshot.EntityId, snapshot.StationId, snapshot.GalacticStationId,
            snapshot.BuildingItemId, F(snapshot.Position.X), F(snapshot.Position.Y),
            F(snapshot.Position.Z), snapshot.IsInterstellar, snapshot.IsCollector,
            snapshot.IsVeinCollector, snapshot.DroneCapacity, snapshot.VesselCapacity,
            snapshot.IdleDroneCount, snapshot.WorkingDroneCount,
            snapshot.IdleVesselCount, snapshot.WorkingVesselCount,
            snapshot.WarperCount, snapshot.WarperCapacity,
            snapshot.DroneAutoReplenish, snapshot.VesselAutoReplenish);
        return Hash(value);
    }

    private static void AppendLogisticsStationConfiguration(
        StringBuilder value,
        LogisticsStationSnapshot snapshot,
        string domain)
    {
        Append(value, domain, snapshot.SessionId, snapshot.PlanetId, snapshot.EntityId,
            snapshot.StationId, snapshot.GalacticStationId, snapshot.BuildingItemId,
            F(snapshot.Position.X), F(snapshot.Position.Y), F(snapshot.Position.Z),
            snapshot.IsInterstellar, snapshot.IsCollector, snapshot.IsVeinCollector,
            snapshot.PowerNetworkId, snapshot.EnergyCapacity,
            snapshot.MaximumChargeEnergyPerTick, snapshot.MaximumChargePowerWatts,
            snapshot.WarperCapacity, F(snapshot.DroneTripRangeRaw), F(snapshot.VesselTripRangeRaw),
            snapshot.IncludeOrbitCollectors, F(snapshot.WarpEnableDistanceRaw), snapshot.WarpersRequired,
            snapshot.DroneDeliverySetting, snapshot.VesselDeliverySetting, snapshot.PilerCount,
            snapshot.DroneAutoReplenish, snapshot.VesselAutoReplenish, snapshot.RemoteGroupMask,
            snapshot.RemoteRoutePriority);
        foreach (var slot in snapshot.StorageSlots.OrderBy(slot => slot.Index))
        {
            Append(value, "storage-config", slot.Index, slot.ItemId, slot.MaximumCount,
                slot.LocalLogic, slot.RemoteLogic, slot.KeepMode, F(slot.KeepIncRatio));
        }

        foreach (var slot in snapshot.BeltSlots.OrderBy(slot => slot.Index))
        {
            Append(value, "belt-slot", slot.Index, slot.Direction, slot.BeltComponentId,
                slot.BeltEntityId, slot.StorageIndex);
        }
    }

    public static string Combine(string actionKind, params object?[] fields)
    {
        var value = new StringBuilder();
        Append(value, "action-v1", actionKind);
        Append(value, fields);
        return Hash(value);
    }

    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Q(float value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static void Append(StringBuilder builder, params object?[] fields)
    {
        foreach (var field in fields)
        {
            var text = field switch
            {
                null => string.Empty,
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => field.ToString() ?? string.Empty,
            };
            builder.Append(text.Length.ToString(CultureInfo.InvariantCulture));
            builder.Append(':');
            builder.Append(text);
            builder.Append('|');
        }
    }

    private static string Hash(StringBuilder canonical)
    {
        using var sha256 = SHA256.Create();
        var digest = sha256.ComputeHash(Encoding.UTF8.GetBytes(canonical.ToString()));
        var hex = new StringBuilder(digest.Length * 2);
        foreach (var value in digest)
        {
            hex.Append(value.ToString("x2", CultureInfo.InvariantCulture));
        }

        return "sha256:" + hex;
    }
}
