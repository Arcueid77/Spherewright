using System;
using Spherewright.Plugin.Game;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class NativeResourceCursorContextTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NativeCheckSeesTheCandidateAndOriginalCursorIsRestored(bool nativeResult)
    {
        var cursor = "original";
        var accepted = NativeResourceCursorContext.Check(
            () => cursor, value => cursor = value, "candidate", () =>
            {
                Assert.Equal("candidate", cursor);
                return nativeResult;
            });

        Assert.Equal(nativeResult, accepted);
        Assert.Equal("original", cursor);
    }

    [Fact]
    public void OriginalCursorIsRestoredWhenNativeCheckThrows()
    {
        var cursor = "original";
        Assert.Throws<InvalidOperationException>(() => NativeResourceCursorContext.Check(
            () => cursor, value => cursor = value, "candidate",
            () => throw new InvalidOperationException("native check failed")));

        Assert.Equal("original", cursor);
    }
}
