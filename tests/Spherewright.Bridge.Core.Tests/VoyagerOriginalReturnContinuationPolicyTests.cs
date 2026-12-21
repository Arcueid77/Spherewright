using Spherewright.Bridge.Core.Safety;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class VoyagerOriginalReturnContinuationPolicyTests
{
    [Fact]
    public void AllowsOnlyFreshUtcDeadlineAfterOriginalExpiryAndWithinOneHour()
    {
        var now = new DateTimeOffset(2026, 12, 21, 3, 0, 0, TimeSpan.Zero);
        var expired = now.AddMinutes(-1);

        Assert.Null(VoyagerOriginalReturnContinuationPolicy.WindowFailure(expired, now.AddHours(1), now));
        Assert.NotNull(VoyagerOriginalReturnContinuationPolicy.WindowFailure(expired, now, now));
        Assert.NotNull(VoyagerOriginalReturnContinuationPolicy.WindowFailure(expired, now.AddHours(1).AddTicks(1), now));
        Assert.NotNull(VoyagerOriginalReturnContinuationPolicy.WindowFailure(now.AddTicks(1), now.AddMinutes(30), now));
        Assert.NotNull(VoyagerOriginalReturnContinuationPolicy.WindowFailure(expired,
            now.AddMinutes(30).ToOffset(TimeSpan.FromHours(8)), now));
    }

    [Fact]
    public void RejectsMissingOrFutureOriginalDeadline()
    {
        var now = new DateTimeOffset(2026, 12, 21, 3, 0, 0, TimeSpan.Zero);
        Assert.NotNull(VoyagerOriginalReturnContinuationPolicy.WindowFailure(default, now.AddMinutes(30), now));
        Assert.NotNull(VoyagerOriginalReturnContinuationPolicy.WindowFailure(now.AddMinutes(1), now.AddMinutes(30), now));
    }
}
