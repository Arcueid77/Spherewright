using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Transport;
using UnityEngine;
using Spherewright.Plugin.Hosting;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private sealed class ProductionSlotBinding
    {
        internal Player Player = null!;
        internal PlanetFactory Factory = null!;
        internal StorageComponent Package = null!;
        internal EntityData[] Entities = null!;
        internal Array Pool = null!;
        internal int ComponentId;
        internal object? Recipe;
        internal ProductionSlotPlan Slot = null!;
    }

    private sealed partial class NormalActionPlanPayload
    {
        public ProductionSlotBinding? ProductionSlot { get; set; }
    }

    private string? BindProductionSlot(FactoryEntitySnapshot entity, string direction, int itemId, int count,
        out ProductionSlotBinding? binding)
    {
        binding = null;
        var player = GameMain.mainPlayer;
        var factory = GameMain.localPlanet?.factory;
        var id = entity.ObjectId;
        var output = direction == TransferDirections.ProductToPlayer;
        var byteRef = typeof(byte).MakeByRefType();
        if (output)
            NativeCompatibility.RequireMethod(typeof(PlanetFactory), "PickFrom", false, typeof(int),
                typeof(int), typeof(int), typeof(int), typeof(int[]), byteRef, byteRef);
        else
            NativeCompatibility.RequireMethod(typeof(PlanetFactory), "InsertInto", false, typeof(int),
                typeof(int), typeof(int), typeof(int), typeof(byte), typeof(byte), byteRef);
        if (!ProductionSlotPolicy.IsDirection(direction) || count is < 1 or > 100 || itemId <= 0
            || LDB.items.Select(itemId) is not { StackSize: > 0 }
            || player?.mecha is null || player.package?.grids is null || player.package.size is < 1 or > 4096
            || player.package.size > player.package.grids.Length || player.package.bans < 0
            || player.package.bans > player.package.size || ReferenceEquals(player.package, player.mecha.reactorStorage)
            || player.inhandItemId != 0 || player.inhandItemCount != 0 || player.inhandItemInc != 0
            || factory?.factorySystem is not { } fs || !ReferenceEquals(factory, player.factory)
            || id <= 0 || id >= factory.entityCursor || id >= factory.entityPool.Length
            || factory.entityMutexs is null || id >= factory.entityMutexs.Length || factory.entityMutexs[id] is null
            || factory.entityNeeds is null || id >= factory.entityNeeds.Length || (!output && factory.entityNeeds[id] is null))
            return "A live machine, an empty hand, an ordinary package and 1 to 100 known items are required.";

        ref var e = ref factory.entityPool[id];
        if (e.id != id || e.protoId != entity.ItemId || e.beltId != 0 || e.ejectorId != 0 || e.siloId != 0
            || e.storageId != 0 || e.stationId != 0 || !(Vector3.Distance(player.position, e.pos) <= player.mecha.buildArea))
            return "An unambiguous local production device within build range is required.";
        var journey = _flightCheckpoints.VoyagerJourney;
        if (journey is not null && !IsVoyagerJourneyClosed(journey))
            return "Production slot transfers require a closed flight journey.";

        var b = new ProductionSlotBinding { Player = player, Factory = factory, Package = player.package, Entities = factory.entityPool };
        var techId = 0;
        int[]? items;
        int[]? counts;
        int[]? points = null;
        if (output && e.assemblerId > 0 && e.labId == 0 && e.assemblerId < fs.assemblerCursor
            && e.assemblerId < fs.assemblerPool.Length && LDB.items.Select(e.protoId)?.prefabDesc?.isAssembler == true)
        {
            var machine = fs.assemblerPool[e.assemblerId];
            if (machine.id != e.assemblerId || machine.entityId != id || machine.pcId != e.powerConId
                || machine.recipeId <= 0 || machine.recipeId != entity.RecipeId || machine.recipeExecuteData?.requires is not { } inputs
                || machine.served?.Length != inputs.Length || machine.incServed?.Length != inputs.Length)
                return "The assembler recipe, identity or buffers are incomplete.";
            b.Pool = fs.assemblerPool;
            b.ComponentId = e.assemblerId;
            b.Recipe = machine.recipeExecuteData;
            items = machine.recipeExecuteData.products;
            counts = machine.produced;
        }
        else if (e.labId > 0 && e.assemblerId == 0 && e.labId < fs.labCursor && fs.labCursor <= 65536
            && fs.labCursor <= fs.labPool.Length && LDB.items.Select(e.protoId)?.prefabDesc?.isLab == true)
        {
            var lab = fs.labPool[e.labId];
            if (lab.id != e.labId || lab.entityId != id || lab.pcId != e.powerConId || lab.recipeId != entity.RecipeId
                || lab.nextLabId != 0 || entity.Stack is not { Complete: true, Layers.Count: 1 }
                || entity.Stack.Layers[0].ObjectId != id || entity.Stack.Attachments.Count != 0)
                return "Choose one completed unstacked lab with known native links.";
            for (var i = 1; i < fs.labCursor; i++)
                if (fs.labPool[i].id != 0 && fs.labPool[i].nextLabId == e.labId) return "This lab has a lower layer.";
            b.Pool = fs.labPool;
            b.ComponentId = e.labId;
            b.Recipe = lab.recipeExecuteData;
            if (lab.researchMode)
            {
                techId = lab.techId;
                items = LabComponent.matrixIds;
                counts = lab.matrixServed;
                points = lab.matrixIncServed;
                if (output || lab.recipeId != 0 || techId <= 0 || techId != GameMain.history.currentTech
                    || LDB.techs.Select(techId)?.Items?.Contains(itemId) != true || itemId is < 6001 or > 6006
                    || items is null || items.Length != 6 || items[itemId - 6001] != itemId)
                    return "Research input requires one matrix used by the active technology and a known native matrix slot.";
            }
            else
            {
                if (lab.recipeId <= 0 || lab.recipeExecuteData?.requires is not { } inputs
                    || lab.recipeExecuteData.products is not { } products || lab.produced?.Length != products.Length
                    || lab.served?.Length != inputs.Length || lab.incServed?.Length != inputs.Length)
                    return "The production lab has no complete recipe and buffers.";
                items = output ? products : inputs;
                counts = output ? lab.produced : lab.served;
                points = output ? null : lab.incServed;
            }
        }
        else return "Choose an assembler product or one unstacked lab input or product.";

        if (items is null || items.Length is < 1 or > 16 || counts?.Length != items.Length
            || (!output && points?.Length != items.Length) || items.Count(item => item == itemId) != 1)
            return "The requested item must identify exactly one known native recipe slot.";
        var slot = Array.IndexOf(items, itemId);
        var p = new ProductionSlotPlan
        {
            EvidenceVersion = 1, EntityId = id, Direction = direction, RecipeId = entity.RecipeId, TechId = techId,
            ItemId = itemId, Count = count, UnitsPerItem = techId > 0 ? 3600 : 1,
            SlotCountBefore = counts[slot], SlotIncBefore = points?[slot] ?? 0,
        };
        if (!ProductionSlotPolicy.Valid(p))
            return "Insufficient finished stock or lab slot would exceed 100 items including fractional matrix points.";
        if (b.Package.grids.Take(b.Package.size).Any(grid => grid.count < 0 || grid.inc < 0 || grid.inc > 10L * grid.count
            || (grid.count > 0 && grid.itemId <= 0)))
            return "The package has unproved counts or proliferator points.";
        // Prove full capacity or exact debits without mutating the player's package.
        using var copy = new StorageCopy(b.Package);
        if (output)
        {
            if (copy.Value.AddItemStacked(itemId, count, 0, out var remainder) != count || remainder != 0)
                return "Free enough package space for every requested product.";
        }
        else if (!TakeLabInputs(copy.Value, p, null, out var inc))
            return "The package cannot supply the full lab input with bounded proliferator points.";
        else p.Inc = inc;
        b.Slot = p;
        binding = b;
        return null;
    }

    private static bool TakeLabInputs(StorageComponent package, ProductionSlotPlan p, PlanetFactory? destination, out int inc)
    {
        inc = 0;
        for (var remaining = p.Count; remaining > 0; remaining -= 25)
        {
            var part = Math.Min(25, remaining);
            if (package.TakeItem(p.ItemId, part, out var points) != part || points < 0 || points > 10 * part)
                return false;
            if (destination is not null && (destination.InsertInto(p.EntityId, 0, p.ItemId, (byte)part,
                (byte)points, out var remainder) != part || remainder != 0)) return false;
            inc += points;
        }
        return true;
    }

    private GameCallResult<PreparedNormalAction> PrepareProductionSlot(string? sessionId, PrepareTransferRequest request)
    {
        var common = ValidatePrepareCommon(sessionId, request.PlanetId, request.StateHashVersion);
        if (common.Error is not null) return GameCallResult<PreparedNormalAction>.Failed(common.Error);
        var player = _reader.GetPlayerStateOnMainThread(sessionId, new LocalPlanetRequest { PlanetId = request.PlanetId });
        var entity = _reader.InspectFactoryEntityOnMainThread(sessionId,
            new InspectFactoryEntityRequest { PlanetId = request.PlanetId, ObjectId = request.StorageEntityId });
        if (player.Value is null) return GameCallResult<PreparedNormalAction>.Failed(player.Error!);
        if (entity.Value is null) return GameCallResult<PreparedNormalAction>.Failed(entity.Error!);
        if (player.Value.StateHash != request.ExpectedPlayerStateHash
            || !ProductionSlotPolicy.MatchesMachine(entity.Value, request.ExpectedStorageStateHash))
            return StalePlan("Refresh the full player stateHash and the machine stateHash or productionSlotStateHash.");
        var error = BindProductionSlot(entity.Value, request.Direction, request.ItemId, request.Count, out var binding);
        if (error is not null) return InvalidPlan(error);
        var slot = binding!.Slot;
        var hash = CanonicalStateHash.Combine("production-slot-v1", sessionId, request.PlanetId,
            player.Value.StateHash, request.ExpectedStorageStateHash, binding.ComponentId, PluginJson.Serialize(slot));
        var payload = NormalActionPlanPayload.Transfer(sessionId!, request.PlanetId, hash, player.Value.StateHash,
            request.ExpectedStorageStateHash, slot.EntityId, slot.Direction, slot.ItemId, slot.Count);
        payload.ProductionSlot = binding;
        var prepared = AddPreparedPlan(payload, common.Session!, 1,
            "Transfer one exact production slot, preserving recipe, progress, other buffers and all item and proliferator totals.");
        if (prepared.Value is { } plan)
        {
            if (slot.Direction == TransferDirections.ProductToPlayer) plan.SourceObjectId = slot.EntityId;
            else plan.DestinationObjectId = slot.EntityId;
            plan.ProductionSlot = slot;
            plan.ItemBudget.Add(new() { Direction = slot.Direction, ItemId = slot.ItemId, Count = slot.Count });
        }
        return prepared;
    }

    private BridgeError? RevalidateProductionSlot(NormalActionPlanPayload plan)
    {
        var prior = plan.ProductionSlot;
        var player = _reader.GetPlayerStateOnMainThread(plan.SessionId, new LocalPlanetRequest { PlanetId = plan.PlanetId });
        var entity = _reader.InspectFactoryEntityOnMainThread(plan.SessionId,
            new InspectFactoryEntityRequest { PlanetId = plan.PlanetId, ObjectId = plan.TransferStorageEntityId });
        if (prior is null || player.Value?.StateHash != plan.PlayerStateHash || entity.Value is null
            || !ProductionSlotPolicy.MatchesMachine(entity.Value, plan.TransferStorageStateHash))
            return Stale("Player or machine changed.");
        var error = BindProductionSlot(entity.Value, plan.TransferDirection, plan.TransferItemId, plan.Count, out var current);
        return error is null && current is not null && ReferenceEquals(current.Player, prior.Player)
            && ReferenceEquals(current.Factory, prior.Factory) && ReferenceEquals(current.Package, prior.Package)
            && ReferenceEquals(current.Entities, prior.Entities) && ReferenceEquals(current.Pool, prior.Pool)
            && ReferenceEquals(current.Recipe, prior.Recipe) && current.ComponentId == prior.ComponentId
            && PluginJson.Serialize(current.Slot) == PluginJson.Serialize(prior.Slot)
            ? null : Stale(error ?? "The approved native slot, component or package changed.");
    }

    private void ExecuteProductionSlot(ActionRecord action)
    {
        var binding = action.Plan.ProductionSlot!;
        var p = binding.Slot;
        var target = new InspectFactoryEntityRequest { PlanetId = action.PlanetId, ObjectId = p.EntityId };
        var before = _reader.InspectFactoryEntityOnMainThread(action.SessionId, target).Value;
        if (before is null || !ProductionSlotPolicy.MatchesMachine(before, action.Plan.TransferStorageStateHash))
            throw new StartCheckException("slot_binding", "Production slot changed before transfer.");
        var component = binding.Pool.GetValue(binding.ComponentId)!;
        var oldPackage = ProductionResetPackage(binding.Package);
        if (p.Direction == TransferDirections.ProductToPlayer)
        {
            // Native PickFrom removes one finished product, never work in progress.
            for (var i = 0; i < p.Count; i++)
                if (binding.Factory.PickFrom(p.EntityId, 0, p.ItemId, null, out var count, out var inc) != p.ItemId
                    || count != 1 || inc != 0)
                    throw new StartCheckException("slot_pick", "DSP did not return exactly one unproliferated product.");
            if (binding.Package.AddItemStacked(p.ItemId, p.Count, 0, out var remainder) != p.Count || remainder != 0)
                throw new StartCheckException("slot_credit", "DSP did not confirm the complete product credit.");
            binding.Player.NotifyPackageAddItem(p.ItemId, p.Count, 0);
        }
        else if (!TakeLabInputs(binding.Package, p, binding.Factory, out var transferredInc) || transferredInc != p.Inc)
            throw new StartCheckException("slot_insert", "DSP did not confirm the complete lab insertion.");

        var after = _reader.InspectFactoryEntityOnMainThread(action.SessionId, target).Value;
        var newPackage = ProductionResetPackage(binding.Package);
        // Struct equality protects scalar cycle state and array identities.
        // Deep-copied buffer rows prove the exact in-place count and inc deltas.
        if (after is null || !component.Equals(binding.Pool.GetValue(binding.ComponentId))
            || !ProductionSlotPolicy.Conserved(p, before, after, oldPackage, newPackage))
            throw new StartCheckException("slot_readback", "Production state or material conservation could not be confirmed.");
        var row = after.Buffers.Single(b => b.Role == ProductionSlotPolicy.Role(p.Direction, p.TechId) && b.ItemId == p.ItemId);
        oldPackage.TryGetValue(p.ItemId, out var oldStock);
        newPackage.TryGetValue(p.ItemId, out var stock);
        action.TargetObjectId = p.EntityId;
        action.TargetItemId = p.ItemId;
        action.BeforeTargetAmount = p.SlotCountBefore;
        action.AfterTargetAmount = row.Count;
        action.ProductionSlotReadback = new()
        {
            CapturedAtGameTick = GameMain.gameTick, Transfer = p, SlotCountAfter = row.Count, SlotIncAfter = row.Inc,
            PackageCountBefore = oldStock.Count, PackageCountAfter = stock.Count,
            PackageIncBefore = oldStock.Inc, PackageIncAfter = stock.Inc,
            OtherBuffersAndProgressPreserved = true, ConservationVerified = true,
        };
        Complete(action, "Verified one production slot and package totals at the same tick. Recipe, progress and other buffers are intact.");
        action.AfterStateHash = after.StateHash;
    }
}
