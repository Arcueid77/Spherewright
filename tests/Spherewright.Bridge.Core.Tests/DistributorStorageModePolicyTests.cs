using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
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

    [Fact]
    public void AStockedNativeDefaultCanSupplyTheSameItemWhileItsFleetIsEmpty()
    {
        var state = new NativeDispenserSnapshot { PlayerMode = 2, FilterItemId = 1303 };
        var host = new NativeStackLayerSnapshot
        {
            ObjectId = 8266, ItemId = 2101, Buffers = { new() { ItemId = 1303, Count = 13 } },
        };
        var stack = new NativeStackSnapshot { Complete = true, State = "observed", TopObjectId = 8266, Layers = { host } };

        Assert.True(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 1, 1303));
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 1, 1210));
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 2, 1303));
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 0, 0));

        state.IdleCouriers = 1;
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 1, 1303));
        state.IdleCouriers = 0;
        state.WorkingCouriers = 1;
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 1, 1303));
        state.WorkingCouriers = 0;
        state.AutoReplenishCouriers = true;
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 1, 1303));
        state.AutoReplenishCouriers = false;
        state.PlayerMode = 1;
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 1, 1303));
        state.PlayerMode = 2;
        state.StorageMode = 2;
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 1, 1303));
        state.StorageMode = 0;

        host.Buffers.Add(new() { ItemId = 1210, Count = 1 });
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 1, 1303));
        host.Buffers.Clear();
        host.Buffers.Add(new() { ItemId = 1303, Count = 13 });
        stack.Complete = false;
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 1, 1303));
    }

    [Fact]
    public void AnEmptyUnstaffedNativeDefaultCanReplaceItsPreselectedFilter()
    {
        var state = new NativeDispenserSnapshot { PlayerMode = 2, FilterItemId = 1305 };
        var host = new NativeStackLayerSnapshot { ObjectId = 7019, ItemId = 2101 };
        var stack = new NativeStackSnapshot { Complete = true, State = "observed", TopObjectId = 7019, Layers = { host } };

        Assert.True(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 2, 1209));
        Assert.True(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 1, 1209));
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 0, 0));

        state.IdleCouriers = 1;
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 2, 1209));
        state.IdleCouriers = 0;
        host.Buffers.Add(new() { ItemId = 1305, Count = 1 });
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 2, 1209));
        host.Buffers.Clear();
        stack.Complete = false;
        Assert.False(DistributorStorageModePolicy.CanSetStorageOnly(state, stack, 2, 1209));
    }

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
