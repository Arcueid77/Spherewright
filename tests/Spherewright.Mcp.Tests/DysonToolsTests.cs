using System.Text.Json;
using Spherewright.Mcp.Tools;
using Xunit;

namespace Spherewright.Mcp.Tests;

public sealed partial class SpherewrightToolsTests
{
    [Fact]
    public async Task DesignPreviewCopiesItsGraphAndRequiresAnExplicitPluginResult()
    {
        var request = new Spherewright.Contracts.Celestial.DysonDesignPreviewRequest
        {
            ExpectedDesignStateHash = "synthetic-design",
            Steps = new() { new() { LocalId = -1, Structure = new()
            {
                Kind = "node", LayerId = 1, LocalPosition = new() { X = 11000 },
            }}},
        };
        var bridge = new FakeBridgeClient(SuccessResult());
        var result = await SpherewrightTools.GetDysonStateAsync(bridge, "synthetic", 104, layerId: 1, designPreview: request);
        Assert.True(result.IsError);
        Assert.NotSame(request, bridge.LastDysonRequest!.DesignPreview);
        request.Steps[0].Structure.LocalPosition!.X++;
        Assert.Equal(11000, bridge.LastDysonRequest.DesignPreview!.Steps[0].Structure.LocalPosition!.X);
        Assert.Null(bridge.LastConfigureRequest);
    }

    [Fact]
    public async Task DysonToolForwardsTheExactOwnedScopeAndReturnsTokenlessData()
    {
        var bridge = new FakeBridgeClient(SuccessResult());
        var result = await SpherewrightTools.GetDysonStateAsync(bridge, "synthetic-dyson-session", 104, layerId: 2);
        Assert.False(result.IsError);
        Assert.Equal("synthetic-dyson-session", bridge.LastSessionId);
        Assert.Equal(104, bridge.LastDysonRequest!.PlanetId);
        Assert.Equal(2, bridge.LastDysonRequest.LayerId);
        Assert.Equal(1, bridge.LastDysonRequest.StateHashVersion);
        var value = result.StructuredContent!.Value.GetProperty("result");
        Assert.True(value.GetProperty("readOnly").GetBoolean());
        Assert.False(value.GetProperty("executable").GetBoolean());
        Assert.False(value.GetProperty("commitAllowedNow").GetBoolean());
        Assert.DoesNotContain("planToken", value.GetRawText());
        Assert.Equal(JsonValueKind.Null, value.GetProperty("structurePoints").ValueKind);
    }

    [Theory]
    [InlineData(-1, 1)] [InlineData(11, 1)] [InlineData(0, 0)] [InlineData(0, 2)]
    public async Task InvalidDysonScopeStopsBeforeTheBridge(int layerId, int version)
    {
        var bridge = new FakeBridgeClient(SuccessResult());
        var result = await SpherewrightTools.GetDysonStateAsync(bridge, "synthetic", 104, layerId, version);
        Assert.True(result.IsError);
        Assert.Null(bridge.LastDysonRequest);
    }

    [Fact]
    public async Task LayerPageRequiresAnExactCoherentPluginEcho()
    {
        var bridge = new FakeBridgeClient(SuccessResult());
        var request = new Spherewright.Contracts.Celestial.DysonLayerPageRequest { Limit = 64, Cursor = "cursor" };
        var missing = await SpherewrightTools.GetDysonStateAsync(bridge, "synthetic", 104, layerId: 1, layerPage: request);
        Assert.True(missing.IsError);
        Assert.NotSame(request, bridge.LastDysonRequest!.LayerPage);
        Assert.Equal("cursor", bridge.LastDysonRequest.LayerPage!.Cursor);
        bridge.DysonLayerPage = new() { SessionId = "synthetic", PlanetId = 104, LayerId = 1,
            CompleteNativeCapture = true, SnapshotId = "snapshot", DesignStateHash = "sha256:" + new string('a', 64),
            StarId = 4, OrbitRadius = 8000,
            PageIndex = 1, PageCount = 2, TotalNodes = 65, Nodes = new() { new() { NodeId = 65 } } };
        var valid = await SpherewrightTools.GetDysonStateAsync(bridge, "synthetic", 104, layerId: 1, layerPage: request);
        Assert.False(valid.IsError);
        bridge.DysonLayerPage.LayerId = 2;
        var wrong = await SpherewrightTools.GetDysonStateAsync(bridge, "synthetic", 104, layerId: 1, layerPage: request);
        Assert.True(wrong.IsError);
    }

    [Fact]
    public async Task ExplicitStarRejectsLocalFallbackAndAlternateStarPages()
    {
        var bridge = new FakeBridgeClient(SuccessResult()) { DysonObservedStarId = 1 };
        var fallback = await SpherewrightTools.GetDysonStateAsync(bridge, "synthetic", 104, layerId: 1, observedStarId: 4);
        Assert.True(fallback.IsError);
        Assert.Equal(4, bridge.LastDysonRequest!.ObservedStarId);

        bridge.DysonObservedStarId = 4;
        var selected = await SpherewrightTools.GetDysonStateAsync(bridge, "synthetic", 104, layerId: 1, observedStarId: 4);
        Assert.False(selected.IsError);
        Assert.Equal(4, selected.StructuredContent!.Value.GetProperty("result").GetProperty("starId").GetInt32());

        var request = new Spherewright.Contracts.Celestial.DysonLayerPageRequest { Limit = 1 };
        bridge.DysonLayerPage = new() { SessionId = "synthetic", PlanetId = 104, LayerId = 1, StarId = 1,
            CompleteNativeCapture = true, SnapshotId = "snapshot", DesignStateHash = "sha256:" + new string('a', 64),
            OrbitRadius = 8000, PageCount = 1 };
        var badPage = await SpherewrightTools.GetDysonStateAsync(bridge, "synthetic", 104, layerId: 1,
            layerPage: request, observedStarId: 4);
        Assert.True(badPage.IsError);
        bridge.DysonLayerPage.StarId = 4;
        var goodPage = await SpherewrightTools.GetDysonStateAsync(bridge, "synthetic", 104, layerId: 1,
            layerPage: request, observedStarId: 4);
        Assert.False(goodPage.IsError);
    }

    [Fact]
    public async Task ExplicitStarRejectsDesignPreviewBeforeDispatch()
    {
        var bridge = new FakeBridgeClient(SuccessResult());
        var result = await SpherewrightTools.GetDysonStateAsync(bridge, "synthetic", 104, layerId: 1,
            designPreview: new Spherewright.Contracts.Celestial.DysonDesignPreviewRequest(), observedStarId: 4);
        Assert.True(result.IsError);
        Assert.Null(bridge.LastDysonRequest);
    }
}
