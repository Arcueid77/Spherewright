using Spherewright.Bridge.Core.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class BlueprintSiteBroadPhaseTests
{
    [Fact]
    public void TouchingOrNearbyBoundsAlwaysReachTheDetailedCheck()
    {
        // Every possible pair of touching bounding spheres must survive the
        // broad phase, including at the exact boundary and large radii.
        foreach (var site in new[] { 0d, 1d, 64d, 250d })
        foreach (var existing in new[] { 0d, 1d, 7d, 200d })
        {
            var touching = site + existing;
            Assert.True(BlueprintSiteBroadPhase.MayOverlap(touching * touching, site, existing));
            Assert.True(BlueprintSiteBroadPhase.MayOverlap((touching + 0.5) * (touching + 0.5), site, existing));
            Assert.False(BlueprintSiteBroadPhase.MayOverlap((touching + 1.01) * (touching + 1.01), site, existing));
        }
    }

    [Fact]
    public void UnavailableOrInvalidBoundsFailOpen()
    {
        foreach (var bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1d })
        {
            Assert.True(BlueprintSiteBroadPhase.MayOverlap(bad, 3, 4));
            Assert.True(BlueprintSiteBroadPhase.MayOverlap(100, bad, 4));
            Assert.True(BlueprintSiteBroadPhase.MayOverlap(100, 3, bad));
        }
    }

    [Fact]
    public void DiscardedAreasCannotContainAnObservedColliderOrCentreContact()
    {
        var random = new Random(7813);
        var rejected = 0;
        for (var sample = 0; sample < 20000; sample++)
        {
            var preview = Point(30);
            var previewRadius = random.NextDouble() * 4;
            var origin = Point(100);
            var localOffset = Point(4);
            var existingRadius = random.NextDouble() * 4;
            var existingCentre = origin + localOffset;
            var previewReach = preview.Length() + Math.Max(1, previewRadius);
            var existingReach = localOffset.Length() + existingRadius;
            var mayOverlap = BlueprintSiteBroadPhase.MayOverlap(origin.LengthSquared(), previewReach, existingReach);
            if (!mayOverlap) rejected++;

            var colliderTouch = System.Numerics.Vector3.Distance(preview, existingCentre) <= previewRadius + existingRadius;
            var nativeCentreCover = System.Numerics.Vector3.Distance(preview, origin) <= 1;
            if (colliderTouch || nativeCentreCover) Assert.True(mayOverlap);
        }
        Assert.True(rejected > 1000); // The bound must actually remove distant work.

        System.Numerics.Vector3 Point(float extent) => new(
            (float)((random.NextDouble() * 2 - 1) * extent),
            (float)((random.NextDouble() * 2 - 1) * extent),
            (float)((random.NextDouble() * 2 - 1) * extent));
    }
}
