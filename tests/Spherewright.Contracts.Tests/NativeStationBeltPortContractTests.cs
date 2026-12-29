using System.Text.Json;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Logistics;
using Xunit;

namespace Spherewright.Contracts.Tests;

public sealed class NativeStationBeltPortContractTests
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [Fact]
    public void ExactSourceAndDestinationPortBindingsRoundTrip()
    {
        var original = new PrepareBuildRequest
        {
            BuildingItemId = 2001,
            SourceObjectId = 17,
            ExpectedSourceStateHash = "sha256:entity",
            SourcePortIndex = 4,
            ExpectedSourcePortStateHash = "sha256:port",
            DestinationObjectId = 29,
            ExpectedDestinationStateHash = "sha256:destination",
            DestinationPortIndex = 1,
        };

        var restored = JsonSerializer.Deserialize<PrepareBuildRequest>(JsonSerializer.Serialize(original, Json), Json)!;
        Assert.Equal(4, restored.SourcePortIndex);
        Assert.Equal("sha256:port", restored.ExpectedSourcePortStateHash);
        Assert.Equal(1, restored.DestinationPortIndex);
    }

    [Fact]
    public void NativeStationPortReadAndPlanEchoRoundTrip()
    {
        var original = new FactoryEntitySnapshot
        {
            LogisticsStation = new LogisticsStationSnapshot
            {
                BeltSlots = new List<LogisticsStationBeltSlotSnapshot>
                {
                    new()
                    {
                        Index = 4,
                        NativePortIndex = 4,
                        NativeConnectionSlotIndex = 4,
                        NativePortState = "free",
                        NativeWorldPosition = new Vector3Snapshot { X = 101, Y = 202, Z = 303 },
                        NativeWorldRotation = new QuaternionSnapshot { W = 1 },
                        NativeConnectionIsOutput = false,
                        ConnectedObjectId = 0,
                        NativePortStateHash = "sha256:port",
                    },
                },
            },
        };
        var restored = JsonSerializer.Deserialize<FactoryEntitySnapshot>(JsonSerializer.Serialize(original, Json), Json)!;
        var port = Assert.Single(restored.LogisticsStation!.BeltSlots);
        Assert.Equal(4, port.NativePortIndex);
        Assert.Equal(4, port.NativeConnectionSlotIndex);
        Assert.Equal("free", port.NativePortState);
        Assert.Equal(101, port.NativeWorldPosition!.X);
        Assert.False(port.NativeConnectionIsOutput);
        Assert.Equal(0, port.ConnectedObjectId);
        Assert.Equal("sha256:port", port.NativePortStateHash);

        var plan = new BeltPathPlanSnapshot
        {
            SourceBindingMode = "native_device_port",
            DestinationBindingMode = "non_removing_belt_cover",
            SourcePortIndex = 4,
            SourcePortStateHash = "sha256:port",
            SourcePortPosition = port.NativeWorldPosition,
            SourcePortRotation = port.NativeWorldRotation,
            DestinationPortIndex = 1,
        };
        var restoredPlan = JsonSerializer.Deserialize<BeltPathPlanSnapshot>(JsonSerializer.Serialize(plan, Json), Json)!;
        Assert.Equal(4, restoredPlan.SourcePortIndex);
        Assert.Equal("sha256:port", restoredPlan.SourcePortStateHash);
        Assert.Equal(101, restoredPlan.SourcePortPosition!.X);
        Assert.Equal(1, restoredPlan.DestinationPortIndex);
    }
}
