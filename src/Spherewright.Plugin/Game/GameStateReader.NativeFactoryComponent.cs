using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Errors;
using Spherewright.Plugin.Hosting;

namespace Spherewright.Plugin.Game;

internal sealed partial class GameStateReader
{
    private const int NativeFlowMonitorItemId = 2030;

    public GameCallResult<NativeFactoryComponentObservationSnapshot> InspectFactoryComponentOnMainThread(
        string? requestedSessionId,
        InspectFactoryComponentRequest request)
    {
        var accessError = ValidateOwnedPlanetOnMainThread(requestedSessionId, request.PlanetId, out var factory);
        if (accessError is not null)
            return GameCallResult<NativeFactoryComponentObservationSnapshot>.Failed(accessError);

        if (request.ObjectId <= 0)
            return GameCallResult<NativeFactoryComponentObservationSnapshot>.Failed(InvalidRequest(
                "Factory component detail requires one positive built entity ID.",
                "Use the exact positive objectId from the current local factory."));

        if (request.ObjectId >= factory!.entityCursor || request.ObjectId >= factory.entityPool.Length)
            return InvalidFactoryComponent("The selected factory entity no longer exists in the local factory.");

        ref var entity = ref factory.entityPool[request.ObjectId];
        if (entity.id != request.ObjectId || entity.protoId <= 0)
            return InvalidFactoryComponent("The selected factory entity identity is incomplete or inconsistent.");

        var capturedAtGameTick = GameMain.gameTick;
        var componentKind = GetComponentKind(ref entity);
        if (entity.protoId != NativeFlowMonitorItemId)
        {
            return GameCallResult<NativeFactoryComponentObservationSnapshot>.Succeeded(new NativeFactoryComponentObservationSnapshot
            {
                SessionId = _sessions.SessionId!,
                PlanetId = factory.planetId,
                ObjectId = request.ObjectId,
                ItemId = entity.protoId,
                ComponentKind = componentKind,
                CapturedAtGameTick = capturedAtGameTick,
                State = NativeFactoryComponentObservationStates.Unsupported,
                ReasonCode = "native_component_type_not_supported",
            });
        }

        var result = new NativeFactoryComponentObservationSnapshot
        {
            SessionId = _sessions.SessionId!,
            PlanetId = factory.planetId,
            ObjectId = request.ObjectId,
            ItemId = entity.protoId,
            ComponentKind = "flow-monitor",
            CapturedAtGameTick = capturedAtGameTick,
            State = NativeFactoryComponentObservationStates.Unavailable,
        };

        var monitorId = entity.monitorId;
        var traffic = factory.cargoTraffic;
        if (monitorId <= 0)
            return Unavailable(result, "monitor_component_id_missing");
        if (traffic?.monitorPool is null || traffic.monitorCursor <= monitorId
            || monitorId >= traffic.monitorPool.Length)
            return Unavailable(result, "monitor_pool_unavailable");

        var monitor = traffic.monitorPool[monitorId];
        if (monitor.id != monitorId || monitor.entityId != request.ObjectId)
            return Unavailable(result, monitor.id != monitorId
                ? "monitor_pool_identity_mismatch"
                : "monitor_entity_binding_mismatch");

        try
        {
            NativeCompatibility.RequireMethod(typeof(CargoTraffic), nameof(CargoTraffic.GetBeltConnectedToMonitor),
                false, typeof(int), typeof(int));
            NativeCompatibility.RequireMethod(typeof(MonitorComponent), nameof(MonitorComponent.GetCargoSpeed),
                false, typeof(int));
            NativeCompatibility.RequireMethod(typeof(MonitorComponent), "get_curPeriodTickCount", false, typeof(int));
        }
        catch (MissingMemberException)
        {
            return Unavailable(result, "native_monitor_api_unsupported");
        }

        var rawTargetBeltId = monitor.targetBeltId;
        var connectedBeltId = 0;
        var beltPoolId = 0;
        var beltEntityId = 0;
        var targetEntityId = 0;
        var targetEntityBeltId = 0;
        var targetEntityProtoId = 0;
        if (rawTargetBeltId < 0)
            return Unavailable(result, "target_belt_component_id_invalid");
        if (rawTargetBeltId > 0)
        {
            if (traffic.beltPool is null || traffic.beltCursor <= rawTargetBeltId
                || rawTargetBeltId >= traffic.beltPool.Length)
                return Unavailable(result, "target_belt_pool_reference_invalid");

            connectedBeltId = traffic.GetBeltConnectedToMonitor(monitorId);
            ref var belt = ref traffic.beltPool[rawTargetBeltId];
            beltPoolId = belt.id;
            beltEntityId = belt.entityId;
            if (beltEntityId > 0 && beltEntityId < factory.entityCursor
                && beltEntityId < factory.entityPool.Length)
            {
                ref var targetEntity = ref factory.entityPool[beltEntityId];
                targetEntityId = targetEntity.id;
                targetEntityBeltId = targetEntity.beltId;
                targetEntityProtoId = targetEntity.protoId;
            }
        }
        else
        {
            // Native safely returns zero for a disconnected monitor. Calling the
            // getter here independently checks the public relation readback.
            connectedBeltId = traffic.GetBeltConnectedToMonitor(monitorId);
        }

        var binding = NativeFlowMonitorBindingPolicy.Validate(
            request.ObjectId,
            entity.monitorId,
            monitor.id,
            monitor.entityId,
            rawTargetBeltId,
            connectedBeltId,
            beltPoolId,
            beltEntityId,
            targetEntityId,
            targetEntityBeltId,
            targetEntityProtoId);
        if (!binding.Available)
            return Unavailable(result, binding.ReasonCode ?? "native_component_binding_unavailable");

        result.State = NativeFactoryComponentObservationStates.Observed;
        result.FlowMonitor = new NativeFlowMonitorObservationSnapshot
        {
            MonitorComponentId = monitorId,
            ConnectionState = binding.ConnectionState,
            TargetBeltComponentId = binding.ConnectionState == NativeFlowMonitorConnectionStates.Connected
                ? rawTargetBeltId : null,
            TargetBeltObjectId = binding.ConnectionState == NativeFlowMonitorConnectionStates.Connected
                ? beltEntityId : null,
            Offset = monitor.offset,
            PeriodTickCount = monitor.curPeriodTickCount,
            CargoFilterItemId = monitor.cargoFilter,
            AlarmMode = monitor.alarmMode,
            SystemWarningMode = monitor.systemWarningMode,
            CargoFlowRaw = monitor.cargoFlow,
            CargoSpeedRaw = monitor.GetCargoSpeed(),
            TotalCargoBytesRaw = monitor.totalCargoBytes,
        };
        return GameCallResult<NativeFactoryComponentObservationSnapshot>.Succeeded(result);
    }

    private static GameCallResult<NativeFactoryComponentObservationSnapshot> InvalidFactoryComponent(string message) =>
        GameCallResult<NativeFactoryComponentObservationSnapshot>.Failed(BridgeError.Create(
            BridgeErrorCodes.InvalidEntity,
            message,
            false,
            "Refresh the local factory-entity list and retry with one current positive objectId."));

    private static GameCallResult<NativeFactoryComponentObservationSnapshot> Unavailable(
        NativeFactoryComponentObservationSnapshot result,
        string reasonCode)
    {
        result.State = NativeFactoryComponentObservationStates.Unavailable;
        result.ReasonCode = reasonCode;
        result.FlowMonitor = null;
        return GameCallResult<NativeFactoryComponentObservationSnapshot>.Succeeded(result);
    }
}
