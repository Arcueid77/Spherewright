namespace Spherewright.Contracts.Sessions;

public sealed class SessionState
{
    public bool BridgeConnected { get; set; }

    public bool GameLoaded { get; set; }

    public bool OwnedBySpherewright { get; set; }

    public bool AccessRestricted { get; set; }

    public string GameVersion { get; set; } = string.Empty;

    public string? SessionId { get; set; }

    public string? SaveName { get; set; }

    public long? GameTick { get; set; }

    /// <summary>Native frame/update observations for a supported owned session; null when unavailable.</summary>
    public SessionPerformanceSnapshot? Performance { get; set; }

    public string? PerformanceWarning { get; set; }

    public long Revision { get; set; }

    public int? LocalPlanetId { get; set; }

    public string? LocalPlanetName { get; set; }

    public string PeacefulMode { get; set; } = PeacefulModeStates.Unknown;

    public string SandboxMode { get; set; } = SandboxModeStates.Unknown;

    public float? ResourceMultiplier { get; set; }

    public bool WritesAllowed { get; set; }

    public string WriteHealth { get; set; } = WriteHealthStates.Healthy;

    public string? WriteQuarantineActionId { get; set; }

    public List<WriteBlocker> WriteBlockers { get; set; } = new List<WriteBlocker>();

    public string OwnedSaveState { get; set; } = OwnedSaveStates.None;

    public string? OwnedSaveError { get; set; }

    public long? LastOwnedSaveGameTick { get; set; }

    public bool RestartResumeAvailable { get; set; }

    public string? RestartResumeToken { get; set; }

    public bool FlightCheckpointAvailable { get; set; }

    public string? FlightCheckpointId { get; set; }

    public string? FlightCheckpointReloadToken { get; set; }

    public int? FlightCheckpointOriginPlanetId { get; set; }

    public int? FlightCheckpointDestinationPlanetId { get; set; }

    public long? FlightCheckpointGameTick { get; set; }

    public bool CurrentSessionLoadedFromFlightCheckpoint { get; set; }

    public string? FlightCheckpointLoadSourceKind { get; set; }

    public long? FlightCheckpointLoadSourceGameTick { get; set; }

    public string? FlightCheckpointLoadSourceFileFingerprint { get; set; }

    public string? FlightCheckpointLoadSourceContentFingerprint { get; set; }

    public bool UserSaveImportConfigured { get; set; }

    public List<string> Capabilities { get; set; } = new List<string>();

    public VoyagerReturnOnlyTaskState? ReturnOnlyRecovery { get; set; }
}

public sealed class SessionPerformanceSnapshot
{
    public double? CurrentFramesPerSecond { get; set; }
    public double? AverageFramesPerSecond { get; set; }
    public double? CurrentUpdatesPerSecond { get; set; }
    public double? AverageUpdatesPerSecond { get; set; }
    public double? ConfiguredFramesPerSecond { get; set; }
    public bool VerticalSynchronizationEnabled { get; set; }
    public bool SavedVerticalSynchronizationPreference { get; set; }
    public string? ConfigurationStateHash { get; set; }
    public int? ConfigurationStateHashVersion { get; set; }
}

public sealed class VoyagerReturnOnlyTaskState
{
    public string TaskId { get; set; } = string.Empty;
    public bool ScopeActive { get; set; }
    public DateTimeOffset DeadlineUtc { get; set; }
    public long MaximumGameTicks { get; set; }
    public long? RemainingGameTicks { get; set; }
    public long OriginalSpentGameTicks { get; set; }
    public long OriginalMaximumGameTicks { get; set; }
    public DateTimeOffset OriginalDeadlineUtc { get; set; }
    public string PauseOutcome { get; set; } = "not_requested";
    public string NativeHandoffState { get; set; } = "not_observed";
    public Spherewright.Contracts.Players.NativeResumeFailureSnapshot? FirstFailure { get; set; }
}
