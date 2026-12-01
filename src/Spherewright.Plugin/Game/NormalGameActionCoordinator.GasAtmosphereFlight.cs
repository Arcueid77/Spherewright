using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Sessions;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private const float GasHoverAltitudeMetres = 20f;
    private const double GasHoverFullThrustJoules = 120_000_000d;
    private const double MinimumGasDepartureCoreRatio = 0.5d;

    private sealed partial class NormalActionPlanPayload
    {
        public string? GasAtmosphereMode { get; set; }
        public double GasAtmosphereReturnEnergy { get; set; }
    }

    private static string? GetGasAtmosphereFlightMode(PlanetData origin, PlanetData destination)
    {
        if (origin.id == destination.id || origin.star is null || origin.star.id != destination.star?.id
            || (origin.type == EPlanetType.Gas) == (destination.type == EPlanetType.Gas))
            return null;

        return origin.type == EPlanetType.Gas
            ? InterplanetaryGasFlightModes.Departure
            : InterplanetaryGasFlightModes.Arrival;
    }

    private static bool CanStartSameStarFlight(Player player, PlanetData origin, string? gasMode) =>
        gasMode == InterplanetaryGasFlightModes.Departure
            ? TryReadLocalGasFlightAltitude(player, origin, out _)
            : player.movementState == EMovementState.Walk;

    private static bool HasGasHoverFullThrust(Mecha mecha) => mecha.coreEnergy >= GasHoverFullThrustJoules;

    private static bool TryReadLocalGasFlightAltitude(Player player, PlanetData planet, out float altitude)
    {
        altitude = player.controller?.actionFly?.currentAltitude ?? float.NaN;
        return planet.type == EPlanetType.Gas && planet.loaded && !planet.loading && planet.factoryLoaded
            && ReferenceEquals(GameMain.localPlanet, planet) && ReferenceEquals(player.planetData, planet)
            && player.isAlive && player.movementState == EMovementState.Fly && !player.warping
            && IsFinite(altitude) && altitude >= 0f && altitude < 48f;
    }

    private void UpdateGasAtmosphereArrival(ActionRecord action, Player player, PlanetData destination)
    {
        if (!TryReadLocalGasFlightAltitude(player, destination, out var altitude)
            || player.currentOrder is not null)
        {
            action.FlightStableLandingAtGameTick = -1L;
            return;
        }

        // Native Fly supplies thrust, damping and fuel usage at the gas minimum altitude.
        player.controller.actionFly.targetAltitude = GasHoverAltitudeMetres;
        if (CalculateAvailableFlightEnergy(player.mecha) < action.Plan.GasAtmosphereReturnEnergy)
        {
            Fail(action, "Atmospheric flight consumed its planned return-energy reserve before stable hover was verified.");
            return;
        }

        var horizontalSpeed = player.controller.horzSpeed;
        var verticalSpeed = Math.Abs(player.controller.vertSpeed);
        var returnCoreFloor = Math.Max(GasHoverFullThrustJoules, player.mecha.coreEnergyCap * MinimumGasDepartureCoreRatio);
        if (Math.Abs(altitude - GasHoverAltitudeMetres) > 2f
            || !(horizontalSpeed >= 0f && horizontalSpeed <= 0.25f)
            || !(verticalSpeed <= 1f) || !(player.mecha.coreEnergy >= returnCoreFloor))
        {
            action.FlightStableLandingAtGameTick = -1L;
            action.Message = $"Native gas Fly on planet {destination.id} is settling at {altitude:F2} m. Horizontal and vertical speed are {horizontalSpeed:F2} and {verticalSpeed:F2} m/s, with {player.mecha.coreEnergy / 1_000_000d:F1}/{returnCoreFloor / 1_000_000d:F1} MJ needed for return admission.";
            return;
        }

        if (action.FlightStableLandingAtGameTick < 0L)
            action.FlightStableLandingAtGameTick = GameMain.gameTick;
        var stableTicks = GameMain.gameTick - action.FlightStableLandingAtGameTick;
        action.Message = $"Native gas hover on planet {destination.id} has remained stable for {stableTicks}/{FlightLandingStableTicks} ticks.";
        if (stableTicks < FlightLandingStableTicks)
            return;

        var after = _reader.GetPlayerStateOnMainThread(action.SessionId, new LocalPlanetRequest { PlanetId = destination.id });
        if (after.Success && after.Value is not null)
        {
            action.AfterStateHash = after.Value.StateHash;
            Complete(action, $"Native flight remained alive in stable atmospheric Fly state on gas planet {destination.id} for {stableTicks} ticks with its return-energy reserve.");
        }
    }
}
