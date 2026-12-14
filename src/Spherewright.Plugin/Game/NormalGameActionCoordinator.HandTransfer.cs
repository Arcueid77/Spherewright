using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Hosting;
using Spherewright.Plugin.Transport;
using UnityEngine;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private sealed class HandBinding
    {
        internal Player Player = null!;
        internal StorageComponent Package = null!;
        internal PlanetFactory Factory = null!;
        internal HandTransferPlan Plan = null!;
        internal GroundPickupOffer? Pickup;
        internal TrashContainer? DropContainer;
        internal NativeStackSnapshot? Stack;
        internal UITankWindow? Window;
        internal Array? Tanks;
        internal int Tank;
    }

    private sealed partial class NormalActionPlanPayload
    {
        internal HandBinding? Hand { get; set; }
    }

    private static bool EmptyHand(Player player) =>
        player.inhandItemId == 0 && player.inhandItemCount == 0 && player.inhandItemInc == 0;

    private string? BindHand(string session, int planet, HandTransferPlan p, GroundPickupOffer? offer, out HandBinding binding)
    {
        var player = GameMain.mainPlayer;
        var factory = GameMain.localPlanet?.factory;
        binding = new HandBinding();
        if (!HandTransferPolicy.Supports(p.Direction) || (p.Direction == TransferDirections.PlayerToGround ? p.Selector != 0 : p.Selector <= 0) || p.ItemId <= 0 || p.Count < 1
            || LDB.items.Select(p.ItemId) is not { StackSize: > 0 } item || player?.mecha is null
            || !player.isAlive || player.planetId != planet || factory is null || !ReferenceEquals(player.factory, factory)
            || player.package is not { size: > 0 and <= 4096, grids: { } grids } bag || bag.size > grids.Length
            || bag.bans < 0 || bag.bans > bag.size || ReferenceEquals(bag, player.mecha.reactorStorage)
            || !EmptyHand(player) || player.currentOrder is not null || player.navigation is not { hasTask: false, navigating: false }
            || (_flightCheckpoints.VoyagerJourney is { } journey && !IsVoyagerJourneyClosed(journey))
            || grids.Take(bag.size).Any(grid => grid.count < 0 || grid.inc < 0 || grid.inc > 10L * grid.count
                || (grid.count > 0 && grid.itemId <= 0)))
            return "Require a local idle player, empty hand, ordinary package and an exact positive item count.";

        binding = new HandBinding { Player = player, Factory = factory, Package = bag, Plan = p };
        using var copy = new StorageCopy(bag);
        if (p.Direction == TransferDirections.PlayerToGround)
        {
            if (p.ItemId == 1099 || p.Count > Math.Min(100, item.StackSize) || !NativeNavigationGroundedStop(player)
                || !BuildUiIsIdle(player) || !LocalRawMovementInputIdle() || player.controller?.actionPick is not
                    { canPick: true, picking: false, pickFilters: { } filters }
                || filters.TryGetValue(p.ItemId, out var allowed) && allowed == 0
                || GameMain.data.trashSystem?.container is not { } container || !DropSlot(container, out _))
                return "Dropping requires an idle grounded player, one eligible stack and a known free native pile slot.";
            NativeCompatibility.RequireMethod(typeof(Player), "SetHandItems", false, typeof(void), typeof(int), typeof(int), typeof(int));
            NativeCompatibility.RequireMethod(typeof(Player), "ThrowHandItems", false, typeof(void));
            binding.DropContainer = container;
            return ProjectHandDebit(copy.Value, bag, p);
        }
        if (p.Direction == TransferDirections.GroundToPlayer)
        {
            NativeCompatibility.RequireMethod(typeof(TrashSystem), "RemoveTrash", false, typeof(void), typeof(int));
            NativeCompatibility.RequireMethod(typeof(Player), "TryAddItemToPackage", false, typeof(int),
                typeof(int), typeof(int), typeof(int), typeof(bool), typeof(int), typeof(bool));
            if (offer is null || !_reader.PickupOffers.TryGetValue(p.Selector, out var latest) || !ReferenceEquals(offer, latest)
                || !offer.Current(player, session) || offer.Hash != p.SourceHash || offer.Index + 1 != p.Selector
                || p.Count != offer.Pile.count || p.Count > item.StackSize || p.ItemId != offer.Pile.item)
                return "Use a fresh pickupHash for one entire eligible landed pile inside 50 metres. Check native pickup filters.";
            p.TargetCountBefore = p.Count;
            p.TargetIncBefore = p.Inc = offer.Pile.inc;
            binding.Pickup = offer;
        }
        else
        {
            var window = UIRoot.instance?.uiGame?.tankWindow;
            if (p.Count > 100 || !ItemProto.isFluid(p.ItemId) || window is null || !window.inited || window.active
                || window.tankId != 0 || window.factory is not null || window.storage is not null || window.player is not null
                || window.gameObject.activeSelf || VFInput.shift || VFInput.control || !BuildUiIsIdle(player)
                || player.controller?.actionInspect?.inspectId != 0)
                return "Tank exchange needs 1..100 fluid units, an idle tank window, no inspection, build preview or modifier key.";
            NativeCompatibility.RequireMethod(typeof(Player), "SetHandItems", false, typeof(void), typeof(int), typeof(int), typeof(int));
            foreach (var method in new[] { "_Open", "_Close", "_Update", "OnTakeBackPointerDown", "OnTakeBackPointerUp" })
                NativeCompatibility.RequireMethod(typeof(UITankWindow), method, false, typeof(void));
            var entity = _reader.InspectFactoryEntityOnMainThread(session,
                new InspectFactoryEntityRequest { PlanetId = planet, ObjectId = p.Selector }).Value;
            if (entity is null || entity.StateHash != p.SourceHash || !TankValvePolicy.Observed(entity.Stack, p.Selector)
                || !(Vector3.Distance(player.position, factory.entityPool[p.Selector].pos) <= player.mecha.buildArea))
                return "Require the tank's full current stateHash, a complete native stack and local build range.";
            var layer = entity.Stack!.Layers.Single(l => l.ObjectId == p.Selector);
            var device = layer.DeviceState!;
            binding.Window = window;
            binding.Stack = entity.Stack;
            binding.Tanks = factory.factoryStorage.tankPool;
            binding.Tank = device.TankId!.Value;
            p.TargetCountBefore = layer.TankFluidCount!.Value;
            p.TargetIncBefore = device.FluidInc!.Value;
            if (p.TargetIncBefore > 10L * p.TargetCountBefore) return "Invalid tank proliferator total.";
            if (p.Direction == TransferDirections.PlayerToTank)
            {
                if (!HandTransferPolicy.CanDeposit(device.FluidId!.Value, p.TargetCountBefore, device.FluidCapacity!.Value, p.ItemId, p.Count))
                    return "Insufficient space or a different fluid in this tank.";
                return ProjectHandDebit(copy.Value, bag, p);
            }
            if (device.FluidId != p.ItemId || HandTransferPolicy.WithdrawalInc(p.TargetCountBefore, p.TargetIncBefore, p.Count) is not int points)
                return "Native withdrawal needs matching stock and an even count unless emptying the tank.";
            p.Inc = points;
        }
        return copy.Value.AddItemStacked(p.ItemId, p.Count, p.Inc, out var remaining) == p.Count && remaining == 0
            ? null : "Free package space for the complete transfer, including all proliferator points.";
    }

    private static string? ProjectHandDebit(StorageComponent copy, StorageComponent bag, HandTransferPlan p)
    {
        var grid = Array.FindIndex(bag.grids, 0, bag.size, cell => cell.itemId == p.ItemId && cell.count >= p.Count);
        if (grid < 0) return "The entire transfer must fit in one source grid.";
        var id = p.ItemId;
        var count = p.Count;
        copy.TakeItemFromGrid(grid, ref id, ref count, out var inc);
        if (id != p.ItemId || count != p.Count || inc < 0 || inc > 10 * count)
            return "The projected native hand debit is ambiguous.";
        p.PackageGrid = grid;
        p.Inc = inc;
        return null;
    }

    private static bool DropSlot(TrashContainer c, out int slot)
    {
        slot = -1;
        if (c.trashObjPool is null || c.trashDataPool is null || c.trashRecycle is null
            || c.trashCursor < 0 || c.trashCursor > c.trashObjPool.Length || c.trashCursor > c.trashDataPool.Length
            || c.trashRecycleCursor < 0 || c.trashRecycleCursor > c.trashCursor || c.trashRecycleCursor > c.trashRecycle.Length)
            return false;
        slot = c.trashRecycleCursor == 0 ? c.trashCursor : c.trashRecycle[c.trashRecycleCursor - 1];
        return slot >= 0 && slot < c.trashObjPool.Length && slot < c.trashDataPool.Length
            && (c.trashRecycleCursor == 0 || slot < c.trashCursor)
            && c.trashObjPool[slot].item == 0 && c.trashObjPool[slot].count == 0;
    }

    private GameCallResult<PreparedNormalAction> PrepareHandTransfer(string? session, PrepareTransferRequest r)
    {
        var common = ValidatePrepareCommon(session, r.PlanetId, r.StateHashVersion);
        if (common.Error is not null) return GameCallResult<PreparedNormalAction>.Failed(common.Error);
        var state = _reader.GetPlayerStateOnMainThread(session, new LocalPlanetRequest { PlanetId = r.PlanetId });
        if (state.Value is null || state.Value.StateHash != r.ExpectedPlayerStateHash) return StalePlan("Inspect the full player state again.");
        if (r.Direction == TransferDirections.PlayerToGround && r.ExpectedStorageStateHash != state.Value.StateHash)
            return InvalidPlan("Use the full player stateHash in both fields for an explicit drop.");
        var p = new HandTransferPlan { Direction = r.Direction, Selector = r.StorageEntityId, ItemId = r.ItemId,
            Count = r.Count, SourceHash = r.ExpectedStorageStateHash };
        _reader.PickupOffers.TryGetValue(p.Selector, out var offer);
        var reason = BindHand(session!, r.PlanetId, p, offer, out var bound);
        if (reason is not null) return InvalidPlan(reason);
        var hash = CanonicalStateHash.Combine("hand-transfer-v1", session, r.PlanetId, state.Value.StateHash,
            bound.Stack?.StateHash, PluginJson.Serialize(p));
        var plan = NormalActionPlanPayload.Transfer(session!, r.PlanetId, hash, state.Value.StateHash,
            p.SourceHash, p.Selector, p.Direction, p.ItemId, p.Count);
        plan.Hand = bound;
        var result = AddPreparedPlan(plan, common.Session!, 1, "One native exchange with full same-tick item and proliferator conservation.");
        if (result.Value is { } prepared)
        {
            prepared.HandTransfer = p;
            prepared.ItemBudget.Add(new() { Direction = p.Direction, ItemId = p.ItemId, Count = p.Count });
            if (bound.Stack is not null) prepared.TargetObjectId = p.Selector;
        }
        return result;
    }

    private BridgeError? RevalidateHandTransfer(NormalActionPlanPayload plan)
    {
        var state = _reader.GetPlayerStateOnMainThread(plan.SessionId, new LocalPlanetRequest { PlanetId = plan.PlanetId });
        if (state.Value?.StateHash != plan.PlayerStateHash || plan.Hand is not { } old) return Stale("The player or transfer changed.");
        var p = new HandTransferPlan { Direction = plan.TransferDirection, ItemId = plan.TransferItemId,
            Count = plan.Count, Selector = plan.TransferStorageEntityId, SourceHash = plan.TransferStorageStateHash };
        var error = BindHand(plan.SessionId, plan.PlanetId, p, old.Pickup, out var current);
        return error is null && ReferenceEquals(current.Player, old.Player) && ReferenceEquals(current.Factory, old.Factory)
            && ReferenceEquals(current.Package, old.Package) && ReferenceEquals(current.Window, old.Window)
            && ReferenceEquals(current.DropContainer, old.DropContainer)
            && ReferenceEquals(current.Tanks, old.Tanks) && current.Tank == old.Tank
            && current.Stack?.StateHash == old.Stack?.StateHash && PluginJson.Serialize(p) == PluginJson.Serialize(old.Plan)
            ? null : Stale(error ?? "The selected pile, tank, fluid, package or native window changed.");
    }

    private void ExecuteHandTransfer(ActionRecord action)
    {
        var b = action.Plan.Hand!;
        var p = b.Plan;
        var tick = GameMain.gameTick;
        var before = ProductionResetPackage(b.Package);
        var receipt = new HandTransferReadback { Transfer = p, CapturedAtGameTick = tick };
        if (b.DropContainer is { } drop)
        {
            if (!ReferenceEquals(GameMain.data.trashSystem.container, drop) || !DropSlot(drop, out var slot)
                || !EmptyHand(b.Player) || !NativeNavigationGroundedStop(b.Player))
                throw new StartCheckException("drop_binding", "The player or free pile slot changed.");
            var cursor = drop.trashCursor;
            var recycled = drop.trashRecycleCursor;
            b.Player.SetHandItems(p.ItemId, p.Count, p.PackageGrid!.Value);
            if (b.Player.inhandItemId != p.ItemId || b.Player.inhandItemCount != p.Count || b.Player.inhandItemInc != p.Inc)
                throw new StartCheckException("drop_debit", "The requested package debit could not be verified.");
            b.Player.ThrowHandItems();
            var pile = drop.trashObjPool[slot];
            if (drop.trashCursor != cursor + (recycled == 0 ? 1 : 0)
                || drop.trashRecycleCursor != Math.Max(0, recycled - 1)
                || pile.item != p.ItemId || pile.count != p.Count || pile.inc != p.Inc || drop.trashDataPool[slot].life != 0)
                throw new StartCheckException("drop_pile", "The native throw did not create exactly one matching pile.");
            receipt.PileCreated = true;
            receipt.TargetCountAfter = pile.count;
            receipt.TargetIncAfter = pile.inc;
        }
        else if (b.Pickup is { } pickup)
        {
            var c = pickup.Container;
            var recycled = c.trashRecycleCursor;
            if (!pickup.Current(b.Player, action.SessionId))
                throw new StartCheckException("pickup_binding", "The selected pile is no longer eligible.");
            GameMain.data.trashSystem.RemoveTrash(pickup.Index);
            if (c.trashRecycleCursor != recycled + 1 || c.trashRecycle[recycled] != pickup.Index
                || c.trashObjPool[pickup.Index].item != 0 || c.trashObjPool[pickup.Index].count != 0)
                throw new StartCheckException("pickup_removal", "The native pile was not released exactly once.");
            if (b.Player.TryAddItemToPackage(p.ItemId, p.Count, p.Inc, false, 0, pickup.Data.life != 0) != p.Count)
                throw new StartCheckException("pickup_credit", "DSP did not confirm the complete pile credit.");
            receipt.PileRemoved = true;
            _reader.PickupOffers.Remove(p.Selector);
        }
        else
        {
            var stack = _reader.CaptureNativeStack(b.Factory, p.Selector);
            if (!TankValvePolicy.Observed(stack, p.Selector) || stack.StateHash != b.Stack!.StateHash)
                throw new StartCheckException("fluid_binding", "The inspected tank stack changed.");
            var source = stack.Layers.Single(l => l.ObjectId == p.Selector);
            if (source.TankFluidCount != p.TargetCountBefore || source.DeviceState!.FluidInc != p.TargetIncBefore
                || source.DeviceState.TankId != b.Tank || (source.TankFluidCount > 0 && source.DeviceState.FluidId != p.ItemId))
                throw new StartCheckException("fluid_changed", "The approved tank contents changed before the native exchange.");
            ExchangeFluid(b);
            var afterStack = _reader.CaptureNativeStack(b.Factory, p.Selector);
            if (!HandTransferPolicy.TankConserved(p, stack, afterStack))
                throw new StartCheckException("fluid_stack", "DSP did not preserve fluid, proliferator points, valves or neighbours.");
            var layer = afterStack.Layers.Single(l => l.ObjectId == p.Selector);
            receipt.TargetCountAfter = layer.TankFluidCount!.Value;
            receipt.TargetIncAfter = layer.DeviceState!.FluidInc!.Value;
            receipt.VerifiedTankLayers = afterStack.Layers.Count;
            action.TargetObjectId = p.Selector;
        }
        var after = ProductionResetPackage(b.Package);
        if (GameMain.gameTick != tick || !EmptyHand(b.Player) || !HandTransferPolicy.PackageConserved(p, before, after))
            throw new StartCheckException("hand_readback", "Same-tick package, hand or proliferator conservation is unproved.");
        before.TryGetValue(p.ItemId, out var oldItem);
        after.TryGetValue(p.ItemId, out var newItem);
        receipt.PackageCountBefore = oldItem.Count;
        receipt.PackageIncBefore = oldItem.Inc;
        receipt.PackageCountAfter = newItem.Count;
        receipt.PackageIncAfter = newItem.Inc;
        receipt.ConservationVerified = true;
        action.TargetItemId = p.ItemId;
        action.BeforeTargetAmount = p.TargetCountBefore;
        action.AfterTargetAmount = receipt.TargetCountAfter;
        action.HandTransferReadback = receipt;
        Complete(action, "Verified the exact hand transfer and all package item and proliferator totals.");
    }

    private static void ExchangeFluid(HandBinding b)
    {
        var w = b.Window!;
        var p = b.Plan;
        var player = b.Player;
        var deposit = p.Direction == TransferDirections.PlayerToTank;
        var order = w.transform.GetSiblingIndex();
        try
        {
            w.tankId = b.Tank;
            w._Open();
            if (!w.active || !w.gameObject.activeInHierarchy || w.tankId != b.Tank || !ReferenceEquals(w.player, player)
                || !ReferenceEquals(w.storage, b.Factory.factoryStorage) || !ReferenceEquals(w.factory, b.Factory)
                || VFInput.control || VFInput.shift || !EmptyHand(player))
                throw new StartCheckException("fluid_window", "The native tank window could not bind this tank.");
            if (deposit)
            {
                player.SetHandItems(p.ItemId, p.Count, p.PackageGrid!.Value);
                if (player.inhandItemId != p.ItemId || player.inhandItemCount != p.Count || player.inhandItemInc != p.Inc)
                    throw new StartCheckException("fluid_debit", "DSP did not confirm the exact hand debit.");
            }
            w.OnTakeBackPointerDown();
            for (var moved = 0; moved < p.Count;)
            {
                w._Update();
                moved = Math.Min(p.Count, moved + 2);
                var tank = b.Factory.factoryStorage.tankPool[b.Tank];
                if (tank.id != b.Tank || tank.entityId != p.Selector
                    || tank.fluidCount != p.TargetCountBefore + (deposit ? moved : -moved)
                    || (long)tank.fluidInc + player.inhandItemInc != p.TargetIncBefore + (deposit ? p.Inc : 0)
                    || !w.active || w.tankId != b.Tank || player.inhandItemCount != (deposit ? p.Count - moved : moved)
                    || (player.inhandItemCount > 0 && player.inhandItemId != p.ItemId))
                    throw new StartCheckException("fluid_step", "The native exchange did not advance by the expected amount.");
            }
            if (!deposit)
            {
                if (player.inhandItemInc != p.Inc) throw new StartCheckException("fluid_points", "Unexpected hand proliferator total.");
                player.SetHandItems(0, 0);
            }
        }
        finally
        {
            w.OnTakeBackPointerUp();
            w._Close();
            if (w.tankId != 0) w.tankId = 0;
            w.transform.SetSiblingIndex(order);
        }
        if (w.active || w.factory is not null || w.player is not null || w.storage is not null || w.tankId != 0)
            throw new StartCheckException("fluid_close", "The native tank window did not release the exchange.");
    }
}
