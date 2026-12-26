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
        Assert.Equal(NativeSolidLandingApproachPolicy.TangentialSpeedTargetMetersPerSecond,
            result.TargetTangentialSpeedMetersPerSecond);
        Assert.InRange(result.MaximumPaidVelocityChangePerTickMetersPerSecond, 0d, 7d);
        Assert.InRange(Math.Sqrt(Math.Pow(result.RequestedPaidRadialDeltaMetersPerSecond, 2)
            + Math.Pow(result.RequestedPaidTangentialDeltaMetersPerSecond, 2)), 0d, 7d + 1e-9d);
        Assert.True(Math.Sqrt(Math.Pow(result.TargetRadialOutwardSpeedMetersPerSecond, 2)
            + Math.Pow(result.TargetTangentialSpeedMetersPerSecond, 2)) < 75d);
    }

    [Fact]
    public void EarlierLowTangentialEntryDoesNotSpendEnergyToAccelerateBeforeNativeOrbitPullReachesTheCap()
    {
        var result = NativeSolidLandingApproachPolicy.Evaluate(FactsAt(520d, -52.1d, 5.59910707166772d));

        Assert.True(result.ControlActive);
        Assert.Equal(0d, result.RequestedPaidTangentialDeltaMetersPerSecond);
        Assert.NotEqual(0d, result.RequestedPaidRadialDeltaMetersPerSecond);
        Assert.InRange(Math.Sqrt(result.RequestedPaidRadialDeltaMetersPerSecond
            * result.RequestedPaidRadialDeltaMetersPerSecond
            + result.RequestedPaidTangentialDeltaMetersPerSecond
                * result.RequestedPaidTangentialDeltaMetersPerSecond), 0d, 7d + 1e-9d);
    }

    [Fact]
    public void NativeOrbitPullRecreatesOldNearSurfaceSpeedPlateauAndPaidCompensationReachesFlyGate()
    {
        var oldAltitude = 31d;
        var oldRadial = 0.3d;
        var oldTangent = 84.3d;
        for (var tick = 0; tick < 7_200; tick++)
        {
            ApplyNativeSailTick(ref oldAltitude, ref oldRadial, ref oldTangent);
            ApplyPreviousSurfaceCorrection(oldAltitude, ref oldRadial, ref oldTangent);
            oldAltitude = Math.Max(0d, oldAltitude + oldRadial
                * NativeSolidLandingApproachPolicy.NativeGameTickSeconds);
        }

        Assert.InRange(oldTangent, 84.2d, 84.5d);
        Assert.InRange(oldAltitude, 55d, 62d);
        Assert.False(IsNativeFlyGateReady(oldAltitude, oldRadial, oldTangent));

        var altitude = 31d;
        var radial = 0.3d;
        var tangent = 84.3d;
        var gateTick = -1;
        var radialAtGate = double.NaN;
        var tangentAtGate = double.NaN;
        var largestPaidCorrection = 0d;

        for (var tick = 1; tick <= 7_200; tick++)
        {
            ApplyNativeSailTick(ref altitude, ref radial, ref tangent);
            var facts = FactsAt(altitude, radial, tangent);
            var result = NativeSolidLandingApproachPolicy.Evaluate(facts);
            Assert.Null(result.BlockerCode);
            if (result.NativeFlyEntryReady)
            {
                gateTick = tick;
                radialAtGate = radial;
                tangentAtGate = tangent;
                break;
            }

            Assert.True(result.ControlActive);
            var correction = Math.Sqrt(result.RequestedPaidRadialDeltaMetersPerSecond
                * result.RequestedPaidRadialDeltaMetersPerSecond
                + result.RequestedPaidTangentialDeltaMetersPerSecond
                    * result.RequestedPaidTangentialDeltaMetersPerSecond);
            Assert.InRange(correction, 0d, NativeSolidLandingApproachPolicy.NativeMaximumControlDeltaPerTickMetersPerSecond + 1e-9d);
            largestPaidCorrection = Math.Max(largestPaidCorrection, correction);
            // Exercise the paid-proof gate with a synthetic chargeable full-ratio
            // sample. The Plugin separately calculates the live cost and calls
            // Native UseSailEnergy; this physics fixture does not invent its coefficients.
            Assert.True(NativeSolidLandingApproachPolicy.IsPaidStepProved(
                requestedEnergyJoules: Math.Max(1d, correction),
                nativePaymentRatio: 1d,
                paidDeltaMagnitudeMetersPerSecond: correction,
                maximumPaidDeltaMetersPerSecond: NativeSolidLandingApproachPolicy.NativeMaximumControlDeltaPerTickMetersPerSecond));
            radial += result.RequestedPaidRadialDeltaMetersPerSecond;
            tangent += result.RequestedPaidTangentialDeltaMetersPerSecond;
            altitude = Math.Max(0d, altitude + radial
                * NativeSolidLandingApproachPolicy.NativeGameTickSeconds);
        }

        Assert.InRange(gateTick, 1, 7_200);
        Assert.InRange(largestPaidCorrection, 0d,
            NativeSolidLandingApproachPolicy.NativeMaximumControlDeltaPerTickMetersPerSecond + 1e-9d);
        Assert.True(IsNativeFlyGateReady(altitude, radialAtGate, tangentAtGate));
        Assert.InRange(Math.Abs(radialAtGate), 0d,
            NativeSolidLandingApproachPolicy.FirstFlyEntryVerticalSpeedMetersPerSecond);
        Assert.InRange(tangentAtGate, 0d,
            NativeSolidLandingApproachPolicy.TangentialSpeedTargetMetersPerSecond + 5d);
    }

    [Theory]
    [InlineData(520d, -52.1d, 5.59910707166772d, 1_500, 2_700d)]
    [InlineData(218d, -4.1d, 67.3d, 1_200, 2_000d)]
    [InlineData(1_000d, -4.1d, 67.3d, 2_500, 2_700d)]
    public void EarlierBoundedApproachEntrypointsReachFlyGateWithinOriginalContactWindow(
        double startAltitude, double startRadial, double startTangential,
        int maximumExpectedTicks, double maximumCumulativePaidDelta)
    {
        var altitude = startAltitude;
        var radial = startRadial;
        var tangent = startTangential;
        var cumulativePaidDelta = 0d;
        var gateTick = -1;

        for (var tick = 1; tick <= ContactTimeoutTicks; tick++)
        {
            ApplyNativeSailTick(ref altitude, ref radial, ref tangent);
            var result = NativeSolidLandingApproachPolicy.Evaluate(FactsAt(altitude, radial, tangent));
            Assert.Null(result.BlockerCode);
            if (result.NativeFlyEntryReady)
            {
                gateTick = tick;
                break;
            }

            Assert.True(result.ControlActive);
            var correction = Math.Sqrt(result.RequestedPaidRadialDeltaMetersPerSecond
                * result.RequestedPaidRadialDeltaMetersPerSecond
                + result.RequestedPaidTangentialDeltaMetersPerSecond
                    * result.RequestedPaidTangentialDeltaMetersPerSecond);
            Assert.InRange(correction, 0d,
                NativeSolidLandingApproachPolicy.NativeMaximumControlDeltaPerTickMetersPerSecond + 1e-9d);
            Assert.True(NativeSolidLandingApproachPolicy.IsPaidStepProved(
                requestedEnergyJoules: Math.Max(1d, correction),
                nativePaymentRatio: 1d,
                paidDeltaMagnitudeMetersPerSecond: correction,
                maximumPaidDeltaMetersPerSecond: NativeSolidLandingApproachPolicy.NativeMaximumControlDeltaPerTickMetersPerSecond));
            cumulativePaidDelta += correction;
            radial += result.RequestedPaidRadialDeltaMetersPerSecond;
            tangent += result.RequestedPaidTangentialDeltaMetersPerSecond;
            altitude = Math.Max(0d, altitude + radial
                * NativeSolidLandingApproachPolicy.NativeGameTickSeconds);
        }

        Assert.InRange(gateTick, 1, maximumExpectedTicks);
        Assert.InRange(cumulativePaidDelta, 0d, maximumCumulativePaidDelta);
        Assert.True(IsNativeFlyGateReady(altitude, radial, tangent));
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

        var unknownNativeInput = Facts();
        unknownNativeInput.NativeSailInputAffinity = double.NaN;
        Assert.Equal("native_solid_landing_native_tick_model_unproved",
            NativeSolidLandingApproachPolicy.Evaluate(unknownNativeInput).BlockerCode);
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
        Assert.InRange(highResult.MaximumPaidVelocityChangePerTickMetersPerSecond, 0d, 7d);

        var low = Facts();
        low.SurfaceAltitudeMeters = 40d;
        low.NativeSurfaceRelativeSpeedMetersPerSecond = 0d;
        low.NativeVerticalSpeedMetersPerSecond = 7d;
        low.NativeRadialOutwardSpeedMetersPerSecond = 0d;
        low.NativeTangentialSpeedMetersPerSecond = 0d;
        var lowResult = NativeSolidLandingApproachPolicy.Evaluate(low);
        Assert.True(lowResult.ControlActive);
        Assert.Equal(7d, lowResult.MaximumPaidVelocityChangePerTickMetersPerSecond);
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
    public void NativeTickObserverWatchdogAllowsPauseAndOneTickHandoffButFailsWhenRunningObserverIsLost()
    {
        Assert.False(NativeSolidLandingReadinessPolicy.IsNativeTickObserverLost(
            nativePaused: true, nativeTickFresh: false, currentGameTick: 103L, lastControlGameTick: 100L));
        Assert.False(NativeSolidLandingReadinessPolicy.IsNativeTickObserverLost(
            nativePaused: false, nativeTickFresh: true, currentGameTick: 103L, lastControlGameTick: 100L));
        Assert.False(NativeSolidLandingReadinessPolicy.IsNativeTickObserverLost(
            nativePaused: false, nativeTickFresh: false, currentGameTick: 101L, lastControlGameTick: 100L));
        Assert.True(NativeSolidLandingReadinessPolicy.IsNativeTickObserverLost(
            nativePaused: false, nativeTickFresh: false, currentGameTick: 102L, lastControlGameTick: 100L));
        Assert.False(NativeSolidLandingReadinessPolicy.IsNativeTickObserverLost(
            nativePaused: false, nativeTickFresh: false, currentGameTick: 99L, lastControlGameTick: 100L));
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

    private static NativeSolidLandingApproachFacts Facts() => FactsAt(31d, 0d, 84.3d);

    private static NativeSolidLandingApproachFacts FactsAt(double altitude, double radial, double tangent)
    {
        const double radius = 20_000d;
        const double sampleAltitude = 31d;
        const double nativeOrbitTarget = 92.73d;
        var centerDistance = radius + altitude;
        var sampleCenterDistance = radius + sampleAltitude;
        var sampleGravityMagnitude = nativeOrbitTarget * nativeOrbitTarget
            / (sampleCenterDistance * NativeSolidLandingApproachPolicy.NativeOrbitSpeedScale);
        var gravitationalParameter = sampleGravityMagnitude * sampleCenterDistance * sampleCenterDistance;
        var gravityMagnitude = gravitationalParameter / (centerDistance * centerDistance);
        var speed = Math.Sqrt(radial * radial + tangent * tangent);
        return new NativeSolidLandingApproachFacts
        {
            IsOrdinarySolidArrival = true,
            IsAtDestination = true,
            ExactNativeLocalPlanetBound = true,
            SurfaceAltitudeMeters = altitude,
            NativeCenterDistanceMeters = centerDistance,
            NativeSurfaceRelativeSpeedMetersPerSecond = speed,
            NativeVerticalSpeedMetersPerSecond = radial,
            NativeRadialOutwardSpeedMetersPerSecond = radial,
            NativeTangentialSpeedMetersPerSecond = Math.Abs(tangent),
            NativeSailInputAffinity = 0d,
            NativeGravityMagnitudeMetersPerSecondSquared = gravityMagnitude,
            NativeRadialGravityMetersPerSecondSquared = -gravityMagnitude,
        };
    }

    private static void ApplyNativeSailTick(ref double altitude, ref double radial, ref double tangent)
    {
        const double radius = 20_000d;
        const double sampleAltitude = 31d;
        const double nativeOrbitTarget = 92.73d;
        var centerDistance = radius + altitude;
        var sampleCenterDistance = radius + sampleAltitude;
        var sampleGravityMagnitude = nativeOrbitTarget * nativeOrbitTarget
            / (sampleCenterDistance * NativeSolidLandingApproachPolicy.NativeOrbitSpeedScale);
        var gravitationalParameter = sampleGravityMagnitude * sampleCenterDistance * sampleCenterDistance;
        var gravityMagnitude = gravitationalParameter / (centerDistance * centerDistance);
        var factor13 = Clamp01((600d - altitude) / 450d);
        var factor14 = Clamp01((600d - altitude) / 300d);
        var blend = factor13 * factor13 * NativeSolidLandingApproachPolicy.NativeOrbitBlendPerTick;
        var orbitTarget = Math.Sqrt(gravityMagnitude * centerDistance
            * NativeSolidLandingApproachPolicy.NativeOrbitSpeedScale);
        var radialAltitudeTarget = altitude > 60d
            ? (60d - altitude) * 0.01d
            : (60d - altitude) * 0.5d;
        radial = radial * (1d - blend) + radialAltitudeTarget * blend
            - tangent * tangent / centerDistance * NativeSolidLandingApproachPolicy.NativeGameTickSeconds * factor14
            - gravityMagnitude * NativeSolidLandingApproachPolicy.NativeGameTickSeconds;
        tangent = tangent * (1d - blend) + orbitTarget * blend;
    }

    private static void ApplyPreviousSurfaceCorrection(double altitude, ref double radial, ref double tangent)
    {
        var targetRadial = -Math.Min(60d, Math.Max(4d, Math.Max(0d, altitude) * 0.1d));
        var targetTangent = Math.Min(tangent, 20d);
        var deltaRadial = targetRadial - radial;
        var deltaTangent = targetTangent - tangent;
        var magnitude = Math.Sqrt(deltaRadial * deltaRadial + deltaTangent * deltaTangent);
        var nativeLimit = Math.Min(7d, Math.Max(0.25d,
            Math.Sqrt(radial * radial + tangent * tangent) * 0.008d));
        var ratio = magnitude > nativeLimit && magnitude > 1e-9d ? nativeLimit / magnitude : 1d;
        radial += deltaRadial * ratio;
        tangent += deltaTangent * ratio;
    }

    private static bool IsNativeFlyGateReady(double altitude, double radial, double tangent)
    {
        var speed = Math.Sqrt(radial * radial + tangent * tangent);
        return altitude < NativeSolidLandingApproachPolicy.UnconditionalFlyEntryAltitudeMeters
            || altitude < NativeSolidLandingApproachPolicy.FirstFlyEntryAltitudeMeters
                && speed < NativeSolidLandingApproachPolicy.FirstFlyEntrySpeedMetersPerSecond
                && Math.Abs(radial) < NativeSolidLandingApproachPolicy.FirstFlyEntryVerticalSpeedMetersPerSecond
            || altitude < NativeSolidLandingApproachPolicy.SecondFlyEntryAltitudeMeters
                && speed < NativeSolidLandingApproachPolicy.SecondFlyEntrySpeedMetersPerSecond
                && Math.Abs(radial) < NativeSolidLandingApproachPolicy.SecondFlyEntryVerticalSpeedMetersPerSecond;
    }

    private static double Clamp01(double value) => Math.Max(0d, Math.Min(1d, value));

    private const int ContactTimeoutTicks = 7_200;
}
