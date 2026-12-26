using Spherewright.Contracts.Actions;

namespace Spherewright.Bridge.Core.Safety;

public static class NavigationCancellationPolicy
{
    public static bool Valid(PrepareMoveRequest r) => r.UserConfirmedInConversation
        && Guid.TryParseExact(r.CancelNavigationChallenge, "N", out _)
        && !r.UseNativeNavigation && !r.PreviewWalkingRoute && !r.AllowPassiveDrift
        && r.NativeNavigationMaximumGameTicks is null
        && r.ExpectedWalkingGeometryHash is null && r.WalkingPreviewPoints is null
        && r.ArrivalTolerance == 0f && r.PlanetId > 0 && !string.IsNullOrWhiteSpace(r.ExpectedPlayerStateHash)
        && r.Target is { } t && Finite(t.X) && Finite(t.Y) && Finite(t.Z)
        && (t.X != 0 || t.Y != 0 || t.Z != 0);

    public static bool Matches(PrepareMoveRequest r, PreparedNormalAction? p) =>
        Valid(r) && p is { Prepared: true, ActionKind: NormalActionKinds.Move, NativeSurfaceNavigation: null }
        && !string.IsNullOrWhiteSpace(p.PlanToken) && !string.IsNullOrWhiteSpace(p.ExpectedStateHash)
        && p.CancelNavigationChallenge == r.CancelNavigationChallenge;

    private static bool Finite(float n) => !float.IsNaN(n) && !float.IsInfinity(n);
}
