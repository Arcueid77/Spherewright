using Spherewright.Bridge.Core.Progression;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class NativePrototypeCoveragePolicyTests
{
    [Fact]
    public void CompleteIdentityInventoryRequiresMatchingCapturedIds()
    {
        var result = NativePrototypeCoveragePolicy.Capture(3, new int?[] { 3, 1, 2 }, new[] { 1, 2, 3 }, true);
        Assert.True(result.CoverageComplete);
        Assert.Equal(3, result.DeclaredPrototypeCount);
        Assert.Equal(3, result.CapturedEntryCount);
        Assert.Empty(result.CoverageIssues);
    }

    [Fact]
    public void MissingDuplicateOrUnmatchedIdsNeverBecomeCompleteCoverage()
    {
        foreach (var result in new[]
        {
            NativePrototypeCoveragePolicy.Capture(3, new int?[] { 1, null, 3 }, new[] { 1, 3 }, true),
            NativePrototypeCoveragePolicy.Capture(3, new int?[] { 1, 1, 3 }, new[] { 1, 2, 3 }, true),
            NativePrototypeCoveragePolicy.Capture(3, new int?[] { 1, 2, 3 }, new[] { 1, 2, 4 }, true),
            NativePrototypeCoveragePolicy.Capture(3, new int?[] { 1, 2, 3 }, new[] { 1, 2, 2 }, true),
            NativePrototypeCoveragePolicy.Capture(3, new int?[] { 1, 2, 3 }, new[] { 1, 2, 3 }, false),
            NativePrototypeCoveragePolicy.Capture(4097, null, Array.Empty<int>(), false),
        })
        {
            Assert.False(result.CoverageComplete);
            Assert.NotEmpty(result.CoverageIssues);
        }
    }
}
