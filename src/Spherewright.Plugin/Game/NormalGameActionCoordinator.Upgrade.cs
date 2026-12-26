using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Players;
using Spherewright.Contracts.Sessions;
using UnityEngine;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    public GameCallResult<PreparedNormalAction> PrepareUpgradeOnMainThread(
        string? sessionId, PrepareUpgradeRequest request)
    {
        var common = ValidatePrepareCommon(sessionId, request.PlanetId, request.StateHashVersion);
        if (common.Error is not null) return GameCallResult<PreparedNormalAction>.Failed(common.Error);
        if (_actions.ActiveValues.Any(a => !a.Terminal && BuildingUpgradePolicy.BlocksConcurrentAction(a.ActionKind)))
            return GameCallResult<PreparedNormalAction>.Failed(UpgradeError(BridgeErrorCodes.PlayerBusy, "Wait for conflicting accepted actions to reach terminal before upgrading."));
        if (request.ObjectId <= 0 || request.ExpectedRecipeId < 0 || request.ExpectedFilterItemId < 0
            || string.IsNullOrWhiteSpace(request.ExpectedEndpointStateHash)
            || string.IsNullOrWhiteSpace(request.ExpectedPlayerStateHash))
            return InvalidPlan("Upgrade requires a positive inspected entity, its recipe/endpoint and fresh player hash.");
        var player = _reader.GetPlayerStateOnMainThread(sessionId, new LocalPlanetRequest { PlanetId = request.PlanetId });
        if (!player.Success || player.Value is null) return GameCallResult<PreparedNormalAction>.Failed(player.Error!);
        if (!MatchesOrdinaryPlayerInspection(request.ExpectedPlayerStateHash, player.Value, forUpgrade: true))
            return StalePlan("The upgrade player binding changed after inspection.");
        var target = _reader.InspectFactoryEntityOnMainThread(sessionId,
            new InspectFactoryEntityRequest { PlanetId = request.PlanetId, ObjectId = request.ObjectId });
        if (!target.Success || target.Value is null) return GameCallResult<PreparedNormalAction>.Failed(target.Error!);
        if (target.Value.EndpointStateHash != request.ExpectedEndpointStateHash || target.Value.RecipeId != request.ExpectedRecipeId
            || (target.Value.FilterItemId ?? 0) != request.ExpectedFilterItemId)
            return StalePlan("Upgrade target identity, pose, connections or recipe changed after inspection.");
        var error = ValidateUpgradeTarget(player.Value, target.Value, request.TargetItemId);
        if (error is not null) return GameCallResult<PreparedNormalAction>.Failed(error);
        var binding = CaptureUpgradeBinding(target.Value);
        var playerHash = CanonicalStateHash.UpgradePlayer(player.Value);
        var plan = NormalActionPlanPayload.Upgrade(sessionId!, request.PlanetId, playerHash, binding,
            request.ObjectId, target.Value.ItemId, request.TargetItemId, common.Session!.Revision);
        var result = AddPreparedPlan(plan, common.Session, 1,
            "One native DoUpgradeObject call consumes a higher-grade device and refunds the old one; immediate readback proves identity, recipe/filter, cargo and reciprocal connections. Assemblers reset current/extra production progress; Mk.I to Mk.II sorters retain the native cycle fraction. No downgrade or batch upgrade.");
        if (result.Value is not null)
        {
            result.Value.TargetObjectId = request.ObjectId;
            result.Value.ItemBudget.Add(new ActionItemBudget { ItemId = request.TargetItemId,
                Name = LDB.items.Select(request.TargetItemId).name, Count = 1, Direction = "consume" });
            result.Value.ItemBudget.Add(new ActionItemBudget { ItemId = target.Value.ItemId,
                Name = target.Value.Name, Count = 1, Direction = "upgrade-refund" });
        }
        return result;
    }

    private BridgeError? RevalidateUpgradeOnMainThread(NormalActionPlanPayload plan)
    {
        if (_actions.ActiveValues.Any(a => !a.Terminal && BuildingUpgradePolicy.BlocksConcurrentAction(a.ActionKind)))
            return UpgradeError(BridgeErrorCodes.PlayerBusy, "A conflicting accepted action is still active; prepare again after it is terminal.");
        if (_sessions.CaptureOnMainThread().Revision != plan.UpgradeRevision)
            return Stale("Revision changed after upgrade prepare; inspect and prepare again.");
        var player = _reader.GetPlayerStateOnMainThread(plan.SessionId, new LocalPlanetRequest { PlanetId = plan.PlanetId });
        if (!player.Success || player.Value is null) return player.Error;
        if (CanonicalStateHash.UpgradePlayer(player.Value) != plan.PlayerStateHash)
            return Stale("Upgrade player posture or build reach changed.");
        var target = _reader.InspectFactoryEntityOnMainThread(plan.SessionId,
            new InspectFactoryEntityRequest { PlanetId = plan.PlanetId, ObjectId = plan.EntityId });
        if (!target.Success || target.Value is null) return target.Error;
        var error = ValidateUpgradeTarget(player.Value, target.Value, plan.UpgradeTargetItemId);
        if (error is not null) return error;
        return target.Value.ItemId == plan.BuildingItemId
            && CaptureUpgradeBinding(target.Value) == plan.FactoryStateHash
            ? null : Stale("Upgrade identity, connections, recipe or acceleration mode changed.");
    }

    private static BridgeError? ValidateUpgradeTarget(PlayerStateSnapshot player, FactoryEntitySnapshot target, int targetItemId)
    {
        var source = LDB.items.Select(target.ItemId);
        var destination = LDB.items.Select(targetItemId);
        var isAssembler = target.ComponentKind == "assembler";
        if (target.ObjectKind != FactoryObjectKinds.Entity || (!isAssembler && target.ComponentKind != "inserter")
            || source?.prefabDesc is null || destination?.prefabDesc is null)
            return UpgradeError(BridgeErrorCodes.InvalidRequest, "Only completed Native-supported assemblers, the exact chemically compatible 2309→2317 pair when Native confirms it, and Mk.I to Mk.II sorters are supported.");
        var nativeFamily = source.canUpgrade && source.Upgrades is not null && destination.Upgrades is not null
            && source.Upgrades.SequenceEqual(destination.Upgrades) && destination.IsUpgradeOf(source)
            && source.GetGradeItem(destination.Grade)?.ID == destination.ID
            && (isAssembler
                ? source.prefabDesc.isAssembler && destination.prefabDesc.isAssembler
                    && source.prefabDesc.assemblerRecipeType == destination.prefabDesc.assemblerRecipeType
                : source.prefabDesc.isInserter && destination.prefabDesc.isInserter
                    && source.Grade == 1 && destination.Grade == 2);
        if (source.ID == 2309 && destination.ID == 2317)
            nativeFamily &= BuildingUpgradePolicy.HasChemicalPlantNativeTypeEvidence(source.ID, destination.ID,
                source.prefabDesc.isAssembler, (int)source.prefabDesc.assemblerRecipeType,
                destination.prefabDesc.isAssembler, (int)destination.prefabDesc.assemblerRecipeType,
                (int)ERecipeType.Chemical);
        var available = player.Inventory.Where(i => i.ItemId == targetItemId).Sum(i => i.Count)
            + (player.InHandItem?.ItemId == targetItemId ? player.InHandItem.Count : 0);
        var code = BuildingUpgradePolicy.Validate(source.ID, destination.ID, nativeFamily,
            source.Grade, destination.Grade, GameMain.history.ItemUnlocked(destination.ID), available,
            player.InventorySlotCount - player.InventoryOccupiedSlotCount);
        if (code is not null) return UpgradeError(code, "Upgrade requires a supported unlocked higher native family grade, one new building item and one empty refund slot.");
        var nativePlayer = GameMain.mainPlayer;
        if (!OrdinaryActionInspection.CanUpgrade(player, HasConflictingNativePlayerOrder(nativePlayer),
                nativePlayer.controller.cmd.type == ECommand.Build))
            return UpgradeError(BridgeErrorCodes.PlayerBusy,
                "Upgrade requires a settled living Walk player with no competing order or active manual build tool.");
        if (Vector3.Distance(ToVector(player.Position), ToVector(target.Position)) > player.BuildArea)
            return UpgradeError(BridgeErrorCodes.TargetOutOfRange, "Upgrade target is outside the native build area.");
        var factory = GameMain.data.localLoadedPlanetFactory;
        if (factory?.factorySystem is null || factory.planet?.physics is null || factory.entityCursor > 131072)
            return UpgradeError(BridgeErrorCodes.ServerBusy, "Upgrade factory or bounded identity readback is unavailable.");
        if (isAssembler)
        {
            var id = factory.entityPool[target.ObjectId].assemblerId;
            if (id <= 0 || id >= factory.factorySystem.assemblerCursor
                || id >= factory.factorySystem.assemblerPool.Length
                || factory.factorySystem.assemblerPool[id].id != id
                || factory.factorySystem.assemblerPool[id].entityId != target.ObjectId)
                return UpgradeError(BridgeErrorCodes.TargetIdentityMismatch, "Upgrade assembler component identity is not proven.");
            if (!TryProjectAssemblerUpgrade(factory.factorySystem.assemblerPool[id], destination, out _))
                return UpgradeError(BridgeErrorCodes.PlayerBusy,
                    "Upgrade needs provable native assembler timing. A paid cycle at zero progress must advance first.");
        }
        else
        {
            var id = factory.entityPool[target.ObjectId].inserterId;
            if (id <= 0 || id >= factory.factorySystem.inserterCursor
                || id >= factory.factorySystem.inserterPool.Length || id >= factory.factorySystem.inserterPosePool.Length)
                return UpgradeError(BridgeErrorCodes.TargetIdentityMismatch, "Upgrade sorter component is unavailable.");
            var inserter = factory.factorySystem.inserterPool[id];
            if (inserter.id != id || inserter.entityId != target.ObjectId || inserter.grade != 1
                || inserter.pickTarget <= 0 || inserter.insertTarget <= 0
                || !BuildingUpgradePolicy.TryGetBasicInserterTiming(inserter.stt, inserter.time,
                    source.prefabDesc.inserterSTT, destination.prefabDesc.inserterSTT, out _, out _))
                return UpgradeError(BridgeErrorCodes.BuildConnectionInvalid, "Mk.I sorter needs proven completed endpoints and a normal one-to-three-cell cycle.");
        }
        if (target.RecipeId > 0 && (!GameMain.history.RecipeUnlocked(target.RecipeId)
            || LDB.recipes.Select(target.RecipeId)?.Type != destination.prefabDesc.assemblerRecipeType))
            return UpgradeError(BridgeErrorCodes.RecipeNotSupportedByBuilding, "Current recipe must remain unlocked and valid for the higher-grade device.");
        return VerifyUpgradeConnections(factory, target) ? null
            : UpgradeError(BridgeErrorCodes.BuildConnectionInvalid, "Both ends of every existing connection must agree before upgrading.");
    }

    private static BridgeError UpgradeError(string code, string message) => BridgeError.Create(code, message,
        false, "Fresh read the player, target and runtime catalog; resolve the blocker before preparing again.");

    private static bool VerifyUpgradeConnections(PlanetFactory factory, FactoryEntitySnapshot target) =>
        UpgradeConnectionFailure(factory, target) is null;

    private static UpgradeFailureReadback? UpgradeConnectionFailure(PlanetFactory factory, FactoryEntitySnapshot target)
    {
        var check = new UpgradeCheck(UpgradeFailureStages.Topology);
        check.Equal("completeInserterEndpoints", true, target.ComponentKind != "inserter"
            || BuildingUpgradePolicy.HasCompleteInserterConnections(target));
        foreach (var connection in target.Connections)
        {
            var valid = connection.OtherObjectId > 0 && connection.OtherObjectId < factory.entityCursor
                && connection.OtherObjectId < factory.entityPool.Length && connection.OtherSlot >= 0
                && connection.OtherSlot < 16 && factory.entityPool[connection.OtherObjectId].id == connection.OtherObjectId;
            check.Equal($"reverse[{connection.Slot}].endpointAvailable", true, valid);
            if (!valid) continue;
            factory.ReadObjectConn(connection.OtherObjectId, connection.OtherSlot, out var output, out var other, out var slot);
            UpgradeCheck.CheckReverseConnection(check, connection, target.ObjectId, other, slot, output);
        }
        return check.Failure;
    }

    private static void RequireUpgradeProof(UpgradeFailureReadback? failure)
    {
        if (failure is not null) throw new UpgradeProofException(failure);
    }

    private sealed class UpgradeProofException : InvalidOperationException
    {
        public UpgradeProofException(UpgradeFailureReadback failure) : base(failure.Stage) => Failure = failure;
        public UpgradeFailureReadback Failure { get; }
    }

    private void ExecuteUpgradeOnMainThread(ActionRecord action)
    {
        var player = GameMain.mainPlayer;
        var world = GameMain.data;
        var factory = world.localLoadedPlanetFactory;
        var witness = new UpgradeWitness(factory, player, world);
        action.UpgradeWitness = witness;
        var destination = LDB.items.Select(action.Plan.UpgradeTargetItemId);
        try
        {
            witness.Before = ObserveUpgradeEntity(action, factory, action.Plan.EntityId);
            RequireUpgradeProof(UpgradeCheck.CheckReadback(beforeCall: true, witness.Before is not null));
            var source = witness.Before!;
            var entity = source.Entity;
            witness.InventoryBefore = CaptureInventory(player);
            witness.PackageBefore = CapturePlayerPackageState(player);
            witness.PriorTargetIds = new HashSet<int>();
            for (var id = 1; id < factory.entityCursor && id < factory.entityPool.Length; id++)
                if (factory.entityPool[id].id == id && factory.entityPool[id].protoId == destination.ID)
                    witness.PriorTargetIds.Add(id);
            RequireUpgradeProof(source.TopologyFailure);
            if (entity.ComponentKind == "assembler")
            {
                var assembler = factory.factorySystem.assemblerPool[source.ComponentId];
                var timing = new UpgradeCheck(UpgradeFailureStages.Runtime);
                timing.Equal("preUpgradeAssemblerTimingProvable", true,
                    TryProjectAssemblerUpgrade(assembler, destination, out var expectedAssembler));
                RequireUpgradeProof(timing.Failure);
                witness.ExpectedAssembler = expectedAssembler;
            }
            else
            {
                var inserter = factory.factorySystem.inserterPool[source.ComponentId];
                var timing = new UpgradeCheck(UpgradeFailureStages.SorterTiming);
                timing.Equal("nativeCycleProvable", true, BuildingUpgradePolicy.TryGetBasicInserterTiming(inserter.stt, inserter.time,
                    LDB.items.Select(entity.ItemId).prefabDesc.inserterSTT, destination.prefabDesc.inserterSTT,
                    out var expectedStt, out var expectedTime));
                RequireUpgradeProof(timing.Failure);
                witness.ExpectedStt = expectedStt;
                witness.ExpectedTime = expectedTime;
            }

            var dispatch = player.controller.actionBuild;
            witness.Dispatched = true;
            witness.NativeAccepted = dispatch.DoUpgradeObject(entity.ObjectId, destination.Grade, 0, out var error);
            witness.NativeError = error;
            if (witness.NativeAccepted == true)
            {
                factory.planet.physics.SetPlanetPhysicsColliderDirty();
                witness.ColliderReadbackReady = true;
            }
        }
        finally
        {
            ObserveUpgradeAfter(action, witness, destination);
        }
        RequireUpgradeProof(UpgradeCheck.CheckNativeReturn(witness.NativeAccepted == true, witness.NativeError.GetValueOrDefault()));
        RequireUpgradeProof(UpgradeCheck.CheckTarget(witness.ResultCandidates.Count, witness.OriginalIdConflict));
        RequireUpgradeProof(UpgradeCheck.CheckReadback(beforeCall: false, witness.SameFrame && witness.After is not null));
        var before = witness.Before!.Entity;
        var after = witness.After!.Entity;
        var isAssembler = before.ComponentKind == "assembler";
        RequireUpgradeProof(BuildingUpgradePolicy.PreservationFailure(before, after, destination.ID));
        RequireUpgradeProof(UpgradeCheck.CompareComponentFields(witness.Before.Fields, witness.After.Fields));
        RequireUpgradeProof(witness.After.TopologyFailure);
        RequireUpgradeProof(witness.RuntimeFailure);
        RequireUpgradeProof(BuildingUpgradePolicy.InventoryFailure(action.BeforeInventory,
            witness.InventoryAfter!, before.ItemId, destination.ID));
        action.TargetObjectId = after.ObjectId;
        action.TargetObjectIds = new List<int> { after.ObjectId };
        action.TargetItemId = destination.ID;
        action.UpgradeReadback = CreateUpgradeReadback(before, after, witness.Tick);
        Complete(action, $"Native upgrade {before.ObjectId} → {after.ObjectId} verified: one new device consumed, old device refunded; recipe/filter, cargo and both connection ends preserved. "
            + (isAssembler ? "Native production progress reset to zero." : "Native sorter cycle fraction and new span timing verified."));
        action.UpgradeWitness = null;
    }

    private static UpgradeReadback CreateUpgradeReadback(FactoryEntitySnapshot before, FactoryEntitySnapshot after, long tick)
    {
        var isAssembler = before.ComponentKind == "assembler";
        return new UpgradeReadback
        {
            CapturedAtGameTick = tick, SourceObjectId = before.ObjectId, ResultObjectId = after.ObjectId,
            SourceItemId = before.ItemId, TargetItemId = after.ItemId, RecipeId = after.RecipeId,
            FilterItemId = after.FilterItemId ?? 0, VerifiedConnectionCount = after.Connections.Count,
            NativeTimingPolicy = isAssembler ? "assembler_progress_reset" : "basic_sorter_cycle_fraction_retained",
            ProgressBefore = before.Progress, ProgressAfter = after.Progress,
            ProgressRequiredBefore = before.ProgressRequired, ProgressRequiredAfter = after.ProgressRequired,
            BuffersBefore = before.Buffers.ToList(), BuffersAfter = after.Buffers.ToList(),
        };
    }

    private static string CaptureUpgradeBinding(FactoryEntitySnapshot target)
    {
        var factory = GameMain.data.localLoadedPlanetFactory;
        var entity = factory.entityPool[target.ObjectId];
        var binding = BuildingUpgradePolicy.BindingHash(target,
            target.ComponentKind == "assembler" && factory.factorySystem.assemblerPool[entity.assemblerId].forceAccMode);
        if (target.ComponentKind != "inserter") return binding;
        var inserter = factory.factorySystem.inserterPool[entity.inserterId];
        return CanonicalStateHash.Combine("upgrade-sorter-binding-v1", binding, inserter.stt,
            inserter.pickOffset, inserter.insertOffset,
            CaptureUpgradeInserterPose(factory.factorySystem.inserterPosePool[entity.inserterId]));
    }

    private static Dictionary<string, object> CaptureUpgradeData(PlanetFactory factory, FactoryEntitySnapshot target)
    {
        var entity = factory.entityPool[target.ObjectId];
        if (target.ComponentKind == "assembler")
        {
            var assembler = factory.factorySystem.assemblerPool[entity.assemblerId];
            return new Dictionary<string, object>
            {
                ["recipeId"] = assembler.recipeId, ["forceAccMode"] = assembler.forceAccMode,
                ["recipeType"] = assembler.recipeType, ["incUsed"] = assembler.incUsed,
                ["cycleCount"] = assembler.cycleCount, ["extraCycleCount"] = assembler.extraCycleCount,
                ["extraPowerRatio"] = assembler.extraPowerRatio,
                ["served"] = CopyUpgradeBuffer(assembler.served), ["incServed"] = CopyUpgradeBuffer(assembler.incServed),
                ["needs"] = CopyUpgradeBuffer(assembler.needs), ["produced"] = CopyUpgradeBuffer(assembler.produced),
            };
        }
        var inserter = factory.factorySystem.inserterPool[entity.inserterId];
        return new Dictionary<string, object>
        {
            ["stage"] = inserter.stage, ["careNeeds"] = inserter.careNeeds, ["pickTarget"] = inserter.pickTarget,
            ["insertTarget"] = inserter.insertTarget, ["pickTargetTypedId"] = inserter.pickTargetTypedId,
            ["insertTargetTypedId"] = inserter.insertTargetTypedId, ["filter"] = inserter.filter,
            ["itemId"] = inserter.itemId, ["stackCount"] = inserter.stackCount, ["itemCount"] = inserter.itemCount,
            ["itemInc"] = inserter.itemInc, ["pickOffset"] = inserter.pickOffset, ["insertOffset"] = inserter.insertOffset,
            ["requireEnergy"] = inserter.requireEnergy,
            ["inserterPoseHash"] = CaptureUpgradeInserterPose(factory.factorySystem.inserterPosePool[entity.inserterId]),
        };
    }

    private static int[] CopyUpgradeBuffer(int[]? buffer) => buffer is null ? Array.Empty<int>() : (int[])buffer.Clone();

    private static string CaptureUpgradeInserterPose(InserterPose pose) =>
        CanonicalStateHash.Combine("upgrade-sorter-pose-v1", pose.pos2.x, pose.pos2.y, pose.pos2.z,
            pose.rot2.x, pose.rot2.y, pose.rot2.z, pose.rot2.w, pose.t1, pose.t2);

    private static UpgradeFailureReadback? UpgradeRuntimeFailure(PlanetFactory factory, FactoryEntitySnapshot target,
        ItemProto destination, int expectedStt, int expectedTime, AssemblerUpgradeRuntime expectedAssembler)
    {
        var entity = factory.entityPool[target.ObjectId];
        var check = new UpgradeCheck(UpgradeFailureStages.Runtime);
        var consumerAvailable = entity.powerConId > 0 && entity.powerConId < factory.powerSystem.consumerPool.Length;
        check.Equal("powerConsumerAvailable", true, consumerAvailable);
        if (consumerAvailable)
        {
            var consumer = factory.powerSystem.consumerPool[entity.powerConId];
            check.Equal("consumer.id", entity.powerConId, consumer.id);
            check.Equal("consumer.entityId", target.ObjectId, consumer.entityId);
            check.Equal("consumer.idleEnergyPerTick", destination.prefabDesc.idleEnergyPerTick, consumer.idleEnergyPerTick);
            check.Equal("consumer.workEnergyPerTick", destination.prefabDesc.workEnergyPerTick, consumer.workEnergyPerTick);
        }
        if (target.ComponentKind == "assembler")
        {
            var assembler = factory.factorySystem.assemblerPool[entity.assemblerId];
            expectedAssembler.Check(check, CaptureAssemblerUpgradeRuntime(assembler));
        }
        else
        {
            var inserter = factory.factorySystem.inserterPool[entity.inserterId];
            check.Equal("stt", expectedStt, inserter.stt);
            check.Equal("time", expectedTime, inserter.time);
            check.Equal("grade", 2, (int)inserter.grade);
            check.Equal("canStack", destination.prefabDesc.inserterCanStack, inserter.canStack);
            check.Equal("bidirectional", false, inserter.bidirectional);
            check.Equal("stackInput", 1, (int)inserter.stackInput);
            check.Equal("stackOutput", 1, (int)inserter.stackOutput);
            check.Equal("delay", 0, inserter.delay);
        }
        return check.Failure;
    }

    private static AssemblerUpgradeRuntime CaptureAssemblerUpgradeRuntime(AssemblerComponent assembler) =>
        new AssemblerUpgradeRuntime(assembler.speed, assembler.speedOverride, assembler.extraSpeed,
            assembler.replicating, assembler.time, assembler.extraTime);

    private static bool TryProjectAssemblerUpgrade(AssemblerComponent assembler, ItemProto destination,
        out AssemblerUpgradeRuntime expected) =>
        AssemblerUpgradeRuntime.TryProject(CaptureAssemblerUpgradeRuntime(assembler),
            destination.prefabDesc.assemblerSpeed, assembler.extraPowerRatio, assembler.recipeExecuteData?.productive,
            assembler.forceAccMode, Cargo.powerTable, Cargo.incTableMilli, Cargo.accTableMilli, out expected);

    private sealed partial class NormalActionPlanPayload
    {
        public int UpgradeTargetItemId { get; private set; }
        public long UpgradeRevision { get; private set; }

        public static NormalActionPlanPayload Upgrade(string sessionId, int planetId, string playerHash,
            string binding, int objectId, int sourceItemId, int targetItemId, long revision) => new NormalActionPlanPayload
        {
            ActionKind = NormalActionKinds.Upgrade, SessionId = sessionId, PlanetId = planetId,
            PlayerStateHash = playerHash, FactoryStateHash = binding, EntityId = objectId,
            BuildingItemId = sourceItemId, UpgradeTargetItemId = targetItemId, UpgradeRevision = revision, Count = 1,
            ExpectedStateHash = CanonicalStateHash.Combine("upgrade-v1", sessionId, planetId, revision,
                playerHash, binding, targetItemId),
        };
    }
}
