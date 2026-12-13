using Spherewright.Bridge.Core.Snapshots;
using Spherewright.Contracts.Players;
using Spherewright.Contracts.Resources;

namespace Spherewright.Plugin.Game;

internal sealed partial class GameStateReader
{
    private readonly SnapshotPageStore<VeinGroupSnapshot> _groupSnapshots =
        new SnapshotPageStore<VeinGroupSnapshot>(TimeSpan.FromSeconds(60), 8);

    internal readonly Dictionary<int, GroundPickupOffer> PickupOffers = new();

    private GroundItemSurvey? ObserveGroundItems(Player player, float radius)
    {
        PickupOffers.Clear();
        var container = GameMain.data?.trashSystem?.container;
        if (container?.trashObjPool is null || container.trashDataPool is null
            || container.trashCursor is < 0 or > 65536 || container.trashCursor > container.trashObjPool.Length
            || container.trashCursor > container.trashDataPool.Length) return null;
        var survey = new GroundItemSurvey { Radius = radius };
        // Native trash IDs start at zero and can be recycled. Do not expose
        // them as persistent identities or treat in-flight drops as landed.
        for (var i = 0; i < container.trashCursor; i++)
        {
            var pile = container.trashObjPool[i];
            var data = container.trashDataPool[i];
            if (pile.item <= 0 || pile.count <= 0 || pile.expire >= 0 || data.landPlanetId != player.planetId) continue;
            var distance = (data.lPos - player.position).magnitude;
            if (!(distance <= radius)) continue;
            if (survey.Piles.Count == 64)
            {
                survey.Truncated = true;
                break;
            }
            var offer = new GroundPickupOffer(container, i, player, _sessions.SessionId!);
            if (offer.Current(player, _sessions.SessionId!)) PickupOffers.Add(i + 1, offer);
            survey.Piles.Add(new GroundItemObservation
            {
                PickupSelector = i + 1, PickupHash = PickupOffers.ContainsKey(i + 1) ? offer.Hash : null,
                ItemId = pile.item, Count = pile.count, Inc = pile.inc,
                Distance = distance, Position = CaptureVector(data.lPos),
            });
        }
        return survey;
    }

    private GameCallResult<ListResourceNodesResult> ListVeinGroups(PlanetFactory factory, ListResourceNodesRequest request)
    {
        if (request.Area is not null || request.ProductItemId is not null)
            return GameCallResult<ListResourceNodesResult>.Failed(InvalidRequest(
                "Vein groups use native unit directions, not individual node positions or yields.",
                "Filter groups by resourceType. Use kind=vein for area or product searches."));
        var type = NormalizeOptional(request.ResourceType);
        var filter = ComputeFilterHash($"groups|type={type ?? "*"}|limit={request.Limit}");
        SnapshotPage<VeinGroupSnapshot>? page;
        if (!string.IsNullOrWhiteSpace(request.Cursor))
        {
            if (_groupSnapshots.TryGetPage(request.Cursor, _sessions.SessionId!, factory.planetId, filter,
                request.Limit, out page) != SnapshotCursorStatus.Success || page is null)
                return GameCallResult<ListResourceNodesResult>.Failed(StaleCursor(
                    "The group cursor is expired or its original filters, planet or session changed."));
        }
        else
        {
            if (factory.veinGroups is not { Length: > 0 and <= 65536 } groups)
                return GameCallResult<ListResourceNodesResult>.Failed(NotReady("Native vein groups are unavailable."));
            var rows = new List<VeinGroupSnapshot>();
            for (var i = 1; i < groups.Length; i++)
            {
                var group = groups[i];
                if (group.count <= 0 || group.type == EVeinType.None) continue;
                var name = group.type.ToString();
                if (type is not null && !string.Equals(name, type, StringComparison.OrdinalIgnoreCase)) continue;
                rows.Add(new VeinGroupSnapshot
                {
                    GroupIndex = i, ResourceType = name, CenterDirection = CaptureVector(group.pos),
                    VeinCount = group.count, RemainingAmount = group.amount, CapturedAtGameTick = GameMain.gameTick,
                });
            }
            if (!_groupSnapshots.TryCreate(_sessions.SessionId!, factory.planetId, filter, rows, request.Limit, out page)
                || page is null) return GameCallResult<ListResourceNodesResult>.Failed(SnapshotCapacityExceeded("vein-group"));
        }
        return GameCallResult<ListResourceNodesResult>.Succeeded(new ListResourceNodesResult
        {
            SessionId = _sessions.SessionId!, PlanetId = factory.planetId, VeinGroups = page.Items.ToList(),
            CapturedAtGameTick = page.Items.Count == 0 ? GameMain.gameTick : page.Items[0].CapturedAtGameTick,
            SnapshotId = page.SnapshotId, SnapshotExpiresAtUtc = page.ExpiresAtUtc, NextCursor = page.NextCursor,
        });
    }
}
