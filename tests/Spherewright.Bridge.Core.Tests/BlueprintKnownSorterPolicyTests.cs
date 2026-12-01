using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class BlueprintKnownSorterPolicyTests
{
    [Fact]
    public void OnlyACompletedSorterFromTheSameNativeApprovedPlanCanUseItsDetailedGeometry()
    {
        var state = new BlueprintBuildState
        {
            Site = new BlueprintSiteSnapshot
            {
                NativeCheckPerformed = true, NativeCheckPassed = true,
                Objects = new List<BlueprintSiteObject>
                {
                    new() { Index = 0, ItemId = 2011 }, new() { Index = 1, ItemId = 2011 },
                },
            },
            Objects = new List<BlueprintObjectProgress>
            {
                new() { Index = 0, State = BlueprintObjectStates.Completed, EntityId = 42 },
                new() { Index = 1, State = BlueprintObjectStates.NotSubmitted },
            },
        };
        Assert.True(BlueprintKnownSorterPolicy.TryFind(state, 1, 42, 2011, out var index));
        Assert.Equal(0, index);
        Assert.False(BlueprintKnownSorterPolicy.TryFind(state, 1, 43, 2011, out _));
        Assert.False(BlueprintKnownSorterPolicy.TryFind(state, 1, 42, 2012, out _));
        Assert.False(BlueprintKnownSorterPolicy.TryFind(state, 0, 42, 2011, out _));
        state.Site.NativeCheckPassed = false;
        Assert.False(BlueprintKnownSorterPolicy.TryFind(state, 1, 42, 2011, out _));
        state.Site.NativeCheckPassed = true;
        state.Objects[0].State = BlueprintObjectStates.PendingConstruction;
        Assert.False(BlueprintKnownSorterPolicy.TryFind(state, 1, 42, 2011, out _));
        state.Objects[0].State = BlueprintObjectStates.Completed;
        state.Site.Objects[1].ItemId = 2001;
        Assert.False(BlueprintKnownSorterPolicy.TryFind(state, 1, 42, 2011, out _));
        state.Site.Objects[1].ItemId = 2011;
        state.Objects.Add(new BlueprintObjectProgress { Index = 2, State = BlueprintObjectStates.Completed, EntityId = 42 });
        state.Site.Objects.Add(new BlueprintSiteObject { Index = 2, ItemId = 2011 });
        Assert.False(BlueprintKnownSorterPolicy.TryFind(state, 1, 42, 2011, out _));
    }
}
