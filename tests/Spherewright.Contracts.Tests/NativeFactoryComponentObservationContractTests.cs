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
}
