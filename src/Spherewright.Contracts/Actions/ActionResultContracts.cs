namespace Spherewright.Contracts.Actions;

public static class NormalActionFailureKinds
{
    // The original owned mining order stopped after the native energy grace
    // period; any partial inventory delta remains part of the failed result.
    public const string MechaPowerStarved = "mecha_power_starved";
}

public static class MovementFailureKinds
{
    public const string PositionStalled = "position_stalled";

    public const string RouteStalled = "route_stalled";

    public const string BoundedTimeout = "bounded_timeout";
}

public sealed class GetActionResultRequest
{
    public string ActionId { get; set; } = string.Empty;
}

public sealed class NavigationCancellationReadback
{
    public int TargetAstroId { get; set; }
    public Spherewright.Contracts.Factory.Vector3Snapshot Target { get; set; } = new();
    public bool WasNavigating { get; set; }
    public bool UsedFlight { get; set; }
    public string PreviousStage { get; set; } = string.Empty;
    public bool NativeTaskCleared { get; set; }
    public long CapturedAtGameTick { get; set; }
}

public sealed class ActionResultSnapshot
{
    public NativeSurfaceNavigationReadback? NativeSurfaceNavigationReadback { get; set; }
    public NavigationCancellationReadback? NavigationCancellationReadback { get; set; }
    public Spherewright.Contracts.Celestial.DysonStructureReadback? DysonStructureReadback { get; set; }
    public SplitterPriorityReadback? SplitterPriorityReadback { get; set; }
    public TerrainFoundationReadback? TerrainFoundationReadback { get; set; }
    public Spherewright.Contracts.Celestial.DysonSwarmOrbitReadback? DysonSwarmOrbitReadback { get; set; }
    public Spherewright.Contracts.Celestial.RayReceiverModeReadback? RayReceiverModeReadback { get; set; }
    public Spherewright.Contracts.Factory.PowerExchangerModeReadback? PowerExchangerModeReadback { get; set; }
    public WindTurbineDismantleReadback? WindTurbineDismantleReadback { get; set; }
    public MovementDiagnosticsSnapshot? MovementDiagnostics { get; set; }
    public Spherewright.Contracts.Factory.NativeStackSnapshot? StackConstructionReadback { get; set; }
    public StationCargoWithdrawalReadback? StationCargoWithdrawalReadback { get; set; }
    public AssemblerInputReadback? AssemblerInputReadback { get; set; }
    public HandTransferReadback? HandTransferReadback { get; set; }
    public ProductionSlotReadback? ProductionSlotReadback { get; set; }
    public Spherewright.Contracts.Players.NativeResumeFailureSnapshot? NativeFirstFailure { get; set; }

    public string ActionId { get; set; } = string.Empty;

    public string ActionKind { get; set; } = string.Empty;

    public string State { get; set; } = string.Empty;

    public bool Terminal { get; set; }

    public bool Succeeded { get; set; }

    public string? SessionId { get; set; }

    public int? PlanetId { get; set; }

    public string? Message { get; set; }

    public string? IdempotencyKey { get; set; }

    public long? StartedAtGameTick { get; set; }

    public long? CompletedAtGameTick { get; set; }

    public string? BeforeStateHash { get; set; }

    public string? AfterStateHash { get; set; }

    public int? TargetObjectId { get; set; }

    public List<int> TargetObjectIds { get; set; } = new List<int>();

    public List<BuildCompletionObservation>? BuiltEntities { get; set; }

    // Current owned player at observation time, not an action debit.
    public double? ObservedCoreEnergy { get; set; }
    public double? ObservedCoreEnergyCapacity { get; set; }
    public long? EnergyObservedAtGameTick { get; set; }

    public int? TargetItemId { get; set; }

    public int? RequestedCount { get; set; }

    public int? BeforeTargetAmount { get; set; }

    public int? AfterTargetAmount { get; set; }

    public List<ActionItemDelta> ItemDeltas { get; set; } = new List<ActionItemDelta>();

    public UpgradeReadback? UpgradeReadback { get; set; }
    public UpgradeFailureReadback? UpgradeFailure { get; set; }
    public MainMenuReturnReadback? MainMenuReturnReadback { get; set; }
    public ResearchQueueReadback? ResearchQueueReadback { get; set; }
    public HandcraftCompletionReadback? HandcraftReadback { get; set; }
    public StorageConfigurationReadback? StorageConfigurationReadback { get; set; }

    public TankValveReadback? TankValveReadback { get; set; }
    public BeltPathReversalReadback? BeltPathReversalReadback { get; set; }
    public MechaWarperSupplyReadback? MechaWarperSupplyReadback { get; set; }
    public NativeHomeReturnEffectSnapshot? NativeHomeReturnFirstEffect {get;set;}
    public MechaWarperAutoSupplyReadback? MechaWarperAutoSupplyReadback { get; set; }
    public VoyagerFlightReadback? VoyagerFlightReadback { get; set; }
    public string? BlueprintBuildId { get; set; }
    public string? BlueprintBuildPhase { get; set; }
    public List<Spherewright.Contracts.Factory.BlueprintObjectProgress>? BlueprintObjects { get; set; }
    public Spherewright.Contracts.Factory.ConstructionControlReadback? ConstructionControl { get; set; }

    public bool ReconciledFromOutcomeUnknown { get; set; }

    public long? ReconciledAtGameTick { get; set; }

    public string? FlightCheckpointId { get; set; }

    public string? FlightCheckpointReloadToken { get; set; }

    public long? FlightCheckpointGameTick { get; set; }

    public bool Stalled { get; set; }

    public bool RecoveryRequired { get; set; }

    public string? FailureKind { get; set; }

    public long? StalledGameTicks { get; set; }

    public double? RemainingDistance { get; set; }

    public bool DoNotRetrySameTarget { get; set; }

    public string? RecommendedRecovery { get; set; }

    public double? RecommendedShortMoveDistanceMeters { get; set; }

    public double? OrthogonalProbeDistanceMeters { get; set; }

    public int? MaximumOrthogonalProbeAttempts { get; set; }
}

public sealed class MainMenuReturnReadback
{
    public bool NormalSaveConfirmed { get; set; }
    public long? SavedGameTick { get; set; }
    public bool CompleteSaveVerified { get; set; }
    public bool NativeEndRequested { get; set; }
    public bool MainMenuVerified { get; set; }
    public string? FailedPredicate { get; set; }
}

public sealed class TankValveReadback
{
    public long CapturedAtGameTick { get; set; }
    public int EntityId { get; set; }
    public string Mode { get; set; } = string.Empty;
    public bool InputEnabled { get; set; }
    public bool OutputEnabled { get; set; }
    public int FluidId { get; set; }
    public int FluidCount { get; set; }
    public int FluidInc { get; set; }
    public int VerifiedLayers { get; set; }
}

public sealed class BuildCompletionObservation
{
    public int EntityId { get; set; }
    public int ItemId { get; set; }
    public int? PowerNetworkId { get; set; }
    public double? PowerServeRatio { get; set; }
    public bool? BothEndsConnected { get; set; }
    public int? SourceObjectId { get; set; }
    public int? DestinationObjectId { get; set; }
}
