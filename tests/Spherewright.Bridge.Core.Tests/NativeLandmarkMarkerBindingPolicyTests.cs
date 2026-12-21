using Spherewright.Bridge.Core.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class NativeLandmarkMarkerBindingPolicyTests
{
    [Fact]
    public void ValidatesSeparateLocalMarkerIdAndGlobalMarkerGid()
    {
        var result = NativeLandmarkMarkerBindingPolicy.Validate(
            selectedEntityObjectId: 42,
            entityMarkerComponentId: 7,
            localMarkerComponentId: 7,
            localMarkerEntityObjectId: 42,
            expectedAstroId: 1001,
            localMarkerAstroId: 1001,
            localMarkerGlobalId: 19,
            globalMarkerPoolIndex: 19,
            globalMarkerGlobalId: 19,
            globalMarkerComponentId: 7,
            globalMarkerEntityObjectId: 42,
            globalMarkerAstroId: 1001,
            isSameNativeMarkerInstance: true);

        Assert.True(result.Available);
        Assert.Null(result.ReasonCode);
    }

    [Theory]
    [InlineData("missing_component", 0, 0, 42, 1001, 1001, 19, 19, 19, 0, 42, 1001, true, "marker_component_id_missing")]
    [InlineData("local_id", 7, 8, 42, 1001, 1001, 19, 19, 19, 8, 42, 1001, true, "marker_local_pool_identity_mismatch")]
    [InlineData("local_entity", 7, 7, 43, 1001, 1001, 19, 19, 19, 7, 43, 1001, true, "marker_local_entity_binding_mismatch")]
    [InlineData("local_astro", 7, 7, 42, 1001, 1002, 19, 19, 19, 7, 42, 1001, true, "marker_local_astro_binding_mismatch")]
    [InlineData("global_id", 7, 7, 42, 1001, 1001, 19, 20, 19, 7, 42, 1001, true, "marker_global_id_mismatch")]
    [InlineData("global_pool", 7, 7, 42, 1001, 1001, 19, 19, 20, 7, 42, 1001, true, "marker_global_pool_identity_mismatch")]
    [InlineData("global_component", 7, 7, 42, 1001, 1001, 19, 19, 19, 8, 42, 1001, true, "marker_global_component_identity_mismatch")]
    [InlineData("global_entity", 7, 7, 42, 1001, 1001, 19, 19, 19, 7, 43, 1001, true, "marker_global_entity_binding_mismatch")]
    [InlineData("global_astro", 7, 7, 42, 1001, 1001, 19, 19, 19, 7, 42, 1002, true, "marker_global_astro_binding_mismatch")]
    [InlineData("different_record", 7, 7, 42, 1001, 1001, 19, 19, 19, 7, 42, 1001, false, "marker_global_record_mismatch")]
    public void BrokenOrAmbiguousNativeBindingIsUnavailable(
        string _, int entityMarkerId, int localMarkerId, int localEntityId,
        int expectedAstroId, int localAstroId, int localGlobalId,
        int globalPoolIndex, int globalGid, int globalComponentId,
        int globalEntityId, int globalAstroId, bool sameInstance, string expectedReason)
    {
        var result = NativeLandmarkMarkerBindingPolicy.Validate(
            42, entityMarkerId, localMarkerId, localEntityId,
            expectedAstroId, localAstroId, localGlobalId,
            globalPoolIndex, globalGid, globalComponentId,
            globalEntityId, globalAstroId, sameInstance);

        Assert.False(result.Available);
        Assert.Equal(expectedReason, result.ReasonCode);
    }
}
