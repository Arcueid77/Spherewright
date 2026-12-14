using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Players;
using Spherewright.Plugin.Hosting;
using UnityEngine;

namespace Spherewright.Plugin.Game;

// Never serialized. Only the latest explicit player inspection can supply an offer.
internal sealed class NavigationOffer
{
    internal readonly string Challenge = Guid.NewGuid().ToString("N");
    internal readonly DateTimeOffset Expires = DateTimeOffset.UtcNow.AddSeconds(90);
    internal readonly string Session, PlayerHash;
    internal readonly int Planet;
    internal readonly long Inspection;
    internal readonly VectorLF3 Target;
    internal readonly PlayerNavigation Navigation;
    private readonly Player _player;
    private readonly PlayerController _controller;
    private readonly PlanetData _planet;
    private readonly GameData _world;
    private readonly bool _fly, _navigating;
    private readonly ENaviStage _stage;

    internal NavigationOffer(Player p, PlayerStateSnapshot state, long inspection)
    {
        Inspection = inspection;
        _player = p;
        _controller = p.controller;
        _world = GameMain.data;
        _planet = GameMain.localPlanet;
        Session = state.SessionId;
        Planet = state.PlanetId;
        PlayerHash = state.StateHash;
        Navigation = p.navigation;
        Target = Navigation.naviTarget;
        _fly = Navigation.useFly;
        _stage = Navigation.stage;
        _navigating = Navigation.navigating;
    }

    internal static bool Eligible(Player p, int planet) => planet > 0 && p.isAlive && p.planetId == planet
        && GameMain.localPlanet?.id == planet && ReferenceEquals(p.factory, GameMain.localPlanet.factory)
        && p.controller?.actionWalk is not null && p.currentOrder is null && p.orders?.orderCount == 0
        && p.movementState < EMovementState.Sail && !GameMain.data.guideRunning
        && p.navigation is { hasTask: true, useSail: false, useWarp: false } nav
        && nav.naviAstroId == planet && nav.naviTarget.sqrMagnitude is > 0 and < double.PositiveInfinity;

    internal bool Current(Player p) => DateTimeOffset.UtcNow <= Expires && ReferenceEquals(p, _player)
        && ReferenceEquals(p.controller, _controller) && ReferenceEquals(GameMain.data, _world)
        && ReferenceEquals(GameMain.localPlanet, _planet) && ReferenceEquals(p.navigation, Navigation)
        && Eligible(p, Planet) && Navigation.naviTarget.Equals(Target)
        && Navigation.useFly == _fly && Navigation.navigating == _navigating && Navigation.stage == _stage;

    internal static bool Released(PlayerNavigation nav) =>
        !nav.hasTask && !nav.navigating && !nav.useFly && !nav.useSail && !nav.useWarp
        && nav.stage == ENaviStage.None && nav.naviAstroId == 0 && nav.naviTarget.sqrMagnitude == 0d;
}

internal sealed partial class GameStateReader
{
    internal long NavigationInspection { get; private set; }
    internal NavigationOffer? LastNavigationOffer { get; private set; }
    internal void ConsumeNavigationOffer() => LastNavigationOffer = null;
}

internal sealed partial class NormalGameActionCoordinator
{
    private sealed partial class NormalActionPlanPayload
    {
        internal NavigationOffer? CancelNavigation { get; set; }
    }

    private bool CanCancel(NavigationOffer offer) => offer.Inspection == _reader.NavigationInspection
        && offer.Current(GameMain.mainPlayer)
        && NativeNavigationInputsIdle(GameMain.mainPlayer)
        && !_actions.ActiveValues.Any(a => !a.Terminal && (a.Plan.NativeNavigation is not null
            || (a.Plan.CancelNavigation is null && IsPlayerOrderAction(a.ActionKind))))
        && (_flightCheckpoints.VoyagerJourney is not { } journey || IsVoyagerJourneyClosed(journey));

    private GameCallResult<PreparedNormalAction> PrepareNavigationCancel(string? session, PrepareMoveRequest request)
    {
        if (!NavigationCancellationPolicy.Valid(request))
            return InvalidPlan("Ask for consent to stop the inspected task, then supply its challenge, target and player hash alone.");
        var common = ValidatePrepareCommon(session, request.PlanetId, request.StateHashVersion);
        if (common.Error is not null) return GameCallResult<PreparedNormalAction>.Failed(common.Error);
        var offer = _reader.LastNavigationOffer;
        if (offer is null || offer.Session != session || offer.Planet != request.PlanetId
            || offer.Challenge != request.CancelNavigationChallenge || offer.PlayerHash != request.ExpectedPlayerStateHash
            || !((Vector3)offer.Target).Equals(ToVector(request.Target)) || !CanCancel(offer))
            return StalePlan("The local navigation task or its owner changed. Inspect again and ask for fresh consent.");
        NativeCompatibility.RequireMethod(typeof(PlayerNavigation), "Abort", false, typeof(void));
        var hash = CanonicalStateHash.Combine("cancel-local-navigation-v1", offer.Session, offer.Planet,
            offer.PlayerHash, offer.Challenge);
        var payload = NormalActionPlanPayload.Move(offer.Session, offer.Planet, hash, offer.PlayerHash, (Vector3)offer.Target, 0, 0);
        payload.CancelNavigation = offer;
        var result = AddPreparedPlan(payload, common.Session!, 1, "Stop this exact native navigation only. No movement or descent order.");
        if (result.Value is { } prepared)
        {
            prepared.CancelNavigationChallenge = offer.Challenge;
            _reader.ConsumeNavigationOffer();
        }
        return result;
    }

    private sealed partial class ActionRecord
    {
        internal NavigationCancellationReadback? NavigationCancellationReadback { get; set; }
    }

    private void CancelNavigation(ActionRecord action, NavigationOffer offer)
    {
        if (!CanCancel(offer)) throw new StartCheckException("navigation_changed", "The native task changed before cancellation.");
        var nav = offer.Navigation;
        var receipt = new NavigationCancellationReadback
        {
            CapturedAtGameTick = GameMain.gameTick, TargetAstroId = nav.naviAstroId,
            Target = Snapshot((Vector3)offer.Target), WasNavigating = nav.navigating,
            UsedFlight = nav.useFly, PreviousStage = nav.stage.ToString(),
        };
        nav.Abort();
        if (!NavigationOffer.Released(nav) || GameMain.gameTick != receipt.CapturedAtGameTick
            || GameMain.mainPlayer.currentOrder is not null || GameMain.mainPlayer.orders?.orderCount != 0
            || !ReferenceEquals(GameMain.mainPlayer.navigation, nav))
            throw new StartCheckException("navigation_release", "DSP did not confirm release of the exact local task.");
        receipt.NativeTaskCleared = true;
        action.NavigationCancellationReadback = receipt;
        Complete(action, "Confirmed local navigation is idle. No movement or forced descent was issued.");
    }
}
