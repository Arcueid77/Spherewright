using Spherewright.Contracts.Actions;
using Spherewright.Mcp.Tools;
using Spherewright.Mcp.BridgeClient;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Xunit;

namespace Spherewright.Mcp.Tests;

public sealed partial class SpherewrightToolsTests
{
    [Theory][InlineData(1,true)][InlineData(2,false)][InlineData(null,false)]
    public async Task VesselDeliverySettingRequiresTheExactNewPreparedEcho(int? echo,bool valid)
    {
        var bridge=new FakeBridgeClient(SuccessResult()) {ConfigurePlan=new PreparedNormalAction
        {Prepared=true,CommitAllowedNow=true,PlanToken="synthetic-delivery-token",PlannedStationVesselDeliveryMinimumPercent=echo}};
        var result=await SpherewrightTools.PrepareConfigureBuildingAsync(bridge,"synthetic-session",7,9,0,"synthetic-factory-hash",
            mode:BuildingConfigurationModes.LogisticsStationDelivery,stationVesselDeliveryMinimumPercent:1,
            expectedStationConfigurationStateHash:"synthetic-station-hash");
        Assert.Equal(!valid,result.IsError);
        if(!valid)Assert.DoesNotContain("synthetic-delivery-token",result.StructuredContent!.Value.GetRawText());
    }

    [Theory][InlineData(1,true)][InlineData(2,false)][InlineData(null,false)]
    public async Task DroneDeliverySettingRequiresItsOwnExactEcho(int? echo,bool valid)
    {
        var bridge=new FakeBridgeClient(SuccessResult()) {ConfigurePlan=new PreparedNormalAction
        {Prepared=true,CommitAllowedNow=true,PlanToken="synthetic-delivery-token",PlannedStationDroneDeliveryMinimumPercent=echo}};
        var result=await SpherewrightTools.PrepareConfigureBuildingAsync(bridge,"synthetic-session",7,9,0,"synthetic-factory-hash",
            mode:BuildingConfigurationModes.LogisticsStationDelivery,stationDroneDeliveryMinimumPercent:1,
            expectedStationConfigurationStateHash:"synthetic-station-hash");
        Assert.Equal(!valid,result.IsError);
        Assert.Equal(1,bridge.LastConfigureRequest!.StationDroneDeliveryMinimumPercent);
        if(!valid)Assert.DoesNotContain("synthetic-delivery-token",result.StructuredContent!.Value.GetRawText());
    }

    [Fact]
    public async Task DronePercentageCannotBeSmuggledIntoOtherModes()
    {
        var bridge=new FakeBridgeClient(SuccessResult());
        var result=await SpherewrightTools.PrepareConfigureBuildingAsync(bridge,"synthetic-session",7,9,0,"synthetic-factory-hash",
            mode:BuildingConfigurationModes.Production,stationDroneDeliveryMinimumPercent:1);
        Assert.True(result.IsError);
        Assert.Null(bridge.LastConfigureRequest);
    }

    [Fact]
    public void PublicSdkAdvertisesTheDronePercentage()
    {
        var services=new ServiceCollection();services.AddSingleton<IBridgeClient>(new FakeBridgeClient(SuccessResult()));
        services.AddMcpServer().WithToolsFromAssembly(typeof(SpherewrightTools).Assembly);
        using var provider=services.BuildServiceProvider();
        var tool=provider.GetServices<McpServerTool>().Single(t=>t.ProtocolTool.Name=="spherewright_prepare_configure_building");
        Assert.True(tool.ProtocolTool.InputSchema.GetProperty("properties").TryGetProperty("stationDroneDeliveryMinimumPercent",out _));
    }
}
