using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using UnityEngine;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private const int OrbitalCollectorItemId = 2105;
    private const float GasCollectorPlacementHeightRatio = 0.025f;
    private const float GasCollectorEquatorToleranceMetres = 0.1f;

    private static BuildPreparation TryPrepareOrbitalCollectorBuild(
        PlanetFactory factory, Player player, ItemProto item, PrepareBuildRequest request, int modelIndex)
    {
        if (request.PreferredPosition is null)
            return BuildPreparation.Failed(BridgeErrorCodes.InvalidRequest,
                "An orbital collector requires one explicit planet-local equatorial position.");

        var point = ToVector(request.PreferredPosition);
        if (!IsFinite(point.x) || !IsFinite(point.y) || !IsFinite(point.z) || point.sqrMagnitude < 1f
            || Mathf.Abs(point.y) > GasCollectorEquatorToleranceMetres)
            return BuildPreparation.Failed(BridgeErrorCodes.BuildLocationInvalid,
                "The orbital collector position must be a finite point on the planet-local equator.");

        var planet = factory.planet;
        if (!planet.loaded || planet.loading || !planet.factoryLoaded
            || planet.aux?.customGrids is null || planet.aux.activeGrid is null)
            return BuildPreparation.Failed(BridgeErrorCodes.ActionRejected,
                "The local gas planet and its Native build grid must finish loading before preparation.");

        var cursor = planet.aux.Snap(point, onTerrain: true);
        var position = cursor + cursor.normalized * (planet.realRadius * GasCollectorPlacementHeightRatio);
        var yaw = Mathf.Repeat(request.PreferredYaw ?? 0f, 360f);
        var candidate = BuildStepPlan.Core(item.ID, position, Maths.SphericalRotation(position, yaw), yaw);
        candidate.ModelIndex = modelIndex;
        return TryValidateClickBuild(factory, player, item, candidate, 0, out var accepted, out var rejection)
            ? BuildPreparation.Succeeded(NormalBuildKinds.Core, new[] { accepted })
            : BuildPreparation.Failed(BridgeErrorCodes.BuildLocationInvalid, rejection);
    }

    private static bool TryBindOrbitalCollectorCursor(
        PlanetFactory factory, Player player, ItemProto item, Vector3 position, out Vector3 cursor, out string rejection)
    {
        cursor = Vector3.zero;
        var planet = factory.planet;
        var flight = player.controller?.actionFly;
        if (!item.BuildInGas || !item.prefabDesc.isCollectStation || planet.type != EPlanetType.Gas
            || !ReferenceEquals(GameMain.localPlanet, planet) || !ReferenceEquals(player.planetData, planet)
            || !planet.loaded || planet.loading || !planet.factoryLoaded
            || planet.aux?.customGrids is null || planet.aux.activeGrid is null
            || !player.isAlive || player.movementState != EMovementState.Fly || player.currentOrder is not null
            || flight is null || !IsFinite(flight.currentAltitude) || flight.currentAltitude < 0f || flight.currentAltitude >= 48f
            || player.mecha is null || !(player.mecha.coreEnergy >= GasHoverFullThrustJoules))
        {
            rejection = "Orbital collector construction requires Native local Fly control in the loaded gas atmosphere with full hover thrust available.";
            return false;
        }

        cursor = position - position.normalized * (planet.realRadius * GasCollectorPlacementHeightRatio);
        if (!IsFinite(cursor.x) || !IsFinite(cursor.y) || !IsFinite(cursor.z)
            || Mathf.Abs(cursor.y) > GasCollectorEquatorToleranceMetres
            || Mathf.Abs(cursor.magnitude - (planet.realRadius + 0.2f)) > 0.05f
            || Vector3.Distance(planet.aux.Snap(cursor, onTerrain: true), cursor) > 0.01f)
        {
            rejection = "The proposed orbital collector does not bind the Native equatorial gas build grid.";
            return false;
        }

        rejection = string.Empty;
        return true;
    }
}
