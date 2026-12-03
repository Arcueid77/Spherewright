using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Transport;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class SessionVSyncPolicyTests
{
    private static (PrepareConfigureBuildingRequest Request, SessionState Session) Fixture(bool enabled = true)
    {
        var hash = SessionVSyncPolicy.Fingerprint("0.10.35.29151", "owned", 104, enabled, true, 60);
        return (new PrepareConfigureBuildingRequest
        {
            PlanetId = 104,
            Mode = enabled ? BuildingConfigurationModes.DisableSessionVSync : BuildingConfigurationModes.EnableSessionVSync,
            ExpectedFactoryStateHash = hash,
        }, new SessionState
        {
            GameLoaded = true, OwnedBySpherewright = true, WritesAllowed = true,
            SessionId = "owned", LocalPlanetId = 104,
            Performance = new SessionPerformanceSnapshot
            {
                VerticalSynchronizationEnabled = enabled, SavedVerticalSynchronizationPreference = true,
                ConfigurationStateHash = hash, ConfigurationStateHashVersion = CanonicalStateHash.Version,
            },
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAnExactChangedSessionSettingCanBePreparedAndEchoed(bool enabled)
    {
        var (r, s) = Fixture(enabled);
        Assert.Null(SessionVSyncPolicy.Validate(r, s));
        var result = new PreparedNormalAction
        {
            Prepared = true, CommitAllowedNow = true, ActionKind = NormalActionKinds.ConfigureBuilding,
            PlanToken = "one-time-token", ExpectedStateHash = r.ExpectedFactoryStateHash,
            StateHashVersion = CanonicalStateHash.Version, PlannedSessionVSyncEnabled = !enabled,
        };
        Assert.True(SessionVSyncPolicy.ConfirmsEcho(r, result));
        result.PlannedSessionVSyncEnabled = enabled;
        Assert.False(SessionVSyncPolicy.ConfirmsEcho(r, result));
        result.PlannedSessionVSyncEnabled = !enabled; result.ExpectedStateHash = "stale";
        Assert.False(SessionVSyncPolicy.ConfirmsEcho(r, result));
        result.ExpectedStateHash = r.ExpectedFactoryStateHash; result.PlanToken = "";
        Assert.False(SessionVSyncPolicy.ConfirmsEcho(r, result));
        s.Performance!.VerticalSynchronizationEnabled = !enabled;
        Assert.Equal("session_vsync_requires_actual_setting_change", SessionVSyncPolicy.Validate(r, s));
    }

    [Theory]
    [InlineData("entity")][InlineData("recipe")][InlineData("station")][InlineData("filter")]
    [InlineData("foundation")][InlineData("mode")][InlineData("drone")][InlineData("storage")]
    public void UnrelatedActionsCannotBeCombinedWithTheRenderSetting(string fault)
    {
        var (r, s) = Fixture();
        switch (fault)
        {
            case "entity": r.EntityId = 5; break;
            case "recipe": r.RecipeId = 1; break;
            case "station": r.StationItemId = 1; break;
            case "filter": r.FilterItemId = 1; break;
            case "foundation": r.TerrainFoundationPosition = new(); break;
            case "mode": r.Mode = BuildingConfigurationModes.Production; break;
            case "drone": r.StationDroneDeliveryMinimumPercent = 1; break;
            case "storage": r.StorageOperation = "set-bans"; break;
        }
        Assert.Equal("session_vsync_requires_exclusive_parameters", SessionVSyncPolicy.Validate(r, s));
    }

    [Theory]
    [InlineData("ownership")][InlineData("loaded")][InlineData("write")][InlineData("session")]
    [InlineData("planet")][InlineData("hash")][InlineData("version")][InlineData("unavailable")]
    public void StaleOrUnownedSessionCannotApplyAnOverride(string fault)
    {
        var (r, s) = Fixture();
        switch (fault)
        {
            case "ownership": s.OwnedBySpherewright = false; break;
            case "loaded": s.GameLoaded = false; break;
            case "write": s.WritesAllowed = false; break;
            case "session": s.SessionId = ""; break;
            case "planet": s.LocalPlanetId = 105; break;
            case "hash": r.ExpectedFactoryStateHash = "stale"; break;
            case "version": r.StateHashVersion = 2; break;
            case "unavailable": s.Performance = null; break;
        }
        Assert.Equal("session_vsync_configuration_changed_or_unavailable", SessionVSyncPolicy.Validate(r, s));
    }

    [Fact]
    public void FingerprintBindsTheSessionAndPersistedPreferenceButNotRateSamples()
    {
        var h = SessionVSyncPolicy.Fingerprint("0.10.35.29151", "owned", 104, true, true, 60);
        Assert.NotEqual(h, SessionVSyncPolicy.Fingerprint("0.10.35.29151", "owned", 104, false, true, 60));
        Assert.NotEqual(h, SessionVSyncPolicy.Fingerprint("0.10.35.29151", "owned", 104, true, false, 60));
        Assert.NotEqual(h, SessionVSyncPolicy.Fingerprint("0.10.35.29151", "other", 104, true, true, 60));
        Assert.NotEqual(h, SessionVSyncPolicy.Fingerprint("0.10.35.29151", "owned", 104, true, true, 30));
    }

    [Fact]
    public void UnrelatedPlansOmitTheOptionalTargetAndAnExplicitFalseSurvivesWireRoundTrip()
    {
        Assert.DoesNotContain("plannedSessionVSyncEnabled", PluginJson.Serialize(new PreparedNormalAction()));
        var result = new PreparedNormalAction { PlannedSessionVSyncEnabled = false };
        Assert.False(PluginJson.Deserialize<PreparedNormalAction>(PluginJson.Serialize(result))!.PlannedSessionVSyncEnabled);
    }
}
