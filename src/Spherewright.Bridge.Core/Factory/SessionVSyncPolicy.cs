using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Sessions;

namespace Spherewright.Bridge.Core.Factory;

/// <summary>A reversible render setting; it grants no simulation-time or gameplay change.</summary>
public static class SessionVSyncPolicy
{
    public static bool? Target(string mode) => mode switch
    {
        BuildingConfigurationModes.EnableSessionVSync => true,
        BuildingConfigurationModes.DisableSessionVSync => false,
        _ => null,
    };

    public static string Fingerprint(string nativeVersion, string sessionId, int planetId,
        bool activeVSync, bool savedPreference, float targetFramesPerSecond) =>
        CanonicalStateHash.Combine("session-vsync-v1", nativeVersion, sessionId, planetId,
            activeVSync, savedPreference, targetFramesPerSecond);

    public static string? ValidateParameters(PrepareConfigureBuildingRequest request)
    {
        if (!Target(request.Mode).HasValue || request.EntityId != 0 || request.RecipeId != 0 || request.TechId != 0
            || request.FilterItemId != 0 || request.EjectorOrbitId != -1
            || request.TerrainFoundationPosition is not null || request.DysonStructure is not null
            || request.DysonSwarmOrbit is not null || !string.IsNullOrEmpty(request.StorageOperation)
            || request.StorageBannedGridCount != -1 || request.StationStorageIndex != -1
            || request.StationBeltSlotIndex != -1 || request.StationBeltStorageIndex != -1
            || request.StationItemId != 0 || request.StationMaximumCount != 0
            || request.StationMaximumChargePowerWatts != 0 || request.StationLocalLogic != "none"
            || request.StationRemoteLogic != "none" || request.StationVesselDeliveryMinimumPercent != -1
            || request.StationDroneDeliveryMinimumPercent != -1
            || !string.IsNullOrEmpty(request.ExpectedStationConfigurationStateHash))
            return "session_vsync_requires_exclusive_parameters";
        return null;
    }

    public static string? Validate(PrepareConfigureBuildingRequest request, SessionState session)
    {
        if (ValidateParameters(request) is { } reason) return reason;
        var target = Target(request.Mode)!.Value;
        var performance = session.Performance;
        if (!session.GameLoaded || !session.OwnedBySpherewright || !session.WritesAllowed
            || string.IsNullOrWhiteSpace(session.SessionId) || session.LocalPlanetId != request.PlanetId
            || request.StateHashVersion != CanonicalStateHash.Version
            || performance?.ConfigurationStateHashVersion != CanonicalStateHash.Version
            || string.IsNullOrWhiteSpace(performance.ConfigurationStateHash)
            || request.ExpectedFactoryStateHash != performance.ConfigurationStateHash)
            return "session_vsync_configuration_changed_or_unavailable";
        return performance.VerticalSynchronizationEnabled == target
            ? "session_vsync_requires_actual_setting_change" : null;
    }

    public static bool ConfirmsEcho(PrepareConfigureBuildingRequest request, PreparedNormalAction? result) =>
        ValidateParameters(request) is null && request.StateHashVersion == CanonicalStateHash.Version
        && !string.IsNullOrWhiteSpace(request.ExpectedFactoryStateHash)
        && result is { Prepared: true, CommitAllowedNow: true, ActionKind: NormalActionKinds.ConfigureBuilding }
        && result.StateHashVersion == CanonicalStateHash.Version
        && result.ExpectedStateHash == request.ExpectedFactoryStateHash
        && result.PlannedSessionVSyncEnabled == Target(request.Mode)
        && !string.IsNullOrWhiteSpace(result.PlanToken);
}
