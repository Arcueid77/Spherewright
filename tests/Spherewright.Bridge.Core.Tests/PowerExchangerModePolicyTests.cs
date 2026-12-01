using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class PowerExchangerModePolicyTests
{
    [Theory]
    [InlineData(BuildingConfigurationModes.PowerExchangerCharge, 0, 1)]
    [InlineData(BuildingConfigurationModes.PowerExchangerIdle, 1, 0)]
    [InlineData(BuildingConfigurationModes.PowerExchangerDischarge, 0, -1)]
    public void ModePlanBindsExactNativeTarget(string mode, int before, int target)
    {
        var (request, entity) = Ready(mode, before);
        Assert.Null(PowerExchangerModePolicy.Validate(request, entity, out var plan));
        Assert.Equal(target, plan!.TargetState);
        var result = new PreparedNormalAction { Prepared = true, CommitAllowedNow = true, PlanToken = "fixture",
            ActionKind = NormalActionKinds.ConfigureBuilding, PlannedPowerExchangerMode = plan };
        Assert.True(PowerExchangerModePolicy.ConfirmsPreparedEcho(request, result));
        plan.TargetState = before;
        Assert.False(PowerExchangerModePolicy.ConfirmsPreparedEcho(request, result));
    }

    [Fact]
    public void AChangedComponentOrMixedConfigurationRefusesTheOriginalPlan()
    {
        var (request, entity) = Ready(BuildingConfigurationModes.PowerExchangerCharge, 0);
        request.FilterItemId = 2206;
        Assert.Equal("power_exchanger_mode_requires_exclusive_configuration_parameters",
            PowerExchangerModePolicy.Validate(request, entity, out _));
        request.FilterItemId = 0;
        entity.PowerExchanger!.ComponentId++;
        Assert.Equal("power_exchanger_identity_or_mode_changed", PowerExchangerModePolicy.Validate(request, entity, out _));
    }

    private static (PrepareConfigureBuildingRequest, FactoryEntitySnapshot) Ready(string mode, int before)
    {
        var state = new PowerExchangerStateSnapshot { EntityId = 4, PlanetId = 104, ComponentId = 2,
            NetworkId = 3, TargetState = before, EmptyAccumulatorCount = 2, FullAccumulatorCount = 1,
            StoredEnergyJoules = 3000 };
        state.ModeStateHash = PowerExchangerModePolicy.ModeHash(state);
        var request = new PrepareConfigureBuildingRequest { EntityId = 4, PlanetId = 104, Mode = mode,
            ExpectedFactoryStateHash = state.ModeStateHash };
        var entity = new FactoryEntitySnapshot { ObjectId = 4, PlanetId = 104, ItemId = 2209,
            ObjectKind = FactoryObjectKinds.Entity, PowerExchanger = state };
        return (request, entity);
    }
}
