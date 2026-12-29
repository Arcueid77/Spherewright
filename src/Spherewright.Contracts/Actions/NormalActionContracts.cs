using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Celestial;
using Spherewright.Contracts.Sessions;

namespace Spherewright.Contracts.Actions;

public static class NormalActionKinds
{
    public const string Move = "move";
    public const string InterplanetaryFlight = "interplanetary-flight";
    public const string Harvest = "harvest";
    public const string Handcraft = "handcraft";
    public const string SelectResearch = "select-research";
    public const string Build = "build";
    public const string Dismantle = "dismantle";
    public const string Upgrade = "upgrade";
    public const string BlueprintBuild = "blueprint-build";
    public const string CancelBlueprintBuild = "cancel-blueprint-build";
    public const string Transfer = "transfer";
    public const string LogisticsStationFleetTransfer = "logistics-station-fleet-transfer";
    public const string ConfigureBuilding = "configure-building";
    public const string Refuel = "refuel";
    public const string SupplyMechaWarpers = "supply_mecha_warpers";
    public const string CancelVoyagerFlight = "cancel_voyager_flight";
    public const string Save = "save";
    public const string ReturnToMainMenu = "return-to-main-menu";

    public static bool IsSaveLifecycle(string actionKind) => actionKind == Save || actionKind == ReturnToMainMenu;
    public const string ReconcileQuarantine = "reconcile-quarantine";
    public const string UserSaveImport = "user-save-import";
}

public static class NormalBuildKinds
{
    public const string Core = "core";
    public const string Resource = "resource";
    public const string Belt = "belt";
    public const string Inserter = "inserter";
}

public static class TransferDirections
{
    public const string PlayerToGround = "player-to-ground";
    public const string GroundToPlayer = "ground-to-player";
    public const string TankToPlayer = "tank-to-player";
    public const string PlayerToTank = "player-to-tank";
    public const string PlayerToBeltCargo = "player-to-belt-cargo";
    public const string BeltCargoToPlayer = "belt-cargo-to-player";
    public const string StationStorageToPlayer = "station-storage-to-player";
    public const string ProductionResetToPlayer = "production-reset-to-player";
    public const string PlayerToGeneratorFuel = "player-to-generator-fuel";
    public const string PlayerToAssemblerInput = "player-to-assembler-input";
    public const string PlayerToDistributorCouriers = "player-to-distributor-couriers";
    public const string ProductToPlayer = "product-to-player";
    public const string PlayerToLabInput = "player-to-lab-input";
    public const string PlayerToStorage = "player-to-storage";
    public const string StorageToPlayer = "storage-to-player";
}

public static class LogisticsStationFleetTransferDirections
{
    public const string PlayerToStation = "player-to-station";
    public const string StationToPlayer = "station-to-player";
}

public static class LogisticsFleetItemIds
{
    public const int Drone = 5001;
    public const int Vessel = 5002;
    public const int Warper = 1210;
}

public static class BuildingConfigurationModes
{
    public const string ReverseBeltPath = "reverse-belt-path";
    public const string DistributorStorageSupply = "logistics-distributor-storage-supply";
    public const string DistributorStorageDemand = "logistics-distributor-storage-demand";
    public const string DistributorStorageOff = "logistics-distributor-storage-off";
    public const string Production = "production";
    public const string Research = "research";
    public const string SorterFilter = "sorter-filter";
    public const string StorageCapacity = "storage-capacity";
    public const string OpenTankInput = "open-tank-input";
    public const string CloseTankInput = "close-tank-input";
    public const string OpenTankOutput = "open-tank-output";
    public const string CloseTankOutput = "close-tank-output";
    public const string LogisticsStationStorage = "logistics-station-storage";
    public const string LogisticsStationBelt = "logistics-station-belt";
    public const string LogisticsStationCharge = "logistics-station-charge";
    public const string LogisticsStationDelivery = "logistics-station-delivery";
    public const string EjectorOrbit = "ejector-orbit";
    public const string RayReceiverPhoton = "ray-receiver-photon";
    public const string RayReceiverElectricity = "ray-receiver-electricity";
    public const string PowerExchangerCharge = "power-exchanger-charge";
    public const string PowerExchangerIdle = "power-exchanger-idle";
    public const string PowerExchangerDischarge = "power-exchanger-discharge";
    public const string MinimalDysonReceivingNode = "dyson-minimal-receiving-node";
    public const string DysonStructure = "dyson-structure";
    public const string SplitterPriority = "splitter-priority";
    public const string TerrainFoundation = "terrain-foundation";
    public const string DysonSwarmOrbit = "dyson-swarm-orbit";
    public const string EnableMechaConstructionDrones = "enable-mecha-construction-drones";
    public const string DisableMechaResearchAutoSupply = "disable-mecha-research-auto-supply";
    public const string EnableMechaResearchAutoSupply = "enable-mecha-research-auto-supply";
    public const string EnableMechaWarperAutoSupply = "enable-mecha-warper-auto-supply";
    public const string EnableSessionVSync = "enable-session-vsync";
    public const string DisableSessionVSync = "disable-session-vsync";
}

public static class StorageConfigurationOperations
{
    public const string SetBans = "set-bans";
    public const string LockOccupied = "lock-occupied";
    public const string FilterEmptyOrMatching = "filter-empty-or-matching";
    public const string ClearFilters = "clear-filters";
}

public static class LogisticsStorageLogics
{
    public const string None = "none";
    public const string Supply = "supply";
    public const string Demand = "demand";
}

public static class NormalActionStates
{
    public const string Reserved = "reserved";
    public const string Queued = "queued";
    public const string Executing = "executing";
    public const string WaitingForGame = "waiting_for_game";
    public const string Completed = "completed";
    public const string ActionFailed = "action_failed";
    public const string RecoveryRequired = "recovery_required";
    public const string OutcomeUnknown = "outcome_unknown";
}

public sealed class PrepareMoveRequest
{
    public string? CancelNavigationChallenge { get; set; }
    public bool UserConfirmedInConversation { get; set; }
    public bool UseNativeNavigation { get; set; }
    public long? NativeNavigationMaximumGameTicks { get; set; }
    public bool PreviewWalkingRoute { get; set; }
    public string? ExpectedWalkingGeometryHash { get; set; }
    public List<Vector3Snapshot>? WalkingPreviewPoints { get; set; }
    public int PlanetId { get; set; }

    public Vector3Snapshot Target { get; set; } = new Vector3Snapshot();

    public float ArrivalTolerance { get; set; } = 1.5f;

    public string ExpectedPlayerStateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;

    public bool AllowPassiveDrift { get; set; }
}

public sealed class PrepareHarvestRequest
{
    public int PlanetId { get; set; }

    public string ResourceKind { get; set; } = string.Empty;

    public int NodeId { get; set; }

    public int RequestedYieldCount { get; set; } = 1;

    public string ExpectedResourceStateHash { get; set; } = string.Empty;

    public string ExpectedPlayerStateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;
}

public sealed class PrepareHandcraftRequest
{
    public int PlanetId { get; set; }

    public int RecipeId { get; set; }

    public int Count { get; set; } = 1;

    public string ExpectedPlayerStateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;
}

public sealed class PrepareSelectResearchRequest
{
    public int PlanetId { get; set; }

    public int TechId { get; set; }

    public string ExpectedSelectionStateHash { get; set; } = string.Empty;

    public bool PrioritizeQueued { get; set; }

    public bool RemoveQueued { get; set; }

    public bool? ResearchPaused { get; set; }

    public int StateHashVersion { get; set; } = 1;
}

public sealed class PrepareBuildRequest
{
    public List<Vector3Snapshot>? CandidatePositions { get; set; }
    public int? StackOnObjectId { get; set; }
    public string? ExpectedStackStateHash { get; set; }
    public int? PreferredModelIndex { get; set; }
    /// <summary>Explicit bounded multispan READ-ONLY qualification, never a build plan.</summary>
    public BeltRoutePreviewRequest? BeltRoutePreview { get; set; }
    /// <summary>Optional read-only qualification of exact existing endpoints against one NEW belt span. Never creates a commit capability.</summary>
    public BeltEndpointPreviewRequest? BeltEndpointPreview { get; set; }

    public int PlanetId { get; set; }

    public int BuildingItemId { get; set; }

    /// <summary>Native initial filter for ordinary2011/2012 sorters; zero is unfiltered.</summary>
    public int InitialSorterFilterItemId { get; set; }

    public float PreferredDistance { get; set; } = 12f;

    public Vector3Snapshot? PreferredPosition { get; set; }

    public float? PreferredYaw { get; set; }

    public int? ResourceNodeId { get; set; }

    public string? ExpectedResourceStateHash { get; set; }

    public int? SourceObjectId { get; set; }

    public string? ExpectedSourceStateHash { get; set; }

    /// <summary>Exact Native station/belt port index; never falls back to another endpoint.</summary>
    public int? SourcePortIndex { get; set; }

    /// <summary>Fresh native port binding hash returned by factory inspection.</summary>
    public string? ExpectedSourcePortStateHash { get; set; }

    public int? DestinationObjectId { get; set; }

    public string? ExpectedDestinationStateHash { get; set; }

    /// <summary>Exact destination input port index when a route explicitly binds one.</summary>
    public int? DestinationPortIndex { get; set; }

    public Vector3Snapshot? PathEnd { get; set; }

    public float PathLength { get; set; } = 6f;

    /// <summary>Default grid routing; geodesic is an explicit bounded free-ground or dual empty-cover belt subset.</summary>
    public string BeltPathMode { get; set; } = BeltPathModes.NativeGrid;

    /// <summary>Explicit native layer numbers; only native_elevated_grid accepts these fields.</summary>
    public int? BeltStartAltitudeLevel { get; set; }

    public int? BeltEndAltitudeLevel { get; set; }

    public string ExpectedPlayerStateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;
}

public sealed class PrepareConfigureBuildingRequest
{
    public int? SplitterInputSlot { get; set; }
    public int? SplitterOutputSlot { get; set; }
    public bool BuryVeins { get; set; }
    public Vector3Snapshot? TerrainFoundationPosition { get; set; }
    public Spherewright.Contracts.Celestial.DysonStructureRequest? DysonStructure { get; set; }
    public Spherewright.Contracts.Celestial.DysonSwarmOrbitRequest? DysonSwarmOrbit { get; set; }
    public int PlanetId { get; set; }

    public int EntityId { get; set; }

    public int RecipeId { get; set; }

    public string Mode { get; set; } = BuildingConfigurationModes.Production;

    public int TechId { get; set; }

    public int FilterItemId { get; set; }

    public string StorageOperation { get; set; } = string.Empty;

    public int StorageBannedGridCount { get; set; } = -1;

    public int StationStorageIndex { get; set; } = -1;

    public int StationBeltSlotIndex { get; set; } = -1;

    public int StationBeltStorageIndex { get; set; } = -1;

    public int StationItemId { get; set; }

    public int StationMaximumCount { get; set; }

    public string StationLocalLogic { get; set; } = LogisticsStorageLogics.None;

    public string StationRemoteLogic { get; set; } = LogisticsStorageLogics.None;

    public long StationMaximumChargePowerWatts { get; set; }
    public int StationVesselDeliveryMinimumPercent { get; set; } = -1;

    public int StationDroneDeliveryMinimumPercent { get; set; } = -1;
    public bool ShouldSerializeStationDroneDeliveryMinimumPercent() => StationDroneDeliveryMinimumPercent != -1;

    public string ExpectedStationConfigurationStateHash { get; set; } = string.Empty;

    // Only ejector-orbit mode: -1 is unspecified; 0 stops orbit targeting.
    public int EjectorOrbitId { get; set; } = -1;

    public string ExpectedFactoryStateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;
}

public sealed class PrepareTransferRequest
{
    public int PlanetId { get; set; }

    public string Direction { get; set; } = string.Empty;

    public int StorageEntityId { get; set; }

    public int ItemId { get; set; }

    public int Count { get; set; } = 1;

    public string ExpectedPlayerStateHash { get; set; } = string.Empty;

    public string ExpectedStorageStateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;
}

public sealed class PrepareRefuelRequest
{
    public int PlanetId { get; set; }

    public int ItemId { get; set; }

    public int Count { get; set; } = 1;

    public string ExpectedPlayerStateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;
}

public sealed class PrepareSaveRequest
{
    public int PlanetId { get; set; }

    public long ExpectedRevision { get; set; }

    public bool PreserveQuarantinedProgress { get; set; }

    // One-shot, explicitly confirmed handoff from a completed exact open_saved_last_exit,
    // or from an accepted-loss open_saved_primary with durable proof and unchanged LastExit.
    // This never authorizes any other write.
    public bool ContinueAfterOpenedHome { get; set; }

    public int StateHashVersion { get; set; } = 1;
}

public sealed class PrepareDismantleRequest
{
    public bool PreviewOnly { get; set; }
    public int PlanetId { get; set; }

    public int ObjectId { get; set; }

    public string ExpectedEndpointStateHash { get; set; } = string.Empty;

    public string ExpectedPlayerStateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;
}

public sealed class PrepareLogisticsStationFleetTransferRequest
{
    public int PlanetId { get; set; }

    public int StationEntityId { get; set; }

    public string Direction { get; set; } = string.Empty;

    public int ItemId { get; set; }

    public int Count { get; set; } = 1;

    public string ExpectedPlayerStateHash { get; set; } = string.Empty;

    public string ExpectedStationFleetStateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;
}

public sealed class PrepareInterplanetaryFlightRequest
{
    public bool UseGasAtmosphere { get; set; }
    public string? SavedHomeReturnPredecessorActionId {get;set;}
    public bool PriorHomeReturnKnownTerminalFailed {get;set;}
    public long StoppedSpaceReturnMaximumGameTicks {get;set;}
    public double StoppedSpaceReturnMaximumWallSeconds {get;set;}
    public int PlanetId { get; set; }

    public int DestinationPlanetId { get; set; }

    public string ExpectedPlayerStateHash { get; set; } = string.Empty;

    public string ExpectedStarSystemStateHash { get; set; } = string.Empty;

    public double MinimumCoreEnergyRatio { get; set; } = 0.95d;

    public int StateHashVersion { get; set; } = 1;
}

public static class InterplanetaryGasFlightModes
{
    public const string Arrival = "arrival";
    public const string Departure = "departure";
}

public sealed class PrepareQuarantineReconciliationRequest
{
    public int PlanetId { get; set; }

    public string ActionId { get; set; } = string.Empty;

    public long ExpectedRevision { get; set; }

    public int StateHashVersion { get; set; } = 1;
}

public sealed class CommitNormalActionRequest
{
    public string SessionId { get; set; } = string.Empty;

    public int PlanetId { get; set; }

    public string PlanToken { get; set; } = string.Empty;

    public string IdempotencyKey { get; set; } = string.Empty;

    public bool UserConfirmedInConversation { get; set; }

    public string ConfirmationDigest { get; set; } = string.Empty;
}

public sealed class PreparedNormalAction
{
    public List<PlacementObservation>? PlacementPreview { get; set; }
    public string? CancelNavigationChallenge { get; set; }
    public NativeSurfaceNavigationPlan? NativeSurfaceNavigation { get; set; }
    public WindTurbineDismantlePreview? WindTurbineDismantle { get; set; }
    public NativeBeltPickupPlan? BeltCargoPickup { get; set; }
    public NativeBeltInsertionPlan? BeltCargoInsertion { get; set; }
    public NativeStorageConfigurationPlan? NativeStorageConfiguration { get; set; }
    public BeltPathReversalPlan? BeltPathReversal { get; set; }
    public WalkingRoutePreview? WalkingRoutePreview { get; set; }
    public int? PlannedModelIndex { get; set; }
    public NativeStackConstructionPlan? PlannedStackConstruction { get; set; }
    public StationCargoWithdrawalPlan? StationCargoWithdrawal { get; set; }
    public int? PlannedStationVesselDeliveryMinimumPercent { get; set; }
    public int? PlannedStationDroneDeliveryMinimumPercent { get; set; }
    public bool ShouldSerializePlannedStationDroneDeliveryMinimumPercent() => PlannedStationDroneDeliveryMinimumPercent.HasValue;
    public GeneratorColdStartFuelPlan? GeneratorColdStartFuel { get; set; }
    public AssemblerInputPlan? AssemblerInput { get; set; }
    public DistributorCourierSupplyPlan? DistributorCourierSupply { get; set; }
    public DistributorStorageModePlan? PlannedDistributorStorageMode { get; set; }
    public HandTransferPlan? HandTransfer { get; set; }
    public ProductionSlotPlan? ProductionSlot { get; set; }
    public ProductionResetPlan? ProductionReset { get; set; }
    public VoyagerMechaWorkSnapshot? VoyagerMechaWork { get; set; }

    public bool PreservesQuarantine { get; set; }

    public long? PreservationGameTick { get; set; }

    public BeltRoutePreviewSnapshot? BeltRoutePreview { get; set; }
    public MoveStateBindingSnapshot? MoveStateBinding { get; set; }

    public BeltEndpointPreviewSnapshot? BeltEndpointPreview { get; set; }

    // Null on older plugins and non-Move plans; absence never means a dry/clear route.
    public MovementSurfacePreview? SurfacePreview { get; set; }

    public string? PlannedStorageOperation { get; set; }

    public StorageConfigurationSnapshot? PlannedStorageConfiguration { get; set; }
    public EjectorOrbitPlanSnapshot? PlannedEjectorOrbit { get; set; }
    public RayReceiverModePlanSnapshot? PlannedRayReceiverMode { get; set; }
    public PowerExchangerModePlan? PlannedPowerExchangerMode { get; set; }
    public MinimalDysonTargetSnapshot? PlannedMinimalDysonTarget { get; set; }
    public Spherewright.Contracts.Celestial.DysonStructurePlan? PlannedDysonStructure { get; set; }
    public SplitterPriorityPlan? PlannedSplitterPriority { get; set; }
    public TerrainFoundationPlan? PlannedTerrainFoundation { get; set; }
    public Spherewright.Contracts.Celestial.DysonSwarmOrbitPlan? PlannedDysonSwarmOrbit { get; set; }

    public bool? PlannedMechaConstructionDronesEnabled { get; set; }

    public bool? PlannedMechaResearchAutoSupplyEnabled { get; set; }
    public bool? PlannedMechaWarperAutoSupplyEnabled { get; set; }
    public bool? PlannedSessionVSyncEnabled { get; set; }
    public bool ShouldSerializePlannedSessionVSyncEnabled() => PlannedSessionVSyncEnabled.HasValue;
    public bool? PlannedMechaWarperUiTopUp { get; set; }
    public bool? PlannedStoppedSpaceHomeReturn {get;set;}
    public string? PlannedSavedHomeReturnPredecessorActionId {get;set;}
    public string? PlannedGasAtmosphereFlight { get; set; }
    public bool? PlannedPaidConstructionReadmission { get; set; }
    public bool? PlannedBlueprintPause { get; set; }

    public BlueprintBuildProgress? BlueprintBuild { get; set; }
    public bool Prepared { get; set; }

    public bool UserConfirmationRequired { get; set; }

    public string ConfirmationDigest { get; set; } = string.Empty;

    public string ActionKind { get; set; } = string.Empty;

    public string PlanToken { get; set; } = string.Empty;

    public DateTimeOffset ExpiresAtUtc { get; set; }

    public string ExpectedStateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;

    public bool CommitAllowedNow { get; set; }

    // Zero/missing is legacy or unproved. Version 1 advertises an ordinary
    // queue control's same-tick queue, research-progress and material readback.
    public int ResearchQueueReadbackVersion { get; set; }
    public bool? PlannedResearchPaused { get; set; }
    public int? PlannedRemovedTechId { get; set; }
    public string? PlannedTankValveMode { get; set; }
    public string? PlannedTankStackHash { get; set; }
    public int HandcraftReadbackVersion { get; set; }

    public double EstimatedDistance { get; set; }

    public long EstimatedGameTicks { get; set; }

    public List<ActionItemBudget> ItemBudget { get; set; } = new List<ActionItemBudget>();

    public List<WriteBlocker> CommitBlockers { get; set; } = new List<WriteBlocker>();

    public string CompletionCondition { get; set; } = string.Empty;

    public Vector3Snapshot? PlannedPosition { get; set; }

    public float? PlannedYaw { get; set; }

    public string? BuildKind { get; set; }

    /// <summary>Null for non-sorter builds; zero explicitly means unfiltered.</summary>
    public int? PlannedSorterFilterItemId { get; set; }

    public InserterAttachmentPlanSnapshot? PlannedInserterAttachment { get; set; }

    public BeltPathPlanSnapshot? PlannedBeltPath { get; set; }

    public int? TargetObjectId { get; set; }

    public int? SourceObjectId { get; set; }

    public int? DestinationObjectId { get; set; }

    public List<Vector3Snapshot> PlannedPath { get; set; } = new List<Vector3Snapshot>();

    public List<int> PlannedResourceNodeIds { get; set; } = new List<int>();

    public string? ReconcilesActionId { get; set; }

    public List<int> ProvedObjectIds { get; set; } = new List<int>();
}

public sealed class GeneratorColdStartFuelPlan
{
    public int EvidenceVersion { get; set; }
    public int EntityId { get; set; }
    public int BuildingItemId { get; set; }
    public int ItemId { get; set; }
    public int Count { get; set; }
    public bool EmptyUnlitGenerator { get; set; }
    public string NativeOperation { get; set; } = string.Empty;
}

public sealed class AssemblerInputPlan
{
    public int EvidenceVersion { get; set; }
    public int EntityId { get; set; }
    public int BuildingItemId { get; set; }
    public int RecipeId { get; set; }
    public int ItemId { get; set; }
    public int Count { get; set; }
    public int BeforeInputCount { get; set; }
    public string NativeOperation { get; set; } = string.Empty;
}

public sealed class DistributorCourierSupplyPlan
{
    public int EvidenceVersion { get; set; }
    public int EntityId { get; set; }
    public int Count { get; set; }
    public int IdleCouriersBefore { get; set; }
    public int WorkingCouriersBefore { get; set; }
    public int CourierCapacity { get; set; }
    public string StackStateHash { get; set; } = string.Empty;
    public string NativeOperation { get; set; } = string.Empty;
}

public sealed class DistributorStorageModePlan
{
    public int EvidenceVersion { get; set; }
    public int EntityId { get; set; }
    public int ComponentId { get; set; }
    public int PlayerModeBefore { get; set; }
    public int PlayerModeAfter { get; set; }
    public int StorageMode { get; set; }
    public int FilterItemId { get; set; }
    public string StackStateHash { get; set; } = string.Empty;
}

public sealed class ProductionResetPlan
{
    public int EvidenceVersion { get; set; }
    public int EntityId { get; set; }
    public int BuildingItemId { get; set; }
    public int OriginalRecipeId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string NativeOperation { get; set; } = string.Empty;
    public int DedicatedEmptyPackageSlots { get; set; }
    public List<ProductionReturnItem> Returns { get; set; } = new();
}

public sealed class ProductionReturnItem
{
    public int ItemId { get; set; }
    public int Count { get; set; }
    public int Inc { get; set; }
}

public sealed class ActionItemBudget
{
    public int ItemId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Count { get; set; }

    public string Direction { get; set; } = string.Empty;
}

public sealed class NormalActionCommitResult
{
    public string ActionId { get; set; } = string.Empty;

    public string ActionKind { get; set; } = string.Empty;

    public string IdempotencyKey { get; set; } = string.Empty;

    public string State { get; set; } = string.Empty;

    public bool Accepted { get; set; }

    public bool IdempotentReplay { get; set; }
}

public sealed class ActionItemDelta
{
    public int ItemId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int BeforeCount { get; set; }

    public int AfterCount { get; set; }

    public int Delta { get; set; }
}
