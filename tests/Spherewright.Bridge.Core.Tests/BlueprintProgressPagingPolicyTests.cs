using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Factory;
using Spherewright.Plugin.Transport;
using Spherewright.Contracts.Protocol;
using System.Text;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class BlueprintProgressPagingPolicyTests
{
    private static BlueprintBuildProgress Snapshot() => new()
    {
        StateHash = "sha256:" + new string('a', 64), CompletedCount = 73,
        Objects = Enumerable.Range(0, 150).Select(i => new BlueprintObjectProgress { Index = i }).ToList(),
        Site = new BlueprintSiteSnapshot
        {
            Objects = Enumerable.Range(0, 150).Select(i => new BlueprintSiteObject { Index = i, ItemId = 2001 }).ToList(),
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
    public void LargeSyntheticRecordPageFitsTheExistingBridgeFrame()
    {
        // Paging only: the current reader, assessment and construction limits remain unchanged.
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
