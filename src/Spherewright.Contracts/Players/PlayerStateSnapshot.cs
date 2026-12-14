using Spherewright.Contracts.Factory;

namespace Spherewright.Contracts.Players;

public sealed class PlayerStateSnapshot
{
    public string SessionId { get; set; } = string.Empty;

    public int PlanetId { get; set; }

    public long CapturedAtGameTick { get; set; }

    public string StateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;

    public string? OrdinaryMoveStateHash { get; set; }

    public string? UpgradePlayerStateHash { get; set; }

    // Opt-in binding for an ordinary build, handcraft or warehouse transfer.
    public string? WorkPlayerStateHash { get; set; }

    public Vector3Snapshot Position { get; set; } = new Vector3Snapshot();

    public string MovementState { get; set; } = string.Empty;

    public bool IsAlive { get; set; }

    public bool IsOnPlanet { get; set; }

    public bool IsFlying { get; set; }

    public bool IsSailing { get; set; }

    public float Speed { get; set; }

    public double CoreEnergy { get; set; }

    public double CoreEnergyCapacity { get; set; }

    public double ReactorEnergy { get; set; }

    public int ReactorItemId { get; set; }

    public string? ReactorItemName { get; set; }

    public int ReactorItemInc { get; set; }

    public bool AutoReplenishFuel { get; set; }

    public int FuelStorageSlotCount { get; set; }

    public int FuelStorageOccupiedSlotCount { get; set; }

    public List<PlayerInventoryItem> FuelStorage { get; set; } = new List<PlayerInventoryItem>();

    public float BuildArea { get; set; }

    public int InventorySlotCount { get; set; }

    public int InventoryOccupiedSlotCount { get; set; }

    public List<PlayerInventoryItem> Inventory { get; set; } = new List<PlayerInventoryItem>();

    public PlayerInventoryItem? InHandItem { get; set; }

    public bool AutoManageResearchItems { get; set; }

    public double MechaResearchPower { get; set; }

    public List<MechaResearchItemSnapshot> MechaResearchItemBuffer { get; set; } = new List<MechaResearchItemSnapshot>();

    public List<HandcraftTaskSnapshot> HandcraftQueue { get; set; } = new List<HandcraftTaskSnapshot>();

    public ConstructionDroneSnapshot ConstructionDrones { get; set; } = new ConstructionDroneSnapshot();

    public NativeNavigationTaskSnapshot? NativeNavigationTask { get; set; }

    public GroundItemSurvey? GroundItems { get; set; }

    public NativePlayerPhysicsSnapshot? NativePhysics { get; set; }
    public NativeLocalControlEnergyObservation? NativeLocalControlEnergy { get; set; }
    public NativeSpaceTransitSnapshot? SpaceTransit { get; set; }
}

public sealed class NativeSpaceTransitSnapshot
{
    public int? OriginalHomePlanetId {get;set;}
    public string? ReturnHomeStateHash {get;set;}
    public long? MaximumReturnGameTicks {get;set;}
    public string EvidenceScope {get;set;}="owned_native_space_read_only";
    public int? StarId {get;set;}
    public bool NativePaused {get;set;}
    public bool FrozenSavedPoseVerified {get;set;}
    public double UniverseX {get;set;}
    public double UniverseY {get;set;}
    public double UniverseZ {get;set;}
    public double VelocityX {get;set;}
    public double VelocityY {get;set;}
    public double VelocityZ {get;set;}
    public double Speed {get;set;}
    public float WarpState {get;set;}
    public bool WarpCommand {get;set;}
    public bool Warping {get;set;}
}

public sealed class MechaResearchItemSnapshot
{
    public int ItemId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int PointCount { get; set; }

    public int WholeItemCount { get; set; }

    public int RemainderPoints { get; set; }
}

public sealed class PlayerInventoryItem
{
    public int ItemId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Count { get; set; }

    public int Inc { get; set; }

    public int SlotCount { get; set; }
}

public sealed class HandcraftTaskSnapshot
{
    public int QueueIndex { get; set; }

    public int RecipeId { get; set; }

    public string RecipeName { get; set; } = string.Empty;

    public int RemainingCraftCount { get; set; }

    public int Progress { get; set; }

    public int ProgressRequired { get; set; }

    public int ParentTaskIndex { get; set; }

    public bool IngredientsReserved { get; set; }

    public List<PlayerItemAmount> Inputs { get; set; } = new List<PlayerItemAmount>();

    public List<PlayerItemAmount> Outputs { get; set; } = new List<PlayerItemAmount>();
}

public sealed class PlayerItemAmount
{
    public int ItemId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Count { get; set; }

    public int BufferedCount { get; set; }
}

public sealed class ConstructionDroneSnapshot
{
    public bool Enabled { get; set; }

    public bool ConstructionEnabled { get; set; }

    public int Total { get; set; }

    public int Alive { get; set; }

    public int Idle { get; set; }

    public int Working { get; set; }

    public int PendingBuildTargets { get; set; }

    public int PendingRepairTargets { get; set; }
    public bool? ActiveObservationsComplete {get;set;}
    public List<ActiveConstructionDroneObservation> ActiveObservations {get;set;}=new();

    // Copied Native observations only. Null is unavailable, never zero or permission.
    public double? NativeSpeedMetersPerSecond { get; set; }
    public double? NativeEnergyPerMeterJoules { get; set; }
    public double? NativeEjectEnergyJoules { get; set; }
    // The Native per-tick repair debit; do not apply the 60-tick rate twice.
    public double? NativeRepairEnergyPerTickJoules { get; set; }
    public int? NativePendingJumpTicks { get; set; }
}

public sealed class ActiveConstructionDroneObservation
{
    public int DroneId {get;set;}
    public int CraftId {get;set;}
    public int Stage {get;set;}
    public float Progress {get;set;}
    public int TargetObjectId {get;set;}
    public List<int> NextTargetObjectIds {get;set;}=new();
    public Spherewright.Contracts.Celestial.UniversalPositionSnapshot Position {get;set;}=new();
    public Vector3Snapshot TargetPosition {get;set;}=new();
    public Vector3Snapshot InitialVector {get;set;}=new();
}

public sealed class NativeNavigationTaskSnapshot
{
    public Vector3Snapshot? Target { get; set; }
    public string? CancelChallenge { get; set; }
    public DateTimeOffset? CancelExpiresAtUtc { get; set; }
    public bool Navigating { get; set; }
    public bool HasTask { get; set; }
    public int TargetAstroId { get; set; }
    public bool? UsesFlight { get; set; }
    public string? NavigationStage { get; set; }
    public bool MatchesActiveAction { get; set; }
    public string? Warning { get; set; }
}

public sealed class GroundItemSurvey
{
    public float Radius { get; set; }
    public bool Truncated { get; set; }
    public List<GroundItemObservation> Piles { get; set; } = new();
}

public sealed class GroundItemObservation
{
    public int PickupSelector { get; set; }
    public string? PickupHash { get; set; }
    public int ItemId { get; set; }
    public int Count { get; set; }
    public int Inc { get; set; }
    public float Distance { get; set; }
    public Vector3Snapshot Position { get; set; } = new();
}
