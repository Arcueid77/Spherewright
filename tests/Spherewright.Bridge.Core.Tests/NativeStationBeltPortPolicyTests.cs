using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Logistics;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class NativeStationBeltPortPolicyTests
{
    [Fact]
    public void RequestRequiresAnExactStationSourceAndExistingBeltInputOne()
    {
        var request = new PrepareBuildRequest
        {
            BuildingItemId = 2001,
            SourceObjectId = 17,
            SourcePortIndex = 0,
            ExpectedSourcePortStateHash = ValidHash,
            DestinationObjectId = 23,
            DestinationPortIndex = 1,
        };

        Assert.Null(NativeStationBeltPortPolicy.ValidateRequest(request));
        request.SourcePortIndex = 1;
        Assert.Null(NativeStationBeltPortPolicy.ValidateRequest(request));

        request.BeltPathMode = BeltPathModes.NativeGeodesic;
        Assert.Equal("station_belt_port_source_requires_native_grid", NativeStationBeltPortPolicy.ValidateRequest(request));
        request.BeltPathMode = BeltPathModes.NativeGrid;

        request.SourcePortIndex = 16;
        Assert.Equal("station_belt_port_source_binding_invalid", NativeStationBeltPortPolicy.ValidateRequest(request));
        request.SourcePortIndex = 0;
        request.ExpectedSourcePortStateHash = "bad";
        Assert.Equal("station_belt_port_source_binding_invalid", NativeStationBeltPortPolicy.ValidateRequest(request));
        request.ExpectedSourcePortStateHash = ValidHash;
        request.DestinationPortIndex = 0;
        Assert.Equal("station_belt_port_destination_binding_invalid", NativeStationBeltPortPolicy.ValidateRequest(request));
        request.DestinationPortIndex = 1;
        request.DestinationObjectId = null;
        Assert.Equal("station_belt_port_destination_binding_invalid", NativeStationBeltPortPolicy.ValidateRequest(request));
        request.DestinationObjectId = 23;
        request.SourceObjectId = null;
        Assert.Equal("station_belt_port_source_entity_required", NativeStationBeltPortPolicy.ValidateRequest(request));
        request.SourceObjectId = 17;
        request.BuildingItemId = 2002;
        Assert.Equal("station_belt_port_source_binding_requires_2001_belt", NativeStationBeltPortPolicy.ValidateRequest(request));
    }

    [Fact]
    public void ExactFreeUnselectedNativePortRequiresItsFreshHashAndExactIndex()
    {
        var station = Station();
        var hash = CanonicalStateHash.LogisticsStationBeltPort(station, station.LogisticsStation!.BeltSlots[0]);

        Assert.True(NativeStationBeltPortPolicy.IsExactFreeUnselectedSource(station, 0, hash, out var port));
        Assert.Equal(0, port!.NativePortIndex);
        Assert.False(NativeStationBeltPortPolicy.IsExactFreeUnselectedSource(station, 1, hash, out _));
        Assert.False(NativeStationBeltPortPolicy.IsExactFreeUnselectedSource(station, 0, ValidHash, out _));

        station.LogisticsStation.BeltSlots[0].StorageIndex = 1;
        Assert.False(NativeStationBeltPortPolicy.IsExactFreeUnselectedSource(station, 0, hash, out _));
        station.LogisticsStation.BeltSlots[0].StorageIndex = 0;
        station.LogisticsStation.BeltSlots[0].NativePortState = NativeStationBeltPortPolicy.Unavailable;
        Assert.False(NativeStationBeltPortPolicy.IsExactFreeUnselectedSource(station, 0, hash, out _));
    }

    [Fact]
    public void PortFingerprintIgnoresLiveCountsButBindsConfigurationAndNativePose()
    {
        var station = Station();
        var port = station.LogisticsStation!.BeltSlots[0];
        var original = CanonicalStateHash.LogisticsStationBeltPort(station, port);

        station.LogisticsStation.StorageSlots[0].Count = 123;
        station.LogisticsStation.StorageSlots[0].Inc = 8;
        station.LogisticsStation.ConfigurationStateHash = CanonicalStateHash.LogisticsStationConfiguration(station.LogisticsStation);
        station.EndpointStateHash = CanonicalStateHash.FactoryEndpoint(station);
        Assert.Equal(original, CanonicalStateHash.LogisticsStationBeltPort(station, port));

        station.LogisticsStation.StorageSlots[0].LocalLogic = "Supply";
        station.LogisticsStation.ConfigurationStateHash = CanonicalStateHash.LogisticsStationConfiguration(station.LogisticsStation);
        Assert.NotEqual(original, CanonicalStateHash.LogisticsStationBeltPort(station, port));
    }

    [Fact]
    public void StableTopologyAllowsOnlySelectedConnectionToChange()
    {
        var station = Station();
        var before = NativeStationBeltPortPolicy.TopologyHashExcludingSelectedConnection(station, 0);

        station.Connections[0].IsOutput = true;
        station.Connections[0].OtherObjectId = 90;
        station.Connections[0].OtherSlot = 1;
        var selected = station.LogisticsStation!.BeltSlots[0];
        selected.NativePortState = NativeStationBeltPortPolicy.Occupied;
        selected.Direction = "Output";
        selected.BeltComponentId = 40;
        selected.BeltEntityId = 90;
        selected.NativeConnectionIsOutput = true;
        selected.ConnectedObjectId = 90;
        selected.ConnectedSlot = 1;
        Assert.Equal(before, NativeStationBeltPortPolicy.TopologyHashExcludingSelectedConnection(station, 0));

        station.LogisticsStation.BeltSlots[1].StorageIndex = 2;
        Assert.NotEqual(before, NativeStationBeltPortPolicy.TopologyHashExcludingSelectedConnection(station, 0));
        var afterOtherPortChange = NativeStationBeltPortPolicy.TopologyHashExcludingSelectedConnection(station, 0);
        station.LogisticsStation.DroneTripRangeRaw = 5;
        Assert.NotEqual(afterOtherPortChange, NativeStationBeltPortPolicy.TopologyHashExcludingSelectedConnection(station, 0));
    }

    [Fact]
    public void TerminalReadbackRequiresExactReciprocalTargetIdentityAndUnselectedIdlePort()
    {
        var station = Station();
        var port = station.LogisticsStation!.BeltSlots[0];
        port.NativePortState = NativeStationBeltPortPolicy.Occupied;
        port.Direction = "Output";
        port.BeltComponentId = 40;
        port.BeltEntityId = 90;
        port.NativeConnectionIsOutput = true;
        port.ConnectedObjectId = 90;
        port.ConnectedSlot = 1;

        Assert.True(NativeStationBeltPortPolicy.ProvesCreatedUnselectedOutput(station, 0, 90));
        Assert.False(NativeStationBeltPortPolicy.ProvesCreatedUnselectedOutput(station, 0, 91));
        port.ConnectedSlot = 2;
        Assert.False(NativeStationBeltPortPolicy.ProvesCreatedUnselectedOutput(station, 0, 90));
        port.ConnectedSlot = 1;
        port.StorageIndex = 1;
        Assert.False(NativeStationBeltPortPolicy.ProvesCreatedUnselectedOutput(station, 0, 90));
        port.StorageIndex = 0;
        port.Counter = 1;
        Assert.False(NativeStationBeltPortPolicy.ProvesCreatedUnselectedOutput(station, 0, 90));
        port.Counter = 0;
        port.NativeConnectionIsOutput = false;
        Assert.False(NativeStationBeltPortPolicy.ProvesCreatedUnselectedOutput(station, 0, 90));
    }

    private static FactoryEntitySnapshot Station()
    {
        var entity = new FactoryEntitySnapshot
        {
            SessionId = "synthetic-session",
            PlanetId = 7,
            ObjectId = 17,
            ObjectKind = FactoryObjectKinds.Entity,
            ItemId = 2104,
            ComponentKind = "station",
            Position = new Vector3Snapshot { X = 100, Y = 200, Z = 300 },
            Rotation = new QuaternionSnapshot { W = 1 },
            Connections = Enumerable.Range(0, 16).Select(slot => new FactoryConnectionSnapshot { Slot = slot }).ToList(),
        };
        var station = new LogisticsStationSnapshot
        {
            SessionId = entity.SessionId,
            PlanetId = entity.PlanetId,
            EntityId = entity.ObjectId,
            StationId = 3,
            GalacticStationId = 4,
            BuildingItemId = entity.ItemId,
            Position = entity.Position,
            StorageSlots = new List<LogisticsStationStorageSlotSnapshot>
            {
                new() { Index = 0, ItemId = 5001, MaximumCount = 100, LocalLogic = "None", RemoteLogic = "None" },
            },
            BeltSlots = new List<LogisticsStationBeltSlotSnapshot>
            {
                Port(0, 100, 200, 300),
                Port(1, 101, 200, 300),
            },
        };
        entity.LogisticsStation = station;
        station.ConfigurationStateHash = CanonicalStateHash.LogisticsStationConfiguration(station);
        entity.EndpointStateHash = CanonicalStateHash.FactoryEndpoint(entity);
        return entity;
    }

    private static LogisticsStationBeltSlotSnapshot Port(int index, float x, float y, float z) => new()
    {
        Index = index,
        Direction = "None",
        NativePortIndex = index,
        NativeConnectionSlotIndex = index,
        NativePortState = NativeStationBeltPortPolicy.Free,
        NativeWorldPosition = new Vector3Snapshot { X = x, Y = y, Z = z },
        NativeWorldRotation = new QuaternionSnapshot { W = 1 },
        NativeConnectionIsOutput = false,
        ConnectedObjectId = 0,
        StorageIndex = 0,
    };

    private const string ValidHash = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
}
