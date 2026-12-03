using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Sessions;

namespace Spherewright.Plugin.Game;

// Main-thread, read-only copy of the FPSController values in the exact
// supported native build. The game's smoothed counters can lag during pauses
// and are not a wall-clock throughput or whole-frame acceptance measurement.
internal static class GameRuntimePerformanceReader
{
    public static SessionPerformanceSnapshot? Capture(string nativeVersion)
    {
        if (!string.Equals(nativeVersion, OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion, StringComparison.Ordinal))
            return null;
        try
        {
            return CaptureCurrentNative();
        }
        catch (Exception exception) when (exception is MissingMemberException || exception is TypeLoadException)
        {
            return null;
        }
    }

    private static SessionPerformanceSnapshot? CaptureCurrentNative()
    {
        var currentFrames = PositiveFinite(FPSController.currentFPS);
        var averageFrames = PositiveFinite(FPSController.averageFPS);
        var currentUpdates = PositiveFinite(FPSController.currentUPS);
        var averageUpdates = PositiveFinite(FPSController.averageUPS);
        // The controller's default target and vSync fields are not proof that
        // the game has initialized its performance counters or applied options.
        if (currentFrames is null && averageFrames is null && currentUpdates is null && averageUpdates is null)
            return null;
        return new SessionPerformanceSnapshot
        {
            CurrentFramesPerSecond = currentFrames,
            AverageFramesPerSecond = averageFrames,
            CurrentUpdatesPerSecond = currentUpdates,
            AverageUpdatesPerSecond = averageUpdates,
            ConfiguredFramesPerSecond = PositiveFinite(FPSController.targetFPS),
            VerticalSynchronizationEnabled = FPSController.vSync,
        };
    }

    private static double? PositiveFinite(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value) && value > 0 ? value : null;
}
