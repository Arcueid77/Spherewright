using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class UpgradeReconciliationTests
{
    [Fact]
    public void SameFrameDispatchAndFullCargoProofCompleteTheOriginalAction()
    {
        var before = Entity(2303);
        var after = Entity(2304);
        var original = new Dictionary<int, int> { [2304] = 2 };
        var paid = new Dictionary<int, int> { [2303] = 1, [2304] = 1 };
        Assert.Equal(UpgradeReconciliationOutcome.Completed, Prove(before, after, Entity(2304), original, paid, paid));
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, false, true)]
    public void UntouchedOriginalCanFailOnlyWithAnUnambiguousDispatchBoundary(
        bool dispatched, bool? accepted, bool retainedError)
    {
        var inventory = new Dictionary<int, int> { [2304] = 1 };
        Assert.Equal(UpgradeReconciliationOutcome.NotApplied, UpgradeReconciliationPolicy.Prove(
            Entity(2303), Entity(2303), Entity(2303), 2304, dispatched, accepted, retainedError,
            true, true, true, true, true, inventory, inventory, inventory, true, true));
    }

    [Theory]
    [InlineData("unknown-return")]
    [InlineData("missing-error")]
    [InlineData("no-attribution")]
    [InlineData("missing-topology-proof")]
    [InlineData("missing-component-proof")]
    [InlineData("missing-runtime-proof")]
    [InlineData("different-component")]
    [InlineData("current-cargo")]
    [InlineData("frame-cargo")]
    [InlineData("current-inc")]
    [InlineData("current-target")]
    [InlineData("current-topology")]
    [InlineData("inventory-moved")]
    [InlineData("package-moved")]
    public void IncompleteWitnessCannotClearEvenWithAMatchingGradeAndDebit(string fault)
    {
        var before = Entity(2303);
        var after = Entity(2304);
        var now = Entity(2304);
        var original = new Dictionary<int, int> { [2304] = 2 };
        var paid = new Dictionary<int, int> { [2303] = 1, [2304] = 1 };
        var current = new Dictionary<int, int>(paid);
        switch (fault)
        {
            case "current-cargo": now.Buffers[0].Count--; break;
            case "frame-cargo": after.Buffers[0].Count--; now.Buffers[0].Count--; break;
            case "current-inc": now.Buffers[0].Inc--; break;
            case "current-target": now.ObjectId++; break;
            case "current-topology": now.Connections[0].OtherObjectId++; break;
            case "inventory-moved": current[2303]++; break;
        }
        var outcome = UpgradeReconciliationPolicy.Prove(before, after, now, 2304,
            true, fault == "unknown-return" ? null : true, fault != "missing-error",
            fault != "no-attribution", fault != "missing-topology-proof", fault != "missing-component-proof",
            fault != "missing-runtime-proof", fault != "different-component", original, paid, current,
            false, fault != "package-moved");
        Assert.Equal(UpgradeReconciliationOutcome.Unproved, outcome);
    }

    [Fact]
    public void ExplicitNativeRejectionWithAChangedPackageIsStillUnknown()
    {
        var original = new Dictionary<int, int> { [2304] = 1 };
        var paid = new Dictionary<int, int>();
        Assert.Equal(UpgradeReconciliationOutcome.Unproved, UpgradeReconciliationPolicy.Prove(
            Entity(2303), Entity(2303), Entity(2303), 2304, true, false, true,
            true, true, true, true, true, original, paid, paid, false, true));
    }

    [Fact]
    public void ReconciliationReceiptCanBeReplayedWithoutClearingTheQuarantineTwice()
    {
        var receipts = new IdempotencyCache<NormalActionCommitResult>(8, TimeSpan.FromMinutes(1));
        var oldId = "fixture-original-upgrade";
        var original = new Dictionary<int, int> { [2304] = 1 };
        var paid = new Dictionary<int, int> { [2303] = 1 };
        var clears = 0;
        NormalActionCommitResult Commit(string fingerprint)
        {
            if (receipts.TryGet("session", "reconcile-key", fingerprint, out var replay, out var conflict))
                return replay!;
            Assert.False(conflict);
            Assert.Equal(UpgradeReconciliationOutcome.Completed, Prove(Entity(2303), Entity(2304),
                Entity(2304), original, paid, paid));
            clears++;
            var receipt = new NormalActionCommitResult { ActionId = oldId, State = NormalActionStates.Completed };
            Assert.True(receipts.TryAdd("session", "reconcile-key", fingerprint, receipt));
            return receipt;
        }

        Assert.Same(Commit("one-exact-plan"), Commit("one-exact-plan"));
        Assert.Equal(1, clears);
        Assert.False(receipts.TryGet("session", "reconcile-key", "other-plan", out _, out var conflict));
        Assert.True(conflict);
    }

    private static UpgradeReconciliationOutcome Prove(FactoryEntitySnapshot before, FactoryEntitySnapshot after,
        FactoryEntitySnapshot current, IReadOnlyDictionary<int, int> inventoryBefore,
        IReadOnlyDictionary<int, int> inventoryAfter, IReadOnlyDictionary<int, int> inventoryNow) =>
        UpgradeReconciliationPolicy.Prove(before, after, current, 2304, true, true, true,
            true, true, true, true, true, inventoryBefore, inventoryAfter, inventoryNow, false, true);

    private static FactoryEntitySnapshot Entity(int proto) => new()
    {
        ObjectId = 3, ItemId = proto, ObjectKind = FactoryObjectKinds.Entity, ComponentKind = "assembler",
        RecipeId = 10, SessionId = "fixture", PlanetId = 1,
        Buffers = new List<FactoryBufferSnapshot> { new() { ItemId = 1101, Count = 5, Inc = 4, Role = "input" } },
        Connections = new List<FactoryConnectionSnapshot> { new() { Slot = 2, OtherObjectId = 4, OtherSlot = 0 } },
    };
}
