using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using UnityEngine;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private const double NativeSolidLandingEnergyScale = 1.5d;

    internal void CheckOrdinarySolidLandingNativeTickWatchdogOnMainThread()
    {
        foreach (var action in _actions.ActiveValues.ToArray())
        {
            if (!IsOrdinarySolidSailContactAtDestination(action)
                || !NativeSolidLandingReadinessPolicy.IsNativeTickObserverLost(
                    GameMain.isPaused,
                    VoyagerNativeTickFresh,
                    GameMain.gameTick,
                    action.FlightLastControlGameTick))
            {
                continue;
            }

            Fail(action, "The post-Player.GameTick observer stopped advancing during Native solid-landing control; preserve this original flight action and reload its bound checkpoint before retrying.");
        }
    }

    internal void UpdateOrdinarySolidLandingNativeTickOnMainThread()
    {
        foreach (var action in _actions.ActiveValues.ToArray())
        {
            if (!IsOrdinarySolidSailContactAtDestination(action)) continue;
            try
            {
                UpdateActionOnMainThread(action);
            }
            catch (Exception exception)
            {
                Fail(action, "The original Native solid-landing control tick could not be proven after "
                    + ActionStartDiagnostics.Describe(exception, typeof(NormalGameActionCoordinator))
                    + "; preserve this flight action and reload its bound checkpoint before retrying.");
            }
        }

        _actions.RefreshTerminals();
    }

    private bool IsOrdinarySolidSailContactAtDestination(ActionRecord action)
    {
        if (action.Terminal || action.ActionKind != NormalActionKinds.InterplanetaryFlight
            || action.Plan.VoyagerBudget is not null || action.Plan.VoyagerReturnLeg
            || action.Plan.StoppedSpaceHomeReturn is not null
            || action.Plan.GasAtmosphereMode is not null)
        {
            return false;
        }

        var player = GameMain.mainPlayer;
        var destination = GetEffectiveFlightDestination(action);
        if (player?.controller is null || player.movementState != EMovementState.Sail
            || destination is null || destination.type == EPlanetType.Gas)
        {
            return false;
        }

        return GameMain.localPlanet?.id == destination.id || player.planetId == destination.id;
    }

    private bool TryHandleNativeSolidLandingSail(ActionRecord action, Player player, PlanetData destination)
    {
        if (action.Plan.VoyagerBudget is not null
            || action.Plan.VoyagerReturnLeg
            || action.Plan.GasAtmosphereMode is not null
            || destination.type == EPlanetType.Gas
            || player.movementState != EMovementState.Sail)
        {
            return false;
        }

        var origin = GameMain.galaxy?.PlanetById(action.Plan.PlanetId);
        if (origin?.star is null || destination.star is null || origin.star.id != destination.star.id)
        {
            Fail(action, "Native solid-planet landing could not prove its original same-star flight binding; the bound checkpoint is required for recovery.");
            return true;
        }

        var localPlanet = GameMain.localPlanet;
        if (localPlanet is null || localPlanet.id != destination.id)
        {
            Fail(action, "Native solid-planet landing lost its exact local-planet binding; the bound checkpoint is required for recovery.");
            return true;
        }

        var controller = player.controller;
        var sail = controller.actionSail;
        var rotation = destination.runtimeRotation;
        if (!destination.loaded || destination.loading || destination.realRadius <= 0f
            || !IsFinite(rotation.x) || !IsFinite(rotation.y) || !IsFinite(rotation.z) || !IsFinite(rotation.w)
            || rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w < 0.9f
            || !IsFinite(player.position.x) || !IsFinite(player.position.y) || !IsFinite(player.position.z)
            || player.position.sqrMagnitude < 1e-6f
            || !Finite(player.uPosition.x) || !Finite(player.uPosition.y) || !Finite(player.uPosition.z)
            || !Finite(player.uVelocity.x) || !Finite(player.uVelocity.y) || !Finite(player.uVelocity.z)
            || !Finite(destination.uPosition.x) || !Finite(destination.uPosition.y) || !Finite(destination.uPosition.z))
        {
            Fail(action, "Native solid-planet landing lost its exact local geometry or velocity frame; the bound checkpoint is required for recovery.");
            return true;
        }

        var localPoint = Maths.QInvRotateLF(rotation, player.uPosition - destination.uPosition);
        var centerDistance = localPoint.magnitude;
        if (!Finite(centerDistance) || centerDistance <= 1e-6d)
        {
            Fail(action, "Native solid-planet landing could not prove a finite local radial frame; the bound checkpoint is required for recovery.");
            return true;
        }

        var bodyVelocity = destination.GetUniversalVelocityAtLocalPoint(GameMain.gameTime, localPoint);
        var nativeSurfaceRelativeVelocity = player.uVelocity - bodyVelocity;
        var localRelativeVelocity = Maths.QInvRotateLF(rotation, nativeSurfaceRelativeVelocity);
        var localUp = localPoint / centerDistance;
        var nativeGravityLocal = Maths.QInvRotateLF(rotation, controller.universalGravity);
        var nativeSpeed = nativeSurfaceRelativeVelocity.magnitude;
        var nativeVerticalSpeed = controller.vertSpeed;
        var radialOutwardSpeed = Dot(localRelativeVelocity, localUp);
        var tangentVelocity = localRelativeVelocity - localUp * radialOutwardSpeed;
        var tangentSpeed = tangentVelocity.magnitude;
        var surfaceAltitude = centerDistance - destination.realRadius;
        var nativeEntryBranchAvailable = !GameMain.data.guideRunning
            && !player.warping && !player.warpCommand && player.warpState == 0f;

        var decision = NativeSolidLandingApproachPolicy.Evaluate(new NativeSolidLandingApproachFacts
        {
            IsOrdinarySolidArrival = true,
            IsAtDestination = true,
            ExactNativeLocalPlanetBound = nativeEntryBranchAvailable,
            SurfaceAltitudeMeters = surfaceAltitude,
            NativeCenterDistanceMeters = centerDistance,
            NativeSurfaceRelativeSpeedMetersPerSecond = nativeSpeed,
            NativeVerticalSpeedMetersPerSecond = nativeVerticalSpeed,
            NativeRadialOutwardSpeedMetersPerSecond = radialOutwardSpeed,
            NativeTangentialSpeedMetersPerSecond = tangentSpeed,
            NativeSailInputAffinity = sail.input_aff_1,
            NativeGravityMagnitudeMetersPerSecondSquared = controller.universalGravity.magnitude,
            NativeRadialGravityMetersPerSecondSquared = Dot(nativeGravityLocal, localUp),
        });

        if (decision.BlockerCode is not null)
        {
            Fail(action, $"Native solid-planet landing cannot prove its Sail-to-Fly frame ({decision.BlockerCode}); the bound checkpoint is required for recovery.");
            return true;
        }

        if (decision.NativeFlyEntryReady)
        {
            action.Message = $"Native solid-planet Sail arrival is inside DSP's Fly-entry envelope at {surfaceAltitude:F2} m, {nativeSpeed:F2} m/s and vertical {Math.Abs(nativeVerticalSpeed):F2} m/s; waiting for the Native state transition.";
            return true;
        }

        if (!decision.ControlActive)
            return false;

        if (!NativeNavigationInputsIdle(player)
            || player.navigation.navigating || player.navigation.hasTask
            || sail.navigation.navigating || sail.navigation.hasTask)
        {
            Fail(action, "Native solid-planet landing lost isolated Sail controls while inside its bounded approach; the bound checkpoint is required for recovery.");
            return true;
        }

        var targetTangentDirection = tangentSpeed > 1e-6d ? tangentVelocity / tangentSpeed : VectorLF3.zero;
        var targetLocalDelta = localUp * decision.RequestedPaidRadialDeltaMetersPerSecond
            + targetTangentDirection * decision.RequestedPaidTangentialDeltaMetersPerSecond;
        var requestedDelta = Maths.QRotateLF(rotation, targetLocalDelta);
        var requestedDeltaMagnitude = requestedDelta.magnitude;
        if (!Finite(requestedDeltaMagnitude))
        {
            Fail(action, "Native solid-planet landing could not prove a finite paid control delta; the bound checkpoint is required for recovery.");
            return true;
        }

        if (requestedDeltaMagnitude <= 1e-6d)
        {
            action.Message = $"Native solid-planet landing is inside its bounded local-frame holding profile at {surfaceAltitude:F1} m, {nativeSpeed:F1} m/s and vertical {Math.Abs(nativeVerticalSpeed):F1} m/s; waiting for the Native Fly-entry envelope.";
            return true;
        }

        var maximumDelta = decision.MaximumPaidVelocityChangePerTickMetersPerSecond;
        if (requestedDeltaMagnitude > maximumDelta && requestedDeltaMagnitude > 1e-9d)
            requestedDelta *= maximumDelta / requestedDeltaMagnitude;

        var requestedEnergy = requestedDelta.magnitude * player.mecha.thrustPowerPerAcc
            * player.mecha.reactorPowerConsRatio * 3d * sail.energy_scale * NativeSolidLandingEnergyScale;
        if (!Finite(requestedEnergy) || requestedEnergy <= 0d)
        {
            Fail(action, "Native solid-planet landing could not prove positive finite energy cost for its Sail correction; the bound checkpoint is required for recovery.");
            return true;
        }

        if (NativeSolidLandingReadinessPolicy.IsSubUnitNativeEnergyCost(requestedEnergy))
        {
            // DSP 29659 UseSailEnergy returns a full ratio without a debit below 1 J.
            // Do not call it here: a real positive correction must wait for a chargeable tick.
            action.Message = $"Native solid-planet landing is waiting for a Native integer-energy correction at {surfaceAltitude:F1} m; no velocity change was applied this tick.";
            return true;
        }

        if (!NativeSolidLandingApproachPolicy.IsPaidStepProved(
                requestedEnergy, 1d, requestedDelta.magnitude, maximumDelta))
        {
            Fail(action, "Native solid-planet landing could not prove a positive paid Sail correction; the bound checkpoint is required for recovery.");
            return true;
        }

        var paidDelta = requestedDelta;
        var paidRatio = sail.UseSailEnergy(ref paidDelta, NativeSolidLandingEnergyScale);
        if (!Finite(paidDelta.x) || !Finite(paidDelta.y) || !Finite(paidDelta.z)
            || !NativeSolidLandingApproachPolicy.IsPaidStepProved(
                requestedEnergy, paidRatio, paidDelta.magnitude, maximumDelta))
        {
            Fail(action, "Native solid-planet landing could not pay its bounded Sail correction; the bound checkpoint is required for recovery.");
            return true;
        }

        player.uVelocity += paidDelta;
        action.Message = $"Native solid-planet landing is using paid local-frame Sail control at {surfaceAltitude:F1} m, {nativeSpeed:F1} m/s and vertical {Math.Abs(nativeVerticalSpeed):F1} m/s; applied {paidDelta.magnitude:F2} m/s of at most {maximumDelta:F2} m/s this tick (Native payment {paidRatio:P1}).";
        return true;
    }

    private static double Dot(VectorLF3 left, VectorLF3 right) => left.x * right.x + left.y * right.y + left.z * right.z;

    private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
