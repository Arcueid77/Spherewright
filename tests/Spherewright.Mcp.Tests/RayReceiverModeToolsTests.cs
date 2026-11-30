using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Celestial;
using Spherewright.Mcp.Tools;
using Xunit;

namespace Spherewright.Mcp.Tests;

public sealed partial class SpherewrightToolsTests
{
    [Theory]
    [InlineData("valid")]
    [InlineData("missing")]
    [InlineData("wrong-mode")]
    [InlineData("wrong-receiver")]
    [InlineData("wrong-hash")]
    public async Task RayReceiverRequiresTheExactNativePlanEcho(string fault)
    {
        var echo = new RayReceiverModePlanSnapshot { EntityId = 17, GeneratorComponentId = 6,
            Mode = "photon", PhotonProductItemId = 1209, ModeStateHash = "fresh-receiver" };
        var prepared = new PreparedNormalAction { Prepared = true, CommitAllowedNow = true,
            ActionKind = NormalActionKinds.ConfigureBuilding, PlanToken = "synthetic-ray-token", PlannedRayReceiverMode = echo };
        if (fault == "missing") prepared.PlannedRayReceiverMode = null;
        if (fault == "wrong-mode") echo.Mode = "electricity";
        if (fault == "wrong-receiver") echo.EntityId++;
        if (fault == "wrong-hash") echo.ModeStateHash = "stale";
        var bridge = new FakeBridgeClient(SuccessResult()) { ConfigurePlan = prepared };
        var result = await SpherewrightTools.PrepareConfigureBuildingAsync(bridge, "synthetic-session", 402, 17, 0,
            "fresh-receiver", mode: BuildingConfigurationModes.RayReceiverPhoton);
        Assert.Equal(fault != "valid", result.IsError);
        if (fault != "valid") Assert.DoesNotContain("synthetic-ray-token", result.StructuredContent!.Value.GetRawText());
    }
}
