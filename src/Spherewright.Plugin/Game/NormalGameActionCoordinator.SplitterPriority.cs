using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Hosting;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private sealed partial class NormalActionPlanPayload
    {
        public SplitterPriorityPlan? Priority { get; set; }
        public PlanetFactory? PriorityFactory { get; set; }
        public SplitterComponent[]? PriorityPool { get; set; }

        public static NormalActionPlanPayload ForSplitter(string sessionId, PrepareConfigureBuildingRequest request,
            PlanetFactory factory, NativeStackSnapshot stack, SplitterPriorityPlan priority) => new()
            {
                ActionKind = NormalActionKinds.ConfigureBuilding, ConfigureMode = request.Mode, EntityId = request.EntityId,
                PlanetId = request.PlanetId, SessionId = sessionId, FactoryStateHash = stack.StateHash,
                Priority = priority, PriorityFactory = factory, PriorityPool = factory.cargoTraffic.splitterPool,
                ExpectedStateHash = CanonicalStateHash.Combine("splitter-priority-v1", sessionId, request.PlanetId,
                    priority.EntityId, priority.ComponentId, priority.StackStateHash, priority.InputSlot, priority.OutputSlot,
                    priority.FilterItemId, priority.InputBeltObjectId, priority.OutputBeltObjectId),
            };
    }

    private sealed partial class ActionRecord
    {
        public SplitterPriorityReadback? SplitterPriorityReadback { get; set; }
    }

    private GameCallResult<PreparedNormalAction> PrepareSplitterPriority(
        string sessionId, PrepareConfigureBuildingRequest request, SessionState session)
    {
        NativeCompatibility.RequireMethod(typeof(SplitterComponent), nameof(SplitterComponent.SetPriority), false,
            typeof(void), typeof(int), typeof(bool), typeof(int));
        NativeCompatibility.RequireMethod(typeof(SplitterComponent), nameof(SplitterComponent.UnsetPriority), false, typeof(void));
        var factory = GameMain.localPlanet?.factory;
        if (factory?.cargoTraffic?.splitterPool is null || factory.planetId != request.PlanetId
            || request.EntityId >= factory.entityCursor || request.EntityId >= factory.entityPool.Length)
            return InvalidPlan("Inspect a built local splitter.");
        var stack = _reader.CaptureNativeStack(factory, request.EntityId);
        if (!stack.Complete || stack.StateHash != request.ExpectedFactoryStateHash)
            return StalePlan("Inspect the complete splitter and use its stack.stateHash.");
        var priority = new SplitterPriorityPlan
        {
            EntityId = request.EntityId, ComponentId = factory.entityPool[request.EntityId].splitterId,
            InputSlot = request.SplitterInputSlot!.Value, OutputSlot = request.SplitterOutputSlot!.Value,
            FilterItemId = request.FilterItemId, StackStateHash = stack.StateHash,
        };
        if (!TryReadSplitter(factory, stack, priority, out var ports, out _, out _, out _))
            return InvalidPlan("Expected attached input/output ports, a known filter, no pending presets and readable connected cargo paths.");
        priority.InputBeltObjectId = priority.InputSlot < 0 ? 0 : ports[priority.InputSlot];
        priority.OutputBeltObjectId = priority.OutputSlot < 0 ? 0 : ports[priority.OutputSlot];
        var projected = factory.cargoTraffic.splitterPool[priority.ComponentId];
        ApplyPriority(ref projected, priority);
        if (!MatchesPriority(projected, priority))
            return InvalidPlan("DSP could not project the requested priorities on the selected physical slots.");
        var payload = NormalActionPlanPayload.ForSplitter(sessionId, request, factory, stack, priority);
        var result = AddPreparedPlan(payload, session, 1,
            "Set one splitter's input and output priority and filter. Verify all connected cargo paths in the same tick.");
        if (result.Value is { } plan)
        {
            plan.TargetObjectId = request.EntityId;
            plan.PlannedSplitterPriority = priority;
        }
        return result;
    }

    private static void ApplyPriority(ref SplitterComponent splitter, SplitterPriorityPlan p)
    {
        splitter.UnsetPriority();
        if (p.InputSlot >= 0) splitter.SetPriority(p.InputSlot, true, 0);
        if (p.OutputSlot >= 0) splitter.SetPriority(p.OutputSlot, true, p.FilterItemId);
    }

    private static bool MatchesPriority(SplitterComponent s, SplitterPriorityPlan p) =>
        s.inPriority == (p.InputSlot >= 0) && s.outPriority == (p.OutputSlot >= 0)
        && s.outFilter == p.FilterItemId && s.prioritySlotPresets == 0 && s.outFilterPreset == 0
        && (p.InputSlot < 0 || s.input0 == s.GetSlotBelt(p.InputSlot))
        && (p.OutputSlot < 0 || s.output0 == s.GetSlotBelt(p.OutputSlot));

    private static bool TryReadSplitter(PlanetFactory factory, NativeStackSnapshot stack, SplitterPriorityPlan p,
        out int[] ports, out string cargoHash, out int pathCount, out int cargoStacks)
    {
        ports = new int[4];
        cargoHash = string.Empty;
        pathCount = cargoStacks = 0;
        var traffic = factory.cargoTraffic;
        var layer = stack.Layers.SingleOrDefault(row => row.ObjectId == p.EntityId);
        if (!stack.Complete || layer?.Family != "splitter" || layer.DeviceState is not { } device
            || device.SplitterId != p.ComponentId || !SplitterPriorityPolicy.CanApply(device, p.InputSlot, p.OutputSlot, p.FilterItemId)
            || (p.FilterItemId != 0 && LDB.items.Select(p.FilterItemId) is null)
            || traffic?.beltPool is null || traffic.beltCursor > traffic.beltPool.Length
            || traffic.splitterPool is null || p.ComponentId < 1 || p.ComponentId >= traffic.splitterCursor
            || p.ComponentId >= traffic.splitterPool.Length || traffic.splitterPool[p.ComponentId].entityId != p.EntityId)
            return false;
        var captured = new Dictionary<int, MaterialCargoPathSnapshot>();
        var budget = new MaterialInventoryCutPolicy();
        var proofs = new List<string>();
        for (var slot = 0; slot < 4; slot++)
        {
            var beltId = device.NativeBeltIds![slot];
            factory.ReadObjectConn(p.EntityId, slot, out var isOutput, out var id, out var other);
            if (beltId == 0)
            {
                if (id != 0) return false;
                continue;
            }
            if (id <= 0 || id >= factory.entityCursor || id >= factory.entityPool.Length || other is < 0 or > 15
                || beltId < 1 || beltId >= traffic.beltCursor || traffic.beltPool[beltId].entityId != id
                || factory.entityPool[id].beltId != beltId || isOutput != device.NativeOutputBeltIds!.Contains(beltId))
                return false;
            factory.ReadObjectConn(id, other, out var reverse, out var parent, out var parentSlot);
            if (parent != p.EntityId || parentSlot != slot || reverse == isOutput
                || !GameStateReader.TryCaptureMaterialCargoPath(factory, id, budget, captured, out _, proofs)) return false;
            ports[slot] = id;
        }
        pathCount = captured.Count;
        cargoStacks = captured.Values.Sum(path => path.CargoStackCount);
        cargoHash = CanonicalStateHash.Combine("splitter-links-v1", layer.EndpointStateHash,
            string.Join(",", ports), string.Join(",", proofs));
        return true;
    }

    private bool RevalidateSplitterPriority(NormalActionPlanPayload plan, out string cargoHash)
    {
        cargoHash = string.Empty;
        var factory = GameMain.localPlanet?.factory;
        if (plan.Priority is not { } p || factory is null || !ReferenceEquals(factory, plan.PriorityFactory)
            || !ReferenceEquals(plan.PriorityPool, factory.cargoTraffic?.splitterPool)) return false;
        var stack = _reader.CaptureNativeStack(factory, p.EntityId);
        return stack.StateHash == p.StackStateHash
            && TryReadSplitter(factory, stack, p, out var ports, out cargoHash, out _, out _)
            && (p.InputSlot < 0 || ports[p.InputSlot] == p.InputBeltObjectId)
            && (p.OutputSlot < 0 || ports[p.OutputSlot] == p.OutputBeltObjectId);
    }

    private void ExecuteSplitterPriority(ActionRecord action)
    {
        var plan = action.Plan;
        if (!RevalidateSplitterPriority(plan, out var before))
            throw new StartCheckException("splitter_binding", "The selected splitter, belt ports or cargo proof changed.");
        var p = plan.Priority!;
        var factory = plan.PriorityFactory!;
        var tick = GameMain.gameTick;
        ref var splitter = ref plan.PriorityPool![p.ComponentId];
        // Allow native round-robin rotation between calls. Project the operation again
        // on a value copy at this tick, then compare every native scalar on readback.
        var expected = splitter;
        ApplyPriority(ref expected, p);
        if (!MatchesPriority(expected, p))
            throw new StartCheckException("splitter_preview", "Native priority projection changed.");
        ApplyPriority(ref splitter, p);
        var stack = _reader.CaptureNativeStack(factory, p.EntityId);
        if (!splitter.Equals(expected) || stack.CapturedAtGameTick != tick
            || !TryReadSplitter(factory, stack, p, out _, out var after, out var paths, out var stacks)
            || before != after)
            throw new StartCheckException("splitter_readback", "Priority settings, connections or path cargo conservation could not be verified.");
        action.SplitterPriorityReadback = new()
        {
            Applied = p, CapturedAtGameTick = tick, VerifiedPathCount = paths, CargoStackCount = stacks,
            CargoAndConnectionsPreserved = true,
        };
        action.TargetObjectId = p.EntityId;
        action.AfterStateHash = stack.StateHash;
        Complete(action, "Verified native splitter priorities, output filter and unchanged connections and cargo at this tick.");
    }
}
