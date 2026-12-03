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

            var snapshot = GameRuntimePerformanceReader.Capture(OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion);

            Assert.NotNull(snapshot);
            Assert.Equal(14, snapshot!.CurrentFramesPerSecond);
            Assert.Equal(15, snapshot.AverageFramesPerSecond);
            Assert.Equal(7.4, snapshot.CurrentUpdatesPerSecond);
            Assert.Equal(7.5, snapshot.AverageUpdatesPerSecond);
            Assert.Equal(60, snapshot.ConfiguredFramesPerSecond);
            Assert.True(snapshot.VerticalSynchronizationEnabled);
            FPSController.currentFPS = 42;
            Assert.Equal(14, snapshot.CurrentFramesPerSecond);
            Assert.True(FPSController.vSync);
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

            var snapshot = GameRuntimePerformanceReader.Capture(OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion);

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

            var snapshot = GameRuntimePerformanceReader.Capture(OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion);

            Assert.NotNull(snapshot);
            Assert.Equal(15, snapshot!.CurrentFramesPerSecond);
            Assert.Null(snapshot.AverageFramesPerSecond);
            Assert.Null(snapshot.CurrentUpdatesPerSecond);
            Assert.Null(snapshot.AverageUpdatesPerSecond);
            Assert.Null(snapshot.ConfiguredFramesPerSecond);
        }

        [Theory]
        [InlineData("")]
        [InlineData("0.10.35.29145")]
        [InlineData("0.10.35.29999")]
        public void UnknownNativeVersionsDoNotExposeUnverifiedCounters(string version) =>
            Assert.Null(GameRuntimePerformanceReader.Capture(version));
    }
}
