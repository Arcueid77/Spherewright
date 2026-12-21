namespace Spherewright.Bridge.Core.Safety;

// Keeps the last paid Sail approach of the original Voyager return inside the
// Native Fly-entry envelope. It does not grant energy, change warp state, or
// extend any journey budget.
public sealed class VoyagerReturnSailApproachFacts
{
    public bool IsReturnLeg { get; set; }
    public bool NativeWarpExited { get; set; }
    public bool IsSolidDestination { get; set; }
    public double SurfaceDistanceMeters { get; set; }
    public double RelativeSpeedMetersPerSecond { get; set; }
    public double NativeMaximumSailSpeedMetersPerSecond { get; set; }
    public double CoreEnergyJoules { get; set; }
    public double CoreEnergyCapacityJoules { get; set; }
    public double ThrustPowerPerAcceleration { get; set; }
    public double ReactorPowerConsumptionRatio { get; set; }
    public double NativeEnergyScale { get; set; }
}

public sealed class VoyagerReturnSailApproachDecision
{
    public bool Active { get; internal set; }
    public bool AllowAccelerationTowardTarget { get; internal set; }
    public double TargetRelativeSpeedMetersPerSecond { get; internal set; }
    public double PaidBrakingFractionPerTick { get; internal set; }
    public double ProfileStartDistanceMeters { get; internal set; }
    // Geometric model assumes the requested Native delta is paid in full each tick.
    // It does not prove that current core energy or physical forces allow that result.
    public double FullPaymentBrakingGameTicks { get; internal set; }
    public double FullPaymentBrakingSeconds { get; internal set; }
    public double FullPaymentBrakingDistanceMeters { get; internal set; }
    public double? FullPaymentCoreEnergyRequirementJoules { get; internal set; }
    public double? FullPaymentCoreEnergyMarginJoules { get; internal set; }
    public bool FullPaymentBrakingFitsRunway { get; internal set; }
}

public static class VoyagerReturnSailApproachPolicy
{
    public const double MinimumTargetSpeedMetersPerSecond = 65d;
    public const double MaximumTargetSpeedMetersPerSecond = 200d;
    public const double TargetSpeedPerDistance = 0.015d;
    public const double MinimumBrakingFractionPerTick = 0.00075d;
    public const double MaximumComfortableBrakingFractionPerTick = 0.002d;
    public const double MaximumNativeBrakingFractionPerTick = 0.008d;
    public const double NativeGameTicksPerSecond = 60d;
    public const double RunwaySafetyFraction = 0.9d;
    public const double MinimumProfileStartDistanceMeters = 50_000d;
    public const double NativeApproachExitMarginMeters = 12_000d;
    public const double NativeApproachSpeedMarginMultiplier = 8d;
    private const double NativeSailEnergyScale = 1.5d;
    private const double NativeThreefoldEnergyFactor = 3d;

    public static VoyagerReturnSailApproachDecision Evaluate(VoyagerReturnSailApproachFacts facts)
    {
        var decision = new VoyagerReturnSailApproachDecision();
        if (!facts.IsReturnLeg || !facts.NativeWarpExited || !facts.IsSolidDestination
            || !FiniteNonNegative(facts.SurfaceDistanceMeters)
            || !FiniteNonNegative(facts.RelativeSpeedMetersPerSecond))
            return decision;

        var surfaceDistance = facts.SurfaceDistanceMeters;
        var relativeSpeed = facts.RelativeSpeedMetersPerSecond;
        var targetSpeed = Math.Max(MinimumTargetSpeedMetersPerSecond,
            Math.Min(MaximumTargetSpeedMetersPerSecond, surfaceDistance * TargetSpeedPerDistance));
        var coreRatio = FiniteNonNegative(facts.CoreEnergyJoules)
            && IsFinite(facts.CoreEnergyCapacityJoules) && facts.CoreEnergyCapacityJoules > 0d
            ? Math.Max(0d, Math.Min(1d, facts.CoreEnergyJoules / facts.CoreEnergyCapacityJoules))
            : 0d;
        var comfortableFraction = MinimumBrakingFractionPerTick
            + (MaximumComfortableBrakingFractionPerTick - MinimumBrakingFractionPerTick) * coreRatio;
        var profileStartDistance = Math.Max(MinimumProfileStartDistanceMeters,
            EstimateBrakingDistance(relativeSpeed, comfortableFraction, EstimateBrakingTicks(
                relativeSpeed, MinimumTargetSpeedMetersPerSecond, comfortableFraction))
            + Math.Max(NativeApproachExitMarginMeters,
                FiniteNonNegative(facts.NativeMaximumSailSpeedMetersPerSecond)
                    ? facts.NativeMaximumSailSpeedMetersPerSecond * NativeApproachSpeedMarginMultiplier
                    : NativeApproachExitMarginMeters));
        if (surfaceDistance > profileStartDistance) return decision;

        var distanceRequiredFraction = relativeSpeed > targetSpeed && surfaceDistance > 0d
            ? (relativeSpeed - targetSpeed) / (surfaceDistance * NativeGameTicksPerSecond * RunwaySafetyFraction)
            : 0d;
        var brakingFraction = Math.Min(MaximumNativeBrakingFractionPerTick,
            Math.Max(comfortableFraction, distanceRequiredFraction));

        var ticks = EstimateBrakingTicks(relativeSpeed, targetSpeed, brakingFraction);
        var estimatedDistance = EstimateBrakingDistance(relativeSpeed, brakingFraction, ticks);
        var energyRequirement = EstimateUnreplenishedEnergyRequirement(facts, relativeSpeed, targetSpeed);

        decision.Active = true;
        decision.AllowAccelerationTowardTarget = relativeSpeed + 1e-9d < targetSpeed;
        decision.TargetRelativeSpeedMetersPerSecond = targetSpeed;
        decision.PaidBrakingFractionPerTick = brakingFraction;
        decision.ProfileStartDistanceMeters = profileStartDistance;
        decision.FullPaymentBrakingGameTicks = ticks;
        decision.FullPaymentBrakingSeconds = ticks / NativeGameTicksPerSecond;
        decision.FullPaymentBrakingDistanceMeters = estimatedDistance;
        decision.FullPaymentCoreEnergyRequirementJoules = energyRequirement;
        decision.FullPaymentCoreEnergyMarginJoules = FiniteNonNegative(facts.CoreEnergyJoules)
            && IsFinite(facts.CoreEnergyCapacityJoules) && facts.CoreEnergyCapacityJoules > 0d
            && energyRequirement.HasValue
            ? facts.CoreEnergyJoules - energyRequirement.Value
            : (double?)null;
        decision.FullPaymentBrakingFitsRunway = estimatedDistance <= surfaceDistance + 1e-6d;
        return decision;
    }

    private static double EstimateBrakingTicks(double speed, double target, double fraction)
    {
        if (speed <= target || fraction <= 0d) return 0d;
        return Math.Ceiling(Math.Log(target / speed) / Math.Log(1d - fraction));
    }

    private static double EstimateBrakingDistance(double speed, double fraction, double ticks)
    {
        if (speed <= 0d || ticks <= 0d || fraction <= 0d) return 0d;
        var after = Math.Pow(1d - fraction, ticks);
        return speed * (1d - after) / (fraction * NativeGameTicksPerSecond);
    }

    private static double? EstimateUnreplenishedEnergyRequirement(
        VoyagerReturnSailApproachFacts facts,
        double speed,
        double target)
    {
        if (!FiniteNonNegative(facts.ThrustPowerPerAcceleration)
            || !FiniteNonNegative(facts.ReactorPowerConsumptionRatio)
            || !FiniteNonNegative(facts.NativeEnergyScale))
            return null;

        var deltaSpeed = Math.Max(0d, speed - target);
        var energyPerSpeedUnit = facts.ThrustPowerPerAcceleration
            * facts.ReactorPowerConsumptionRatio
            * NativeThreefoldEnergyFactor
            * facts.NativeEnergyScale
            * NativeSailEnergyScale;
        var required = deltaSpeed * energyPerSpeedUnit;
        return IsFinite(required) ? required : null;
    }

    private static bool FiniteNonNegative(double value) => IsFinite(value) && value >= 0d;

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
