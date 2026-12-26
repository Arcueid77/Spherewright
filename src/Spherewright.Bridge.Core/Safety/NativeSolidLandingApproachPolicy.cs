namespace Spherewright.Bridge.Core.Safety;

/// <summary>
/// Keeps an ordinary same-star solid-planet arrival inside DSP's native
/// Sail-to-Fly landing envelope. It only describes a paid velocity correction;
/// the Native state machine still owns every movement-state transition.
/// </summary>
public sealed class NativeSolidLandingApproachFacts
{
    public bool IsOrdinarySolidArrival { get; set; }
    public bool IsAtDestination { get; set; }
    public bool ExactNativeLocalPlanetBound { get; set; }
    public double SurfaceAltitudeMeters { get; set; }
    public double NativeSurfaceRelativeSpeedMetersPerSecond { get; set; }
    public double NativeVerticalSpeedMetersPerSecond { get; set; }
    public double NativeRadialOutwardSpeedMetersPerSecond { get; set; }
    public double NativeTangentialSpeedMetersPerSecond { get; set; }
}

public sealed class NativeSolidLandingApproachDecision
{
    public bool Applicable { get; internal set; }
    public bool NativeFlyEntryReady { get; internal set; }
    public bool ControlActive { get; internal set; }
    public string? BlockerCode { get; internal set; }
    public double TargetRadialOutwardSpeedMetersPerSecond { get; internal set; }
    public double TargetTangentialSpeedMetersPerSecond { get; internal set; }
    public double MaximumPaidVelocityChangePerTickMetersPerSecond { get; internal set; }
}

public enum NativeSolidLandingReadinessState
{
    Pending,
    Ready,
    ConflictingLocalPlanet,
    InvalidDestination,
}

public static class NativeSolidLandingReadinessPolicy
{
    public static NativeSolidLandingReadinessState Evaluate(
        int destinationPlanetId,
        bool destinationLoaded,
        bool destinationLoading,
        int? localPlanetId,
        int playerPlanetId)
    {
        if (destinationPlanetId <= 0)
            return NativeSolidLandingReadinessState.InvalidDestination;

        if (!destinationLoaded || destinationLoading || !localPlanetId.HasValue)
            return NativeSolidLandingReadinessState.Pending;

        if (localPlanetId.Value != destinationPlanetId)
            return NativeSolidLandingReadinessState.ConflictingLocalPlanet;

        return playerPlanetId == destinationPlanetId
            ? NativeSolidLandingReadinessState.Ready
            : NativeSolidLandingReadinessState.Pending;
    }

    public static bool IsContactWindowExpired(long contactAtGameTick, long currentGameTick, long timeoutTicks)
    {
        return contactAtGameTick < 0L || currentGameTick < contactAtGameTick || timeoutTicks < 0L
            || currentGameTick - contactAtGameTick > timeoutTicks;
    }

    public static bool IsSubUnitNativeEnergyCost(double requestedEnergyJoules) =>
        Finite(requestedEnergyJoules) && requestedEnergyJoules > 0d && requestedEnergyJoules < 1d;

    private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}

public static class NativeSolidLandingApproachPolicy
{
    private const double NativePaymentRatioTolerance = 1.000001d;
    private const double PaidDeltaTolerance = 1e-6d;

    public const double FirstFlyEntryAltitudeMeters = 46d;
    public const double FirstFlyEntrySpeedMetersPerSecond = 75d;
    public const double FirstFlyEntryVerticalSpeedMetersPerSecond = 7d;
    public const double SecondFlyEntryAltitudeMeters = 25d;
    public const double SecondFlyEntrySpeedMetersPerSecond = 85d;
    public const double SecondFlyEntryVerticalSpeedMetersPerSecond = 18d;
    public const double UnconditionalFlyEntryAltitudeMeters = 7d;

    public const double MinimumControlRangeMeters = 1_500d;
    public const double ExistingBrakeFractionPerTick = 0.008d;
    public const double NativeMaximumControlDeltaPerTickMetersPerSecond = 7d;
    public const double MinimumControlDeltaPerTickMetersPerSecond = 0.25d;
    public const double TangentialSpeedTargetMetersPerSecond = 20d;
    public const double MinimumInwardSpeedMetersPerSecond = 4d;
    public const double MaximumInwardSpeedMetersPerSecond = 60d;
    public const double InwardSpeedPerAltitude = 0.1d;

    public static bool IsPaidStepProved(
        double requestedEnergyJoules,
        double nativePaymentRatio,
        double paidDeltaMagnitudeMetersPerSecond,
        double maximumPaidDeltaMetersPerSecond)
    {
        return Finite(requestedEnergyJoules) && requestedEnergyJoules >= 1d
            && Finite(nativePaymentRatio) && nativePaymentRatio > 0d
                && nativePaymentRatio <= NativePaymentRatioTolerance
            && Finite(paidDeltaMagnitudeMetersPerSecond) && paidDeltaMagnitudeMetersPerSecond > 0d
            && Finite(maximumPaidDeltaMetersPerSecond) && maximumPaidDeltaMetersPerSecond > 0d
            && paidDeltaMagnitudeMetersPerSecond <= maximumPaidDeltaMetersPerSecond + PaidDeltaTolerance;
    }

    public static NativeSolidLandingApproachDecision Evaluate(NativeSolidLandingApproachFacts facts)
    {
        var result = new NativeSolidLandingApproachDecision();
        if (!facts.IsOrdinarySolidArrival || !facts.IsAtDestination)
            return result;

        result.Applicable = true;
        if (!facts.ExactNativeLocalPlanetBound)
        {
            result.BlockerCode = "native_solid_landing_local_planet_unbound";
            return result;
        }

        if (!Finite(facts.SurfaceAltitudeMeters)
            || !FiniteNonNegative(facts.NativeSurfaceRelativeSpeedMetersPerSecond)
            || !Finite(facts.NativeVerticalSpeedMetersPerSecond)
            || !Finite(facts.NativeRadialOutwardSpeedMetersPerSecond)
            || !FiniteNonNegative(facts.NativeTangentialSpeedMetersPerSecond))
        {
            result.BlockerCode = "native_solid_landing_geometry_unproved";
            return result;
        }

        var altitude = facts.SurfaceAltitudeMeters;
        var speed = facts.NativeSurfaceRelativeSpeedMetersPerSecond;
        var verticalSpeed = Math.Abs(facts.NativeVerticalSpeedMetersPerSecond);
        result.NativeFlyEntryReady = altitude < UnconditionalFlyEntryAltitudeMeters
            || altitude < FirstFlyEntryAltitudeMeters
                && speed < FirstFlyEntrySpeedMetersPerSecond
                && verticalSpeed < FirstFlyEntryVerticalSpeedMetersPerSecond
            || altitude < SecondFlyEntryAltitudeMeters
                && speed < SecondFlyEntrySpeedMetersPerSecond
                && verticalSpeed < SecondFlyEntryVerticalSpeedMetersPerSecond;
        if (result.NativeFlyEntryReady)
            return result;

        // Keep the existing late-braking runway. The target profile is below
        // the stricter Native gate and preserves an inward radial component.
        var controlRange = Math.Max(MinimumControlRangeMeters, speed * 6d);
        if (altitude > controlRange)
            return result;

        var inwardSpeed = Math.Min(MaximumInwardSpeedMetersPerSecond,
            Math.Max(MinimumInwardSpeedMetersPerSecond, Math.Max(0d, altitude) * InwardSpeedPerAltitude));
        result.TargetRadialOutwardSpeedMetersPerSecond = -inwardSpeed;
        result.TargetTangentialSpeedMetersPerSecond = Math.Min(
            facts.NativeTangentialSpeedMetersPerSecond,
            TangentialSpeedTargetMetersPerSecond);
        result.MaximumPaidVelocityChangePerTickMetersPerSecond = Math.Min(
            NativeMaximumControlDeltaPerTickMetersPerSecond,
            Math.Max(MinimumControlDeltaPerTickMetersPerSecond, speed * ExistingBrakeFractionPerTick));
        result.ControlActive = true;
        return result;
    }

    private static bool FiniteNonNegative(double value) => Finite(value) && value >= 0d;

    private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
