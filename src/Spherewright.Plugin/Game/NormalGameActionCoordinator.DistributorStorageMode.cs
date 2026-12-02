using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Sessions;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private GameCallResult<PreparedNormalAction> PrepareDistributorStorageMode(string? sessionId,
        PrepareConfigureBuildingRequest request, SessionState session)
    {
        if (!DistributorStorageModePolicy.HasExclusiveParameters(request)
            || DistributorStorageModePolicy.TargetMode(request.Mode) is not { } target)
            return InvalidPlan("Use one distributor storage mode, its exact filter and the default unrelated arguments.");
        var binding = ReadDistributorCourierBinding(sessionId, request.PlanetId, request.EntityId);
        if (binding is null) return NotReadyPlan("The exact local distributor and its reachable storage attachment are unavailable.");
        if (binding.Stack.StateHash != request.ExpectedFactoryStateHash)
            return StalePlan("The distributor stack changed after inspection.");
        if (!DistributorStorageModePolicy.CanSetStorageOnly(binding.State.PlayerMode, binding.State.StorageMode, binding.State.FilterItemId))
            return InvalidPlan("Use a storage-only distributor or an unconfigured distributor with an empty filter and storage role.");
        if (!CanConfigureDistributorStorage(binding, target, request.FilterItemId))
            return StalePlan("The distributor requires a changed setting, an unlocked filter and no affected courier orders.");

        var expected = DistributorStorageModeFingerprint(binding, target, request.FilterItemId);
        var payload = NormalActionPlanPayload.Configure(sessionId!, request.PlanetId, expected, binding.Stack.StateHash,
            request.EntityId, 0, request.Mode, 0, request.FilterItemId, string.Empty, -1, -1, -1, 0, 0, 0,
            LogisticsStorageLogics.None, LogisticsStorageLogics.None, 0);
        payload.DistributorCouriers = binding;
        var prepared = AddPreparedPlan(payload, session, 1,
            "Configures the Native storage filter and role on the selected distributor. Later courier dispatch is ordinary simulation.");
        if (prepared.Success && prepared.Value is { } plan)
        {
            plan.PlannedDistributorStorageMode = new()
            {
                EvidenceVersion = DistributorStorageModePolicy.EvidenceVersion, EntityId = request.EntityId,
                ComponentId = binding.State.ComponentId, StorageMode = target, FilterItemId = request.FilterItemId,
                PlayerModeBefore = binding.State.PlayerMode, PlayerModeAfter = (int)EPlayerDeliveryMode.None,
                StackStateHash = binding.Stack.StateHash,
            };
        }
        return prepared;
    }

    private bool CanConfigureDistributorStorage(DistributorCourierBinding binding, int target, int filterItemId)
    {
        var state = binding.State;
        var distributor = binding.Distributor;
        if ((_flightCheckpoints.VoyagerJourney is { } journey && !IsVoyagerJourneyClosed(journey))
            || state.StorageMode is < 0 or > 2
            || !DistributorStorageModePolicy.CanSetStorageOnly(state.PlayerMode, state.StorageMode, state.FilterItemId)
            || state.IdleCouriers < 0 || state.IdleCouriers > state.CourierCapacity || state.WorkingCouriers != 0
            || state.HeldItemCount != 0 || state.HeldCargo.Any(cargo => cargo.Count != 0 || cargo.Inc != 0)
            || distributor.playerOrdered != 0 || distributor.storageOrdered != 0
            || state.PlayerMode == (int)EPlayerDeliveryMode.None && target == state.StorageMode && filterItemId == state.FilterItemId
            || (target == (int)EStorageDeliveryMode.None ? filterItemId != 0
                : filterItemId <= 0 || filterItemId == 1099 || LDB.items.Select(filterItemId) is null
                  || !GameMain.history.ItemUnlocked(filterItemId)))
            return false;

        var transport = binding.Factory.transport;
        if (transport.dispenserCursor > transport.dispenserPool.Length) return false;
        for (var index = 1; index < transport.dispenserCursor; index++)
        {
            var other = transport.dispenserPool[index];
            if (other is null || other.id != index || other.workCourierCount == 0) continue;
            if (other.orders is null || other.workCourierDatas is null || other.workCourierCount < 0
                || other.workCourierCount > other.orders.Length || other.workCourierCount > other.workCourierDatas.Length)
                return false;
            for (var i = 0; i < other.workCourierCount; i++)
                if (other.orders[i].otherId == distributor.id || other.workCourierDatas[i].endId == distributor.id)
                    return false;
        }
        return true;
    }

    private static string DistributorStorageModeFingerprint(DistributorCourierBinding binding, int target, int filter)
        => CanonicalStateHash.Combine("distributor-storage-mode-v1", binding.Stack.StateHash,
            binding.State.ComponentId, target, filter);

    private BridgeError? RevalidateDistributorStorageMode(NormalActionPlanPayload plan, out DistributorCourierBinding? binding)
    {
        binding = ReadDistributorCourierBinding(plan.SessionId, plan.PlanetId, plan.EntityId);
        if (binding is null || plan.DistributorCouriers is not { } original || !SameDistributorBinding(original, binding)
            || DistributorStorageModePolicy.TargetMode(plan.ConfigureMode) is not { } target
            || !CanConfigureDistributorStorage(binding, target, plan.ConfigureFilterItemId)
            || DistributorStorageModeFingerprint(binding, target, plan.ConfigureFilterItemId) != plan.ExpectedStateHash)
            return Stale("The Native distributor, filter, storage settings or affected courier orders changed.");
        return null;
    }

    private void ExecuteDistributorStorageMode(ActionRecord action)
    {
        var plan = action.Plan;
        var error = RevalidateDistributorStorageMode(plan, out var before);
        if (error is not null || before is null || DistributorStorageModePolicy.TargetMode(plan.ConfigureMode) is not { } target)
            throw new InvalidOperationException(error?.Message ?? "The Native distributor storage-mode binding is unavailable.");
        var layers = before.Stack.Layers.Select(layer => layer.ObjectId).ToArray();
        var storage = _reader.CaptureNativeStackContents(before.Factory, layers);
        var package = CapturePlayerPackageState(before.Player);

        var transport = before.Factory.transport;
        // A new Native distributor starts in Both with no filter or storage pairing.
        // Close that empty player mode before assigning the storage item and role.
        transport.SetDispenserPlayerDeliveryMode(before.State.ComponentId, EPlayerDeliveryMode.None);
        transport.SetDispenserFilter(before.State.ComponentId, plan.ConfigureFilterItemId);
        transport.SetDispenserStorageDeliveryMode(before.State.ComponentId, (EStorageDeliveryMode)target);

        var after = ReadDistributorCourierBinding(plan.SessionId, plan.PlanetId, plan.EntityId);
        if (after is null || !SameNativeDistributor(before, after) || before.Stack.TopObjectId != after.Stack.TopObjectId
            || before.State.StorageId != after.State.StorageId || after.State.FilterItemId != plan.ConfigureFilterItemId
            || after.State.StorageMode != target || after.State.PlayerMode != (int)EPlayerDeliveryMode.None
            || before.State.IdleCouriers != after.State.IdleCouriers || before.State.WorkingCouriers != after.State.WorkingCouriers
            || before.State.CourierCapacity != after.State.CourierCapacity || before.State.Energy != after.State.Energy
            || before.State.AutoReplenishCouriers != after.State.AutoReplenishCouriers
            || before.State.HeldItemCount != after.State.HeldItemCount || !SameCourierCargo(before.State.HeldCargo, after.State.HeldCargo)
            || CapturePlayerPackageState(after.Player) != package || _reader.CaptureNativeStackContents(after.Factory, layers) != storage)
            throw new InvalidOperationException("The Native storage mode or same-tick preservation was not proved. Retain the original action.");

        action.TargetObjectId = plan.EntityId;
        action.TargetItemId = plan.ConfigureFilterItemId;
        action.BeforeTargetAmount = before.State.StorageMode;
        action.AfterTargetAmount = target;
        action.AfterStateHash = DistributorStorageModeFingerprint(after, target, plan.ConfigureFilterItemId);
        Complete(action, "Native distributor storage filter and mode changed with original stock, fleet and other settings preserved.");
    }
}
