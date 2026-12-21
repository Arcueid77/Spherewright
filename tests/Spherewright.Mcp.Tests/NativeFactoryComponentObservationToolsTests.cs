using System.ComponentModel;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Spherewright.Contracts.Factory;
using Spherewright.Mcp.BridgeClient;
using Spherewright.Mcp.Tools;
using Xunit;

namespace Spherewright.Mcp.Tests;

public sealed class NativeFactoryComponentObservationToolsTests
{
    [Fact]
    public async Task DetailRouteMapsOneExactLocalEntityRead()
    {
        var bridge = DispatchProxy.Create<IBridgeClient, ComponentProxy>();
        var proxy = (ComponentProxy)bridge;

        var result = await SpherewrightTools.InspectFactoryComponentAsync(bridge, "fixture-session", 104, 901);

        Assert.False(result.IsError);
        Assert.Equal(1, proxy.Calls);
        Assert.Equal("fixture-session", proxy.SessionId);
        Assert.Equal(104, proxy.Request!.PlanetId);
        Assert.Equal(901, proxy.Request.ObjectId);
        Assert.True(result.StructuredContent!.Value.GetProperty("result").GetProperty("flowMonitor")
            .GetProperty("targetBeltComponentId").GetInt32() == 11);
    }

    [Fact]
    public void RouteIsReadOnlyAndKeepsTheExistingEntityInspectionTool()
    {
        var method = typeof(SpherewrightTools).GetMethod(nameof(SpherewrightTools.InspectFactoryComponentAsync))!;
        var attribute = method.GetCustomAttribute<McpServerToolAttribute>()!;
        Assert.Equal("spherewright_inspect_factory_component", attribute.Name);
        Assert.True(attribute.ReadOnly);
        Assert.False(attribute.Destructive);
        Assert.NotNull(typeof(SpherewrightTools).GetMethod(nameof(SpherewrightTools.InspectFactoryEntityAsync)));
        Assert.Contains("raw Native values", method.GetCustomAttribute<DescriptionAttribute>()!.Description);
    }

    public class ComponentProxy : DispatchProxy
    {
        public int Calls { get; private set; }
        public string? SessionId { get; private set; }
        public InspectFactoryComponentRequest? Request { get; private set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != nameof(IBridgeClient.InspectFactoryComponentAsync))
                throw new InvalidOperationException("Only the exact read-only component detail route is permitted by this fixture.");
            Calls++;
            SessionId = (string)args![0]!;
            Request = (InspectFactoryComponentRequest)args[1]!;
            return Task.FromResult(BridgeCallResult<NativeFactoryComponentObservationSnapshot>.Succeeded(new()
            {
                SessionId = SessionId,
                PlanetId = Request.PlanetId,
                ObjectId = Request.ObjectId,
                ItemId = 2030,
                ComponentKind = "flow-monitor",
                CapturedAtGameTick = 7,
                State = NativeFactoryComponentObservationStates.Observed,
                FlowMonitor = new NativeFlowMonitorObservationSnapshot
                {
                    MonitorComponentId = 7,
                    ConnectionState = NativeFlowMonitorConnectionStates.Connected,
                    TargetBeltComponentId = 11,
                    TargetBeltObjectId = 901,
                },
            }));
        }
    }
}
