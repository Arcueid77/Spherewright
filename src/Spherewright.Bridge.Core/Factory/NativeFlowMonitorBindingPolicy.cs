using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public sealed class NativeFlowMonitorBindingResult
{
    public bool Available { get; set; }
    public string ConnectionState { get; set; } = NativeFlowMonitorConnectionStates.Disconnected;
    public string? ReasonCode { get; set; }
}

/// <summary>Validates Native pool IDs separately from public factory entity IDs.</summary>
public static class NativeFlowMonitorBindingPolicy
{
    public static NativeFlowMonitorBindingResult Validate(
        int selectedMonitorObjectId,
        int entityMonitorComponentId,
        int monitorPoolComponentId,
        int monitorEntityId,
        int rawTargetBeltComponentId,
        int connectedBeltComponentId,
        int beltPoolComponentId,
        int beltEntityId,
        int targetEntityObjectId,
        int targetEntityBeltComponentId,
        int targetEntityProtoId)
    {
        if (selectedMonitorObjectId <= 0 || entityMonitorComponentId <= 0)
            return Unavailable("monitor_component_id_missing");
        if (monitorPoolComponentId != entityMonitorComponentId)
            return Unavailable("monitor_pool_identity_mismatch");
        if (monitorEntityId != selectedMonitorObjectId)
            return Unavailable("monitor_entity_binding_mismatch");

        if (rawTargetBeltComponentId == 0)
            return connectedBeltComponentId == 0
                ? new NativeFlowMonitorBindingResult
                {
                    Available = true,
                    ConnectionState = NativeFlowMonitorConnectionStates.Disconnected,
                }
                : Unavailable("monitor_connection_readback_mismatch");

        if (rawTargetBeltComponentId < 0)
            return Unavailable("target_belt_component_id_invalid");
        if (connectedBeltComponentId != rawTargetBeltComponentId)
            return Unavailable("monitor_connection_readback_mismatch");
        if (beltPoolComponentId != rawTargetBeltComponentId)
            return Unavailable("belt_pool_identity_mismatch");
        if (beltEntityId <= 0 || beltEntityId == selectedMonitorObjectId
            || targetEntityObjectId != beltEntityId || targetEntityProtoId <= 0
            || targetEntityBeltComponentId != rawTargetBeltComponentId)
            return Unavailable("belt_entity_binding_mismatch");

        return new NativeFlowMonitorBindingResult
        {
            Available = true,
            ConnectionState = NativeFlowMonitorConnectionStates.Connected,
        };
    }

    private static NativeFlowMonitorBindingResult Unavailable(string reasonCode) => new()
    {
        Available = false,
        ConnectionState = NativeFlowMonitorConnectionStates.Disconnected,
        ReasonCode = reasonCode,
    };
}
