using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Sessions;
using UnityEngine;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private sealed class DistributorCourierBinding
    {
        internal PlanetFactory Factory = null!;
        internal Player Player = null!;
        internal StorageComponent Package = null!;
        internal DispenserComponent Distributor = null!;
        internal NativeStackSnapshot Stack = null!;
        internal NativeDispenserSnapshot State = null!;
    }

    private sealed partial class NormalActionPlanPayload
    {
        public DistributorCourierBinding? DistributorCouriers { get; set; }
    }

    private GameCallResult<PreparedNormalAction> PrepareDistributorCourierSupply(string? sessionId, PrepareTransferRequest request)
    {
        var common = ValidatePrepareCommon(sessionId, request.PlanetId, request.StateHashVersion);
        if (common.Error is not null) return GameCallResult<PreparedNormalAction>.Failed(common.Error);
        if (request.StorageEntityId <= 0 || request.ItemId != DistributorCourierSupplyPolicy.CourierItemId || request.Count <= 0)
            return InvalidPlan("Courier supply requires one completed distributor, item 5003 and an exact positive count.");
        var player = _reader.GetPlayerStateOnMainThread(sessionId, new LocalPlanetRequest { PlanetId = request.PlanetId });
        if (!player.Success || player.Value is null) return GameCallResult<PreparedNormalAction>.Failed(player.Error!);
        var binding = ReadDistributorCourierBinding(sessionId, request.PlanetId, request.StorageEntityId);
        if (binding is null) return NotReadyPlan("The exact local distributor and its reachable storage attachment are unavailable.");
        if (player.Value.StateHash != request.ExpectedPlayerStateHash || binding.Stack.StateHash != request.ExpectedStorageStateHash)
            return StalePlan("The exact player or distributor stack changed after inspection.");
        if (!AllowsNativeCourierSupply(binding, request.Count))
            return InvalidPlan("The count must match the Native fill for the current zero-inc package stock and vacant courier capacity.");

        var playerHash = CanonicalStateHash.PlayerAction(player.Value);
        var hash = DistributorCourierFingerprint(binding, playerHash, request.Count);
        var payload = NormalActionPlanPayload.Transfer(_sessions.SessionId!, request.PlanetId, hash, playerHash,
            binding.Stack.StateHash, request.StorageEntityId, request.Direction, request.ItemId, request.Count);
        payload.DistributorCouriers = binding;
        var prepared = AddPreparedPlan(payload, common.Session!, 1,
            "A single Native courier fill consumes the exact package count and restores the original auto-replenish setting.");
        if (prepared.Success && prepared.Value is { } plan)
        {
            plan.DestinationObjectId = request.StorageEntityId;
            plan.DistributorCourierSupply = new()
            {
                EvidenceVersion = DistributorCourierSupplyPolicy.EvidenceVersion,
                EntityId = request.StorageEntityId, Count = request.Count, StackStateHash = binding.Stack.StateHash,
                IdleCouriersBefore = binding.State.IdleCouriers, WorkingCouriersBefore = binding.State.WorkingCouriers,
                CourierCapacity = binding.State.CourierCapacity, NativeOperation = DistributorCourierSupplyPolicy.NativeOperation,
            };
            plan.ItemBudget.Add(new() { ItemId = request.ItemId, Count = request.Count, Direction = request.Direction });
        }
        return prepared;
    }

    private DistributorCourierBinding? ReadDistributorCourierBinding(string? sessionId, int planetId, int entityId)
    {
        var factory = GameMain.localPlanet?.factory;
        var player = GameMain.mainPlayer;
        var package = player?.package;
        if (factory?.transport is not { dispenserPool: not null } transport || factory.entityPool is null
            || player?.mecha is null || package?.grids is null
            || !ReferenceEquals(player.factory, factory) || package.size < 1 || package.size > package.grids.Length
            || GameMain.data is not { guideRunning: false } || entityId <= 0
            || entityId >= factory.entityCursor || entityId >= factory.entityPool.Length)
            return null;
        var entity = factory.entityPool[entityId];
        if (entity.id != entityId || entity.protoId != 2107 || entity.stationId != 0
            || Vector3.Distance(player.position, entity.pos) > player.mecha.buildArea)
            return null;
        var inspected = _reader.InspectFactoryEntityOnMainThread(sessionId,
            new InspectFactoryEntityRequest { PlanetId = planetId, ObjectId = entityId });
        if (!inspected.Success || inspected.Value?.Stack is not { Complete: true, State: "observed" } stack)
            return null;
        var attachment = stack.Attachments.SingleOrDefault(candidate => candidate.Entity.ObjectId == entityId);
        if (attachment is null || attachment.ParentObjectId != stack.TopObjectId) return null;
        var id = entity.dispenserId;
        if (id <= 0 || id >= transport.dispenserCursor || id >= transport.dispenserPool.Length
            || transport.dispenserPool[id] is not { } distributor || distributor.id != id || distributor.entityId != entityId
            || distributor.storage is null || distributor.storage.id != attachment.Dispenser.StorageId
            || attachment.Dispenser.ComponentId != id)
            return null;
        return new() { Factory = factory, Player = player, Package = package, Distributor = distributor,
            Stack = stack, State = attachment.Dispenser };
    }

    private bool AllowsNativeCourierSupply(DistributorCourierBinding binding, int count)
    {
        var player = binding.Player;
        var packageCount = binding.Package.GetItemCount(DistributorCourierSupplyPolicy.CourierItemId, out var inc);
        return player.inhandItemId == 0 && player.inhandItemCount == 0 && player.inhandItemInc == 0
            && (_flightCheckpoints.VoyagerJourney is not { } journey || IsVoyagerJourneyClosed(journey))
            && DistributorCourierSupplyPolicy.CountMatchesNativeFill(count, packageCount, inc,
                binding.State.IdleCouriers, binding.State.WorkingCouriers, binding.State.CourierCapacity);
    }

    private static string DistributorCourierFingerprint(DistributorCourierBinding binding, string playerHash, int count)
        => CanonicalStateHash.Combine("distributor-courier-supply-v1", playerHash, binding.Stack.StateHash, count,
            binding.State.ComponentId, binding.State.CourierCapacity, binding.State.IdleCouriers, binding.State.WorkingCouriers);

    private BridgeError? RevalidateDistributorCourierSupply(NormalActionPlanPayload plan)
        => RevalidateDistributorCourierSupply(plan, out _);

    private BridgeError? RevalidateDistributorCourierSupply(NormalActionPlanPayload plan, out DistributorCourierBinding? binding)
    {
        binding = ReadDistributorCourierBinding(plan.SessionId, plan.PlanetId, plan.TransferStorageEntityId);
        if (binding is null || plan.DistributorCouriers is not { } original || !SameDistributorBinding(original, binding)
            || !AllowsNativeCourierSupply(binding, plan.Count))
            return Stale("The bound distributor, exact package supply or vacant courier capacity changed.");
        var player = _reader.GetPlayerStateOnMainThread(plan.SessionId, new LocalPlanetRequest { PlanetId = plan.PlanetId });
        if (!player.Success || player.Value is null) return player.Error;
        var playerHash = CanonicalStateHash.PlayerAction(player.Value);
        return DistributorCourierFingerprint(binding, playerHash, plan.Count) == plan.ExpectedStateHash
            ? null : Stale("The bound player, stack settings or Native courier counts changed after preparation.");
    }

    private static bool SameDistributorBinding(DistributorCourierBinding before, DistributorCourierBinding after)
        => SameNativeDistributor(before, after) && before.Stack.StateHash == after.Stack.StateHash;

    private static bool SameNativeDistributor(DistributorCourierBinding before, DistributorCourierBinding after)
        => ReferenceEquals(before.Factory, after.Factory) && ReferenceEquals(before.Player, after.Player)
           && ReferenceEquals(before.Package, after.Package) && ReferenceEquals(before.Distributor, after.Distributor);

    private void ExecuteDistributorCourierSupply(ActionRecord action)
    {
        var plan = action.Plan;
        var error = RevalidateDistributorCourierSupply(plan, out var before);
        if (error is not null || before is null)
            throw new InvalidOperationException(error?.Message ?? "The Native distributor binding is unavailable.");
        var expectedPackage = ProductionResetPackage(before.Package);
        var initialCourierStock = expectedPackage[plan.TransferItemId].Count;
        if (initialCourierStock == plan.Count) expectedPackage.Remove(plan.TransferItemId);
        else expectedPackage[plan.TransferItemId] = (initialCourierStock - plan.Count, 0);
        var layers = before.Stack.Layers.Select(layer => layer.ObjectId).ToArray();
        var storageBefore = _reader.CaptureNativeStackContents(before.Factory, layers);

        // The ordinary dispenser UI enables this setting and uses the same factory operation.
        // Restore the original checkbox even if the Native call fails after changing inventory.
        try
        {
            before.Distributor.courierAutoReplenish = true;
            before.Factory.EntityAutoReplenishIfNeeded(plan.TransferStorageEntityId, Vector2.zero);
        }
        finally
        {
            before.Distributor.courierAutoReplenish = before.State.AutoReplenishCouriers;
        }

        var after = ReadDistributorCourierBinding(plan.SessionId, plan.PlanetId, plan.TransferStorageEntityId);
        if (after is null || !SameDistributorBinding(before, after)
            || after.State.IdleCouriers != before.State.IdleCouriers + plan.Count
            || after.State.WorkingCouriers != before.State.WorkingCouriers || after.State.CourierCapacity != before.State.CourierCapacity
            || after.State.Energy != before.State.Energy || after.State.HeldItemCount != before.State.HeldItemCount
            || !SameCourierCargo(before.State.HeldCargo, after.State.HeldCargo)
            || !SameCourierCargo(before.State.CourierCargo, after.State.CourierCargo)
            || !SameNativePackageContents(expectedPackage, ProductionResetPackage(after.Package))
            || _reader.CaptureNativeStackContents(after.Factory, layers) != storageBefore)
            throw new InvalidOperationException("Exact Native idle-courier, package and storage conservation was not proved. Retain the original action.");

        action.TargetObjectId = plan.TransferStorageEntityId;
        action.TargetItemId = plan.TransferItemId;
        action.BeforeTargetAmount = before.State.IdleCouriers;
        action.AfterTargetAmount = after.State.IdleCouriers;
        action.AfterStateHash = CanonicalStateHash.Combine("distributor-courier-supply-completed-v1",
            plan.ExpectedStateHash, action.AfterTargetAmount, initialCourierStock - plan.Count);
        Complete(action, "Native courier fill conserved the exact package debit and idle courier increase. The original settings, storage and other cargo were preserved.");
    }

    private static bool SameCourierCargo(IEnumerable<FactoryBufferSnapshot> before, IEnumerable<FactoryBufferSnapshot> after)
        => before.Select(row => (row.Role, row.ItemId, row.Count, row.Inc))
            .SequenceEqual(after.Select(row => (row.Role, row.ItemId, row.Count, row.Inc)));
}
