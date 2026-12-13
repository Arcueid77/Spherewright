using Spherewright.Bridge.Core.Safety;

namespace Spherewright.Plugin.Game;

// Pool indices start at zero and are reused. Bind the last survey to the live
// object, landing pose, drop lifetime, warning and native container generation.
internal sealed class GroundPickupOffer
{
    internal readonly string Hash;
    internal readonly int Index;
    internal readonly TrashContainer Container;
    internal readonly TrashObject Pile;
    internal readonly TrashData Data;
    private readonly Player _player;
    private readonly string _session;
    private readonly Array _objects, _data, _recycle;
    private readonly int _recycleCursor, _cursor;
    private readonly DateTimeOffset _expires = DateTimeOffset.UtcNow.AddSeconds(60);
    private readonly long _tick = GameMain.gameTick;

    internal GroundPickupOffer(TrashContainer c, int index, Player player, string session)
    {
        Index = index;
        Container = c;
        _objects = c.trashObjPool;
        _data = c.trashDataPool;
        _recycle = c.trashRecycle;
        _recycleCursor = c.trashRecycleCursor;
        _cursor = c.trashCursor;
        Pile = c.trashObjPool[index];
        Data = c.trashDataPool[index];
        _player = player;
        _session = session;
        Hash = CanonicalStateHash.Combine("ground-pile-v1", session, player.planetId, index, Pile.item,
            Pile.count, Pile.inc, Data.warningId, Guid.NewGuid().ToString("N"));
    }

    internal bool Current(Player player, string session)
    {
        var c = Container;
        if (DateTimeOffset.UtcNow > _expires || !ReferenceEquals(player, _player) || session != _session
            || !ReferenceEquals(GameMain.data?.trashSystem?.container, c) || !ReferenceEquals(_objects, c.trashObjPool)
            || !ReferenceEquals(_data, c.trashDataPool) || Index >= c.trashCursor
            || !ReferenceEquals(_recycle, c.trashRecycle) || c.trashCursor != _cursor || c.trashRecycleCursor != _recycleCursor
            || c.trashRecycle is null || c.trashRecycleCursor < 0 || c.trashRecycleCursor >= c.trashRecycle.Length
            || GameMain.localPlanet is not { } planet || player.planetId != planet.id || planet.astroId != Data.landPlanetId
            || !player.isAlive || player.position.magnitude - planet.realRadius >= 80f || Pile.item is <= 0 or 1099
            || Pile.count <= 0 || Pile.inc < 0 || Pile.inc > 10L * Pile.count
            || player.controller?.actionPick is not { canPick: true, picking: false, pickFilters: { } filters }
            || filters.TryGetValue(Pile.item, out var filter) && filter == 0) return false;
        var obj = c.trashObjPool[Index];
        var data = c.trashDataPool[Index];
        // Use the smaller native 50 m radius for explicit, individually selected local pickups.
        return HandTransferPolicy.SamePile(Pile.item, obj.item, Pile.count, obj.count, Pile.inc, obj.inc,
            _tick, Data.life, GameMain.gameTick, data.life, data.landPlanetId == Data.landPlanetId
                && data.warningId == Data.warningId && data.lPos.Equals(Data.lPos) && data.lRot.Equals(Data.lRot),
            obj.expire < 0 && (obj.rPos - player.position).sqrMagnitude < 2500
                && (data.lPos - player.position).sqrMagnitude < 2500);
    }
}
