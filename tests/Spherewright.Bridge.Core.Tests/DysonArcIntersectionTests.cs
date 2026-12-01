using System.Numerics;
using Spherewright.Bridge.Core.Celestial;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class DysonArcIntersectionTests
{
    [Fact]
    public void RejectsTheObservedCaphArcsThatUseOppositeIntersections()
    {
        var a = new Vector3(-1f, 0f, 0f);
        var b = new Vector3(-0.8660254f, -0.5f, 0f);
        var c = new Vector3(0.9159363f, 0.3101167f, 0.2547319f);
        var d = new Vector3(0.8659931f, 0.5f, -0.0074818f);

        Assert.False(IntersectAfterSideTests(a, b, c, d));
    }

    [Fact]
    public void RetainsAProperCrossingAtTheCommonIntersection()
    {
        var a = Vector3.Normalize(new Vector3(1f, 0.2f, 0f));
        var b = Vector3.Normalize(new Vector3(1f, -0.2f, 0f));
        var c = Vector3.Normalize(new Vector3(1f, 0f, 0.2f));
        var d = Vector3.Normalize(new Vector3(1f, 0f, -0.2f));

        Assert.True(IntersectAfterSideTests(a, b, c, d));
    }

    private static bool IntersectAfterSideTests(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        var ab = Vector3.Normalize(Vector3.Cross(a, b));
        var cd = Vector3.Normalize(Vector3.Cross(c, d));
        Assert.True(Vector3.Dot(a, cd) * Vector3.Dot(b, cd) < -1e-9);
        Assert.True(Vector3.Dot(c, ab) * Vector3.Dot(d, ab) < -1e-9);

        var intersection = Vector3.Cross(ab, cd);
        return DysonStructurePolicy.SelectsSameIntersection(
            Vector3.Dot(a + b, intersection), Vector3.Dot(c + d, intersection));
    }
}
