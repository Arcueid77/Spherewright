using Spherewright.Bridge.Core.Safety;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class NativeSolidLandingApproachPolicyTests
{
    [Fact]
    public void NativeEntryUsesThreeStrictSolidPlanetAlternatives()
    {
        AssertReady(45.999d, 74.999d, 6.999d);
        AssertNotReady(46d, 74d, 6d);
        AssertNotReady(45d, 75d, 6d);
        AssertNotReady(45d, 74d, 7d);

        AssertReady(24.999d, 84.999d, 17.999d);
        AssertNotReady(25d, 84d, 17d);
        AssertNotReady(24d, 85d, 17d);
        AssertNotReady(24d, 84d, 18d);

        // DSP 29659 has a final altitude-only branch below seven metres.
        AssertReady(6.999d, 1_000d, 1_000d);
        AssertNotReady(7d, 90d, 0d);
    }

    [Fact]
    public void Observed31Metre84Point3MetrePerSecondArrivalGetsPaidEnvelopeInsteadOfWaitingInTheNativeDeadBand()
    {
        var facts = Facts();
        facts.SurfaceAltitudeMeters = 31d;
        facts.NativeSurfaceRelativeSpeedMetersPerSecond = 84.3d;
        facts.NativeVerticalSpeedMetersPerSecond = 0d;
        facts.NativeRadialOutwardSpeedMetersPerSecond = 0d;
        facts.NativeTangentialSpeedMetersPerSecond = 84.3d;

        var result = NativeSolidLandingApproachPolicy.Evaluate(facts);

        Assert.True(result.Applicable);
        Assert.False(result.NativeFlyEntryReady);
        Assert.True(result.ControlActive);
        Assert.Equal(-4d, result.TargetRadialOutwardSpeedMetersPerSecond);
        Assert.Equal(20d, result.TargetTangentialSpeedMetersPerSecond);
        Assert.Equal(84.3d * NativeSolidLandingApproachPolicy.ExistingBrakeFractionPerTick,
            result.MaximumPaidVelocityChangePerTickMetersPerSecond, 10);
        Assert.True(Math.Sqrt(Math.Pow(result.TargetRadialOutwardSpeedMetersPerSecond, 2)
            + Math.Pow(result.TargetTangentialSpeedMetersPerSecond, 2)) < 75d);
    }

    [Fact]
    public void MultiTickPaidEnvelopeCanEnterStrictNativeFlyGateFromTheObservedNearSurfaceRegime()
    {
        var altitude = 4_094d;
        var radialOutward = -50d;
        var tangent = 691d;
        var enteredNativeGate = false;
        var gateTick = -1;
        var radialAtGate = double.NaN;
        var tangentAtGate = double.NaN;

        for (var tick = 0; tick < 7_200; tick++)
        {
            var speed = Math.Sqrt(radialOutward * radialOutward + tangent * tangent);
            var facts = Facts();
            facts.SurfaceAltitudeMeters = altitude;
            facts.NativeSurfaceRelativeSpeedMetersPerSecond = speed;
            facts.NativeVerticalSpeedMetersPerSecond = radialOutward;
            facts.NativeRadialOutwardSpeedMetersPerSecond = radialOutward;
            facts.NativeTangentialSpeedMetersPerSecond = Math.Abs(tangent);

            var result = NativeSolidLandingApproachPolicy.Evaluate(facts);
            Assert.Null(result.BlockerCode);
            if (result.NativeFlyEntryReady)
            {
                enteredNativeGate = true;
                gateTick = tick;
                radialAtGate = radialOutward;
                tangentAtGate = tangent;
                break;
            }

            if (result.ControlActive)
            {
                var deltaRadial = result.TargetRadialOutwardSpeedMetersPerSecond - radialOutward;
                var deltaTangent = result.TargetTangentialSpeedMetersPerSecond - tangent;
                var requestedMagnitude = Math.Sqrt(deltaRadial * deltaRadial + deltaTangent * deltaTangent);
                var appliedRatio = requestedMagnitude <= 1e-9d
                    ? 0d
                    : Math.Min(1d, result.MaximumPaidVelocityChangePerTickMetersPerSecond / requestedMagnitude);
                // This models only fully paid, bounded Native velocity changes.
                radialOutward += deltaRadial * appliedRatio;
                tangent += deltaTangent * appliedRatio;
            }

            altitude = Math.Max(0d, altitude + radialOutward / 60d);
        }

        Assert.True(enteredNativeGate);
        Assert.InRange(gateTick, 0, 7_199);
        Assert.True(altitude < NativeSolidLandingApproachPolicy.FirstFlyEntryAltitudeMeters
            || Math.Abs(radialAtGate) < NativeSolidLandingApproachPolicy.SecondFlyEntryVerticalSpeedMetersPerSecond);
        Assert.True(Math.Sqrt(radialAtGate * radialAtGate + tangentAtGate * tangentAtGate)
            < NativeSolidLandingApproachPolicy.SecondFlyEntrySpeedMetersPerSecond);
        Assert.InRange(Math.Abs(radialAtGate), 0d, NativeSolidLandingApproachPolicy.FirstFlyEntryVerticalSpeedMetersPerSecond);
        Assert.InRange(Math.Abs(tangentAtGate), 0d, NativeSolidLandingApproachPolicy.TangentialSpeedTargetMetersPerSecond + 0.01d);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    public void GasVoyagerAndNonDestinationFlightKeepExistingController(bool ordinarySolid, bool atDestination, bool localBound)
    {
        var facts = Facts();
        facts.IsOrdinarySolidArrival = ordinarySolid;
        facts.IsAtDestination = atDestination;
        facts.ExactNativeLocalPlanetBound = localBound;

        var result = NativeSolidLandingApproachPolicy.Evaluate(facts);

        Assert.False(result.Applicable);
        Assert.False(result.ControlActive);
    }

    [Fact]
    public void UnboundOrNonfiniteNativeGeometryCannotProduceAControlStep()
    {
        var unbound = Facts();
        unbound.ExactNativeLocalPlanetBound = false;
        Assert.Equal("native_solid_landing_local_planet_unbound",
            NativeSolidLandingApproachPolicy.Evaluate(unbound).BlockerCode);

        var unknown = Facts();
        unknown.NativeVerticalSpeedMetersPerSecond = double.NaN;
        var result = NativeSolidLandingApproachPolicy.Evaluate(unknown);
        Assert.Equal("native_solid_landing_geometry_unproved", result.BlockerCode);
        Assert.False(result.ControlActive);
    }

    [Fact]
    public void FarApproachRemainsWithExistingControllerUntilThePaidBrakingRunway()
    {
        var facts = Facts();
        facts.SurfaceAltitudeMeters = 3_000d;
        facts.NativeSurfaceRelativeSpeedMetersPerSecond = 100d;
        facts.NativeTangentialSpeedMetersPerSecond = 100d;

        var result = NativeSolidLandingApproachPolicy.Evaluate(facts);

        Assert.True(result.Applicable);
        Assert.False(result.NativeFlyEntryReady);
        Assert.False(result.ControlActive);
    }

    [Fact]
    public void PaidCorrectionStepNeverExceedsNativeBrakeOrAccelerationCeiling()
    {
        var high = Facts();
        high.SurfaceAltitudeMeters = 4_094d;
        high.NativeSurfaceRelativeSpeedMetersPerSecond = 693d;
        high.NativeRadialOutwardSpeedMetersPerSecond = -50d;
        high.NativeTangentialSpeedMetersPerSecond = Math.Sqrt(693d * 693d - 50d * 50d);
        var highResult = NativeSolidLandingApproachPolicy.Evaluate(high);
        Assert.True(highResult.ControlActive);
        Assert.True(highResult.MaximumPaidVelocityChangePerTickMetersPerSecond <= 7d);
        Assert.InRange(highResult.MaximumPaidVelocityChangePerTickMetersPerSecond, 0d, 693d * 0.008d + 1e-9d);

        var low = Facts();
        low.SurfaceAltitudeMeters = 40d;
        low.NativeSurfaceRelativeSpeedMetersPerSecond = 0d;
        low.NativeVerticalSpeedMetersPerSecond = 7d;
        low.NativeRadialOutwardSpeedMetersPerSecond = 0d;
        low.NativeTangentialSpeedMetersPerSecond = 0d;
        var lowResult = NativeSolidLandingApproachPolicy.Evaluate(low);
        Assert.True(lowResult.ControlActive);
        Assert.Equal(0.25d, lowResult.MaximumPaidVelocityChangePerTickMetersPerSecond);
    }

    [Fact]
    public void NativePaymentMustBePositiveFiniteAndWithinTheRequestedPerTickBound()
    {
        Assert.True(NativeSolidLandingApproachPolicy.IsPaidStepProved(5d, 1d, 0.67d, 0.68d));
        Assert.True(NativeSolidLandingApproachPolicy.IsPaidStepProved(5d, 0.25d, 0.17d, 0.68d));

        Assert.False(NativeSolidLandingApproachPolicy.IsPaidStepProved(0d, 1d, 0.1d, 0.2d));
        Assert.False(NativeSolidLandingApproachPolicy.IsPaidStepProved(5d, 0d, 0d, 0.68d));
        Assert.False(NativeSolidLandingApproachPolicy.IsPaidStepProved(5d, double.NaN, 0.1d, 0.68d));
        Assert.False(NativeSolidLandingApproachPolicy.IsPaidStepProved(5d, 1d, 0.69d, 0.68d));
        Assert.False(NativeSolidLandingApproachPolicy.IsPaidStepProved(5d, 1d, 0.1d, double.PositiveInfinity));
    }

    [Fact]
    public void SubUnitPositiveNativeEnergyCostWaitsWithoutQualifyingAsAPaidStep()
    {
        Assert.True(NativeSolidLandingReadinessPolicy.IsSubUnitNativeEnergyCost(0.5d));
        Assert.True(NativeSolidLandingReadinessPolicy.IsSubUnitNativeEnergyCost(0.999999d));
        Assert.False(NativeSolidLandingReadinessPolicy.IsSubUnitNativeEnergyCost(0d));
        Assert.False(NativeSolidLandingReadinessPolicy.IsSubUnitNativeEnergyCost(1d));
        Assert.False(NativeSolidLandingReadinessPolicy.IsSubUnitNativeEnergyCost(double.NaN));

        Assert.False(NativeSolidLandingApproachPolicy.IsPaidStepProved(0.5d, 1d, 0.1d, 0.25d));
    }

    [Fact]
    public void DestinationLoadTransitionWaitsWithoutResettingTheOriginalContactWindow()
    {
        var contactAt = 10_000L;
        Assert.Equal(NativeSolidLandingReadinessState.Pending,
            NativeSolidLandingReadinessPolicy.Evaluate(21, false, false, null, 21));
        Assert.Equal(NativeSolidLandingReadinessState.Pending,
            NativeSolidLandingReadinessPolicy.Evaluate(21, true, true, 22, 21));
        Assert.Equal(NativeSolidLandingReadinessState.Pending,
            NativeSolidLandingReadinessPolicy.Evaluate(21, true, false, 21, 22));
        Assert.Equal(NativeSolidLandingReadinessState.Ready,
            NativeSolidLandingReadinessPolicy.Evaluate(21, true, false, 21, 21));

        var boundArrival = Facts();
        boundArrival.SurfaceAltitudeMeters = 31d;
        boundArrival.NativeSurfaceRelativeSpeedMetersPerSecond = 84.3d;
        boundArrival.NativeTangentialSpeedMetersPerSecond = 84.3d;
        Assert.True(NativeSolidLandingApproachPolicy.Evaluate(boundArrival).ControlActive);

        Assert.False(NativeSolidLandingReadinessPolicy.IsContactWindowExpired(contactAt, contactAt + 7_200, 7_200));
        Assert.True(NativeSolidLandingReadinessPolicy.IsContactWindowExpired(contactAt, contactAt + 7_201, 7_200));
    }

    [Fact]
    public void AReadyForeignLocalPlanetIsNotTreatedAsATransientLoad()
    {
        Assert.Equal(NativeSolidLandingReadinessState.ConflictingLocalPlanet,
            NativeSolidLandingReadinessPolicy.Evaluate(21, true, false, 22, 21));
        Assert.Equal(NativeSolidLandingReadinessState.InvalidDestination,
            NativeSolidLandingReadinessPolicy.Evaluate(0, true, false, 0, 0));
    }

    private static void AssertReady(double altitude, double speed, double vertical)
    {
        var facts = Facts();
        facts.SurfaceAltitudeMeters = altitude;
        facts.NativeSurfaceRelativeSpeedMetersPerSecond = speed;
        facts.NativeVerticalSpeedMetersPerSecond = vertical;
        var result = NativeSolidLandingApproachPolicy.Evaluate(facts);
        Assert.True(result.NativeFlyEntryReady);
        Assert.False(result.ControlActive);
    }

    private static void AssertNotReady(double altitude, double speed, double vertical)
    {
        var facts = Facts();
        facts.SurfaceAltitudeMeters = altitude;
        facts.NativeSurfaceRelativeSpeedMetersPerSecond = speed;
        facts.NativeVerticalSpeedMetersPerSecond = vertical;
        var result = NativeSolidLandingApproachPolicy.Evaluate(facts);
        Assert.False(result.NativeFlyEntryReady);
    }

    private static NativeSolidLandingApproachFacts Facts() => new()
    {
        IsOrdinarySolidArrival = true,
        IsAtDestination = true,
        ExactNativeLocalPlanetBound = true,
        SurfaceAltitudeMeters = 31d,
        NativeSurfaceRelativeSpeedMetersPerSecond = 84.3d,
        NativeVerticalSpeedMetersPerSecond = 0d,
        NativeRadialOutwardSpeedMetersPerSecond = 0d,
        NativeTangentialSpeedMetersPerSecond = 84.3d,
    };
}
