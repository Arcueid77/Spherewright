using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Factory;
using Spherewright.Plugin.Transport;
using Spherewright.Contracts.Protocol;
using System.Text;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class BlueprintProgressPagingPolicyTests
{
    private static BlueprintBuildProgress Snapshot(int total = 150) => new()
    {
        StateHash = "sha256:" + new string('a', 64), CompletedCount = 73,
        Objects = Enumerable.Range(0, total).Select(i => new BlueprintObjectProgress { Index = i }).ToList(),
        Site = new BlueprintSiteSnapshot
        {
            Objects = Enumerable.Range(0, total).Select(i => new BlueprintSiteObject { Index = i, ItemId = 2001 }).ToList(),
            Connections = new List<BlueprintPlanConnection>
            {
                new() { FromIndex = 0, ToIndex = 149 }, new() { FromIndex = 100, ToIndex = 0 },
            },
        },
    };

    [Fact]
    public void PagesPartitionObjectsAndEdgesUnderTheSameFullStateHash()
    {
        var first = Snapshot();
        BlueprintProgressPagingPolicy.Apply(first, new BlueprintProgressPageRequest { Offset = 0, Limit = 100 });
        Assert.Equal(100, first.Objects.Count); Assert.Equal(100, first.Site!.Objects.Count);
        Assert.Equal(150, first.Page!.TotalObjects); Assert.Equal(100, first.Page.NextOffset);
        Assert.Equal(0, Assert.Single(first.Site.Connections).FromIndex);
        var second = Snapshot();
        BlueprintProgressPagingPolicy.Apply(second, new BlueprintProgressPageRequest
            { Offset = first.Page.NextOffset!.Value, Limit = 100, ExpectedStateHash = first.StateHash });
        Assert.Equal(50, second.Objects.Count); Assert.Equal(149, second.Objects.Last().Index);
        Assert.Null(second.Page!.NextOffset); Assert.Equal(100, Assert.Single(second.Site!.Connections).FromIndex);
        Assert.Equal(73, second.CompletedCount); Assert.Equal(first.StateHash, second.StateHash);
    }

    [Fact]
    public void MissingOrChangedSnapshotAndMalformedPagesFailClosed()
    {
        var snapshot = Snapshot();
        Assert.Equal("blueprint_progress_page_invalid", BlueprintProgressPagingPolicy.Error(snapshot,
            new BlueprintProgressPageRequest { Offset = 100, Limit = 100 }));
        Assert.Equal("blueprint_progress_page_stale", BlueprintProgressPagingPolicy.Error(snapshot,
            new BlueprintProgressPageRequest { Offset = 100, Limit = 100, ExpectedStateHash = "sha256:" + new string('b', 64) }));
        Assert.Equal("blueprint_progress_page_invalid", BlueprintProgressPagingPolicy.Error(snapshot,
            new BlueprintProgressPageRequest { Offset = 0, Limit = 101 }));
        Assert.Equal("blueprint_progress_page_invalid", BlueprintProgressPagingPolicy.Error(snapshot,
            new BlueprintProgressPageRequest { Offset = 150, Limit = 1, ExpectedStateHash = snapshot.StateHash }));
        snapshot.Site!.Objects[4].Index = 3;
        Assert.Equal("blueprint_progress_page_invalid", BlueprintProgressPagingPolicy.Error(snapshot,
            new BlueprintProgressPageRequest { Offset = 0, Limit = 100 }));
    }

    [Fact]
    public void OmittedPagesKeepTheExistingNativeWireShape()
    {
        Assert.DoesNotContain("\"page\"", PluginJson.Serialize(new BlueprintBuildRequest { PlanetId = 104, BuildId = "build" }));
        Assert.DoesNotContain("\"page\"", PluginJson.Serialize(Snapshot()));
        var page = new BlueprintProgressPageRequest { Offset = 0, Limit = 100 };
        var wire = PluginJson.Serialize(new BlueprintBuildRequest { PlanetId = 104, BuildId = "build", Page = page });
        Assert.Contains("\"page\"", wire);
        var restored = PluginJson.Deserialize<BlueprintBuildRequest>(wire)!;
        Assert.Equal(0, restored.Page!.Offset); Assert.Equal(100, restored.Page.Limit);
    }

    [Fact]
    public void AutomaticLargePagesPartitionDetailedBlockersAndPreserveWholePowerReadiness()
    {
        const int total = 320;
        BlueprintBuildProgress Input()
        {
            var snapshot = Snapshot(total);
            snapshot.Blockers.Add("completed_object_changed_or_missing:319");
            snapshot.Site!.Blockers.AddRange(new[] { "native_translation_condition:7:TooSkew", "blueprint_internal_collision:7:319" });
            snapshot.Site.Power = new FoundryPowerAssessment
            {
                AllPlannedConsumersCovered = false, UncoveredObjectIndices = new List<int> { 6, 319 },
                Components = new List<FoundryPowerComponentBudget>
                {
                    new() { PlannedNodeIndices = new List<int> { 12 }, PlannedConsumerIndices = new List<int> { 20, 318 } },
                    new() { PlannedNodeIndices = new List<int> { 302 } },
                },
            };
            return snapshot;
        }
        Assert.Null(BlueprintProgressPagingPolicy.ForResponse(256));
        var first = Input();
        BlueprintProgressPagingPolicy.Apply(first, BlueprintProgressPagingPolicy.ForResponse(total)!);
        Assert.Equal(total, first.Page!.TotalObjects);
        Assert.Contains("additional_object_blockers_on_other_pages", first.Blockers);
        Assert.Contains("native_translation_condition:7:TooSkew", first.Site!.Blockers);
        Assert.DoesNotContain("blueprint_internal_collision:7:319", first.Site.Blockers);
        Assert.False(first.Site.Power!.AllPlannedConsumersCovered);
        Assert.Equal(new[] { 6 }, first.Site.Power.UncoveredObjectIndices);
        Assert.Equal(new[] { 20, 318 }, Assert.Single(first.Site.Power.Components).PlannedConsumerIndices);

        var last = Input();
        BlueprintProgressPagingPolicy.Apply(last, new BlueprintProgressPageRequest { Offset = 300, ExpectedStateHash = first.StateHash });
        Assert.Null(last.Page!.NextOffset);
        Assert.Equal("completed_object_changed_or_missing:319", Assert.Single(last.Blockers));
        Assert.Contains("blueprint_internal_collision:7:319", last.Site!.Blockers);
        Assert.Equal(319, Assert.Single(last.Site.Power!.UncoveredObjectIndices));
        Assert.Equal(302, Assert.Single(Assert.Single(last.Site.Power.Components).PlannedNodeIndices));
    }

    [Fact]
    public void LargeSyntheticRecordPageFitsTheExistingBridgeFrame()
    {
        const int total = 5000;
        var snapshot = new BlueprintBuildProgress
        {
            StateHash = "sha256:" + new string('a', 64),
            Objects = Enumerable.Range(0, total).Select(i => new BlueprintObjectProgress { Index = i }).ToList(),
            Site = new BlueprintSiteSnapshot
            {
                Objects = Enumerable.Range(0, total).Select(i => new BlueprintSiteObject
                    { Index = i, ItemId = 2101, Parameters = Enumerable.Repeat(32767, 128).ToArray() }).ToList(),
                Connections = Enumerable.Range(0, total - 1).Select(i => new BlueprintPlanConnection
                    { FromIndex = i, ToIndex = i + 1 }).ToList(),
            },
        };
        BlueprintProgressPagingPolicy.Apply(snapshot, new BlueprintProgressPageRequest
            { Offset = 4000, Limit = 100, ExpectedStateHash = snapshot.StateHash });
        Assert.Equal(total, snapshot.Page!.TotalObjects);
        Assert.True(Encoding.UTF8.GetByteCount(PluginJson.Serialize(snapshot)) < ProtocolConstants.DefaultMaxFrameBytes - 65536);
    }
}
