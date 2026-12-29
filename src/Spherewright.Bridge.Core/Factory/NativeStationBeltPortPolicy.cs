using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Logistics;

namespace Spherewright.Bridge.Core.Factory;

/// <summary>Fail-closed binding rules for exact Native logistics-station belt ports.</summary>
public static class NativeStationBeltPortPolicy
{
    public const string Free = "free";
    public const string Occupied = "occupied";
    public const string Unavailable = "unavailable";

    public static string? ValidateRequest(PrepareBuildRequest request)
    {
        if (request is null) return "station_belt_port_request_missing";
        var hasIndex = request.SourcePortIndex.HasValue;
        var hasHash = !string.IsNullOrWhiteSpace(request.ExpectedSourcePortStateHash);
        if (hasIndex != hasHash) return "station_belt_port_index_and_hash_must_be_paired";
        if (hasIndex && !request.SourceObjectId.HasValue) return "station_belt_port_source_entity_required";
        if (hasIndex && (request.SourcePortIndex!.Value < 0 || request.SourcePortIndex.Value >= 16
            || !ValidHash(request.ExpectedSourcePortStateHash))) return "station_belt_port_source_binding_invalid";
        if (hasIndex && request.BeltPathMode != BeltPathModes.NativeGrid)
            return "station_belt_port_source_requires_native_grid";
        if (hasIndex && (request.BeltEndpointPreview is not null || request.BeltRoutePreview is not null
            || request.CandidatePositions is not null))
            return "station_belt_port_source_requires_ordinary_build";
        if (request.DestinationPortIndex.HasValue
            && (!request.DestinationObjectId.HasValue || request.DestinationPortIndex.Value != 1))
            return "station_belt_port_destination_binding_invalid";
        if (hasIndex && request.BuildingItemId != 2001)
            return "station_belt_port_source_binding_requires_2001_belt";
        if (hasIndex && (!request.DestinationObjectId.HasValue || request.DestinationPortIndex != 1))
            return "station_belt_port_source_requires_explicit_belt_input";
        if (request.DestinationPortIndex.HasValue && request.BuildingItemId is not (2001 or 2002 or 2003))
            return "station_belt_port_destination_binding_requires_native_belt";
        return null;
    }

    public static bool IsExactFreeUnselectedSource(FactoryEntitySnapshot entity, int portIndex,
        string expectedPortStateHash, out LogisticsStationBeltSlotSnapshot? port)
    {
        port = FindPort(entity?.LogisticsStation, portIndex);
        if (entity is null || entity.ObjectKind != FactoryObjectKinds.Entity
            || entity.ComponentKind != "station" || entity.LogisticsStation is not { } station
            || station.IsCollector || station.IsVeinCollector
            || station.SessionId != entity.SessionId || station.PlanetId != entity.PlanetId
            || station.EntityId != entity.ObjectId || station.BuildingItemId != entity.ItemId
            || port is null || port.NativePortIndex != portIndex
            || port.NativeConnectionSlotIndex != portIndex || port.NativePortState != Free
            || port.Direction != "None" || port.BeltComponentId != 0 || port.BeltEntityId != 0
            || port.StorageIndex != 0 || port.Counter != 0 || port.NativeConnectionIsOutput != false
            || port.ConnectedObjectId != 0 || port.ConnectedSlot is not null
            || !ValidPose(port.NativeWorldPosition, port.NativeWorldRotation)
            || !ValidHash(expectedPortStateHash)) return false;

        var actualHash = CanonicalStateHash.LogisticsStationBeltPort(entity, port);
        return string.Equals(actualHash, expectedPortStateHash, StringComparison.Ordinal);
    }

    public static string TopologyHashExcludingSelectedConnection(FactoryEntitySnapshot entity, int portIndex) =>
        CanonicalStateHash.LogisticsStationBeltPortTopology(entity, portIndex);

    public static bool ProvesCreatedUnselectedOutput(FactoryEntitySnapshot stationEntity, int portIndex,
        int firstBeltObjectId) => firstBeltObjectId > 0
        && FindPort(stationEntity?.LogisticsStation, portIndex) is { } port
        && port.NativePortIndex == portIndex && port.NativeConnectionSlotIndex == portIndex
        && port.NativePortState == Occupied && port.Direction == "Output"
        && port.NativeConnectionIsOutput == true && port.ConnectedObjectId == firstBeltObjectId
        && port.ConnectedSlot == 1
        && port.BeltEntityId == firstBeltObjectId && port.StorageIndex == 0 && port.Counter == 0
        && ValidPose(port.NativeWorldPosition, port.NativeWorldRotation);

    public static bool ValidHash(string? value) => value is { Length: 71 }
        && value.StartsWith("sha256:", StringComparison.Ordinal)
        && value.Skip(7).All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));

    private static LogisticsStationBeltSlotSnapshot? FindPort(LogisticsStationSnapshot? station, int index) =>
        station?.BeltSlots is { } slots && index >= 0 && slots.Count(port => port.Index == index) == 1
            ? slots.Single(port => port.Index == index)
            : null;

    private static bool ValidPose(Vector3Snapshot? position, QuaternionSnapshot? rotation)
    {
        if (position is null || rotation is null || !Finite(position.X) || !Finite(position.Y) || !Finite(position.Z)
            || !Finite(rotation.X) || !Finite(rotation.Y) || !Finite(rotation.Z) || !Finite(rotation.W)) return false;
        var radiusSquared = (double)position.X * position.X + (double)position.Y * position.Y + (double)position.Z * position.Z;
        var rotationLengthSquared = (double)rotation.X * rotation.X + (double)rotation.Y * rotation.Y
            + (double)rotation.Z * rotation.Z + (double)rotation.W * rotation.W;
        return radiusSquared >= 1 && rotationLengthSquared is >= .95 and <= 1.05;
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
