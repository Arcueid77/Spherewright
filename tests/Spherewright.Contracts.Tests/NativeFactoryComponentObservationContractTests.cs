using System.Text.Json;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Contracts.Tests;

public sealed class NativeFactoryComponentObservationContractTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    [Fact]
    public void ExistingFactoryEntityWireShapeDoesNotGainNativeComponentDetail()
    {
        var json = JsonSerializer.Serialize(new FactoryEntitySnapshot(), Options);
        using var document = JsonDocument.Parse(json);

        Assert.DoesNotContain("flowMonitor", document.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.DoesNotContain("nativeFactoryComponent", document.RootElement.EnumerateObject().Select(property => property.Name));
    }

    [Fact]
    public void NativeFlowMonitorObservationNamesComponentAndPublicEntityIdsSeparately()
    {
        var observation = new NativeFactoryComponentObservationSnapshot
        {
            State = NativeFactoryComponentObservationStates.Observed,
            FlowMonitor = new NativeFlowMonitorObservationSnapshot
            {
                MonitorComponentId = 7,
                ConnectionState = NativeFlowMonitorConnectionStates.Connected,
                TargetBeltComponentId = 11,
                TargetBeltObjectId = 901,
                PeriodTickCount = 60,
                CargoFlowRaw = 180,
                CargoSpeedRaw = 180,
                TotalCargoBytesRaw = 360,
            },
        };
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(observation, Options));
        var flow = document.RootElement.GetProperty("flowMonitor");

        Assert.Equal(11, flow.GetProperty("targetBeltComponentId").GetInt32());
        Assert.Equal(901, flow.GetProperty("targetBeltObjectId").GetInt32());
        Assert.Equal(180, flow.GetProperty("cargoSpeedRaw").GetInt32());
    }

    [Fact]
    public void NativeLandmarkMarkerObservationExposesOnlyVerifiedNonTextFields()
    {
        var observation = new NativeFactoryComponentObservationSnapshot
        {
            ItemId = 2401,
            ComponentKind = "landmark-marker",
            State = NativeFactoryComponentObservationStates.Observed,
            LandmarkMarker = new NativeLandmarkMarkerObservationSnapshot
            {
                MarkerComponentId = 7,
                GlobalMarkerId = 19,
                EntityObjectId = 42,
                AstroId = 1001,
                Position = new Vector3Snapshot { X = 1f, Y = 2f, Z = 3f },
                IconId = 6,
                VisibilityModeNativeValue = 2,
                DetailLevelNativeValue = 1,
                Offline = false,
                ColorNativeValue = 83,
                PowerNative = 0.75f,
                Radius = 1.25f,
                Height = 10f,
            },
        };

        var json = JsonSerializer.Serialize(observation, Options);
        using var document = JsonDocument.Parse(json);
        var marker = document.RootElement.GetProperty("landmarkMarker");

        Assert.Equal(7, marker.GetProperty("markerComponentId").GetInt32());
        Assert.Equal(19, marker.GetProperty("globalMarkerId").GetInt32());
        Assert.Equal(42, marker.GetProperty("entityObjectId").GetInt32());
        Assert.Equal(1001, marker.GetProperty("astroId").GetInt32());
        Assert.Equal(3f, marker.GetProperty("position").GetProperty("z").GetSingle());
        Assert.Equal(6, marker.GetProperty("iconId").GetInt32());
        Assert.Equal(2, marker.GetProperty("visibilityModeNativeValue").GetInt32());
        Assert.DoesNotContain("name", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("word", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tags", json, StringComparison.OrdinalIgnoreCase);
    }
}
