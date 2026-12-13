using Spherewright.Bridge.Core.Safety;
using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Sessions;

namespace Spherewright.Plugin.Game;

// Main-thread, read-only copy of the FPSController values on supported builds
// or a locally admitted trial. The game's smoothed counters can lag during pauses
// and are not a wall-clock throughput or whole-frame acceptance measurement.
internal static class GameRuntimePerformanceReader
{
    public static SessionPerformanceSnapshot? Capture(string nativeVersion, string? sessionId, int? planetId,
        GameVersionAdmission? admission = null) => Capture(nativeVersion, sessionId, planetId, admission, out _);

    public static SessionPerformanceSnapshot? Capture(string nativeVersion, string? sessionId, int? planetId,
        GameVersionAdmission? admission, out string? unavailableReason)
    {
        unavailableReason = null;
        if (nativeVersion != OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion
            && !(admission?.IsTrial == true && admission.GameVersion == nativeVersion))
            return null;
        try
        {
            var sample = CaptureCurrentNative(nativeVersion, sessionId, planetId);
            if (sample is not null && admission?.IsTrial == true
                && typeof(FPSController).GetField("vSync") is not { IsStatic: true, IsInitOnly: false, IsLiteral: false })
            {
                sample.ConfigurationStateHash = null;
                sample.ConfigurationStateHashVersion = null;
                unavailableReason = "FPSController.vSync cannot be confirmed writable. Session vSync changes are blocked.";
            }
            return sample;
        }
        catch (Exception exception) when (exception is MissingMemberException || exception is TypeLoadException)
        {
            unavailableReason = "DSP performance interface unavailable. " + exception.Message;
            return null;
        }
    }

    private static SessionPerformanceSnapshot? CaptureCurrentNative(string nativeVersion, string? sessionId, int? planetId)
    {
        var currentFrames = PositiveFinite(FPSController.currentFPS);
        var averageFrames = PositiveFinite(FPSController.averageFPS);
        var currentUpdates = PositiveFinite(FPSController.currentUPS);
        var averageUpdates = PositiveFinite(FPSController.averageUPS);
        // The controller's default target and vSync fields are not proof that
        // the game has initialized its performance counters or applied options.
        if (currentFrames is null && averageFrames is null && currentUpdates is null && averageUpdates is null)
            return null;
        var activeVSync = FPSController.vSync;
        var savedVSync = DSPGame.globalOption.vSync;
        var targetFps = FPSController.targetFPS;
        var canBind = !string.IsNullOrWhiteSpace(sessionId) && planetId is > 0
            && !float.IsNaN(targetFps) && !float.IsInfinity(targetFps) && targetFps > 0;
        return new SessionPerformanceSnapshot
        {
            CurrentFramesPerSecond = currentFrames,
            AverageFramesPerSecond = averageFrames,
            CurrentUpdatesPerSecond = currentUpdates,
            AverageUpdatesPerSecond = averageUpdates,
            ConfiguredFramesPerSecond = PositiveFinite(targetFps),
            VerticalSynchronizationEnabled = activeVSync,
            SavedVerticalSynchronizationPreference = savedVSync,
            ConfigurationStateHash = canBind
                ? SessionVSyncPolicy.Fingerprint(nativeVersion, sessionId!, planetId!.Value, activeVSync, savedVSync, targetFps)
                : null,
            ConfigurationStateHashVersion = canBind ? CanonicalStateHash.Version : null,
        };
    }

    private static double? PositiveFinite(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value) && value > 0 ? value : null;
}
