using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Errors;
using Spherewright.Plugin.Hosting;

namespace Spherewright.Plugin.Game;

internal sealed partial class GameStateReader
{
    private const int NativeFlowMonitorItemId = 2030;
    // Use the exact Native item identity for the 29659 marker prefab.
    private const int NativeLandmarkMarkerItemId = ItemProto.kMarkerId;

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
        if (entity.protoId != NativeFlowMonitorItemId && entity.protoId != NativeLandmarkMarkerItemId)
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

        if (entity.protoId == NativeLandmarkMarkerItemId)
        {
            var markerResult = new NativeFactoryComponentObservationSnapshot
            {
                SessionId = _sessions.SessionId!,
                PlanetId = factory.planetId,
                ObjectId = request.ObjectId,
                ItemId = entity.protoId,
                ComponentKind = "landmark-marker",
                CapturedAtGameTick = capturedAtGameTick,
                State = NativeFactoryComponentObservationStates.Unavailable,
            };
            return ObserveLandmarkMarker(factory, request.ObjectId, entity.markerId, markerResult);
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

    private static GameCallResult<NativeFactoryComponentObservationSnapshot> ObserveLandmarkMarker(
        PlanetFactory factory,
        int selectedEntityObjectId,
        int entityMarkerComponentId,
        NativeFactoryComponentObservationSnapshot result)
    {
        if (entityMarkerComponentId <= 0)
            return Unavailable(result, "marker_component_id_missing");

        var digitalSystem = factory.digitalSystem;
        if (digitalSystem is null || !ReferenceEquals(digitalSystem.factory, factory)
            || !ReferenceEquals(digitalSystem.planet, factory.planet) || digitalSystem.markers is null)
            return Unavailable(result, "marker_local_system_unavailable");

        var localPool = digitalSystem.markers;
        if (localPool.buffer is null || localPool.cursor <= entityMarkerComponentId
            || entityMarkerComponentId >= localPool.buffer.Length)
            return Unavailable(result, "marker_local_pool_reference_invalid");

        var localMarker = localPool.buffer[entityMarkerComponentId];
        if (localMarker is null)
            return Unavailable(result, "marker_local_pool_entry_missing");

        var gameData = factory.gameData;
        var galacticDigital = gameData?.galacticDigital;
        if (gameData is null || galacticDigital is null || !ReferenceEquals(galacticDigital.gameData, gameData)
            || galacticDigital.markerPool is null)
            return Unavailable(result, "marker_global_pool_unavailable");

        var globalMarkerId = localMarker.gid;
        if (globalMarkerId <= 0 || galacticDigital.markerCursor <= globalMarkerId
            || globalMarkerId >= galacticDigital.markerPool.Length)
            return Unavailable(result, "marker_global_pool_reference_invalid");

        var globalMarker = galacticDigital.markerPool[globalMarkerId];
        if (globalMarker is null)
            return Unavailable(result, "marker_global_pool_entry_missing");

        var expectedAstroId = factory.planet.astroId;
        var binding = NativeLandmarkMarkerBindingPolicy.Validate(
            selectedEntityObjectId,
            entityMarkerComponentId,
            localMarker.id,
            localMarker.entityId,
            expectedAstroId,
            localMarker.astroId,
            localMarker.gid,
            globalMarkerId,
            globalMarker.gid,
            globalMarker.id,
            globalMarker.entityId,
            globalMarker.astroId,
            ReferenceEquals(localMarker, globalMarker));
        if (!binding.Available)
            return Unavailable(result, binding.ReasonCode ?? "marker_binding_unavailable");

        if (!IsFinite(localMarker.pos.x) || !IsFinite(localMarker.pos.y) || !IsFinite(localMarker.pos.z)
            || !IsFinite(localMarker.power) || !IsFinite(localMarker.radius) || !IsFinite(localMarker.height))
            return Unavailable(result, "marker_native_fields_invalid");

        result.State = NativeFactoryComponentObservationStates.Observed;
        result.LandmarkMarker = new NativeLandmarkMarkerObservationSnapshot
        {
            MarkerComponentId = localMarker.id,
            GlobalMarkerId = localMarker.gid,
            EntityObjectId = localMarker.entityId,
            AstroId = localMarker.astroId,
            Position = new Vector3Snapshot { X = localMarker.pos.x, Y = localMarker.pos.y, Z = localMarker.pos.z },
            IconId = localMarker.icon,
            VisibilityModeNativeValue = (int)localMarker.visibility,
            DetailLevelNativeValue = (int)localMarker.detailLevel,
            Offline = localMarker.offline,
            ColorNativeValue = localMarker.color,
            PowerNative = localMarker.power,
            Radius = localMarker.radius,
            Height = localMarker.height,
        };
        return GameCallResult<NativeFactoryComponentObservationSnapshot>.Succeeded(result);
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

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
        result.LandmarkMarker = null;
        return GameCallResult<NativeFactoryComponentObservationSnapshot>.Succeeded(result);
    }
}
