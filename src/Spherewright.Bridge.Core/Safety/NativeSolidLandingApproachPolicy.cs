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
    public double NativeCenterDistanceMeters { get; set; }
    public double NativeSurfaceRelativeSpeedMetersPerSecond { get; set; }
    public double NativeVerticalSpeedMetersPerSecond { get; set; }
    public double NativeRadialOutwardSpeedMetersPerSecond { get; set; }
    public double NativeTangentialSpeedMetersPerSecond { get; set; }
    public double NativeSailInputAffinity { get; set; }
    public double NativeGravityMagnitudeMetersPerSecondSquared { get; set; }
    public double NativeRadialGravityMetersPerSecondSquared { get; set; }
}

public sealed class NativeSolidLandingApproachDecision
{
    public bool Applicable { get; internal set; }
    public bool NativeFlyEntryReady { get; internal set; }
    public bool ControlActive { get; internal set; }
    public string? BlockerCode { get; internal set; }
    public double TargetRadialOutwardSpeedMetersPerSecond { get; internal set; }
    public double TargetTangentialSpeedMetersPerSecond { get; internal set; }
    public double RequestedPaidRadialDeltaMetersPerSecond { get; internal set; }
    public double RequestedPaidTangentialDeltaMetersPerSecond { get; internal set; }
    public double NativeOrbitTargetTangentialSpeedMetersPerSecond { get; internal set; }
    public double NativeOrbitBlendUpperBound { get; internal set; }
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

    public static bool IsNativeTickObserverLost(
        bool nativePaused,
        bool nativeTickFresh,
        long currentGameTick,
        long lastControlGameTick)
    {
        if (nativePaused || nativeTickFresh || currentGameTick <= lastControlGameTick)
            return false;
        return currentGameTick - lastControlGameTick > 1L;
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
    public const double NativeGameTickSeconds = 1d / 60d;
    public const double NativeOrbitBlendPerTick = 0.08d;
    public const double NativeOrbitSpeedScale = 0.7d;
    public const double NativeMaximumControlDeltaPerTickMetersPerSecond = 7d;
    public const double TangentialSpeedTargetMetersPerSecond = 70d;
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

        if (!FinitePositive(facts.NativeCenterDistanceMeters)
            || !FiniteNonNegative(facts.NativeSailInputAffinity)
            || facts.NativeSailInputAffinity > 1d
            || !FiniteNonNegative(facts.NativeGravityMagnitudeMetersPerSecondSquared)
            || !Finite(facts.NativeRadialGravityMetersPerSecondSquared))
        {
            result.BlockerCode = "native_solid_landing_native_tick_model_unproved";
            return result;
        }

        var inwardSpeed = Math.Min(MaximumInwardSpeedMetersPerSecond,
            Math.Max(MinimumInwardSpeedMetersPerSecond, Math.Max(0d, altitude) * InwardSpeedPerAltitude));
        result.TargetRadialOutwardSpeedMetersPerSecond = -inwardSpeed;
        result.TargetTangentialSpeedMetersPerSecond = TangentialSpeedTargetMetersPerSecond;

        // DSP 29659's native local-planet Sail tick blends tangent velocity toward
        // sqrt(|universalGravity| * centerDistance * 0.7). Native multiplies
        // this blend by (1 - input_aff_1)^2. With idle controls and a validated
        // affinity in [0,1], the no-input upper bound is 8%. Compensating for
        // that upper bound makes any paid overshoot safer than leaving an
        // orbit-restoring remainder in the next Native tick.
        var factor13 = Clamp01((600d - altitude) / 450d);
        var factor14 = Clamp01((600d - altitude) / 300d);
        var nativeBlend = factor13 * factor13 * NativeOrbitBlendPerTick;
        var nativeOrbitTarget = Math.Sqrt(facts.NativeGravityMagnitudeMetersPerSecondSquared
            * facts.NativeCenterDistanceMeters * NativeOrbitSpeedScale);
        if (!Finite(nativeOrbitTarget) || nativeBlend < 0d || nativeBlend >= 1d)
        {
            result.BlockerCode = "native_solid_landing_native_tick_model_unproved";
            return result;
        }

        var nativeRadialAltitudeTarget = altitude > 60d
            ? (60d - altitude) * 0.01d
            : (60d - altitude) * 0.5d;
        var nativeGravityDelta = facts.NativeRadialGravityMetersPerSecondSquared * NativeGameTickSeconds;

        var currentTangential = facts.NativeTangentialSpeedMetersPerSecond;
        var maximumNextNativeTangential = currentTangential * (1d - nativeBlend)
            + nativeBlend * nativeOrbitTarget;
        var tangentialDelta = 0d;
        if (currentTangential > result.TargetTangentialSpeedMetersPerSecond)
        {
            // Cover both blend endpoints: the current value and the maximum
            // no-input blend. Do not spend energy accelerating an already-safe
            // tangential speed when Native can bring it up on its own.
            var noBlendDelta = result.TargetTangentialSpeedMetersPerSecond - currentTangential;
            var maximumBlendDelta = (result.TargetTangentialSpeedMetersPerSecond
                - nativeBlend * nativeOrbitTarget) / (1d - nativeBlend) - currentTangential;
            tangentialDelta = Math.Min(noBlendDelta, maximumBlendDelta);
        }
        else if (maximumNextNativeTangential > result.TargetTangentialSpeedMetersPerSecond)
        {
            // If the maximum Native orbit pull would cross the cap, brake only
            // enough to keep its next-tick result below the cap.
            tangentialDelta = (result.TargetTangentialSpeedMetersPerSecond
                - nativeBlend * nativeOrbitTarget) / (1d - nativeBlend) - currentTangential;
        }
        var tangentialScale = 1d;
        var radialDelta = 0d;
        var scaledTangentialDelta = 0d;
        var requestedMagnitude = 0d;
        for (var iteration = 0; iteration < 3; iteration++)
        {
            scaledTangentialDelta = tangentialDelta * tangentialScale;
            var nextNativeTangential = currentTangential + scaledTangentialDelta;
            var nativeCentripetalDelta = nextNativeTangential * nextNativeTangential
                / facts.NativeCenterDistanceMeters * NativeGameTickSeconds * factor14;
            radialDelta = (result.TargetRadialOutwardSpeedMetersPerSecond
                - nativeBlend * nativeRadialAltitudeTarget + nativeCentripetalDelta - nativeGravityDelta)
                / (1d - nativeBlend) - facts.NativeRadialOutwardSpeedMetersPerSecond;
            requestedMagnitude = Math.Sqrt(radialDelta * radialDelta
                + scaledTangentialDelta * scaledTangentialDelta);
            if (!Finite(radialDelta) || !Finite(scaledTangentialDelta) || !Finite(requestedMagnitude))
            {
                result.BlockerCode = "native_solid_landing_native_tick_model_unproved";
                return result;
            }

            if (requestedMagnitude <= NativeMaximumControlDeltaPerTickMetersPerSecond)
                break;
            tangentialScale *= NativeMaximumControlDeltaPerTickMetersPerSecond / requestedMagnitude;
        }

        if (requestedMagnitude > NativeMaximumControlDeltaPerTickMetersPerSecond)
        {
            var scale = NativeMaximumControlDeltaPerTickMetersPerSecond / requestedMagnitude;
            radialDelta *= scale;
            scaledTangentialDelta *= scale;
        }

        result.RequestedPaidRadialDeltaMetersPerSecond = radialDelta;
        result.RequestedPaidTangentialDeltaMetersPerSecond = scaledTangentialDelta;
        result.NativeOrbitTargetTangentialSpeedMetersPerSecond = nativeOrbitTarget;
        result.NativeOrbitBlendUpperBound = nativeBlend;
        result.MaximumPaidVelocityChangePerTickMetersPerSecond = NativeMaximumControlDeltaPerTickMetersPerSecond;
        result.ControlActive = true;
        return result;
    }

    private static double Clamp01(double value) => Math.Max(0d, Math.Min(1d, value));

    private static bool FinitePositive(double value) => Finite(value) && value > 0d;

    private static bool FiniteNonNegative(double value) => Finite(value) && value >= 0d;

    private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
