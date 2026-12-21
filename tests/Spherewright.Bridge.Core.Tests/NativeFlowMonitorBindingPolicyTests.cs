using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class NativeFlowMonitorBindingPolicyTests
{
    [Fact]
    public void ConnectedBindingKeepsBeltComponentAndPublicEntityIdsDistinct()
    {
        var result = NativeFlowMonitorBindingPolicy.Validate(
            selectedMonitorObjectId: 42,
            entityMonitorComponentId: 7,
            monitorPoolComponentId: 7,
            monitorEntityId: 42,
            rawTargetBeltComponentId: 11,
            connectedBeltComponentId: 11,
            beltPoolComponentId: 11,
            beltEntityId: 901,
            targetEntityObjectId: 901,
            targetEntityBeltComponentId: 11,
            targetEntityProtoId: 2001);

        Assert.True(result.Available);
        Assert.Equal(NativeFlowMonitorConnectionStates.Connected, result.ConnectionState);
        Assert.Null(result.ReasonCode);
    }

    [Fact]
    public void ExactZeroTargetAndZeroNativeReadbackMeansObservedDisconnected()
    {
        var result = NativeFlowMonitorBindingPolicy.Validate(
            selectedMonitorObjectId: 42,
            entityMonitorComponentId: 7,
            monitorPoolComponentId: 7,
            monitorEntityId: 42,
            rawTargetBeltComponentId: 0,
            connectedBeltComponentId: 0,
            beltPoolComponentId: 0,
            beltEntityId: 0,
            targetEntityObjectId: 0,
            targetEntityBeltComponentId: 0,
            targetEntityProtoId: 0);

        Assert.True(result.Available);
        Assert.Equal(NativeFlowMonitorConnectionStates.Disconnected, result.ConnectionState);
        Assert.Null(result.ReasonCode);
    }

    [Theory]
    [InlineData("monitor_pool", 42, 7, 8, 42, 11, 11, 11, 901, 901, 11, 2001, "monitor_pool_identity_mismatch")]
    [InlineData("monitor_entity", 42, 7, 7, 43, 11, 11, 11, 901, 901, 11, 2001, "monitor_entity_binding_mismatch")]
    [InlineData("positive_target_no_readback", 42, 7, 7, 42, 11, 0, 11, 901, 901, 11, 2001, "monitor_connection_readback_mismatch")]
    [InlineData("target_pool", 42, 7, 7, 42, 11, 11, 12, 901, 901, 11, 2001, "belt_pool_identity_mismatch")]
    [InlineData("target_entity", 42, 7, 7, 42, 11, 11, 11, 901, 902, 11, 2001, "belt_entity_binding_mismatch")]
    [InlineData("entity_component", 42, 7, 7, 42, 11, 11, 11, 901, 901, 12, 2001, "belt_entity_binding_mismatch")]
    [InlineData("negative_target", 42, 7, 7, 42, -1, 0, 0, 0, 0, 0, 0, "target_belt_component_id_invalid")]
    [InlineData("no_target_prototype", 42, 7, 7, 42, 11, 11, 11, 901, 901, 11, 0, "belt_entity_binding_mismatch")]
    [InlineData("self_target", 42, 7, 7, 42, 11, 11, 11, 42, 42, 11, 2001, "belt_entity_binding_mismatch")]
    public void InconsistentOrUnreadablePositiveTargetIsUnavailableNotDisconnected(
        string _, int selectedObjectId, int entityMonitorId, int monitorPoolId, int monitorEntityId,
        int targetBeltId, int connectedBeltId, int beltPoolId, int beltEntityId,
        int targetEntityObjectId, int targetEntityBeltId, int targetEntityProtoId, string reasonCode)
    {
        var result = NativeFlowMonitorBindingPolicy.Validate(
            selectedObjectId, entityMonitorId, monitorPoolId, monitorEntityId,
            targetBeltId, connectedBeltId, beltPoolId, beltEntityId,
            targetEntityObjectId, targetEntityBeltId, targetEntityProtoId);

        Assert.False(result.Available);
        Assert.Equal(reasonCode, result.ReasonCode);
    }

    [Fact]
    public void ZeroTargetWithUnexpectedNativeConnectionReadbackIsUnavailable()
    {
        var result = NativeFlowMonitorBindingPolicy.Validate(42, 7, 7, 42, 0, 11, 0, 0, 0, 0, 0);

        Assert.False(result.Available);
        Assert.Equal("monitor_connection_readback_mismatch", result.ReasonCode);
    }
}
