using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public static class TerrainFoundationPolicy
{
    public const int FoundationItemId = 1131;

    public static string? ValidateRequest(PrepareConfigureBuildingRequest request)
    {
        if (request.Mode != BuildingConfigurationModes.TerrainFoundation)
            return request.TerrainFoundationPosition is null ? null : "terrain_foundation_position_requires_terrain_foundation_mode";

        if (request.EntityId != 0 || request.RecipeId != 0 || request.TechId != 0 || request.FilterItemId != 0
            || request.DysonStructure is not null || request.DysonSwarmOrbit is not null || request.EjectorOrbitId != -1
            || !string.IsNullOrEmpty(request.StorageOperation) || request.StorageBannedGridCount != -1
            || request.StationStorageIndex != -1 || request.StationBeltSlotIndex != -1
            || request.StationBeltStorageIndex != -1 || request.StationItemId != 0 || request.StationMaximumCount != 0
            || request.StationLocalLogic != LogisticsStorageLogics.None || request.StationRemoteLogic != LogisticsStorageLogics.None
            || request.StationMaximumChargePowerWatts != 0 || request.StationVesselDeliveryMinimumPercent != -1
            || request.StationDroneDeliveryMinimumPercent != -1
            || !string.IsNullOrEmpty(request.ExpectedStationConfigurationStateHash))
            return "terrain_foundation_requires_exclusive_parameters";

        if (!IsFinitePosition(request.TerrainFoundationPosition) || string.IsNullOrWhiteSpace(request.ExpectedFactoryStateHash))
            return "terrain_foundation_requires_one_surface_position_and_fresh_player_hash";
        return null;
    }

    public static bool ConfirmsPreparedEcho(string sessionId, PrepareConfigureBuildingRequest request, PreparedNormalAction? prepared)
    {
        return ValidateRequest(request) is null && request.Mode == BuildingConfigurationModes.TerrainFoundation
            && prepared is { Prepared: true, CommitAllowedNow: true, ActionKind: NormalActionKinds.ConfigureBuilding,
                CommitBlockers.Count: 0, ItemBudget.Count: 1, PlannedTerrainFoundation: { } plan }
            && plan.SessionId == sessionId && plan.PlanetId == request.PlanetId
            && !string.IsNullOrWhiteSpace(prepared.PlanToken)
            && plan.FoundationItemId == FoundationItemId && plan.FoundationCount == 1 && plan.TileIndex >= 0
            && plan.SoilPileBefore >= 0 && plan.SoilPileBefore - plan.SoilPileCost >= 0
            && plan.AffectedRadiusMetres > 0f && plan.AffectedRadiusMetres <= 13f
            && !string.IsNullOrEmpty(plan.BindingHash) && plan.BindingHash == prepared.ExpectedStateHash
            && IsFinitePosition(plan.SnappedPosition) && SamePosition(plan.RequestedPosition, request.TerrainFoundationPosition!)
            && prepared.ItemBudget[0].ItemId == FoundationItemId
            && prepared.ItemBudget[0].Count == 1 && prepared.ItemBudget[0].Direction == "construction-consumption";
    }

    public static bool SamePosition(Vector3Snapshot left, Vector3Snapshot right) =>
        left.X == right.X && left.Y == right.Y && left.Z == right.Z;

    public static bool IsFinitePosition(Vector3Snapshot? position) => position is not null
        && Coordinate(position.X) && Coordinate(position.Y) && Coordinate(position.Z)
        && (position.X != 0f || position.Y != 0f || position.Z != 0f);

    private static bool Coordinate(float value) =>
        !float.IsNaN(value) && !float.IsInfinity(value) && Math.Abs(value) <= 10000f;
}
