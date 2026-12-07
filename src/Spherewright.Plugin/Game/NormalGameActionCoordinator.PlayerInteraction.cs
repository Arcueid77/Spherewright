using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Players;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private bool MatchesPlayerInteraction(string expectedHash, PlayerStateSnapshot current,
        out PassiveDriftMoveInspection? inspection)
    {
        inspection = null;
        var observed = _reader.LastPlayerInteractionInspection;
        if (GameMain.mainPlayer.currentOrder is not null || GameMain.mainPlayer.navigation.hasTask
            || GameMain.mainPlayer.navigation.navigating || observed is null
            || !observed.Allows(expectedHash, current, GameStateReader.PassiveDriftClockSeconds()))
            return expectedHash == current.StateHash;
        inspection = observed;
        return true;
    }

    private bool PlayerInteractionMatchesPlan(NormalActionPlanPayload plan, PlayerStateSnapshot current)
        => plan.PlayerInteractionInspection is { } inspection
            ? ReferenceEquals(inspection, _reader.LastPlayerInteractionInspection)
                && GameMain.mainPlayer.currentOrder is null && !GameMain.mainPlayer.navigation.hasTask
                && !GameMain.mainPlayer.navigation.navigating
                && inspection.Allows(inspection.StateHash, current, GameStateReader.PassiveDriftClockSeconds())
            : CanonicalStateHash.PlayerAction(current) == plan.PlayerStateHash;

    private static bool HasConflictingNativePlayerOrder(Player player) => player.currentOrder is not null
        || player.orders is null || player.orders.orderCount != 0
        || player.navigation is null || player.navigation.hasTask || player.navigation.navigating;

    private static bool CanStartOrdinaryMove(PlayerStateSnapshot player) =>
        OrdinaryActionInspection.CanMove(player, HasConflictingNativePlayerOrder(GameMain.mainPlayer), !LocalRawMovementInputIdle());

    private bool MatchesOrdinaryPlayerInspection(string requestedHash, PlayerStateSnapshot player, bool forUpgrade)
    {
        var inspection = _reader.LastOrdinaryActionInspection;
        return OrdinaryActionInspection.Matches(requestedHash,
            forUpgrade ? CanonicalStateHash.UpgradePlayer(player) : CanonicalStateHash.OrdinaryMove(player),
            player.StateHash, forUpgrade ? inspection?.UpgradeStateHash : inspection?.MoveStateHash,
            inspection, GameStateReader.PassiveDriftClockSeconds());
    }

    private bool MatchesPreparedOrdinaryMove(NormalActionPlanPayload plan, PlayerStateSnapshot current)
    {
        if (plan.PassiveDriftInspection is { } drift)
            return ReferenceEquals(drift, _reader.LastPassiveDriftMoveInspection)
                && GameMain.mainPlayer.currentOrder is null
                && drift.Allows(drift.StateHash, current, GameStateReader.PassiveDriftClockSeconds());

        return CanStartOrdinaryMove(current) && CanonicalStateHash.OrdinaryMove(current) == plan.PlayerStateHash;
    }

    private sealed partial class NormalActionPlanPayload
    {
        public PassiveDriftMoveInspection? PlayerInteractionInspection { get; set; }
    }
}
