namespace Spherewright.Contracts.Sessions;

public sealed class BridgeStatus
{
    public bool BridgeConnected { get; set; }

    public string BridgeInstanceId { get; set; } = string.Empty;

    public string PluginVersion { get; set; } = string.Empty;

    public int ProtocolVersion { get; set; }

    public string GameVersion { get; set; } = string.Empty;

    // Absent on older plugins. A trial never declares the game build supported.
    public string? GameVersionStatus { get; set; }

    public string? CompatibilityNotice { get; set; }

    public string? TrialPrompt { get; set; }

    public string? TrialDecisionToken { get; set; }

    public DateTimeOffset? TrialDecisionExpiresAtUtc { get; set; }

    public bool GameLoaded { get; set; }

    public bool WritesConfigured { get; set; }

    public string WriteHealth { get; set; } = WriteHealthStates.Healthy;
}

