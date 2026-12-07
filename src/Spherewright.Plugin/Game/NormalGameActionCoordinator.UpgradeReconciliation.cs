using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using UnityEngine;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    // Process-local evidence. The unknown action owns these copied observations until
    // reconciliation. A load or replacement factory cannot supply the original witness.
    private sealed class UpgradeWitness
    {
        public UpgradeWitness(PlanetFactory factory, Player player, GameData world)
        {
            Factory = factory;
            Player = player;
            World = world;
            Tick = GameMain.gameTick;
            Frame = Time.frameCount;
        }

        public PlanetFactory Factory { get; }
        public Player Player { get; }
        public GameData World { get; }
        public long Tick { get; }
        public int Frame { get; }
        public UpgradeObservation? Before { get; set; }
        public UpgradeObservation? After { get; set; }
        public Dictionary<int, int>? InventoryBefore { get; set; }
        public Dictionary<int, int>? InventoryAfter { get; set; }
        public string? PackageBefore { get; set; }
        public string? PackageAfter { get; set; }
        public HashSet<int>? PriorTargetIds { get; set; }
        public List<int> ResultCandidates { get; set; } = new List<int>();
        public bool OriginalIdConflict { get; set; }
        public bool Dispatched { get; set; }
        public bool? NativeAccepted { get; set; }
        public int? NativeError { get; set; }
        public bool SameFrame { get; set; }
        public bool ColliderReadbackReady { get; set; }
        public int ExpectedStt { get; set; }
        public int ExpectedTime { get; set; }
        public AssemblerUpgradeRuntime ExpectedAssembler { get; set; }
        public UpgradeFailureReadback? RuntimeFailure { get; set; }

        public bool IsCurrentWorld() => ReferenceEquals(World, GameMain.data)
            && ReferenceEquals(Factory, GameMain.data?.localLoadedPlanetFactory)
            && ReferenceEquals(Player, GameMain.mainPlayer);
    }

    private sealed class UpgradeObservation
    {
        public UpgradeObservation(FactoryEntitySnapshot entity, int componentId,
            Dictionary<string, object> fields, string runtimeHash, UpgradeFailureReadback? topologyFailure)
        {
            Entity = entity;
            ComponentId = componentId;
            Fields = fields;
            RuntimeHash = runtimeHash;
            TopologyFailure = topologyFailure;
        }

        public FactoryEntitySnapshot Entity { get; }
        public int ComponentId { get; }
        public Dictionary<string, object> Fields { get; }
        public string RuntimeHash { get; }
        public UpgradeFailureReadback? TopologyFailure { get; }
    }

    private UpgradeObservation? ObserveUpgradeEntity(ActionRecord action, PlanetFactory factory, int id)
    {
        var entity = _reader.InspectFactoryEntityOnMainThread(action.SessionId,
            new InspectFactoryEntityRequest { PlanetId = action.PlanetId, ObjectId = id }).Value;
        if (entity is null || id <= 0 || id >= factory.entityCursor || id >= factory.entityPool.Length
            || factory.entityPool[id].id != id || entity.ObjectId != id) return null;
        var data = factory.entityPool[id];
        var isAssembler = entity.ComponentKind == "assembler";
        var system = factory.factorySystem;
        var component = isAssembler ? data.assemblerId : data.inserterId;
        if (component <= 0 || data.powerConId <= 0 || data.powerConId >= factory.powerSystem.consumerPool.Length)
            return null;
        var power = factory.powerSystem.consumerPool[data.powerConId];
        if (power.id != data.powerConId || power.entityId != id) return null;
        var powerHash = CanonicalStateHash.Combine("upgrade-consumer-v1", power.id, power.entityId,
            power.networkId, power.idleEnergyPerTick, power.workEnergyPerTick);

        string runtimeHash;
        if (isAssembler)
        {
            if (component >= system.assemblerCursor || component >= system.assemblerPool.Length) return null;
            var a = system.assemblerPool[component];
            if (a.id != component || a.entityId != id) return null;
            runtimeHash = CanonicalStateHash.Combine("upgrade-assembler-runtime-v1", powerHash,
                a.speed, a.speedOverride, a.extraSpeed, a.replicating, a.time, a.extraTime);
        }
        else
        {
            if (entity.ComponentKind != "inserter" || component >= system.inserterCursor
                || component >= system.inserterPool.Length || component >= system.inserterPosePool.Length) return null;
            var i = system.inserterPool[component];
            if (i.id != component || i.entityId != id) return null;
            runtimeHash = CanonicalStateHash.Combine("upgrade-sorter-runtime-v1", powerHash, i.stt, i.time,
                i.grade, i.canStack, i.bidirectional, i.stackInput, i.stackOutput, i.delay);
        }

        return new UpgradeObservation(entity, component, CaptureUpgradeData(factory, entity), runtimeHash,
            UpgradeConnectionFailure(factory, entity));
    }

    private static List<int> FindUpgradeCandidates(UpgradeWitness witness, ItemProto destination)
    {
        var candidates = new List<int>();
        var factory = witness.Factory;
        var position = ToVector(witness.Before!.Entity.Position);
        for (var id = 1; id < factory.entityCursor && id < factory.entityPool.Length; id++)
        {
            ref var entity = ref factory.entityPool[id];
            if (entity.id == id && entity.protoId == destination.ID && !witness.PriorTargetIds!.Contains(id)
                && (entity.pos - position).sqrMagnitude <= 0.000001f)
                candidates.Add(id);
        }
        return candidates;
    }

    private static bool OriginalIdConflict(UpgradeWitness witness, List<int> candidates) =>
        candidates.Count == 1 && candidates[0] != witness.Before!.Entity.ObjectId
        && witness.Factory.entityPool[witness.Before.Entity.ObjectId].id != 0;

    private void ObserveUpgradeAfter(ActionRecord action, UpgradeWitness witness, ItemProto destination)
    {
        if (witness.Before is null || witness.PriorTargetIds is null
            || !witness.IsCurrentWorld() || witness.Tick != GameMain.gameTick || witness.Frame != Time.frameCount) return;
        try
        {
            witness.ResultCandidates = FindUpgradeCandidates(witness, destination);
            witness.OriginalIdConflict = OriginalIdConflict(witness, witness.ResultCandidates);
            var id = witness.NativeAccepted == true
                ? witness.ResultCandidates.Count == 1 && !witness.OriginalIdConflict ? witness.ResultCandidates[0] : 0
                : witness.Before.Entity.ObjectId;
            if (id > 0) witness.After = ObserveUpgradeEntity(action, witness.Factory, id);
            witness.InventoryAfter = CaptureInventory(witness.Player);
            witness.PackageAfter = CapturePlayerPackageState(witness.Player);
            if (witness.NativeAccepted == true && witness.After is { } after)
                witness.RuntimeFailure = UpgradeRuntimeFailure(witness.Factory, after.Entity, destination,
                    witness.ExpectedStt, witness.ExpectedTime, witness.ExpectedAssembler);
            witness.SameFrame = witness.Tick == GameMain.gameTick && witness.Frame == Time.frameCount;
        }
        catch (Exception)
        {
            // A partial observation is still useful for diagnosis, but cannot authorize reconciliation.
            witness.SameFrame = false;
        }
    }

    private bool TryProveQuarantinedUpgrade(ActionRecord action, out UpgradeReconciliationOutcome outcome,
        out IReadOnlyList<int> ids, out string proofHash, out string rejection)
    {
        outcome = UpgradeReconciliationOutcome.Unproved;
        ids = Array.Empty<int>();
        proofHash = string.Empty;
        rejection = "Upgrade dispatch or same-frame witness is incomplete.";
        var witness = action.UpgradeWitness;
        if (!action.Terminal || action.State != NormalActionStates.OutcomeUnknown
            || witness is null || !witness.SameFrame || witness.Tick != action.StartedAtGameTick
            || !witness.IsCurrentWorld() || witness.Factory.entityCursor > 131072
            || witness.Before is not { } before || witness.After is not { } after
            || witness.PriorTargetIds is null || witness.InventoryBefore is null || witness.InventoryAfter is null
            || action.AfterInventory is null || witness.PackageBefore is null || witness.PackageAfter is null
            || !UpgradeReconciliationPolicy.SameCounts(witness.InventoryBefore, action.BeforeInventory)
            || !UpgradeReconciliationPolicy.SameCounts(witness.InventoryAfter, action.AfterInventory)) return false;

        var destination = LDB.items.Select(action.Plan.UpgradeTargetItemId);
        var candidates = FindUpgradeCandidates(witness, destination);
        var accepted = witness.NativeAccepted == true;
        var current = ObserveUpgradeEntity(action, witness.Factory, after.Entity.ObjectId);
        if (current is null || !candidates.SequenceEqual(witness.ResultCandidates) || OriginalIdConflict(witness, candidates))
        {
            rejection = "The retained upgrade entity identity or candidate set changed.";
            return false;
        }

        outcome = UpgradeReconciliationPolicy.Prove(
            before.Entity, after.Entity, current.Entity, action.Plan.UpgradeTargetItemId,
            witness.Dispatched, witness.NativeAccepted, witness.NativeError.HasValue,
            accepted ? candidates.Count == 1 && candidates[0] == current.Entity.ObjectId && witness.ColliderReadbackReady
                : candidates.Count == 0,
            before.TopologyFailure is null && after.TopologyFailure is null && current.TopologyFailure is null,
            UpgradeCheck.CompareComponentFields(before.Fields, after.Fields) is null
                && UpgradeCheck.CompareComponentFields(after.Fields, current.Fields) is null,
            accepted ? witness.RuntimeFailure is null : before.RuntimeHash == after.RuntimeHash
                && after.RuntimeHash == current.RuntimeHash && before.ComponentId == after.ComponentId,
            after.ComponentId == current.ComponentId,
            witness.InventoryBefore, witness.InventoryAfter, CaptureInventory(witness.Player),
            witness.PackageBefore == witness.PackageAfter,
            witness.PackageAfter == CapturePlayerPackageState(witness.Player));
        if (outcome == UpgradeReconciliationOutcome.Unproved)
        {
            rejection = "Upgrade cargo, topology, runtime or inventory no longer proves a unique settled outcome.";
            return false;
        }

        ids = new[] { current.Entity.ObjectId };
        proofHash = CanonicalStateHash.Combine("quarantine-upgrade-v1", action.SessionId, action.PlanetId,
            action.ActionId, action.BeforeStateHash, witness.Tick, witness.Frame, witness.Dispatched,
            witness.NativeAccepted, witness.NativeError, outcome, current.Entity.ObjectId,
            current.ComponentId, witness.PackageBefore, witness.PackageAfter);
        rejection = string.Empty;
        return true;
    }
}
