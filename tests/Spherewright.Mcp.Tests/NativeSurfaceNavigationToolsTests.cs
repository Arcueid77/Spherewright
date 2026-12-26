using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Mcp.Resources;
using Spherewright.Mcp.Tools;
using Xunit;

namespace Spherewright.Mcp.Tests;

public sealed partial class SpherewrightToolsTests
{
    [Fact]
    public async Task NativeNavigationForwardsTheExactRequestAndRequiresTheFundedEcho()
    {
        var plan = new NativeSurfaceNavigationPlan
        {
            SessionId = "nav-session", PlayerActionStateHash = "synthetic-action", PlanetId = 104,
            Target = new() { X = 200 }, ArcDistanceMetres = 100, NativeFlyThresholdMetres = 50,
            NativeSailThresholdMetres = 200, ArrivalToleranceMetres = 4, MaximumGameTicks = 3600,
            LandingReserveGameTicks = 900, EnergyUpperPerTickJoules = 1000, RequiredLoadedEnergyJoules = 3600000,
        };
        plan.BindingHash = NativeSurfaceNavigationPolicy.Hash(plan.SessionId, plan.PlayerActionStateHash, plan);
        var bridge = new FakeBridgeClient(SuccessResult()) { MovePlan = new()
        {
            Prepared = true, CommitAllowedNow = true, PlanToken = "synthetic-navigation-token",
            ActionKind = NormalActionKinds.Move, ExpectedStateHash = plan.BindingHash, NativeSurfaceNavigation = plan,
        }};
        var result = await SpherewrightTools.PrepareMoveAsync(bridge, "nav-session", 104, 200, 0, 0,
            "synthetic-player", arrivalTolerance: 4, useNativeNavigation: true);
        Assert.False(result.IsError);
        Assert.True(bridge.LastMoveRequest!.UseNativeNavigation);
        Assert.False(bridge.LastMoveRequest.PreviewWalkingRoute);
        Assert.Equal(4, bridge.LastMoveRequest.ArrivalTolerance);
    }

    [Fact]
    public async Task NativeNavigationCanSelectTheShortWindowAndPreservesItsExactEcho()
    {
        var plan = new NativeSurfaceNavigationPlan
        {
            SessionId = "nav-session", PlayerActionStateHash = "synthetic-action", PlanetId = 104,
            Target = new() { X = 200 }, ArcDistanceMetres = 100, NativeFlyThresholdMetres = 50,
            NativeSailThresholdMetres = 200, ArrivalToleranceMetres = 4, MaximumGameTicks = 1800,
            LandingReserveGameTicks = 900, EnergyUpperPerTickJoules = 1000, RequiredLoadedEnergyJoules = 1800000,
        };
        plan.BindingHash = NativeSurfaceNavigationPolicy.Hash(plan.SessionId, plan.PlayerActionStateHash, plan);
        var bridge = new FakeBridgeClient(SuccessResult()) { MovePlan = new()
        {
            Prepared = true, CommitAllowedNow = true, PlanToken = "short-navigation-token",
            ActionKind = NormalActionKinds.Move, ExpectedStateHash = plan.BindingHash, NativeSurfaceNavigation = plan,
        }};
        var result = await SpherewrightTools.PrepareMoveAsync(bridge, "nav-session", 104, 200, 0, 0,
            "synthetic-player", arrivalTolerance: 4, useNativeNavigation: true,
            nativeNavigationMaximumGameTicks: 1800);
        Assert.False(result.IsError);
        Assert.Equal(1800, bridge.LastMoveRequest!.NativeNavigationMaximumGameTicks);
        Assert.True(bridge.LastMoveRequest.UseNativeNavigation);
    }

    [Fact]
    public async Task LegacyWalkPlanCannotExposeANavigationToken()
    {
        var bridge = new FakeBridgeClient(SuccessResult()) { MovePlan = new()
        {
            Prepared = true, CommitAllowedNow = true, PlanToken = "legacy-navigation-token", ActionKind = NormalActionKinds.Move,
        }};
        var result = await SpherewrightTools.PrepareMoveAsync(bridge, "nav-session", 104, 200, 0, 0,
            "synthetic-player", arrivalTolerance: 4, useNativeNavigation: true);
        Assert.True(result.IsError);
        Assert.DoesNotContain("legacy-navigation-token", result.StructuredContent!.Value.GetRawText());
    }

    [Theory]
    [InlineData(true, false, 4)] [InlineData(false, true, 4)] [InlineData(false, false, 1.5f)]
    public async Task InvalidNavigationArgumentsStopBeforeTheBridge(bool drift, bool preview, float tolerance)
    {
        var bridge = new FakeBridgeClient(SuccessResult());
        var result = await SpherewrightTools.PrepareMoveAsync(bridge, "nav-session", 104, 200, 0, 0,
            "synthetic-player", arrivalTolerance: tolerance, allowPassiveDrift: drift,
            previewWalkingRoute: preview, useNativeNavigation: true);
        Assert.True(result.IsError);
        Assert.Null(bridge.LastMoveRequest);
    }

    [Theory]
    [InlineData(0)] [InlineData(900)] [InlineData(1801)] [InlineData(7200)]
    public async Task UnsupportedWindowStopsBeforeTheBridge(long maximumTicks)
    {
        var bridge = new FakeBridgeClient(SuccessResult());
        var result = await SpherewrightTools.PrepareMoveAsync(bridge, "nav-session", 104, 200, 0, 0,
            "synthetic-player", arrivalTolerance: 4, useNativeNavigation: true,
            nativeNavigationMaximumGameTicks: maximumTicks);
        Assert.True(result.IsError);
        Assert.Null(bridge.LastMoveRequest);
    }

    [Fact]
    public async Task WindowWithoutNativeNavigationStopsBeforeTheBridge()
    {
        var bridge = new FakeBridgeClient(SuccessResult());
        var result = await SpherewrightTools.PrepareMoveAsync(bridge, "nav-session", 104, 200, 0, 0,
            "synthetic-player", nativeNavigationMaximumGameTicks: 1800);
        Assert.True(result.IsError);
        Assert.Null(bridge.LastMoveRequest);
    }

    [Fact]
    public void EmbeddedPlaybookDocumentsTheOptInWindowAndKeepsItsResourceIdentity()
    {
        var playbook = AgentPlaybookResources.GetOpeningMovementPlaybook();
        Assert.Equal(AgentPlaybookResources.OpeningMovementUri, playbook.Uri);
        Assert.Contains("Omit `nativeNavigationMaximumGameTicks`", playbook.Text, StringComparison.Ordinal);
        Assert.Contains("caps navigation work at900 ticks", playbook.Text, StringComparison.Ordinal);
        Assert.Contains("has not been established by a live Native run", playbook.Text, StringComparison.Ordinal);
    }
}
