using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class StorageCapacityBindingTests
{
    private static readonly IReadOnlyDictionary<int, int> Sizes = new Dictionary<int, int> { [1101] = 100 };

    [Theory]
    [InlineData(false, 9, 9, 9)]
    [InlineData(false, 9, 10, 11)]
    [InlineData(true, 9, 10, 11)]
    public void SetBansUsesAnExactSelectionAndFreshOrderedContents(bool distributor, int inspectedCount,
        int prepareCount, int commitCount)
    {
        var inspection = Observe(distributor, inspectedCount);
        var prepare = Observe(distributor, prepareCount);
        var commit = Observe(distributor, commitCount);
        Assert.NotNull(inspection.StorageCapacityStateHash);
        Assert.True(StorageConfigurationSelectionPolicy.MatchesInspection(
            prepare, StorageConfigurationOperations.SetBans, inspection.StorageCapacityStateHash!));
        Assert.Equal(prepare.StorageCapacityStateHash, commit.StorageCapacityStateHash);
        var approved = StorageConfigurationPolicy.Project(Grids(prepareCount), StorageConfigurationOperations.SetBans, 0, 1, Sizes);
        var before = Grids(commitCount);
        var expected = StorageConfigurationPolicy.Project(before, StorageConfigurationOperations.SetBans, 0, 1, Sizes);
        Assert.True(StorageConfigurationPolicy.SameConfiguration(approved, expected));
        var receipt = StorageConfigurationPolicy.CreateReadback(8, 300, before, expected,
            StorageConfigurationOperations.SetBans, 0, 1, Sizes, 1);
        Assert.Equal(commitCount, Assert.Single(receipt.BuffersBefore).Count);
        Assert.Equal(commitCount, Assert.Single(receipt.BuffersAfter).Count);
        Assert.Equal(3, Assert.Single(receipt.BuffersAfter).Inc);
        Assert.Equal(1, receipt.ConfigurationAfter.BannedGridCount);
    }

    [Theory]
    [InlineData("parent")]
    [InlineData("stack")]
    [InlineData("topology")]
    [InlineData("native-link")]
    [InlineData("configuration")]
    public void TheCapacityHashStillRejectsStaticBindingChanges(string fault)
    {
        var before = Observe(true, 9);
        var modified = Observe(true, 10, fault);
        Assert.NotEqual(before.StorageCapacityStateHash, modified.StorageCapacityStateHash);
        Assert.False(StorageConfigurationSelectionPolicy.MatchesInspection(modified,
            StorageConfigurationOperations.SetBans, before.StorageCapacityStateHash!));
    }

    [Fact]
    public void SetBansRequiresAValidGridAndTheReceiptRejectsACountOrProliferatorChange()
    {
        var invalid = Grids(101);
        Assert.Throws<ArgumentException>(() => StorageConfigurationPolicy.Project(invalid,
            StorageConfigurationOperations.SetBans, 0, 1, Sizes));
        var before = Grids(10);
        var badReadback = new StorageUiState("default", 1,
            new[] { new StorageUiGrid(1101, 10, 0, 0, 100), new StorageUiGrid(0, 0, 0, 0, 0) });
        Assert.Throws<ArgumentException>(() => StorageConfigurationPolicy.CreateReadback(8, 300, before, badReadback,
            StorageConfigurationOperations.SetBans, 0, 1, Sizes, 1));
    }

    [Fact]
    public void FullFilterPlansStayStrictAndCapacityPlansRequireTheSameOrderedFilters()
    {
        var before = Observe(false, 9);
        var changed = Observe(false, 10);
        Assert.True(StorageConfigurationSelectionPolicy.MatchesInspection(before, StorageConfigurationOperations.LockOccupied, before.StateHash));
        Assert.False(StorageConfigurationSelectionPolicy.MatchesInspection(changed, StorageConfigurationOperations.LockOccupied, before.StateHash));
        Assert.True(StorageConfigurationSelectionPolicy.MatchesInspection(changed,
            StorageConfigurationOperations.LockOccupied, before.StorageCapacityStateHash!));
        Assert.False(StorageConfigurationSelectionPolicy.UsesLiveContents(before,
            StorageConfigurationOperations.LockOccupied, before.StateHash));
        Assert.False(StorageConfigurationSelectionPolicy.MatchesInspection(
            Observe(false, 9, "topology"), StorageConfigurationOperations.ClearFilters, before.StorageCapacityStateHash!));

        var preview = StorageConfigurationPolicy.Project(Grids(9), StorageConfigurationOperations.LockOccupied, 0, -1, Sizes);
        var fresh = StorageConfigurationPolicy.Project(Grids(10), StorageConfigurationOperations.LockOccupied, 0, -1, Sizes);
        Assert.True(StorageConfigurationPolicy.SameConfiguration(preview, fresh));
        Assert.Equal(StorageConfigurationPolicy.ConfigurationFingerprint(preview),
            StorageConfigurationPolicy.ConfigurationFingerprint(fresh));
        var changedSlots = new StorageUiState("default", 0,
            new[] { new StorageUiGrid(0, 0, 0, 0, 0), new StorageUiGrid(1101, 10, 3, 0, 100) });
        var different = StorageConfigurationPolicy.Project(changedSlots, StorageConfigurationOperations.LockOccupied, 0, -1, Sizes);
        Assert.False(StorageConfigurationPolicy.SameConfiguration(preview, different));
        Assert.NotEqual(StorageConfigurationPolicy.ConfigurationFingerprint(preview),
            StorageConfigurationPolicy.ConfigurationFingerprint(different));
        var receipt = StorageConfigurationPolicy.CreateReadback(8, 300, Grids(10), fresh,
            StorageConfigurationOperations.LockOccupied, 0, -1, Sizes, 1);
        Assert.Equal(10, Assert.Single(receipt.BuffersAfter).Count);
        Assert.Equal(3, Assert.Single(receipt.BuffersAfter).Inc);
        Assert.Throws<ArgumentException>(() => StorageConfigurationPolicy.CreateReadback(8, 300,
            Grids(10), preview, StorageConfigurationOperations.LockOccupied, 0, -1, Sizes, 1));
    }

    private static FactoryEntitySnapshot Observe(bool distributor, int count, string? fault = null)
    {
        var targetId = fault == "parent" ? 16 : 8;
        var target = new FactoryEntitySnapshot
        {
            SessionId = "fixture", PlanetId = 1, ObjectId = targetId, ItemId = 2101, ObjectKind = FactoryObjectKinds.Entity,
            ComponentKind = "storage", Connections = new() { new() { Slot = 2, OtherObjectId = fault == "topology" ? 17 : 18 } },
            StorageConfiguration = StorageConfigurationPolicy.ToSnapshot(Grids(count, fault == "configuration" ? 1 : 0)),
            Buffers = new() { new() { Role = "storage", ItemId = 1101, Count = count, Inc = 3 } },
        };
        var selection = distributor ? new FactoryEntitySnapshot
        {
            ObjectId = 9, SessionId = target.SessionId, PlanetId = target.PlanetId, ItemId = 2107,
            ObjectKind = FactoryObjectKinds.Entity, ComponentKind = "other",
            Connections = new() { new() { Slot = 0, OtherObjectId = targetId, OtherSlot = 13 } },
        } : target;
        target.EndpointStateHash = CanonicalStateHash.FactoryEndpoint(target);
        selection.EndpointStateHash = CanonicalStateHash.FactoryEndpoint(selection);
        selection.StateHash = CanonicalStateHash.Factory(selection);
        selection.Stack = new NativeStackSnapshot
        {
            Complete = true, State = "observed", SelectedObjectId = selection.ObjectId,
            RootObjectId = targetId, TopObjectId = targetId,
            StateHash = CanonicalStateHash.Combine("fixture-stack", targetId, target.EndpointStateHash, fault == "stack"),
            Layers = new() { new() { ObjectId = targetId, ItemId = 2101 } },
        };
        if (distributor) selection.Stack.Attachments.Add(new() { ParentObjectId = targetId, Entity = selection });
        selection.StorageCapacityStateHash = StorageConfigurationSelectionPolicy.CapacityStateHash(
            selection, fault == "native-link" ? "changed-native-link" : "original-native-link");
        return selection;
    }

    private static StorageUiState Grids(int count, int bans = 0) => new("default", bans,
        new[] { new StorageUiGrid(1101, count, 3, 0, 100), new StorageUiGrid(0, 0, 0, 0, 0) });
}
