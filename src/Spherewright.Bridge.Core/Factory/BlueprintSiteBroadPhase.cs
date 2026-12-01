namespace Spherewright.Bridge.Core.Factory;

/// <summary>Conservative sphere rejection only; an overlap still needs the native collider checks.</summary>
public static class BlueprintSiteBroadPhase
{
    public static bool MayOverlap(double centreDistanceSquared, double siteRadius, double existingRadius)
    {
        // Invalid or unavailable bounds must never be interpreted as empty space.
        if (double.IsNaN(centreDistanceSquared) || double.IsInfinity(centreDistanceSquared)
            || double.IsNaN(siteRadius) || double.IsInfinity(siteRadius)
            || double.IsNaN(existingRadius) || double.IsInfinity(existingRadius)
            || centreDistanceSquared < 0 || siteRadius < 0 || existingRadius < 0)
            return true;
        var radius = siteRadius + existingRadius + 1d;
        return double.IsInfinity(radius) || centreDistanceSquared <= radius * radius;
    }
}
