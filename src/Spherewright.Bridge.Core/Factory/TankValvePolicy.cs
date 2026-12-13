using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public static class TankValvePolicy
{
    public static bool IsMode(string mode) => mode is BuildingConfigurationModes.OpenTankInput
        or BuildingConfigurationModes.CloseTankInput or BuildingConfigurationModes.OpenTankOutput
        or BuildingConfigurationModes.CloseTankOutput;

    private static bool Input(string mode) => mode is BuildingConfigurationModes.OpenTankInput
        or BuildingConfigurationModes.CloseTankInput;

    private static bool Open(string mode) => mode is BuildingConfigurationModes.OpenTankInput
        or BuildingConfigurationModes.OpenTankOutput;

    public static bool ValidRequest(PrepareConfigureBuildingRequest request) =>
        IsMode(request.Mode) && request.EntityId > 0 && request.RecipeId == 0
        && request.TechId == 0 && request.FilterItemId == 0 && request.EjectorOrbitId == -1
        && !string.IsNullOrWhiteSpace(request.ExpectedFactoryStateHash)
        && string.IsNullOrEmpty(request.StorageOperation) && request.StorageBannedGridCount == -1
        && request.StationStorageIndex == -1 && request.StationBeltSlotIndex == -1
        && request.StationBeltStorageIndex == -1 && request.StationItemId == 0
        && request.StationMaximumCount == 0 && request.StationMaximumChargePowerWatts == 0
        && request.StationVesselDeliveryMinimumPercent == -1 && request.StationLocalLogic == LogisticsStorageLogics.None
        && request.StationRemoteLogic == LogisticsStorageLogics.None && string.IsNullOrEmpty(request.ExpectedStationConfigurationStateHash)
        && request.DysonStructure is null && request.DysonSwarmOrbit is null;

    public static bool CanChange(NativeStackSnapshot? stack, int entityId, string mode, string expectedHash)
    {
        if (!IsMode(mode) || !Observed(stack, entityId) || stack!.StateHash != expectedHash) return false;
        var valve = stack.Layers.Single(layer => layer.ObjectId == entityId).DeviceState!;
        return (Input(mode) ? valve.InputEnabled : valve.OutputEnabled) != Open(mode);
    }

    // The stack hash binds geometry, connections and valves. Fluid may flow up
    // to the commit tick. Inside that tick every layer must be unchanged except
    // the selected valve.
    public static TankValveReadback? Prove(NativeStackSnapshot before, NativeStackSnapshot after,
        int entityId, string mode)
    {
        if (!CanChange(before, entityId, mode, before.StateHash) || !Observed(after, entityId)
            || before.CapturedAtGameTick != after.CapturedAtGameTick || before.Layers.Count != after.Layers.Count
            || before.StateHash == after.StateHash) return null;
        for (var i = 0; i < before.Layers.Count; i++)
        {
            var a = before.Layers[i];
            var b = after.Layers[i];
            var x = a.DeviceState!;
            var y = b.DeviceState!;
            if (a.ObjectId != b.ObjectId || a.ItemId != b.ItemId || a.ModelIndex != b.ModelIndex
                || a.EndpointStateHash != b.EndpointStateHash || a.TankFluidCount != b.TankFluidCount
                || x.TankId != y.TankId || x.FluidId != y.FluidId || x.FluidInc != y.FluidInc
                || x.FluidCapacity != y.FluidCapacity
                || y.InputEnabled != (a.ObjectId == entityId && Input(mode) ? Open(mode) : x.InputEnabled)
                || y.OutputEnabled != (a.ObjectId == entityId && !Input(mode) ? Open(mode) : x.OutputEnabled))
                return null;
        }
        var layer = after.Layers.Single(l => l.ObjectId == entityId);
        var device = layer.DeviceState!;
        return new TankValveReadback
        {
            CapturedAtGameTick = after.CapturedAtGameTick, EntityId = entityId, Mode = mode,
            InputEnabled = device.InputEnabled!.Value, OutputEnabled = device.OutputEnabled!.Value,
            FluidId = device.FluidId!.Value, FluidCount = layer.TankFluidCount!.Value,
            FluidInc = device.FluidInc!.Value, VerifiedLayers = after.Layers.Count,
        };
    }

    private static bool Observed(NativeStackSnapshot? stack, int entityId)
    {
        if (stack is not { Complete: true, State: "observed", EvidenceVersion: 1, CapturedAtGameTick: >= 0 }
            || string.IsNullOrEmpty(stack.StateHash) || stack.SelectedObjectId != entityId
            || stack.Layers is not { Count: > 0 and <= NativeStackingPolicy.MaximumObservedLayers }
            || stack.Attachments is not { Count: 0 } || stack.RootObjectId != stack.Layers[0].ObjectId
            || stack.TopObjectId != stack.Layers[stack.Layers.Count - 1].ObjectId) return false;
        var ids = new HashSet<int>();
        var tanks = new HashSet<int>();
        for (var i = 0; i < stack.Layers.Count; i++)
        {
            var layer = stack.Layers[i];
            if (layer.Family != "tank" || layer.ObjectId <= 0 || !ids.Add(layer.ObjectId)
                || string.IsNullOrEmpty(layer.EndpointStateHash) || layer.TankFluidCount is not >= 0
                || layer.DeviceState is not { TankId: > 0, FluidId: >= 0, FluidInc: >= 0, FluidCapacity: > 0,
                    InputEnabled: not null, OutputEnabled: not null } device
                || !tanks.Add(device.TankId.Value) || layer.TankFluidCount > device.FluidCapacity
                || (layer.TankFluidCount > 0 && device.FluidId == 0) || (layer.TankFluidCount == 0 && device.FluidInc != 0)
                || device.PreviousComponentId != (i == 0 ? 0 : stack.Layers[i - 1].DeviceState?.TankId)
                || device.NextComponentId != (i + 1 == stack.Layers.Count ? 0 : stack.Layers[i + 1].DeviceState?.TankId))
                return false;
        }
        return ids.Contains(entityId);
    }
}
