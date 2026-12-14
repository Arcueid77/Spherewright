using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Snapshots;
using Spherewright.Contracts.Factory;

namespace Spherewright.Plugin.Game;

internal sealed partial class GameStateReader
{
    private readonly SnapshotPageStore<FactoryProductionRow> _statPages = new(TimeSpan.FromSeconds(60), 8);
    private readonly SnapshotPageStore<LineKey> _linePages = new(TimeSpan.FromSeconds(60), 8);

    private sealed class LineKey
    {
        public int Id, Anchor, BeltCount, Cells;
        public long Tick;
    }

    private GameCallResult<ListFactoryEntitiesResult> ReadFactoryView(PlanetFactory f, ListFactoryEntitiesRequest request)
    {
        if (!FactoryViews.Valid(request))
            return GameCallResult<ListFactoryEntitiesResult>.Failed(InvalidRequest(
                "Invalid factory view or conflicting filters.", "Use production (optional itemId), belt-lines or prebuild-count alone."));
        var result = new ListFactoryEntitiesResult
        {
            SessionId = _sessions.SessionId!, PlanetId = f.planetId, View = request.View, CapturedAtGameTick = GameMain.gameTick,
        };
        if (request.View == FactoryViews.PrebuildCount)
        {
            if (f.prebuildPool is null || f.prebuildCursor < 1 || f.prebuildCursor > f.prebuildPool.Length)
                return Unavailable("The native prebuild pool is unavailable.");
            var count = 0;
            for (var i = 1; i < f.prebuildCursor; i++)
            {
                ref var entry = ref f.prebuildPool[i];
                if (entry.id == i && entry.protoId > 0 && !entry.isDestroyed) count++;
            }
            result.PrebuildCount = count;
            return GameCallResult<ListFactoryEntitiesResult>.Succeeded(result);
        }

        var filter = ComputeFilterHash($"{request.View}|{request.ItemId}|{request.Limit}");
        if (request.View == FactoryViews.Production)
        {
            List<FactoryProductionRow>? rows = null;
            if (string.IsNullOrWhiteSpace(request.Cursor))
            {
                if (request.ItemId is int selected)
                {
                    if (LDB.items.Select(selected) is null)
                        return GameCallResult<ListFactoryEntitiesResult>.Failed(InvalidRequest(
                            "Unknown production item.", "Use a known local item ID."));
                    result.SelectedItemStock = ObserveItemStock(f, selected, result.CapturedAtGameTick);
                    result.SelectedItemRateEstimate = EstimateRates(f, selected, result.CapturedAtGameTick);
                }
                var pool = GameMain.data?.statistics?.production?.factoryStatPool;
                if (pool is null || f.index < 0 || f.index >= pool.Length || pool[f.index] is not { } stats
                    || stats.productPool is null || stats.productIndices is null
                    || stats.productCursor < 1 || stats.productCursor > stats.productPool.Length)
                    return Unavailable("The local native statistics pool is unavailable.");
                rows = new();
                for (var i = 1; i < stats.productCursor; i++)
                {
                    var stat = stats.productPool[i];
                    if (stat is null || stat.itemId <= 0 || stat.itemId >= stats.productIndices.Length
                        || stats.productIndices[stat.itemId] != i) return Unavailable("Inconsistent production item index.");
                    if (request.ItemId is int item && stat.itemId != item) continue;
                    var windows = FactorySurveyPolicy.Windows(result.CapturedAtGameTick, stat.total);
                    if (windows is null) return Unavailable("Unsupported or invalid native production counters.");
                    var row = new FactoryProductionRow
                    {
                        ItemId = stat.itemId, CapturedAtGameTick = result.CapturedAtGameTick, Windows = windows,
                        PlayerPackageCount = GameMain.mainPlayer?.package?.GetItemCount(stat.itemId),
                    };
                    // The statistics UI refreshes these asynchronously. Never trigger that
                    // mutating recalculation for a survey or use these values as stock proof.
                    if (stat.detailedStorageCounts is { Length: 5 } stock && stock.All(n => n >= 0)
                        && stat.refProductSpeed >= 0 && stat.refProductSpeed < float.PositiveInfinity
                        && stat.refConsumeSpeed >= 0 && stat.refConsumeSpeed < float.PositiveInfinity)
                        row.NativeUiCache = new CachedStatisticsExtras
                        {
                            ReferenceProductionPerMinute = stat.refProductSpeed, ReferenceConsumptionPerMinute = stat.refConsumeSpeed,
                            Storage = stock[(int)EDetailedStorageCountType.Storage], Stations = stock[(int)EDetailedStorageCountType.LogisticsStorage],
                            Belts = stock[(int)EDetailedStorageCountType.Path], Other = stock[(int)EDetailedStorageCountType.Other],
                        };
                    rows.Add(row);
                }
            }
            if (!Page(_statPages, rows, request.Limit, out var page)) return PageError(rows is null);
            result.Production = page!.Items.ToList();
            if (page.Items.Count > 0) result.CapturedAtGameTick = page.Items[0].CapturedAtGameTick;
        }
        else
        {
            var traffic = f.cargoTraffic;
            if (traffic?.pathPool is null || traffic.beltPool is null || traffic.pathCursor < 1
                || traffic.pathCursor > traffic.pathPool.Length || traffic.beltCursor > traffic.beltPool.Length)
                return Unavailable("Native belt topology is unavailable.");
            List<LineKey>? keys = null;
            if (string.IsNullOrWhiteSpace(request.Cursor))
            {
                keys = new();
                for (var i = 1; i < traffic.pathCursor; i++)
                {
                    var line = traffic.pathPool[i];
                    if (line is null || line.id == 0) continue;
                    if (line.id != i || line.belts is not { Count: > 0 }) return Unavailable("Inconsistent belt path identity.");
                    keys.Add(new LineKey { Id = i, Anchor = line.belts[0], Cells = line.pathLength,
                        BeltCount = line.belts.Count, Tick = result.CapturedAtGameTick });
                }
            }
            // Freeze membership, then sample the cargo for only this bounded page.
            if (!Page(_linePages, keys, Math.Min(8, request.Limit), out var page)) return PageError(keys is null);
            result.BeltLines = new();
            if (page!.Items.Count > 0) result.CapturedAtGameTick = page.Items[0].Tick;
            var budget = new MaterialInventoryCutPolicy();
            foreach (var key in page.Items)
            {
                var row = new BeltLineRow { PathId = key.Id };
                result.BeltLines.Add(row);
                if (key.Id >= traffic.pathCursor || traffic.pathPool[key.Id] is not { } path || path.id != key.Id
                    || path.belts?.Count != key.BeltCount || path.pathLength != key.Cells || path.belts[0] != key.Anchor
                    || key.Anchor <= 0 || key.Anchor >= traffic.beltCursor || traffic.beltPool[key.Anchor].segPathId != key.Id)
                { row.UnavailableReason = "path_changed"; continue; }
                var entityId = traffic.beltPool[key.Anchor].entityId;
                var captured = new Dictionary<int, MaterialCargoPathSnapshot>();
                string? reason = null;
                if (entityId <= 0 || entityId >= f.entityCursor || entityId >= f.entityPool.Length
                    || !TryCaptureMaterialCargoPath(f, entityId, budget, captured, out reason)
                    || !captured.TryGetValue(key.Id, out var line))
                { row.UnavailableReason = reason ?? "path_unverified"; continue; }
                var ordered = FactorySurveyPolicy.OrderBelts(path.belts.Select(id =>
                    (traffic.beltPool[id].entityId, traffic.beltPool[id].segIndex)));
                if (ordered is null || !ordered.OrderBy(id => id).SequenceEqual(line.BeltObjectIds))
                { row.UnavailableReason = "ambiguous_belt_order"; continue; }
                line.BeltObjectIds = ordered;
                row.Line = line;
                var members = new HashSet<int>(ordered);
                row.FirstBeltExternalConnections = External(ordered[0]);
                row.LastBeltExternalConnections = External(ordered[ordered.Count - 1]);

                List<FactoryConnectionSnapshot> External(int id)
                {
                    var connections = new List<FactoryConnectionSnapshot>();
                    CaptureConnections(f, id, connections);
                    return connections.Where(c => !members.Contains(c.OtherObjectId)).ToList();
                }
            }
        }
        return GameCallResult<ListFactoryEntitiesResult>.Succeeded(result);

        bool Page<T>(SnapshotPageStore<T> store, List<T>? rows, int limit, out SnapshotPage<T>? page)
        {
            var ok = rows is not null
                ? store.TryCreate(result.SessionId, f.planetId, filter, rows, limit, out page)
                : store.TryGetPage(request.Cursor!, result.SessionId, f.planetId, filter, limit, out page) == SnapshotCursorStatus.Success;
            if (!ok || page is null) return false;
            result.SnapshotId = page.SnapshotId;
            result.SnapshotExpiresAtUtc = page.ExpiresAtUtc;
            result.NextCursor = page.NextCursor;
            return true;
        }
        GameCallResult<ListFactoryEntitiesResult> PageError(bool cursor) =>
            GameCallResult<ListFactoryEntitiesResult>.Failed(cursor ? StaleCursor("The factory view, session, planet or limit changed or expired.")
                : SnapshotCapacityExceeded("factory view"));
        GameCallResult<ListFactoryEntitiesResult> Unavailable(string reason) =>
            GameCallResult<ListFactoryEntitiesResult>.Failed(NotReady(reason));
    }
}
