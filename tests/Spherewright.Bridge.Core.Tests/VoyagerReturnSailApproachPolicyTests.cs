using Spherewright.Bridge.Core.Safety;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class VoyagerReturnSailApproachPolicyTests
{
    [Fact]
    public void LowCoreReturnSpreadsPaidBrakingAcrossTheAvailableRunway()
    {
        var facts = Facts();
        facts.SurfaceDistanceMeters = 50_000d;
        facts.RelativeSpeedMetersPerSecond = 2_000d;
        facts.CoreEnergyJoules = 390_000_000d;

        var result = VoyagerReturnSailApproachPolicy.Evaluate(facts);

        Assert.True(result.Active);
        Assert.False(result.AllowAccelerationTowardTarget);
        Assert.Equal(200d, result.TargetRelativeSpeedMetersPerSecond);
        Assert.InRange(result.PaidBrakingFractionPerTick, 0.00075d, 0.002d);
        Assert.True(result.FullPaymentBrakingGameTicks > 0d);
        Assert.Equal(result.FullPaymentBrakingGameTicks / 60d, result.FullPaymentBrakingSeconds, 8);
        Assert.True(result.FullPaymentBrakingFitsRunway);
        Assert.True(result.FullPaymentBrakingDistanceMeters < facts.SurfaceDistanceMeters);
        Assert.NotNull(result.FullPaymentCoreEnergyRequirementJoules);
        Assert.Equal(194_400_000d, result.FullPaymentCoreEnergyRequirementJoules.Value);
        Assert.NotNull(result.FullPaymentCoreEnergyMarginJoules);
        Assert.True(result.FullPaymentCoreEnergyMarginJoules.Value > 0d);
    }

    [Fact]
    public void FullCoreAllowsAQuickerEnvelopeButStillUsesTheSamePaidControl()
    {
        var low = VoyagerReturnSailApproachPolicy.Evaluate(Facts());
        var fullFacts = Facts();
        fullFacts.CoreEnergyJoules = fullFacts.CoreEnergyCapacityJoules;

        var full = VoyagerReturnSailApproachPolicy.Evaluate(fullFacts);

        Assert.Equal(VoyagerReturnSailApproachPolicy.MaximumComfortableBrakingFractionPerTick,
            full.PaidBrakingFractionPerTick, 12);
        Assert.True(full.PaidBrakingFractionPerTick > low.PaidBrakingFractionPerTick);
        Assert.True(full.FullPaymentBrakingSeconds < low.FullPaymentBrakingSeconds);
    }

    [Theory]
    [InlineData(10_000d, 150d)]
    [InlineData(5_000d, 75d)]
    [InlineData(46d, 65d)]
    [InlineData(0d, 65d)]
    public void SpeedEnvelopeFallsBelowNativeLandingThreshold(double distance, double target)
    {
        var facts = Facts();
        facts.SurfaceDistanceMeters = distance;

        var result = VoyagerReturnSailApproachPolicy.Evaluate(facts);

        Assert.Equal(target, result.TargetRelativeSpeedMetersPerSecond);
    }

    [Fact]
    public void NearSurfaceUsesNoMoreThanTheExistingNativeBrakingRate()
    {
        var facts = Facts();
        facts.SurfaceDistanceMeters = 100d;
        facts.RelativeSpeedMetersPerSecond = 2_000d;

        var result = VoyagerReturnSailApproachPolicy.Evaluate(facts);

        Assert.Equal(VoyagerReturnSailApproachPolicy.MaximumNativeBrakingFractionPerTick,
            result.PaidBrakingFractionPerTick, 12);
        Assert.False(result.FullPaymentBrakingFitsRunway);
        Assert.False(result.AllowAccelerationTowardTarget);
    }

    [Fact]
    public void ShorterRunwayRaisesPaidBrakeRateButNeverPastTheExistingNativeStep()
    {
        var facts = Facts();
        facts.SurfaceDistanceMeters = 10_000d;
        facts.RelativeSpeedMetersPerSecond = 2_000d;
        facts.CoreEnergyJoules = 0d;

        var result = VoyagerReturnSailApproachPolicy.Evaluate(facts);

        var minimumRateForRunway = (2_000d - 150d) / (10_000d * 60d * 0.9d);
        Assert.True(result.PaidBrakingFractionPerTick >= minimumRateForRunway);
        Assert.True(result.FullPaymentBrakingFitsRunway);
        Assert.True(result.PaidBrakingFractionPerTick < VoyagerReturnSailApproachPolicy.MaximumNativeBrakingFractionPerTick);
    }

    [Fact]
    public void FarNormalSailDoesNotEnterTheSlowProfileButHighSpeedUsesItsRunwayEstimate()
    {
        var far = Facts();
        far.SurfaceDistanceMeters = 300_000d;
        var farResult = VoyagerReturnSailApproachPolicy.Evaluate(far);
        Assert.False(farResult.Active);

        var highSpeed = Facts();
        highSpeed.SurfaceDistanceMeters = 100_000d;
        highSpeed.RelativeSpeedMetersPerSecond = 20_000d;
        highSpeed.CoreEnergyJoules = 0d;
        highSpeed.NativeMaximumSailSpeedMetersPerSecond = 2_000d;
        var highSpeedResult = VoyagerReturnSailApproachPolicy.Evaluate(highSpeed);
        Assert.True(highSpeedResult.Active);
        Assert.True(highSpeedResult.ProfileStartDistanceMeters >= highSpeed.SurfaceDistanceMeters);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void OrdinaryFlightUnexitedWarpAndGasDestinationsKeepTheExistingController(
        bool isReturn, bool exited, bool solid)
    {
        var facts = Facts();
        facts.IsReturnLeg = isReturn;
        facts.NativeWarpExited = exited;
        facts.IsSolidDestination = solid;

        Assert.False(VoyagerReturnSailApproachPolicy.Evaluate(facts).Active);
    }

    [Fact]
    public void InvalidGeometryDisablesThePolicyAndInvalidCoreUsesTheSlowestPaidRate()
    {
        var invalidGeometry = Facts();
        invalidGeometry.SurfaceDistanceMeters = double.NaN;
        Assert.False(VoyagerReturnSailApproachPolicy.Evaluate(invalidGeometry).Active);

        var invalidCore = Facts();
        invalidCore.CoreEnergyJoules = double.NaN;
        var result = VoyagerReturnSailApproachPolicy.Evaluate(invalidCore);
        Assert.True(result.Active);
        Assert.Equal(VoyagerReturnSailApproachPolicy.MinimumBrakingFractionPerTick,
            result.PaidBrakingFractionPerTick, 12);
        Assert.NotNull(result.FullPaymentCoreEnergyRequirementJoules);
        Assert.Equal(194_400_000d, result.FullPaymentCoreEnergyRequirementJoules.Value);
        Assert.Null(result.FullPaymentCoreEnergyMarginJoules);

        var emptyCore = Facts();
        emptyCore.CoreEnergyJoules = 0d;
        var empty = VoyagerReturnSailApproachPolicy.Evaluate(emptyCore);
        Assert.NotNull(empty.FullPaymentCoreEnergyMarginJoules);
        Assert.Equal(-194_400_000d, empty.FullPaymentCoreEnergyMarginJoules.Value);
    }

    [Fact]
    public void LowSpeedCanConvergeOnlyThroughExistingPaidNativeAcceleration()
    {
        var facts = Facts();
        facts.SurfaceDistanceMeters = 46d;
        facts.RelativeSpeedMetersPerSecond = 50d;

        var result = VoyagerReturnSailApproachPolicy.Evaluate(facts);

        Assert.True(result.Active);
        Assert.True(result.AllowAccelerationTowardTarget);
        Assert.Equal(65d, result.TargetRelativeSpeedMetersPerSecond);
        Assert.NotNull(result.FullPaymentCoreEnergyRequirementJoules);
        Assert.Equal(0d, result.FullPaymentCoreEnergyRequirementJoules.Value);
    }

    [Fact]
    public void FullSyntheticApproachReachesNativeSpeedEnvelopeWithMoreCoreThanTheOldLateBrake()
    {
        var old = SimulateApproach(useReturnProfile: false);
        var revised = SimulateApproach(useReturnProfile: true);

        Assert.True(old.RemainingSpeedMetersPerSecond > 75d);
        Assert.Equal(0d, old.RemainingCoreEnergyJoules);
        Assert.InRange(revised.RemainingSpeedMetersPerSecond, 0d, 65.01d);
        Assert.True(revised.RemainingCoreEnergyJoules > old.RemainingCoreEnergyJoules);
        Assert.True(revised.GameTicks < 54_000);
    }

    private static (double RemainingSpeedMetersPerSecond, double RemainingCoreEnergyJoules, long GameTicks)
        SimulateApproach(bool useReturnProfile)
    {
        const double coreCapacity = 1_600_000_000d;
        const double syntheticStartCore = 390_000_000d;
        const double syntheticCoreGenerationWatts = 5_000_000d;
        // Synthetic UseSailEnergy cost per m/s: thrustPowerPerAcceleration *
        // reactorPowerConsumptionRatio * 3 * NativeEnergyScale * 1.5.
        const double syntheticPaidEnergyPerSpeedUnit = 300_000d;
        var distance = 50_000d;
        var speed = 2_000d;
        var coreEnergy = syntheticStartCore;

        for (var tick = 0; tick < 54_000 && distance > 46d; tick++)
        {
            coreEnergy = Math.Min(coreCapacity, coreEnergy + syntheticCoreGenerationWatts / 60d);
            var targetSpeed = Math.Max(25d, Math.Min(200d, distance * 0.15d));
            double deltaSpeed;

            if (useReturnProfile)
            {
                var decision = VoyagerReturnSailApproachPolicy.Evaluate(new VoyagerReturnSailApproachFacts
                {
                    IsReturnLeg = true,
                    NativeWarpExited = true,
                    IsSolidDestination = true,
                    SurfaceDistanceMeters = distance,
                    RelativeSpeedMetersPerSecond = speed,
                    NativeMaximumSailSpeedMetersPerSecond = 2_000d,
                    CoreEnergyJoules = coreEnergy,
                    CoreEnergyCapacityJoules = coreCapacity,
                });

                if (decision.Active && speed > decision.TargetRelativeSpeedMetersPerSecond)
                {
                    deltaSpeed = speed * decision.PaidBrakingFractionPerTick;
                }
                else if (decision.Active && decision.AllowAccelerationTowardTarget)
                {
                    deltaSpeed = -Math.Min(7d, decision.TargetRelativeSpeedMetersPerSecond - speed);
                }
                else
                {
                    deltaSpeed = 0d;
                }
            }
            else if (distance <= Math.Max(1_500d, speed * 6d) && speed > targetSpeed)
            {
                deltaSpeed = speed * 0.008d;
            }
            else if (distance > Math.Max(1_500d, speed * 6d) && speed < 2_000d)
            {
                deltaSpeed = -Math.Min(2_000d - speed,
                    Math.Min(20d, Math.Max(7d, Math.Max(1d, speed) * 0.02d)));
            }
            else
            {
                deltaSpeed = 0d;
            }

            if (Math.Abs(deltaSpeed) > 0d)
            {
                var requestedEnergy = Math.Abs(deltaSpeed) * syntheticPaidEnergyPerSpeedUnit;
                var ratio = requestedEnergy > 0d ? Math.Min(1d, coreEnergy / requestedEnergy) : 1d;
                coreEnergy -= requestedEnergy * ratio;
                speed -= deltaSpeed * ratio;
            }

            var travelMeters = speed / 60d;
            distance = Math.Max(46d, distance - travelMeters);
            if (distance <= 46d)
                return (speed, coreEnergy, tick + 1L);
        }

        return (speed, coreEnergy, 54_000L);
    }

    private static VoyagerReturnSailApproachFacts Facts() => new()
    {
        IsReturnLeg = true,
        NativeWarpExited = true,
        IsSolidDestination = true,
        SurfaceDistanceMeters = 50_000d,
        RelativeSpeedMetersPerSecond = 2_000d,
        NativeMaximumSailSpeedMetersPerSecond = 2_000d,
        CoreEnergyJoules = 800_000_000d,
        CoreEnergyCapacityJoules = 1_600_000_000d,
        ThrustPowerPerAcceleration = 10_000d,
        ReactorPowerConsumptionRatio = 1.2d,
        NativeEnergyScale = 2d,
    };
}
