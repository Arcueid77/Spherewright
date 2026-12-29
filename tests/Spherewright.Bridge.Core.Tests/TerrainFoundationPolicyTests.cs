using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class TerrainFoundationPolicyTests
{
    [Fact]
    public void AcceptsExactlyOneOrdinaryTileRequest()
    {
        var request = Request();
        Assert.Null(TerrainFoundationPolicy.ValidateRequest(request));

        request.StationDroneDeliveryMinimumPercent = 1;
        Assert.NotNull(TerrainFoundationPolicy.ValidateRequest(request));
        request.StationDroneDeliveryMinimumPercent = -1;

        request.StationVesselDeliveryMinimumPercent = 1;
        Assert.NotNull(TerrainFoundationPolicy.ValidateRequest(request));
        request.StationVesselDeliveryMinimumPercent = -1;
        request.EntityId = 81;
        Assert.NotNull(TerrainFoundationPolicy.ValidateRequest(request));
        request.EntityId = 0;
        request.Mode = BuildingConfigurationModes.Production;
        Assert.NotNull(TerrainFoundationPolicy.ValidateRequest(request));
    }

    [Fact]
    public void RejectsMissingAndNonfinitePositionsOrMissingPlayerHash()
    {
        var request = Request();
        request.TerrainFoundationPosition = new Vector3Snapshot();
        Assert.NotNull(TerrainFoundationPolicy.ValidateRequest(request));
        request.TerrainFoundationPosition.X = float.PositiveInfinity;
        Assert.NotNull(TerrainFoundationPolicy.ValidateRequest(request));
        request.TerrainFoundationPosition.X = 190f;
        request.ExpectedFactoryStateHash = string.Empty;
        Assert.NotNull(TerrainFoundationPolicy.ValidateRequest(request));
    }

    [Fact]
    public void WithholdsTokenWithoutTheExactTileCostAndCohortBinding()
    {
        var request = Request();
        var plan = new TerrainFoundationPlan
        {
            SessionId = "owned", PlanetId = 104, RequestedPosition = new Vector3Snapshot { X = 200f },
            SnappedPosition = new Vector3Snapshot { X = 200.2f }, TileIndex = 443,
            FoundationItemId = 1131, FoundationCount = 1, SoilPileBefore = 500, SoilPileCost = 20,
            AffectedRadiusMetres = 4.5f, BindingHash = "bound",
        };
        var prepared = new PreparedNormalAction
        {
            Prepared = true, CommitAllowedNow = true, ActionKind = NormalActionKinds.ConfigureBuilding,
            PlanToken = "single-use", ExpectedStateHash = "bound", PlannedTerrainFoundation = plan,
            ItemBudget = new() { new() { ItemId = 1131, Count = 1, Direction = "construction-consumption" } },
        };

        Assert.True(TerrainFoundationPolicy.ConfirmsPreparedEcho("owned", request, prepared));
        Assert.False(TerrainFoundationPolicy.ConfirmsPreparedEcho("another", request, prepared));
        plan.SoilPileCost = 501;
        Assert.False(TerrainFoundationPolicy.ConfirmsPreparedEcho("owned", request, prepared));
        plan.SoilPileCost = 20;
        plan.RequestedPosition.Y = 1f;
        Assert.False(TerrainFoundationPolicy.ConfirmsPreparedEcho("owned", request, prepared));
        plan.RequestedPosition.Y = 0f;
        prepared.ItemBudget[0].Count = 2;
        Assert.False(TerrainFoundationPolicy.ConfirmsPreparedEcho("owned", request, prepared));
        prepared.ItemBudget[0].Count = 1;
        prepared.PlannedTerrainFoundation = null;
        Assert.False(TerrainFoundationPolicy.ConfirmsPreparedEcho("owned", request, prepared));
    }

    private static PrepareConfigureBuildingRequest Request() => new()
    {
        Mode = BuildingConfigurationModes.TerrainFoundation, PlanetId = 104,
        TerrainFoundationPosition = new Vector3Snapshot { X = 200f }, ExpectedFactoryStateHash = "player",
    };
}
