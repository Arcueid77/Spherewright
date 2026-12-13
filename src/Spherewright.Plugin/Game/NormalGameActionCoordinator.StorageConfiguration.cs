using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Transport;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private GameCallResult<PreparedNormalAction> PrepareStorageConfigurationOnMainThread(
        string? sessionId, PrepareConfigureBuildingRequest request, SessionState session)
    {
        var snapshot = _reader.InspectFactoryEntityOnMainThread(sessionId,
            new InspectFactoryEntityRequest { PlanetId = request.PlanetId, ObjectId = request.EntityId });
        if (!snapshot.Success || snapshot.Value is null)
            return GameCallResult<PreparedNormalAction>.Failed(snapshot.Error!);
        if (!StorageConfigurationSelectionPolicy.MatchesInspection(snapshot.Value, request.StorageOperation, request.ExpectedFactoryStateHash))
            return StalePlan("The warehouse selection, scope or configuration changed after inspection.");
        if (request.RecipeId != 0 || request.TechId != 0)
            return InvalidPlan("Storage capacity operations do not select recipes or technologies.");
        var targetId = StorageConfigurationSelectionPolicy.ResolveTarget(snapshot.Value);
        if (targetId <= 0)
            return InvalidPlan("Storage capacity configuration requires an observed ordinary small/large warehouse layer or its distributor selector.");
        var target = targetId == request.EntityId ? snapshot
            : _reader.InspectFactoryEntityOnMainThread(sessionId,
                new InspectFactoryEntityRequest { PlanetId = request.PlanetId, ObjectId = targetId });
        if (!target.Success || target.Value is null) return NotReadyPlan("The selected warehouse layer is unavailable.");
        if (!TryCaptureConfigurableStorage(targetId, request.FilterItemId,
                out var storage, out var before, out var sizes))
            return InvalidPlan("Storage capacity configuration requires one ordinary2101/2102 layer with bounded valid Native grids.");
        StorageUiState after;
        try
        {
            after = StorageConfigurationPolicy.Project(before!, request.StorageOperation,
                request.FilterItemId, request.StorageBannedGridCount, sizes!);
            if (!StorageFilterChangesUnlocked(before!, after))
                return InvalidPlan("Every newly assigned storage filter item must be unlocked.");
        }
        catch (ArgumentException ex) { return InvalidPlan(ex.Message); }
        var liveCapacity = StorageConfigurationSelectionPolicy.UsesLiveContents(
            snapshot.Value, request.StorageOperation, request.ExpectedFactoryStateHash);
        if (request.StorageOperation == StorageConfigurationOperations.SetBans && !liveCapacity)
            return InvalidPlan("The exact warehouse topology and storage-link binding is unavailable.");
        var capacityHash = liveCapacity ? snapshot.Value.StorageCapacityStateHash : null;
        var beforeHash = StorageConfigurationPolicy.Fingerprint(before!);
        var identityHash = StorageLinksFingerprint(storage!);
        var expectedHash = CanonicalStateHash.Combine(NormalActionKinds.ConfigureBuilding,
            sessionId, request.PlanetId, request.EntityId, targetId, request.Mode, request.StorageOperation,
            request.FilterItemId, request.StorageBannedGridCount, identityHash,
            liveCapacity ? capacityHash : snapshot.Value.StateHash,
            liveCapacity ? target.Value.EndpointStateHash : beforeHash,
            liveCapacity ? StorageConfigurationPolicy.ConfigurationFingerprint(after)
                : StorageConfigurationPolicy.Fingerprint(after));
        var plan = NormalActionPlanPayload.StorageConfiguration(sessionId!, request.PlanetId, targetId,
            target.Value.StateHash, target.Value.EndpointStateHash, identityHash, beforeHash, expectedHash, request.StorageOperation,
            request.FilterItemId, request.StorageBannedGridCount, after);
        plan.StorageSelectionObjectId = request.EntityId;
        plan.StorageSelectionStateHash = snapshot.Value.StateHash;
        plan.StorageCapacityStateHash = capacityHash;
        try { plan.StorageProtectedStackHash = CaptureStorageStackBoundary(request.EntityId, targetId); }
        catch (InvalidOperationException error) { return InvalidPlan(error.Message); }
        var result = AddPreparedPlan(plan, session, 1,
            "One ordinary warehouse UI capacity/filter operation preserves every ordered item/count/inc and all topology. It does not move stock or guarantee throughput; bans count the final disabled automation grids.");
        if (result.Value is not null)
        {
            result.Value.TargetObjectId = targetId;
            result.Value.PlannedStorageOperation = request.StorageOperation;
            result.Value.PlannedStorageConfiguration = StorageConfigurationPolicy.ToSnapshot(after);
            result.Value.NativeStorageConfiguration = new()
            {
                SelectedObjectId = request.EntityId, TargetObjectId = targetId,
                RootObjectId = snapshot.Value.Stack!.RootObjectId, StorageItemId = target.Value.ItemId,
                LayerObjectIds = snapshot.Value.Stack.Layers.Select(layer => layer.ObjectId).ToList(),
                AttachmentObjectIds = snapshot.Value.Stack.Attachments.Select(value => value.Entity.ObjectId).ToList(),
                PreservesOtherLayers = true,
            };
        }
        return result;
    }

    private BridgeError? RevalidateStorageConfigurationOnMainThread(NormalActionPlanPayload plan) =>
        CaptureStorageConfigurationFrame(plan, out _);

    private BridgeError? CaptureStorageConfigurationFrame(NormalActionPlanPayload plan, out StorageConfigurationFrame? frame)
    {
        frame = null;
        // A full-state filter plan stays strict. Only an explicitly selected
        // capacity hash permits changes in contents before this same-tick frame.
        var liveCapacity = plan.StorageCapacityStateHash is not null;
        var selected = _reader.InspectFactoryEntityOnMainThread(plan.SessionId,
            new InspectFactoryEntityRequest { PlanetId = plan.PlanetId, ObjectId = plan.StorageSelectionObjectId });
        if (!selected.Success || selected.Value is null || StorageConfigurationSelectionPolicy.ResolveTarget(selected.Value) != plan.EntityId
            || (liveCapacity ? selected.Value.StorageCapacityStateHash != plan.StorageCapacityStateHash
                : selected.Value.StateHash != plan.StorageSelectionStateHash))
            return Stale("The warehouse layer, topology, configuration or distributor selection changed.");

        var snapshot = plan.EntityId == plan.StorageSelectionObjectId ? selected
            : _reader.InspectFactoryEntityOnMainThread(plan.SessionId,
                new InspectFactoryEntityRequest { PlanetId = plan.PlanetId, ObjectId = plan.EntityId });
        if (!snapshot.Success || snapshot.Value is null || (!liveCapacity && snapshot.Value.StateHash != plan.FactoryStateHash)
            || snapshot.Value.EndpointStateHash != plan.StorageEndpointStateHash
            || !TryCaptureConfigurableStorage(plan.EntityId, plan.ConfigureFilterItemId,
                out var storage, out var before, out var sizes)
            || StorageLinksFingerprint(storage!) != plan.StorageIdentityStateHash
            || (!liveCapacity && StorageConfigurationPolicy.Fingerprint(before!) != plan.StorageNativeStateHash))
            return Stale("The exact warehouse, ordered grids, inventory, or automation configuration changed.");

        try
        {
            var after = StorageConfigurationPolicy.Project(before!, plan.StorageOperation,
                plan.ConfigureFilterItemId, plan.StorageBannedGridCount, sizes!);
            var protectedStack = CaptureStorageStackBoundary(plan.StorageSelectionObjectId, plan.EntityId);
            if (!StorageFilterChangesUnlocked(before!, after) || plan.StorageExpectedAfter is not { } prepared
                || (liveCapacity ? !StorageConfigurationPolicy.SameConfiguration(prepared, after)
                    : protectedStack != plan.StorageProtectedStackHash
                        || StorageConfigurationPolicy.Fingerprint(after) != StorageConfigurationPolicy.Fingerprint(prepared)))
                return Stale("The approved storage configuration, filter slots or native stack changed after preparation.");
            frame = new StorageConfigurationFrame(storage!, before!, after, sizes!, snapshot.Value, protectedStack);
            return null;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        { return Stale("The warehouse UI operation or protected stack is no longer applicable."); }
    }

    private void ExecuteStorageConfigurationOnMainThread(ActionRecord action)
    {
        var plan = action.Plan;
        if (CaptureStorageConfigurationFrame(plan, out var frame) is not null || frame is null)
            throw new StartCheckException("storage_binding", "Storage configuration lost its exact pre-write proof.");
        var storage = frame.Storage;
        var before = frame.Before;
        var expectedAfter = frame.ExpectedAfter;
        var factory = GameMain.localPlanet!.factory;
        var entityBefore = factory.entityPool[plan.EntityId];
        var packageBefore = CapturePlayerPackageState(GameMain.mainPlayer);
        var gridArrayBefore = storage.grids;
        var linksBefore = StorageLinksFingerprint(storage);
        frame.Entity.StorageConfiguration = StorageConfigurationPolicy.ToSnapshot(expectedAfter);
        var expectedEndpoint = CanonicalStateHash.FactoryEndpoint(frame.Entity);

        if (plan.StorageOperation == StorageConfigurationOperations.SetBans)
            storage.SetBans(plan.StorageBannedGridCount);
        else
        {
            if (plan.StorageOperation != StorageConfigurationOperations.ClearFilters)
                storage.type = EStorageType.Filtered;
            for (var i = 0; i < before.Grids.Count; i++)
            {
                var grid = before.Grids[i];
                if (plan.StorageOperation == StorageConfigurationOperations.ClearFilters
                    || (plan.StorageOperation == StorageConfigurationOperations.LockOccupied && grid.ItemId > 0)
                    || (plan.StorageOperation == StorageConfigurationOperations.FilterEmptyOrMatching
                        && (grid.Count == 0 || grid.ItemId == plan.ConfigureFilterItemId)))
                    storage.SetFilter(i, expectedAfter.Grids[i].Filter);
            }
            if (plan.StorageOperation == StorageConfigurationOperations.ClearFilters)
                storage.type = EStorageType.Default;
            // Same normal notification used by BuildingParameters storage paste.
            storage.NotifyStorageChange();
        }

        var readback = _reader.InspectFactoryEntityOnMainThread(plan.SessionId,
            new InspectFactoryEntityRequest { PlanetId = plan.PlanetId, ObjectId = plan.EntityId });
        if (!TryCaptureConfigurableStorage(plan.EntityId, plan.ConfigureFilterItemId,
                out var sameStorage, out var after, out _)
            || !ReferenceEquals(storage, sameStorage) || !ReferenceEquals(gridArrayBefore, storage.grids)
            || !entityBefore.Equals(factory.entityPool[plan.EntityId])
            || linksBefore != StorageLinksFingerprint(storage)
            || CaptureStorageStackBoundary(plan.StorageSelectionObjectId, plan.EntityId) != frame.ProtectedStackHash
            || StorageConfigurationPolicy.Fingerprint(after!) != StorageConfigurationPolicy.Fingerprint(expectedAfter)
            || CapturePlayerPackageState(GameMain.mainPlayer) != packageBefore
            || !readback.Success || readback.Value is null || readback.Value.EndpointStateHash != expectedEndpoint)
            throw new StartCheckException("storage_readback", "Storage UI configuration could not prove exact ordered inventory, filters, identity, topology and player preservation.");
        action.TargetObjectId = plan.EntityId;
        // Retain the immediate boundary. Fresh inspection after terminal can already
        // include normal inserter delivery, notably the held cargo released by unbanning.
        action.StorageConfigurationReadback = StorageConfigurationPolicy.CreateReadback(
            plan.EntityId, GameMain.gameTick, before, after!, plan.StorageOperation,
            plan.ConfigureFilterItemId, plan.StorageBannedGridCount, frame.StackSizes, readback.Value.Connections.Count);
        action.StorageConfigurationReadback.SelectedObjectId = plan.StorageSelectionObjectId;
        action.StorageConfigurationReadback.OtherLayersPreserved = true;
        action.StorageConfigurationReadback.PreservedLayerObjectIds = _reader.CaptureNativeStack(factory,
            plan.StorageSelectionObjectId).Layers.Select(layer => layer.ObjectId).ToList();
        foreach (var buffer in action.StorageConfigurationReadback.BuffersBefore
                     .Concat(action.StorageConfigurationReadback.BuffersAfter))
            buffer.Name = LDB.items.Select(buffer.ItemId)?.name ?? string.Empty;
        Complete(action, "Native warehouse capacity/filter configuration applied once; ordered item/count/inc, identity, topology and player inventory were preserved. Delivery and throughput require separate observation.");
        action.AfterStateHash = CanonicalStateHash.Combine(BuildingConfigurationModes.StorageCapacity,
            readback.Value.StateHash, StorageConfigurationPolicy.Fingerprint(after!));
    }

    private sealed class StorageConfigurationFrame
    {
        public StorageConfigurationFrame(StorageComponent storage, StorageUiState before, StorageUiState expectedAfter,
            IReadOnlyDictionary<int, int> stackSizes, FactoryEntitySnapshot entity, string protectedStackHash)
        {
            Storage = storage;
            Before = before;
            ExpectedAfter = expectedAfter;
            StackSizes = stackSizes;
            Entity = entity;
            ProtectedStackHash = protectedStackHash;
        }

        public StorageComponent Storage { get; }
        public StorageUiState Before { get; }
        public StorageUiState ExpectedAfter { get; }
        public IReadOnlyDictionary<int, int> StackSizes { get; }
        public FactoryEntitySnapshot Entity { get; }
        public string ProtectedStackHash { get; }
    }

    internal static string? TryCaptureStorageCapacityStateHash(PlanetFactory factory, FactoryEntitySnapshot selection)
    {
        if (StorageConfigurationSelectionPolicy.ResolveTarget(selection) <= 0
            || !EmptyStorageDismantlePolicy.BoundedPool(factory.factoryStorage.storageCursor, factory.factoryStorage.storagePool.Length))
            return null;
        try
        {
            var stack = selection.Stack!;
            var links = stack.Layers.Select(layer => ReadStorageStackMember(factory, stack, layer.ObjectId))
                .Where(storage => storage is not null).Select(storage => (object?)StorageLinksFingerprint(storage!)).ToArray();
            return StorageConfigurationSelectionPolicy.CapacityStateHash(selection,
                CanonicalStateHash.Combine("storage-capacity-links-v1", links));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static string StorageLinksFingerprint(StorageComponent storage) => CanonicalStateHash.Combine(
        "storage-links-v1", storage.id, storage.entityId, storage.previous, storage.next, storage.bottom, storage.top,
        storage.previousStorage?.id, storage.nextStorage?.id, storage.bottomStorage?.id, storage.topStorage?.id,
        storage.isPlayerInventory, storage.size);

    private static bool StorageFilterChangesUnlocked(StorageUiState before, StorageUiState after) =>
        after.Grids.Select((grid, i) => grid.Filter == 0 || grid.Filter == before.Grids[i].Filter
            || GameMain.history.ItemUnlocked(grid.Filter)).All(unlocked => unlocked);

    private static bool TryCaptureConfigurableStorage(int entityId, int extraFilter,
        out StorageComponent? storage, out StorageUiState? state, out IReadOnlyDictionary<int, int>? sizes)
    {
        storage = null; state = null; sizes = null;
        var factory = GameMain.localPlanet?.factory;
        if (factory is null || entityId <= 0 || entityId >= factory.entityCursor
            || entityId >= factory.entityPool.Length || factory.entityPool[entityId].id != entityId
            || factory.entityPool[entityId].protoId is not (2101 or 2102) || !TryGetStorage(factory, entityId, out storage)
            || storage is null || storage.id != factory.entityPool[entityId].storageId || storage.entityId != entityId
            || storage.isPlayerInventory
            || storage.size < 1 || storage.size > BlueprintStoragePolicy.MaximumGridCount
            || storage.grids is null || storage.grids.Length != storage.size
            || (storage.type != EStorageType.Default && storage.type != EStorageType.Filtered)) return false;
        var grids = storage.grids.Select(grid => new StorageUiGrid(grid.itemId, grid.count, grid.inc, grid.filter, grid.stackSize)).ToArray();
        var catalog = new Dictionary<int, int>();
        foreach (var itemId in grids.Select(grid => grid.ItemId).Concat(grids.Select(grid => grid.Filter)).Append(extraFilter).Distinct())
        {
            if (itemId == 0) continue;
            if (itemId < 0 || itemId >= 12000 || itemId >= StorageComponent.itemStackCount.Length
                || LDB.items.Select(itemId) is null || StorageComponent.itemStackCount[itemId] <= 0) return false;
            catalog[itemId] = StorageComponent.itemStackCount[itemId];
        }
        state = new StorageUiState(storage.type == EStorageType.Default ? "default" : "filtered", storage.bans, grids);
        try { StorageConfigurationPolicy.Validate(state, catalog); }
        catch (ArgumentException) { return false; }
        sizes = catalog;
        return true;
    }

    private string CaptureStorageStackBoundary(int selectedId, int targetId)
    {
        var factory = GameMain.localPlanet!.factory;
        if (!EmptyStorageDismantlePolicy.BoundedPool(factory.factoryStorage.storageCursor, factory.factoryStorage.storagePool.Length))
            throw new InvalidOperationException("storage_native_pool_unavailable");
        var stack = _reader.CaptureNativeStack(factory, selectedId);
        if (!stack.Complete || stack.State != "observed" || stack.Layers.Count(layer => layer.ObjectId == targetId) != 1)
            throw new InvalidOperationException("storage_complete_stack_unavailable");
        var links = new List<object?>();
        stack.CapturedAtGameTick = 0; stack.StateHash = string.Empty;
        foreach (var layer in stack.Layers)
        {
            layer.EndpointStateHash = string.Empty;
            if (layer.ObjectId == targetId) layer.StorageConfiguration = null;
            var storage = ReadStorageStackMember(factory, stack, layer.ObjectId);
            if (storage is null) continue;
            links.Add(StorageLinksFingerprint(storage));
            if (layer.ObjectId != targetId)
            {
                links.Add(storage.type); links.Add(storage.bans);
                foreach (var grid in storage.grids.Take(storage.size))
                { links.Add(grid.itemId); links.Add(grid.count); links.Add(grid.inc); links.Add(grid.filter); links.Add(grid.stackSize); }
            }
        }
        foreach (var attachment in stack.Attachments)
        {
            attachment.Entity.CapturedAtGameTick = 0;
            attachment.Entity.StateHash = attachment.Entity.EndpointStateHash = attachment.Entity.ConfigurationStateHash = string.Empty;
        }
        return CanonicalStateHash.Combine("storage-protected-stack-v1", PluginJson.Serialize(stack),
            CanonicalStateHash.Combine("storage-native-peer-links", links.ToArray()));
    }

    private static StorageComponent? ReadStorageStackMember(PlanetFactory factory, NativeStackSnapshot stack, int id)
    {
        var entity = factory.entityPool[id];
        var storageId = entity.storageId;
        if (storageId <= 0 && entity.protoId is not (2101 or 2102)) return null;
        var native = factory.factoryStorage;
        if (storageId <= 0 || storageId >= native.storageCursor || storageId >= native.storagePool.Length)
            throw new InvalidOperationException("storage_stack_component_binding_unavailable");
        var storage = native.storagePool[storageId];
        if (storage is null || storage.id != storageId || storage.entityId != id
            || storage.size < 1 || storage.size > BlueprintStoragePolicy.MaximumGridCount
            || storage.grids is null || storage.grids.Length < storage.size)
            throw new InvalidOperationException("storage_stack_component_binding_unavailable");
        foreach (var linked in new[] { storage.previousStorage, storage.nextStorage, storage.bottomStorage, storage.topStorage })
            if (linked is not null && (linked.id <= 0 || linked.id >= native.storageCursor
                || !ReferenceEquals(native.storagePool[linked.id], linked)
                || !stack.Layers.Any(member => member.ObjectId == linked.entityId)))
                throw new InvalidOperationException("storage_stack_cached_reference_unavailable");
        return storage;
    }

    private sealed partial class NormalActionPlanPayload
    {
        public string StorageOperation { get; private set; } = string.Empty;
        public int StorageBannedGridCount { get; private set; } = -1;
        public string StorageNativeStateHash { get; private set; } = string.Empty;
        public string StorageIdentityStateHash { get; private set; } = string.Empty;
        public string StorageEndpointStateHash { get; private set; } = string.Empty;
        public StorageUiState? StorageExpectedAfter { get; private set; }
        public int StorageSelectionObjectId { get; set; }
        public string StorageSelectionStateHash { get; set; } = string.Empty;
        public string? StorageCapacityStateHash { get; set; }
        public string StorageProtectedStackHash { get; set; } = string.Empty;

        public static NormalActionPlanPayload StorageConfiguration(string sessionId, int planetId, int entityId,
            string factoryHash, string endpointHash, string identityHash, string nativeHash, string expectedHash, string operation, int filter, int bans,
            StorageUiState after) => new NormalActionPlanPayload
        {
            ActionKind = NormalActionKinds.ConfigureBuilding, ConfigureMode = BuildingConfigurationModes.StorageCapacity,
            SessionId = sessionId, PlanetId = planetId, EntityId = entityId, FactoryStateHash = factoryHash,
            StorageEndpointStateHash = endpointHash, StorageIdentityStateHash = identityHash,
            StorageNativeStateHash = nativeHash, ExpectedStateHash = expectedHash, StorageOperation = operation,
            ConfigureFilterItemId = filter, StorageBannedGridCount = bans, StorageExpectedAfter = after,
        };
    }
}
