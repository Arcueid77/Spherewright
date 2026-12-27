using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class NativeSurfaceNavigationPolicyTests
{
    [Fact]
    public void OriginalNavigationSignaturesRetainTheFullWindow()
    {
        Func<double, double, double, double, double, double, double, bool> fund = NativeSurfaceNavigationPolicy.CanFund;
        Func<NativeSurfaceNavigationReadback, float, bool> arrived = NativeSurfaceNavigationPolicy.HasArrived;
        Assert.False(fund(100, 50, 200, 1000, 2000, 1800000, 0));
        Assert.True(fund(100, 50, 200, 1000, 2000, 3600000, 0));
        var result = Arrived();
        result.NativeGameTicks = 1801;
        Assert.True(arrived(result, 4));
        Assert.False(NativeSurfaceNavigationPolicy.HasArrived(result, 4, 1800));
    }

    [Theory]
    [InlineData("Walk", true)] [InlineData("Drift", false)] [InlineData("Fly", false)]
    public void NativeSurfaceArrivalAllowsNormalMovementToContinue(string movement, bool grounded)
    {
        var result = Arrived();
        result.MovementState = movement;
        result.GroundedStopVerified = grounded;
        result.FinalDistanceMetres = 15;
        Assert.True(NativeSurfaceNavigationPolicy.HasArrived(result, 4));
    }

    [Theory]
    [InlineData("start")] [InlineData("fly")] [InlineData("arrival")] [InlineData("release")]
    [InlineData("range")] [InlineData("nonfinite")] [InlineData("mode")] [InlineData("expired")]
    public void UnprovedOrUnreleasedNavigationDoesNotComplete(string missing)
    {
        var result = Arrived();
        switch (missing)
        {
            case "start": result.NativeNavigationStarted = false; break;
            case "fly": result.NativeFlyObserved = false; break;
            case "arrival": result.NativeArrivalObserved = false; break;
            case "release": result.NativeNavigationReleased = false; break;
            case "range": result.FinalSurfaceDistanceMetres = 5; break;
            case "nonfinite": result.FinalSurfaceDistanceMetres = double.NaN; break;
            case "mode": result.MovementState = "Sail"; break;
            case "expired": result.NativeGameTicks = NativeSurfaceNavigationPolicy.MaximumGameTicks + 1; break;
        }
        Assert.False(NativeSurfaceNavigationPolicy.HasArrived(result, 4));
    }

    private static NativeSurfaceNavigationReadback Arrived() => new()
    {
        NativeNavigationStarted = true, NativeFlyObserved = true, NativeArrivalObserved = true,
        NativeNavigationReleased = true, NativeGameTicks = 120, MovementState = "Drift",
        FinalSurfaceDistanceMetres = 2,
    };

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void DescentContinuesIndependentlyOfTheArrivalResult(bool descentRequested)
    {
        var result = Arrived();
        result.MovementState = "Fly";
        result.NativeDescentRequested = descentRequested;
        result.GroundedStopVerified = false;
        Assert.True(NativeSurfaceNavigationPolicy.HasArrived(result, 4));
    }

    [Theory]
    [InlineData(51, true)] [InlineData(200, true)] [InlineData(50, false)] [InlineData(201, false)]
    [InlineData(double.NaN, false)] [InlineData(double.PositiveInfinity, false)]
    public void NativeThresholdsDetermineTheFundedFlySubset(double distance, bool expected)
        => Assert.Equal(expected, NativeSurfaceNavigationPolicy.CanFund(distance, 50, 200, 1000, 2000, 3600000, 0));

    [Theory]
    [InlineData(2000, 3600000, 0, true)]
    [InlineData(1999, 3600000, 0, false)]
    [InlineData(2000, 3599999, 0, false)]
    [InlineData(2000, 3600100, 100, true)]
    [InlineData(2000, 3600000, 100, false)]
    public void TheCompleteWindowAndProtectedFloorRemainFunded(double core, double loaded, double floor, bool expected)
        => Assert.Equal(expected, NativeSurfaceNavigationPolicy.CanFund(100, 50, 200, 1000, core, loaded, floor));

    [Theory]
    [InlineData(3600, 3600000, true)]
    [InlineData(1800, 1800000, true)]
    [InlineData(1800, 1799999, false)]
    [InlineData(3600, 3599999, false)]
    public void EachSupportedWindowRequiresItsEntireEnergyBudget(long maximumTicks, double loaded, bool expected)
        => Assert.Equal(expected, NativeSurfaceNavigationPolicy.CanFund(100, 50, 200, 1000, 2000, loaded, 0, maximumTicks));

    [Fact]
    public void ShortWindowKeepsTheFullLandingReserveAndCapsWorkAtNineHundredTicks()
    {
        Assert.Equal(900, NativeSurfaceNavigationPolicy.MaximumWorkGameTicks(1800));
        Assert.Equal(2700, NativeSurfaceNavigationPolicy.MaximumWorkGameTicks(3600));
        Assert.Null(NativeSurfaceNavigationPolicy.MaximumWorkGameTicks(1801));

        var atCap = Arrived();
        atCap.NativeGameTicks = 1800;
        Assert.True(NativeSurfaceNavigationPolicy.HasArrived(atCap, 4, 1800));
        atCap.NativeGameTicks = 1801;
        Assert.False(NativeSurfaceNavigationPolicy.HasArrived(atCap, 4, 1800));
    }

    [Theory]
    [InlineData("drift")][InlineData("preview")][InlineData("points")][InlineData("hash")]
    [InlineData("tolerance")][InlineData("window_preview")][InlineData("window_drift")]
    public void MixedModesCannotAcquireANavigationToken(string fault)
    {
        var request = Request();
        if (fault == "drift") request.AllowPassiveDrift = true;
        if (fault == "preview") request.PreviewWalkingRoute = true;
        if (fault == "points") request.WalkingPreviewPoints = new();
        if (fault == "hash") request.ExpectedWalkingGeometryHash = "synthetic";
        if (fault == "tolerance") request.ArrivalTolerance = 1.5f;
        if (fault == "window_preview") { request.NativeNavigationMaximumGameTicks = 1800; request.PreviewWalkingRoute = true; }
        if (fault == "window_drift") { request.NativeNavigationMaximumGameTicks = 1800; request.AllowPassiveDrift = true; }
        Assert.NotNull(NativeSurfaceNavigationPolicy.ValidateRequest(request));
    }

    [Theory]
    [InlineData(1800, true)] [InlineData(3600, true)]
    [InlineData(0, false)] [InlineData(900, false)] [InlineData(1801, false)] [InlineData(7200, false)]
    public void OnlyExplicitSupportedNativeWindowsAreAccepted(long maximumTicks, bool expected)
    {
        var request = Request();
        request.NativeNavigationMaximumGameTicks = maximumTicks;
        Assert.Equal(expected, NativeSurfaceNavigationPolicy.ValidateRequest(request) is null);
        Assert.Equal(maximumTicks, NativeSurfaceNavigationPolicy.ResolveMaximumGameTicks(request));
    }

    [Fact]
    public void OmittedWindowRetainsTheOriginalThreeThousandSixHundredTickDefault()
    {
        var request = Request();
        Assert.Null(request.NativeNavigationMaximumGameTicks);
        Assert.Equal(3600, NativeSurfaceNavigationPolicy.ResolveMaximumGameTicks(request));
        Assert.True(NativeSurfaceNavigationPolicy.ConfirmsEcho("synthetic", request, Prepared(request)));
    }

    [Fact]
    public void AWindowCannotBeSelectedForOrdinaryMovementOrCancellation()
    {
        var ordinary = new PrepareMoveRequest { NativeNavigationMaximumGameTicks = 1800 };
        Assert.NotNull(NativeSurfaceNavigationPolicy.ValidateRequest(ordinary));
        Assert.False(NavigationCancellationPolicy.Valid(new PrepareMoveRequest
        {
            UserConfirmedInConversation = true, CancelNavigationChallenge = Guid.NewGuid().ToString("N"),
            NativeNavigationMaximumGameTicks = 1800, PlanetId = 104, ExpectedPlayerStateHash = "player",
            Target = new() { X = 200 },
        }));
    }

    [Fact]
    public void ACompleteRequestBoundEchoIsRequired()
    {
        var request = Request();
        var prepared = Prepared(request);
        Assert.True(NativeSurfaceNavigationPolicy.ConfirmsEcho("synthetic", request, prepared));
        prepared.NativeSurfaceNavigation!.EnergyUpperPerTickJoules++;
        Assert.False(NativeSurfaceNavigationPolicy.ConfirmsEcho("synthetic", request, prepared));
    }

    [Theory]
    [InlineData("session")][InlineData("planet")][InlineData("target")][InlineData("evidence")]
    [InlineData("native_method")][InlineData("blocked")][InlineData("legacy")][InlineData("hash")]
    public void AChangedOrLegacyEchoWithholdsTheCapability(string fault)
    {
        var request = Request();
        var prepared = Prepared(request);
        var plan = prepared.NativeSurfaceNavigation!;
        if (fault == "session") plan.SessionId = "foreign";
        if (fault == "planet") plan.PlanetId++;
        if (fault == "target") plan.Target.Z++;
        if (fault == "evidence") plan.EvidenceVersion = 0;
        if (fault == "native_method") plan.NativeOperation = "MoveTo";
        if (fault == "blocked") prepared.CommitAllowedNow = false;
        if (fault == "legacy") prepared.NativeSurfaceNavigation = null;
        if (fault == "hash") prepared.ExpectedStateHash = "foreign";
        Assert.False(NativeSurfaceNavigationPolicy.ConfirmsEcho("synthetic", request, prepared));
    }

    [Fact]
    public void AChangedRequestedWindowCannotReuseTheOldPlan()
    {
        var request = Request();
        var prepared = Prepared(request);
        request.NativeNavigationMaximumGameTicks = 1800;
        Assert.False(NativeSurfaceNavigationPolicy.ConfirmsEcho("synthetic", request, prepared));
    }

    [Fact]
    public void AChangedPlanWindowCannotReuseItsOldHashOrDefaultRequest()
    {
        var request = Request();
        var prepared = Prepared(request);
        prepared.NativeSurfaceNavigation!.MaximumGameTicks = 1800;
        prepared.NativeSurfaceNavigation.RequiredLoadedEnergyJoules = 1800000;
        prepared.NativeSurfaceNavigation.BindingHash = NativeSurfaceNavigationPolicy.Hash("synthetic",
            prepared.NativeSurfaceNavigation.PlayerActionStateHash, prepared.NativeSurfaceNavigation);
        prepared.ExpectedStateHash = prepared.NativeSurfaceNavigation.BindingHash;
        Assert.False(NativeSurfaceNavigationPolicy.ConfirmsEcho("synthetic", request, prepared));
    }

    [Fact]
    public void ShortWindowEchoBindsFullBudgetAndItsSelectedMaximum()
    {
        var request = Request();
        request.NativeNavigationMaximumGameTicks = 1800;
        var prepared = Prepared(request, 1800);
        Assert.True(NativeSurfaceNavigationPolicy.ConfirmsEcho("synthetic", request, prepared));
        prepared.NativeSurfaceNavigation!.RequiredLoadedEnergyJoules = 1799999;
        prepared.NativeSurfaceNavigation.BindingHash = NativeSurfaceNavigationPolicy.Hash("synthetic",
            prepared.NativeSurfaceNavigation.PlayerActionStateHash, prepared.NativeSurfaceNavigation);
        prepared.ExpectedStateHash = prepared.NativeSurfaceNavigation.BindingHash;
        Assert.False(NativeSurfaceNavigationPolicy.ConfirmsEcho("synthetic", request, prepared));
    }

    [Fact]
    public void LegacyWalkArgumentsKeepTheirExistingAdmission()
    {
        var request = new PrepareMoveRequest { ArrivalTolerance = 1.5f };
        Assert.Null(NativeSurfaceNavigationPolicy.ValidateRequest(request));
        Assert.False(NativeSurfaceNavigationPolicy.ConfirmsEcho("synthetic", request, new()));
    }

    private static PrepareMoveRequest Request() => new()
    {
        UseNativeNavigation = true, PlanetId = 104, ArrivalTolerance = 4, Target = new() { X = 200 },
    };

    private static PreparedNormalAction Prepared(PrepareMoveRequest request, long? maximumGameTicks = null)
    {
        var maximum = maximumGameTicks ?? NativeSurfaceNavigationPolicy.ResolveMaximumGameTicks(request);
        var plan = new NativeSurfaceNavigationPlan
        {
            SessionId = "synthetic", PlanetId = request.PlanetId, PlayerActionStateHash = "synthetic-action",
            Target = new() { X = request.Target.X }, ArrivalToleranceMetres = request.ArrivalTolerance,
            ArcDistanceMetres = 100, NativeFlyThresholdMetres = 50, NativeSailThresholdMetres = 200,
            MaximumGameTicks = maximum, LandingReserveGameTicks = 900,
            EnergyUpperPerTickJoules = 1000, RequiredLoadedEnergyJoules = maximum * 1000,
        };
        plan.BindingHash = NativeSurfaceNavigationPolicy.Hash(plan.SessionId, plan.PlayerActionStateHash, plan);
        return new() { Prepared = true, CommitAllowedNow = true, PlanToken = "synthetic-token",
            ActionKind = NormalActionKinds.Move, ExpectedStateHash = plan.BindingHash, NativeSurfaceNavigation = plan };
    }
}
