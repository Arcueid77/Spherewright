using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class DistributorStorageModePolicyTests
{
    [Theory]
    [InlineData(2, 0, 0, true)]
    [InlineData(0, 1, 1303, true)]
    [InlineData(2, 0, 1210, false)]
    [InlineData(2, 1, 0, false)]
    [InlineData(4, 0, 0, false)]
    public void TheNativeDefaultCanSwitchToStorageWithoutChangingAnAssignedPlayerRoute(
        int playerMode, int storageMode, int filter, bool allowed)
        => Assert.Equal(allowed, DistributorStorageModePolicy.CanSetStorageOnly(playerMode, storageMode, filter));

    [Theory]
    [InlineData(BuildingConfigurationModes.DistributorStorageSupply, 1303, true)]
    [InlineData(BuildingConfigurationModes.DistributorStorageDemand, 1303, true)]
    [InlineData(BuildingConfigurationModes.DistributorStorageDemand, 1099, false)]
    [InlineData(BuildingConfigurationModes.DistributorStorageOff, 1303, false)]
    [InlineData(BuildingConfigurationModes.DistributorStorageOff, 0, true)]
    public void TheFilterAndArgumentsAreExclusiveToTheRequestedMode(string mode, int filter, bool allowed)
    {
        var request = new PrepareConfigureBuildingRequest { Mode = mode, FilterItemId = filter };
        Assert.Equal(allowed, DistributorStorageModePolicy.HasExclusiveParameters(request));
        request.StationBeltSlotIndex = 1;
        Assert.False(DistributorStorageModePolicy.HasExclusiveParameters(request));
    }

    [Fact]
    public void AnAcceptedPlanBindsOneStackRoleAndItem()
    {
        var request = new PrepareConfigureBuildingRequest
        {
            EntityId = 42, Mode = BuildingConfigurationModes.DistributorStorageDemand,
            FilterItemId = 1303, ExpectedFactoryStateHash = "stack-hash",
        };
        var result = new PreparedNormalAction
        {
            Prepared = true, CommitAllowedNow = true, ActionKind = NormalActionKinds.ConfigureBuilding, PlanToken = "token",
            PlannedDistributorStorageMode = new()
            {
                EvidenceVersion = 1, EntityId = 42, ComponentId = 7, StorageMode = 2,
                FilterItemId = 1303, StackStateHash = "stack-hash", PlayerModeBefore = 2, PlayerModeAfter = 0,
            },
        };
        Assert.True(DistributorStorageModePolicy.ConfirmsPreparedEcho(request, result));
        result.PlannedDistributorStorageMode.StorageMode = 1;
        Assert.False(DistributorStorageModePolicy.ConfirmsPreparedEcho(request, result));
        result.PlannedDistributorStorageMode.StorageMode = 2;
        result.PlannedDistributorStorageMode.PlayerModeAfter = 2;
        Assert.False(DistributorStorageModePolicy.ConfirmsPreparedEcho(request, result));
        result.PlannedDistributorStorageMode.PlayerModeAfter = 0;
        result.PlannedDistributorStorageMode.StackStateHash = "other-stack";
        Assert.False(DistributorStorageModePolicy.ConfirmsPreparedEcho(request, result));
    }
}
