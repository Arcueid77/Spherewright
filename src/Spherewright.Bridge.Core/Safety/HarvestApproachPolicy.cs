namespace Spherewright.Bridge.Core.Safety;

public static class HarvestApproachPolicy
{
    public static float? StandingDistance(float? resourceRadius, float? playerBodyRadius)
    {
        // Native raycast uses a one-metre diameter when a resource prototype is unavailable.
        var radius = resourceRadius ?? 0.5f;
        if (playerBodyRadius is not { } body || !IsValidRadius(radius) || !IsValidRadius(body))
        {
            return null;
        }

        var distance = radius + body + 0.6f;
        return float.IsInfinity(distance) ? null : distance;
    }

    private static bool IsValidRadius(float radius) => radius >= 0 && !float.IsInfinity(radius);
}
