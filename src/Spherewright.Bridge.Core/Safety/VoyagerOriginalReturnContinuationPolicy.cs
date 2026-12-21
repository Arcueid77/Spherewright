using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Players;

namespace Spherewright.Bridge.Core.Safety;

// A short wall-clock continuation of the exact original return. It never adds
// game ticks or replaces the original journey's resource/accounting limits.
public static class VoyagerOriginalReturnContinuationPolicy
{
    public const int MaximumWallSeconds = 3600;

    public static NativeResumeFailureSnapshot? WindowFailure(
        DateTimeOffset originalDeadlineUtc,
        DateTimeOffset proposedDeadlineUtc,
        DateTimeOffset nowUtc)
    {
        var e = new NativeResumeDecisionEvidence("original_return_continuation_window", null, nowUtc, true);
        e.Number("proposed_wall_seconds", (proposedDeadlineUtc - nowUtc).TotalSeconds);
        e.Number("original_wall_seconds", (originalDeadlineUtc - nowUtc).TotalSeconds);
        e.NotReached("old_window_expired", "new_window_utc", "new_window_open", "new_window_bounded");
        var checks = new (string Name, bool Value)[]
        {
            ("old_window_expired", originalDeadlineUtc != default && originalDeadlineUtc.Offset == TimeSpan.Zero
                && originalDeadlineUtc <= nowUtc),
            ("new_window_utc", proposedDeadlineUtc != default && proposedDeadlineUtc.Offset == TimeSpan.Zero),
            ("new_window_open", proposedDeadlineUtc > nowUtc),
            ("new_window_bounded", proposedDeadlineUtc > nowUtc
                && proposedDeadlineUtc - nowUtc <= TimeSpan.FromSeconds(MaximumWallSeconds)),
        };
        e.NotReached(checks.Select(c => c.Name).ToArray());
        foreach (var check in checks)
            if (!e.Require(check.Name, check.Value)) return e.Failure(BridgeErrorCodes.InvalidRequest);
        return null;
    }
}
