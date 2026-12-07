using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class UpgradeDiagnosticsTests
{
    [Fact]
    public void NativeRejectionRetainsTheNativeErrorWithoutExceptionText()
    {
        var failure = UpgradeCheck.CheckNativeReturn(false, 1)!;
        Assert.Equal(UpgradeFailureStages.NativeRejected, failure.Stage);
        Assert.Contains(failure.Differences, d => d.Field == "nativeError" && d.Expected == "0" && d.Actual == "1");
    }

    [Theory]
    [InlineData(0, false, "candidateCount", "1", "0")]
    [InlineData(2, false, "candidateCount", "1", "2")]
    [InlineData(1, true, "originalIdStillOccupied", "False", "True")]
    public void IdentityAmbiguityReportsTheExactDifference(int count, bool conflict,
        string field, string expected, string actual)
    {
        var failure = UpgradeCheck.CheckTarget(count, conflict)!;
        Assert.Equal(UpgradeFailureStages.ResultIdentity, failure.Stage);
        Assert.Contains(failure.Differences, d => d.Field == field && d.Expected == expected && d.Actual == actual);
        Assert.Null(UpgradeCheck.CheckTarget(1, false));
    }

    [Fact]
    public void BeforeAndAfterReadbackFailuresHaveDifferentStages()
    {
        Assert.Equal(UpgradeFailureStages.BeforeReadback, UpgradeCheck.CheckReadback(true, false)!.Stage);
        Assert.Equal(UpgradeFailureStages.ResultReadback, UpgradeCheck.CheckReadback(false, false)!.Stage);
    }

    [Fact]
    public void BufferLossAndUnchangedProliferatorAreDistinguishable()
    {
        var before = Entity(2303, 5);
        var after = Entity(2304, 4);
        var failure = BuildingUpgradePolicy.PreservationFailure(before, after, 2304)!;
        Assert.Equal(UpgradeFailureStages.Preservation, failure.Stage);
        AssertField(failure, "buffers[0].count", "5", "4");
        Assert.DoesNotContain(failure.Differences, d => d.Field.EndsWith(".inc", StringComparison.Ordinal));

        var component = UpgradeCheck.CompareComponentFields(
            new Dictionary<string, object> { ["incServed"] = new[] { 3, 5 } },
            new Dictionary<string, object> { ["incServed"] = new[] { 3, 4 } })!;
        Assert.Equal(UpgradeFailureStages.Component, component.Stage);
        AssertField(component, "incServed[1]", "5", "4");
    }

    [Fact]
    public void BrokenReciprocalLinkShowsWhichPeerWasRead()
    {
        var check = new UpgradeCheck(UpgradeFailureStages.Topology);
        UpgradeCheck.CheckReverseConnection(check,
            new FactoryConnectionSnapshot { Slot = 2, IsOutput = true }, 41, 0, 0, false);
        Assert.Equal(UpgradeFailureStages.Topology, check.Failure!.Stage);
        AssertField(check.Failure, "reverse[2].objectId", "41", "0");
    }

    [Fact]
    public void RuntimeAndInventoryFailuresRetainSeparateBoundedFieldDiffs()
    {
        var runtime = new UpgradeCheck(UpgradeFailureStages.Runtime);
        runtime.Equal("speedOverride", 10000, 15000);
        AssertField(runtime.Failure!, "speedOverride", "10000", "15000");
        var inventory = BuildingUpgradePolicy.InventoryFailure(
            new Dictionary<int, int> { [2304] = 2 }, new Dictionary<int, int> { [2304] = 1 }, 2303, 2304)!;
        Assert.Equal(UpgradeFailureStages.Inventory, inventory.Stage);
        AssertField(inventory, "inventoryDelta[2303]", "1", "0");
        for (var i = 0; i < 20; i++) runtime.Equal($"field{i}", 0, i + 1);
        Assert.Equal(8, runtime.Failure!.Differences.Count);
    }

    private static FactoryEntitySnapshot Entity(int itemId, int count) => new()
    {
        ObjectId = 41, ItemId = itemId, ObjectKind = FactoryObjectKinds.Entity, ComponentKind = "assembler",
        Buffers = new List<FactoryBufferSnapshot> { new() { ItemId = 1101, Role = "input", Count = count, Inc = 2 } },
    };

    private static void AssertField(UpgradeFailureReadback failure, string field, string expected, string actual)
    {
        Assert.Contains(failure.Differences, d => d.Field == field && d.Expected == expected && d.Actual == actual);
    }
}
