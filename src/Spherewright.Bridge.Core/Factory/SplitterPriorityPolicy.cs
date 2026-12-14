using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public static class SplitterPriorityPolicy
{
    public static bool ValidRequest(PrepareConfigureBuildingRequest r)
    {
        if (r.Mode != BuildingConfigurationModes.SplitterPriority)
            return !r.SplitterInputSlot.HasValue && !r.SplitterOutputSlot.HasValue;
        return r.EntityId > 0 && r.RecipeId == 0 && r.TechId == 0 && r.EjectorOrbitId == -1
            && r.SplitterInputSlot is >= -1 and <= 3 && r.SplitterOutputSlot is >= -1 and <= 3
            && (r.SplitterInputSlot == -1 || r.SplitterInputSlot != r.SplitterOutputSlot)
            && r.FilterItemId >= 0 && r.FilterItemId <= short.MaxValue
            && (r.FilterItemId == 0 || r.SplitterOutputSlot >= 0)
            && !string.IsNullOrWhiteSpace(r.ExpectedFactoryStateHash)
            && !r.BuryVeins && r.TerrainFoundationPosition is null
            && string.IsNullOrEmpty(r.StorageOperation) && r.StorageBannedGridCount == -1
            && r.StationStorageIndex == -1 && r.StationBeltSlotIndex == -1 && r.StationBeltStorageIndex == -1
            && r.StationItemId == 0 && r.StationMaximumCount == 0 && r.StationMaximumChargePowerWatts == 0
            && r.StationVesselDeliveryMinimumPercent == -1
            && r.StationDroneDeliveryMinimumPercent == -1
            && r.StationLocalLogic == LogisticsStorageLogics.None && r.StationRemoteLogic == LogisticsStorageLogics.None
            && string.IsNullOrEmpty(r.ExpectedStationConfigurationStateHash) && r.DysonStructure is null && r.DysonSwarmOrbit is null;
    }

    public static bool Matches(PrepareConfigureBuildingRequest r, PreparedNormalAction? prepared) =>
        ValidRequest(r) && r.Mode == BuildingConfigurationModes.SplitterPriority
        && prepared is { Prepared: true, CommitAllowedNow: true, CommitBlockers.Count: 0,
            ItemBudget.Count: 0, ActionKind: NormalActionKinds.ConfigureBuilding, PlannedSplitterPriority: { } p }
        && !string.IsNullOrWhiteSpace(prepared.PlanToken)
        && !string.IsNullOrWhiteSpace(prepared.ExpectedStateHash) && prepared.TargetObjectId == r.EntityId
        && p.EntityId == r.EntityId && p.ComponentId > 0 && p.StackStateHash == r.ExpectedFactoryStateHash
        && p.InputSlot == r.SplitterInputSlot && p.OutputSlot == r.SplitterOutputSlot && p.FilterItemId == r.FilterItemId
        && (p.InputSlot == -1 ? p.InputBeltObjectId == 0 : p.InputBeltObjectId > 0)
        && (p.OutputSlot == -1 ? p.OutputBeltObjectId == 0 : p.OutputBeltObjectId > 0)
        && (p.InputBeltObjectId == 0 || p.InputBeltObjectId != p.OutputBeltObjectId);

    public static bool CanApply(NativeStackDeviceState d, int input, int output, int filter)
    {
        if (d.SplitterId is not > 0 || d.NativeBeltIds is not { Count: 4 } slots
            || d.NativeInputBeltIds is not { Count: 4 } ins || d.NativeOutputBeltIds is not { Count: 4 } outs
            || d.PrioritySlotPresets != 0 || d.OutputFilterPreset != 0 || d.OutputFilterItemId is not >= 0
            || d.InputPriority is null || d.OutputPriority is null
            || !Packed(ins) || !Packed(outs)
            || !PriorityValid(d.InputPriority.Value, d.InputPrioritySlot, ins, slots)
            || !PriorityValid(d.OutputPriority.Value, d.OutputPrioritySlot, outs, slots)
            || (!d.OutputPriority.Value && d.OutputFilterItemId != 0)
            || input is < -1 or > 3 || output is < -1 or > 3 || filter is < 0 or > short.MaxValue || (filter != 0 && output < 0))
            return false;
        var connected = slots.Where(id => id != 0).OrderBy(id => id).ToList();
        return connected.Count > 0 && connected.All(id => id > 0) && connected.Distinct().Count() == connected.Count
            && connected.SequenceEqual(ins.Concat(outs).Where(id => id != 0).OrderBy(id => id))
            && (input < 0 || (slots[input] > 0 && ins.Contains(slots[input])))
            && (output < 0 || (slots[output] > 0 && outs.Contains(slots[output])));
    }

    // DSP compacts the connected IDs before choosing index zero as the priority.
    private static bool Packed(List<int> order) =>
        order.SkipWhile(id => id > 0).All(id => id == 0);

    private static bool PriorityValid(bool active, int? slot, List<int> order, List<int> slots) =>
        active ? slot is >= 0 and < 4 && order[0] > 0 && order[0] == slots[slot.Value] : slot == -1;
}
