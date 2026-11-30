using Spherewright.Contracts.Celestial;

namespace Spherewright.Bridge.Core.Celestial;

// The game thread captures one complete, bounded layer before any page is
// exposed. Pages are immutable views of that one tick, not repeated scans.
public static class DysonLayerPagingPolicy
{
    public const int MaximumObjects = 8192;
    public const int MaximumBoundaryNodes = 32768;
    public const int MaximumPageSize = 100;

    public static bool ConfirmsPage(DysonLayerPageRequest? request, DysonLayerPageSnapshot? page,
        string sessionId, int planetId, int layerId)
    {
        if (request is null || request.Limit < 1 || request.Limit > MaximumPageSize || page is null
            || !page.CompleteNativeCapture || page.SessionId != sessionId || page.PlanetId != planetId
            || page.LayerId != layerId || page.StarId <= 0 || page.CapturedAtGameTick < 0
            || double.IsNaN(page.OrbitRadius) || double.IsInfinity(page.OrbitRadius) || page.OrbitRadius <= 0
            || string.IsNullOrEmpty(page.SnapshotId) || page.SnapshotId.Length > 128
            || page.DesignStateHash is not { Length: 71 } || !page.DesignStateHash.StartsWith("sha256:", StringComparison.Ordinal)
            || page.PageCount < 1 || page.PageIndex < 0 || page.PageIndex >= page.PageCount
            || page.TotalNodes < 0 || page.TotalFrames < 0 || page.TotalShells < 0
            || (long)page.TotalNodes + page.TotalFrames + page.TotalShells > MaximumObjects
            || page.Nodes is null || page.Frames is null || page.Shells is null
            || page.Nodes.Any(x => x is null || x.NodeId <= 0) || page.Nodes.Select(x => x.NodeId).Distinct().Count() != page.Nodes.Count
            || page.Frames.Any(x => x is null || x.FrameId <= 0) || page.Frames.Select(x => x.FrameId).Distinct().Count() != page.Frames.Count
            || page.Shells.Any(x => x is null || x.ShellId <= 0) || page.Shells.Select(x => x.ShellId).Distinct().Count() != page.Shells.Count) return false;
        var total = page.TotalNodes + page.TotalFrames + page.TotalShells;
        var count = page.Nodes.Count + page.Frames.Count + page.Shells.Count;
        var expectedPages = Math.Max(1, (total + request.Limit - 1) / request.Limit);
        if (page.PageCount != expectedPages || page.PageIndex >= expectedPages) return false;
        var expectedCount = Math.Min(request.Limit, Math.Max(0, total - page.PageIndex * request.Limit));
        return count == expectedCount
            && (string.IsNullOrEmpty(request.Cursor) == (page.PageIndex == 0))
            && (string.IsNullOrEmpty(page.NextCursor) == (page.PageIndex == page.PageCount - 1))
            && (page.NextCursor?.Length ?? 0) <= 128;
    }

    public static List<DysonLayerPageSnapshot>? Create(DysonStateSnapshot? source, int limit)
    {
        if (source is null || limit < 1 || limit > MaximumPageSize || string.IsNullOrEmpty(source.SessionId)
            || source.PlanetId <= 0 || source.StarId <= 0 || source.CapturedAtGameTick < 0
            || !source.SphereAvailable || !source.NativeBindingVerified || !source.StructureCoverageComplete
            || !DysonObservationPolicy.ValidPagedLayer(source, MaximumObjects, MaximumBoundaryNodes)) return null;
        var layer = source.Layers[0];
        var nodes = layer.Nodes.OrderBy(x => x.NodeId).Select(x => new DysonNodeSnapshot
        {
            NodeId = x.NodeId, PrototypeId = x.PrototypeId,
            Position = new() { X = x.Position.X, Y = x.Position.Y, Z = x.Position.Z },
            StructurePoints = x.StructurePoints, MaximumStructurePoints = x.MaximumStructurePoints,
            OrderedStructurePoints = x.OrderedStructurePoints, OrderedCellPoints = x.OrderedCellPoints,
        }).ToArray();
        var frames = layer.Frames.OrderBy(x => x.FrameId).Select(x => new DysonFrameSnapshot
        {
            FrameId = x.FrameId, PrototypeId = x.PrototypeId, NodeAId = x.NodeAId, NodeBId = x.NodeBId,
            Euler = x.Euler, StructurePointsA = x.StructurePointsA, StructurePointsB = x.StructurePointsB,
            MaximumStructurePoints = x.MaximumStructurePoints,
        }).ToArray();
        var shells = layer.Shells.OrderBy(x => x.ShellId).Select(x => new DysonShellSnapshot
        {
            ShellId = x.ShellId, PrototypeId = x.PrototypeId, NodeIds = x.NodeIds.ToList(), FrameIds = x.FrameIds.ToList(),
            CellPoints = x.CellPoints, MaximumCellPoints = x.MaximumCellPoints,
        }).ToArray();
        var total = nodes.Length + frames.Length + shells.Length;
        var pageCount = Math.Max(1, (total + limit - 1) / limit);
        var hash = DysonObservationPolicy.DesignHash(source);
        var pages = Enumerable.Range(0, pageCount).Select(index => new DysonLayerPageSnapshot
        {
            SessionId = source.SessionId, PlanetId = source.PlanetId, StarId = source.StarId,
            LayerId = layer.LayerId, CapturedAtGameTick = source.CapturedAtGameTick, OrbitRadius = layer.OrbitRadius,
            OrbitRotation = new() { X = layer.OrbitRotation.X, Y = layer.OrbitRotation.Y,
                Z = layer.OrbitRotation.Z, W = layer.OrbitRotation.W }, DesignStateHash = hash, CompleteNativeCapture = true,
            PageIndex = index, PageCount = pageCount, TotalNodes = nodes.Length, TotalFrames = frames.Length,
            TotalShells = shells.Length,
        }).ToList();
        var ordinal = 0;
        foreach (var node in nodes) pages[ordinal++ / limit].Nodes.Add(node);
        foreach (var frame in frames) pages[ordinal++ / limit].Frames.Add(frame);
        foreach (var shell in shells) pages[ordinal++ / limit].Shells.Add(shell);
        return pages;
    }
}
