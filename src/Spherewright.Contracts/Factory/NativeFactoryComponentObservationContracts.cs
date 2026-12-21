namespace Spherewright.Contracts.Factory;

public static class NativeFactoryComponentObservationStates
{
    public const string Observed = "observed";
    public const string Unsupported = "unsupported";
    public const string Unavailable = "unavailable";
}

public static class NativeFlowMonitorConnectionStates
{
    public const string Connected = "connected";
    public const string Disconnected = "disconnected";
}

/// <summary>Reads bounded detail for one already-created entity in the current local factory.</summary>
public sealed class InspectFactoryComponentRequest
{
    public int PlanetId { get; set; }
    public int ObjectId { get; set; }
}

/// <summary>
/// Detail-only Native component observation. It is deliberately separate from
/// FactoryEntitySnapshot so the existing entity inspection wire shape stays stable.
/// Future component families can add a new nullable detail object here.
/// </summary>
public sealed class NativeFactoryComponentObservationSnapshot
{
    public string SessionId { get; set; } = string.Empty;
    public int PlanetId { get; set; }
    public int ObjectId { get; set; }
    public int ItemId { get; set; }
    public string ComponentKind { get; set; } = string.Empty;
    public long CapturedAtGameTick { get; set; }
    public string State { get; set; } = NativeFactoryComponentObservationStates.Unavailable;
    public string? ReasonCode { get; set; }
    public NativeFlowMonitorObservationSnapshot? FlowMonitor { get; set; }
}

/// <summary>
/// Same-tick raw Native fields for a verified traffic monitor and, when connected,
/// its exact belt component and factory entity. Cargo speed and flow remain Native
/// values; their physical unit is intentionally unspecified.
/// </summary>
public sealed class NativeFlowMonitorObservationSnapshot
{
    public int MonitorComponentId { get; set; }
    public string ConnectionState { get; set; } = NativeFlowMonitorConnectionStates.Disconnected;
    public int? TargetBeltComponentId { get; set; }
    public int? TargetBeltObjectId { get; set; }
    public int Offset { get; set; }
    public int PeriodTickCount { get; set; }
    public int CargoFilterItemId { get; set; }
    public int AlarmMode { get; set; }
    public int SystemWarningMode { get; set; }
    public int CargoFlowRaw { get; set; }
    public int CargoSpeedRaw { get; set; }
    public int TotalCargoBytesRaw { get; set; }
}
