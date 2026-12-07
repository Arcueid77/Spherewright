using Spherewright.Contracts.Players;

namespace Spherewright.Bridge.Core.Safety;

// Only the last public inspection can translate its legacy player hash to an
// ordinary action binding. Native navigation and passive drift do not use it.
public sealed class OrdinaryActionInspection
{
    private const double LegacyInspectionSeconds = 2;

    public OrdinaryActionInspection(PlayerStateSnapshot snapshot, double observedAt)
    {
        StateHash = snapshot.StateHash;
        MoveStateHash = CanonicalStateHash.OrdinaryMove(snapshot);
        UpgradeStateHash = CanonicalStateHash.UpgradePlayer(snapshot);
        ObservedAt = observedAt;
    }

    public string StateHash { get; }
    public string MoveStateHash { get; }
    public string UpgradeStateHash { get; }
    public double ObservedAt { get; }

    public static bool Matches(string requested, string currentActionHash, string currentLegacyHash,
        string? inspectedActionHash, OrdinaryActionInspection? inspection, double now)
    {
        if (requested == currentActionHash || requested == currentLegacyHash) return true;
        return inspection is not null && now >= inspection.ObservedAt && now - inspection.ObservedAt <= LegacyInspectionSeconds
            && requested == inspection.StateHash && currentActionHash == inspectedActionHash;
    }

    public static bool CanMove(PlayerStateSnapshot player, bool conflictingOrder, bool manualMovement) =>
        player.IsAlive && player.IsOnPlanet && !player.IsSailing && !conflictingOrder && !manualMovement;

    public static bool CanUpgrade(PlayerStateSnapshot player, bool conflictingOrder, bool manualBuild) =>
        player.IsAlive && player.IsOnPlanet && player.MovementState == "Walk" && player.Speed >= 0 && player.Speed <= 0.1f
        && player.BuildArea > 0 && !float.IsInfinity(player.BuildArea) && !conflictingOrder && !manualBuild;
}
