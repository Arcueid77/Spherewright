using Spherewright.Bridge.Core.Safety;
using Spherewright.Plugin.Game;
using Xunit;

// Native getters are substituted here; live FPS/UPS requires a running game.
internal static class FPSController
{
    public static double currentFPS;
    public static double averageFPS;
    public static double currentUPS;
    public static double averageUPS;
    public static float targetFPS;
    public static bool vSync;
}

namespace Spherewright.Plugin.Game
{
    internal struct TestSessionGameOption { public bool vSync; }
    internal static partial class DSPGame { internal static TestSessionGameOption globalOption; }
}

namespace Spherewright.Bridge.Core.Tests
{
    [Collection("Native performance reader")]
    public sealed class GameRuntimePerformanceReaderTests
    {
        [Fact]
        public void SupportedNativeVersionCopiesFrameAndUpdateCountersWithoutChangingThem()
        {
            FPSController.currentFPS = 14;
            FPSController.averageFPS = 15;
            FPSController.currentUPS = 7.4;
            FPSController.averageUPS = 7.5;
            FPSController.targetFPS = 60;
            FPSController.vSync = true;
            DSPGame.globalOption.vSync = true;

            var snapshot = GameRuntimePerformanceReader.Capture(OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion, "owned-session", 104);

            Assert.NotNull(snapshot);
            Assert.Equal(14, snapshot!.CurrentFramesPerSecond);
            Assert.Equal(15, snapshot.AverageFramesPerSecond);
            Assert.Equal(7.4, snapshot.CurrentUpdatesPerSecond);
            Assert.Equal(7.5, snapshot.AverageUpdatesPerSecond);
            Assert.Equal(60, snapshot.ConfiguredFramesPerSecond);
            Assert.True(snapshot.VerticalSynchronizationEnabled);
            Assert.True(snapshot.SavedVerticalSynchronizationPreference);
            Assert.NotNull(snapshot.ConfigurationStateHash);
            Assert.Equal(CanonicalStateHash.Version, snapshot.ConfigurationStateHashVersion);
            FPSController.currentFPS = 42;
            Assert.Equal(14, snapshot.CurrentFramesPerSecond);
            Assert.True(FPSController.vSync);
            var next = GameRuntimePerformanceReader.Capture(OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion, "owned-session", 104)!;
            Assert.Equal(snapshot.ConfigurationStateHash, next.ConfigurationStateHash);
            FPSController.vSync = false;
            var changed = GameRuntimePerformanceReader.Capture(OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion, "owned-session", 104)!;
            Assert.NotEqual(snapshot.ConfigurationStateHash, changed.ConfigurationStateHash);
            Assert.True(changed.SavedVerticalSynchronizationPreference);
        }

        [Fact]
        public void InvalidOrNotYetInitializedCountersStayUnknown()
        {
            FPSController.currentFPS = double.NaN;
            FPSController.averageFPS = double.PositiveInfinity;
            FPSController.currentUPS = 0;
            FPSController.averageUPS = -1;
            FPSController.targetFPS = 60;
            FPSController.vSync = false;

            var snapshot = GameRuntimePerformanceReader.Capture(OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion, "owned-session", 104);

            Assert.Null(snapshot);
        }

        [Fact]
        public void PartialSampleKeepsUnavailableRatesNull()
        {
            FPSController.currentFPS = 15;
            FPSController.averageFPS = double.PositiveInfinity;
            FPSController.currentUPS = 0;
            FPSController.averageUPS = double.NaN;
            FPSController.targetFPS = float.NegativeInfinity;

            var snapshot = GameRuntimePerformanceReader.Capture(OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion, "owned-session", 104);

            Assert.NotNull(snapshot);
            Assert.Equal(15, snapshot!.CurrentFramesPerSecond);
            Assert.Null(snapshot.AverageFramesPerSecond);
            Assert.Null(snapshot.CurrentUpdatesPerSecond);
            Assert.Null(snapshot.AverageUpdatesPerSecond);
            Assert.Null(snapshot.ConfiguredFramesPerSecond);
            Assert.Null(snapshot.ConfigurationStateHash);
        }

        [Fact]
        public void TrialPerformanceRequiresMatchingApprovalAndLiveCounters()
        {
            const string version = "0.11.0.12";
            FPSController.currentFPS = 33;
            var admission = GameVersionAdmission.Evaluate(version, version);
            Assert.Equal(33, GameRuntimePerformanceReader.Capture(version, "owned", 104, admission)!.CurrentFramesPerSecond);
            Assert.Null(GameRuntimePerformanceReader.Capture("0.11.0.13", "owned", 104, admission));
            Assert.Null(GameRuntimePerformanceReader.Capture(version, "owned", 104, GameVersionAdmission.Evaluate(version, "")));
        }

        [Theory]
        [InlineData("")]
        [InlineData("0.10.35.29145")]
        [InlineData("0.10.35.29999")]
        public void UnknownNativeVersionsDoNotExposeUnverifiedCounters(string version) =>
            Assert.Null(GameRuntimePerformanceReader.Capture(version, "owned-session", 104));
    }
}
