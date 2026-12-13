using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Players;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class OrdinaryHandcraftConcurrencyTests
{
    [Theory]
    [InlineData(4, 15, 0)]
    [InlineData(0, 14, 1)]
    public void OrdinaryMoveAndUpgradeBindTheSamePlayerWhileNativeHandcraftProgresses(int progress, int remaining, int output)
    {
        var first = Player(0, 15, 0);
        var observed = new OrdinaryActionInspection(first, 10);
        var next = Player(progress, remaining, output);
        Assert.NotEqual(first.StateHash, next.StateHash);
        Assert.True(OrdinaryActionInspection.CanMove(next, conflictingOrder: false, manualMovement: false));
        Assert.True(OrdinaryActionInspection.CanUpgrade(next, conflictingOrder: false, manualBuild: false));
        var moveHash = CanonicalStateHash.OrdinaryMove(next);
        var upgradeHash = CanonicalStateHash.UpgradePlayer(next);
        Assert.Equal(observed.MoveStateHash, moveHash);
        Assert.Equal(observed.UpgradeStateHash, upgradeHash);
        Assert.True(OrdinaryActionInspection.Matches(observed.StateHash, moveHash, next.StateHash,
            observed.MoveStateHash, observed, 10.1));
        Assert.True(OrdinaryActionInspection.Matches(observed.StateHash, upgradeHash, next.StateHash,
            observed.UpgradeStateHash, observed, 10.1));
        Assert.False(OrdinaryActionInspection.Matches(observed.StateHash, moveHash, next.StateHash,
            observed.MoveStateHash, observed, 12.1));
        Assert.False(BuildingUpgradePolicy.BlocksConcurrentAction(NormalActionKinds.Handcraft));
    }

    [Theory]
    [InlineData("position")]
    [InlineData("planet")]
    [InlineData("session")]
    [InlineData("movement")]
    [InlineData("dead")]
    public void ScopeStillRejectsChangedPlayerIdentityPoseOrMovement(string change)
    {
        var first = Player(0, 15, 0);
        var next = Player(4, 15, 0);
        switch (change)
        {
            case "position": next.Position.X += .1f; break;
            case "planet": next.PlanetId++; break;
            case "session": next.SessionId = "other"; break;
            case "movement": next.MovementState = "Fly"; break;
            case "dead": next.IsAlive = false; break;
        }

        Assert.NotEqual(CanonicalStateHash.OrdinaryMove(first), CanonicalStateHash.OrdinaryMove(next));
        Assert.NotEqual(CanonicalStateHash.UpgradePlayer(first), CanonicalStateHash.UpgradePlayer(next));
    }

    [Fact]
    public void MovementAndUpgradeStillRejectTheirOwnControllerConflicts()
    {
        var player = Player(4, 15, 0);
        Assert.False(OrdinaryActionInspection.CanMove(player, conflictingOrder: true, manualMovement: false));
        Assert.False(OrdinaryActionInspection.CanMove(player, conflictingOrder: false, manualMovement: true));
        Assert.False(OrdinaryActionInspection.CanUpgrade(player, conflictingOrder: true, manualBuild: false));
        Assert.False(OrdinaryActionInspection.CanUpgrade(player, conflictingOrder: false, manualBuild: true));

        var priorHash = CanonicalStateHash.UpgradePlayer(player);
        player.BuildArea--;
        Assert.NotEqual(priorHash, CanonicalStateHash.UpgradePlayer(player));
        player.MovementState = "Drift";
        Assert.False(OrdinaryActionInspection.CanUpgrade(player, conflictingOrder: false, manualBuild: false));
    }

    [Theory]
    [InlineData(1, 1, null)]
    [InlineData(0, 1, BridgeErrorCodes.InventoryInsufficient)]
    [InlineData(1, 0, BridgeErrorCodes.InventoryFull)]
    public void UpgradeUsesCurrentTargetStockAndRefundSpaceWhileHandcraftIsNonterminal(
        int stock, int emptySlots, string? error)
    {
        Assert.False(BuildingUpgradePolicy.BlocksConcurrentAction(NormalActionKinds.Handcraft));
        Assert.True(BuildingUpgradePolicy.BlocksConcurrentAction(NormalActionKinds.Harvest));
        Assert.True(BuildingUpgradePolicy.BlocksConcurrentAction(NormalActionKinds.ConfigureBuilding));
        Assert.Equal(error, BuildingUpgradePolicy.Validate(2303, 2304, true, 1, 2, true, stock, emptySlots));
    }

    [Fact]
    public void NativeNavigationRetainsItsIndependentForgeGuard()
    {
        var result = VoyagerMechaWorkQuiescencePolicy.Evaluate(new VoyagerMechaWorkFacts
        {
            ForgeObserved = true, ForgeTaskCount = 1, HistoryObserved = true,
            QueuedTechnologyIds = Array.Empty<int>(),
        }, allowRecipeOnlyMechaResearch: true, allowDysonLatitudeResearch: true);
        Assert.False(result.Proved);
        Assert.Equal("native_mecha_work_unproved", result.BlockerCode);
    }

    [Fact]
    public void WorkHashIgnoresOnlyPassiveForgeAndDroneActivity()
    {
        var player = Player(10, 3, 1);
        var strict = CanonicalStateHash.PlayerAction(player);
        var work = CanonicalStateHash.WorkPlayer(player);
        Assert.NotEqual(strict, work);
        player.HandcraftQueue[0].Progress++;
        player.ConstructionDrones.Idle++;
        player.ConstructionDrones.PendingBuildTargets++;
        player.ConstructionDrones.PendingRepairTargets++;
        Assert.Equal(work, CanonicalStateHash.WorkPlayer(player));
        Assert.NotEqual(strict, CanonicalStateHash.PlayerAction(player));
    }

    [Theory]
    [InlineData("remaining")] [InlineData("recipe")] [InlineData("queue")]
    [InlineData("alive")] [InlineData("total")] [InlineData("enabled")]
    [InlineData("inventory")] [InlineData("inc")] [InlineData("input")] [InlineData("output")]
    [InlineData("range")] [InlineData("position")] [InlineData("session")] [InlineData("planet")]
    public void WorkHashStillBindsMaterialIdentityAndCapability(string field)
    {
        var player = Player(10, 3, 1);
        var task = player.HandcraftQueue[0];
        task.Inputs.Add(new() { ItemId = 1001, Count = 2 });
        task.Outputs.Add(new() { ItemId = 1201, Count = 1 });
        var work = CanonicalStateHash.WorkPlayer(player);
        switch (field)
        {
            case "remaining": task.RemainingCraftCount--; break;
            case "recipe": task.RecipeId++; break;
            case "queue": player.HandcraftQueue.Clear(); break;
            case "alive": player.ConstructionDrones.Alive++; break;
            case "total": player.ConstructionDrones.Total++; break;
            case "enabled": player.ConstructionDrones.Enabled = !player.ConstructionDrones.Enabled; break;
            case "inventory": player.Inventory[0].Count++; break;
            case "inc": player.Inventory[0].Inc++; break;
            case "input": task.Inputs[0].BufferedCount++; break;
            case "output": task.Outputs[0].BufferedCount++; break;
            case "range": player.BuildArea--; break;
            case "position": player.Position.Z++; break;
            case "session": player.SessionId += "2"; break;
            case "planet": player.PlanetId++; break;
        }
        Assert.NotEqual(work, CanonicalStateHash.WorkPlayer(player));
    }

    [Fact]
    public void WorkProjectionBindsActualFuelChangesDuringCrafting()
    {
        var p = Player(6, 10, 1);
        p.FuelStorage.Add(new() { ItemId = 1006, Count = 10, Inc = 5 });
        var original = CanonicalStateHash.WorkPlayer(p);
        p.HandcraftQueue[0].Progress++;
        Assert.Equal(original, CanonicalStateHash.WorkPlayer(p));
        p.FuelStorage[0].Inc--;
        Assert.NotEqual(original, CanonicalStateHash.WorkPlayer(p));
        p.FuelStorage[0].Inc++;
        p.FuelStorage[0].Count--;
        Assert.NotEqual(original, CanonicalStateHash.WorkPlayer(p));
        p.FuelStorage[0].Count++;
        p.CoreEnergy = 0;
        Assert.NotEqual(original, CanonicalStateHash.WorkPlayer(p));
    }

    private static PlayerStateSnapshot Player(int progress, int remaining, int output)
    {
        var player = new PlayerStateSnapshot
        {
            IsAlive = true, IsOnPlanet = true, SessionId = "session", PlanetId = 1, MovementState = "Walk",
            Position = new Vector3Snapshot { Z = 200 }, BuildArea = 37, CoreEnergy = 100, CoreEnergyCapacity = 100,
            InventorySlotCount = 20, InventoryOccupiedSlotCount = 1 + output,
            HandcraftQueue = new() { new() { RecipeId = 12, RemainingCraftCount = remaining, Progress = progress } },
        };
        if (output > 0) player.Inventory.Add(new PlayerInventoryItem { ItemId = 1201, Count = output, SlotCount = 1 });
        player.StateHash = CanonicalStateHash.PlayerAction(player);
        return player;
    }
}
