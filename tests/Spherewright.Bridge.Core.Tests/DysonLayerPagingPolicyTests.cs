using Spherewright.Bridge.Core.Celestial;
using Spherewright.Bridge.Core.Snapshots;
using Spherewright.Contracts.Celestial;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class DysonLayerPagingPolicyTests
{
    private static DysonStateSnapshot Large()
    {
        var layer = new DysonLayerSnapshot { LayerId = 1, OrbitRadius = 8000,
            OrbitRotation = new QuaternionSnapshot { W = 1 } };
        for (var i = 1; i <= 300; i++)
            layer.Nodes.Add(new DysonNodeSnapshot { NodeId = i, PrototypeId = 1,
                Position = new Vector3Snapshot { X = i, Y = 1, Z = 1 }, MaximumStructurePoints = 10, StructurePoints = 10 });
        for (var i = 1; i <= 299; i++)
            layer.Frames.Add(new DysonFrameSnapshot { FrameId = i, PrototypeId = 1,
                NodeAId = i, NodeBId = i + 1, MaximumStructurePoints = 10, StructurePointsA = 4, StructurePointsB = 6 });
        return new DysonStateSnapshot { SessionId = "owned", PlanetId = 402, StarId = 4, SelectedLayerId = 1,
            CapturedAtGameTick = 1234, SphereAvailable = true, NativeBindingVerified = true,
            StructureCoverageComplete = true, Layers = new() { layer } };
    }

    [Fact]
    public void LargerThanSingleReadIsCopiedIntoOneConsistentCompleteSnapshot()
    {
        var source = Large();
        var pages = DysonLayerPagingPolicy.Create(source, 64)!;
        Assert.Equal(10, pages.Count);
        Assert.All(pages, page =>
        {
            Assert.True(page.CompleteNativeCapture);
            Assert.Equal(1234, page.CapturedAtGameTick);
            Assert.Equal(300, page.TotalNodes);
            Assert.Equal(299, page.TotalFrames);
            Assert.Equal(pages[0].DesignStateHash, page.DesignStateHash);
        });
        Assert.Equal(Enumerable.Range(0, 10), pages.Select(page => page.PageIndex));
        Assert.Equal(300, pages.SelectMany(page => page.Nodes).Select(node => node.NodeId).Distinct().Count());
        Assert.Equal(299, pages.SelectMany(page => page.Frames).Select(frame => frame.FrameId).Distinct().Count());
        Assert.All(pages, page => Assert.InRange(page.Nodes.Count + page.Frames.Count + page.Shells.Count, 0, 64));
        source.Layers[0].Nodes[0].StructurePoints = 0;
        source.Layers[0].Nodes[0].Position.X = 9999;
        Assert.Equal(10, pages[0].Nodes[0].StructurePoints);
        Assert.Equal(1, pages[0].Nodes[0].Position.X);
    }

    [Fact]
    public void InvalidOrTruncatedNativeCaptureNeverProducesCompletePages()
    {
        var source = Large();
        source.StructureCoverageComplete = false;
        Assert.Null(DysonLayerPagingPolicy.Create(source, 64));
        source.StructureCoverageComplete = true; source.Layers[0].Frames[0].NodeBId = 999;
        Assert.Null(DysonLayerPagingPolicy.Create(source, 64));
        source = Large(); source.Layers[0].Nodes[1].NodeId = source.Layers[0].Nodes[0].NodeId;
        Assert.Null(DysonLayerPagingPolicy.Create(source, 64));
        Assert.Null(DysonLayerPagingPolicy.Create(Large(), 101));
        Assert.Null(DysonLayerPagingPolicy.Create(Large(), 0));
    }

    [Fact]
    public void FullDeclaredObjectBoundPagesWithoutDroppingOrRepeatingIds()
    {
        var source = Large(); var layer = source.Layers[0];
        layer.Nodes.Clear(); layer.Frames.Clear();
        for (var i = 1; i <= DysonLayerPagingPolicy.MaximumObjects; i++)
            layer.Nodes.Add(new DysonNodeSnapshot { NodeId = i, Position = new Vector3Snapshot { X = i, Y = 1 },
                MaximumStructurePoints = 1 });
        var pages = DysonLayerPagingPolicy.Create(source, 100)!;
        Assert.Equal(82, pages.Count);
        Assert.Equal(DysonLayerPagingPolicy.MaximumObjects, pages.SelectMany(page => page.Nodes).Select(node => node.NodeId).Distinct().Count());
        layer.Nodes.Add(new DysonNodeSnapshot { NodeId = 9000, Position = new Vector3Snapshot { X = 1 }, MaximumStructurePoints = 1 });
        Assert.Null(DysonLayerPagingPolicy.Create(source, 100));
    }

    [Fact]
    public void CursorSequenceKeepsOneCaptureAndRejectsDifferentBindings()
    {
        var chunks = DysonLayerPagingPolicy.Create(Large(), 64)!;
        var store = new SnapshotPageStore<DysonLayerPageSnapshot>(TimeSpan.FromMinutes(2), 4);
        Assert.True(store.TryCreate("owned", 402, "layer-1-size-64", chunks, 1, out var page));
        var id = page!.SnapshotId; var cursor = page.NextCursor;
        var seen = new List<DysonLayerPageSnapshot> { Assert.Single(page.Items) };
        Assert.NotNull(cursor);
        Assert.Equal(SnapshotCursorStatus.Stale, store.TryGetPage(cursor, "other", 402, "layer-1-size-64", 1, out _));
        Assert.Equal(SnapshotCursorStatus.Stale, store.TryGetPage(cursor, "owned", 402, "layer-2-size-64", 1, out _));
        while (cursor is not null)
        {
            Assert.Equal(SnapshotCursorStatus.Success, store.TryGetPage(cursor, "owned", 402, "layer-1-size-64", 1, out page));
            Assert.Equal(id, page!.SnapshotId);
            seen.Add(Assert.Single(page.Items));
            cursor = page.NextCursor;
        }
        Assert.Equal(chunks.Count, seen.Count);
        Assert.Equal(300, seen.SelectMany(x => x.Nodes).Select(x => x.NodeId).Distinct().Count());
        Assert.All(seen, x => Assert.Equal(1234, x.CapturedAtGameTick));
    }
}
