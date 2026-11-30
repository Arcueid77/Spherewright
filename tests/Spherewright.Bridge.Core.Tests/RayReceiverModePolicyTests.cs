using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Celestial;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class RayReceiverModePolicyTests
{
    private static (PrepareConfigureBuildingRequest Request, FactoryEntitySnapshot Entity) Ready()
    {
        var state = new RayReceiverStateSnapshot { NativeBindingVerified = true, PlanetId = 402, StarId = 4,
            EntityId = 17, ItemId = 2208, GeneratorComponentId = 6, NetworkId = 1,
            PhotonProductItemId = 1209, PhotonProductUnlocked = true, ProductHeat = 100 };
        state.ModeStateHash = RayReceiverModePolicy.ModeHash(state);
        var entity = new FactoryEntitySnapshot { PlanetId = 402, ObjectId = 17, ItemId = 2208,
            ObjectKind = "entity", ComponentKind = "power-generator", RayReceiver = state };
        var request = new PrepareConfigureBuildingRequest { PlanetId = 402, EntityId = 17,
            Mode = BuildingConfigurationModes.RayReceiverPhoton, ExpectedFactoryStateHash = state.ModeStateHash };
        return (request, entity);
    }

    [Fact]
    public void PhotonSelectionRequiresBoundNativeUnlockAndPreservesTheEmptyOutput()
    {
        var (request, entity) = Ready();
        Assert.Null(RayReceiverModePolicy.Validate(request, entity, out var plan));
        Assert.Equal("photon", plan!.Mode);
        Assert.Equal(1209, plan.PhotonProductItemId);
        Assert.True(VoyagerFactoryConfigurationPolicy.IsImmediateMode(request.Mode));
        var state = entity.RayReceiver!;
        state.PhotonProductUnlocked = false; state.ModeStateHash = RayReceiverModePolicy.ModeHash(state);
        request.ExpectedFactoryStateHash = state.ModeStateHash;
        Assert.Equal("ray_receiver_photon_product_locked", RayReceiverModePolicy.Validate(request, entity, out _));
    }

    [Theory]
    [InlineData(0.001f)] [InlineData(1f)] [InlineData(19f)]
    public void SwitchingToElectricityNeverClearsFractionalOrWholePhotons(float count)
    {
        var (request, entity) = Ready(); var state = entity.RayReceiver!;
        state.ProductItemId = state.PhotonProductItemId; state.ProductCount = count;
        state.ModeStateHash = RayReceiverModePolicy.ModeHash(state);
        request.Mode = BuildingConfigurationModes.RayReceiverElectricity;
        request.ExpectedFactoryStateHash = state.ModeStateHash;
        Assert.Equal("ray_receiver_output_buffer_not_empty", RayReceiverModePolicy.Validate(request, entity, out _));
        state.ProductCount = 0;
        Assert.Null(RayReceiverModePolicy.Validate(request, entity, out var plan));
        Assert.Equal("electricity", plan!.Mode);
        Assert.True(VoyagerFactoryConfigurationPolicy.IsImmediateMode(request.Mode));
    }

    [Fact]
    public void WrongIdentityChangedModeOrMixedConfigurationFailsClosed()
    {
        var (request, entity) = Ready();
        request.EntityId = 18;
        Assert.NotNull(RayReceiverModePolicy.Validate(request, entity, out _));
        request.EntityId = 17; request.FilterItemId = 1001;
        Assert.Equal("ray_receiver_mode_requires_exclusive_configuration_parameters", RayReceiverModePolicy.Validate(request, entity, out _));
        request.FilterItemId = 0; entity.RayReceiver!.ProductItemId = 999;
        Assert.Equal("ray_receiver_identity_or_mode_changed", RayReceiverModePolicy.Validate(request, entity, out _));
    }

    [Fact]
    public void MixedCohortDoesNotExposeThePreparedTokenWithoutTheExactPluginEcho()
    {
        var (request, entity) = Ready();
        Assert.Null(RayReceiverModePolicy.Validate(request, entity, out var plan));
        var response = new PreparedNormalAction { Prepared = true, CommitAllowedNow = true,
            PlanToken = "token", ActionKind = NormalActionKinds.ConfigureBuilding };
        Assert.False(RayReceiverModePolicy.ConfirmsPreparedEcho(request, response));
        response.PlannedRayReceiverMode = plan;
        Assert.True(RayReceiverModePolicy.ConfirmsPreparedEcho(request, response));
        plan!.Mode = "electricity";
        Assert.False(RayReceiverModePolicy.ConfirmsPreparedEcho(request, response));
    }
}
