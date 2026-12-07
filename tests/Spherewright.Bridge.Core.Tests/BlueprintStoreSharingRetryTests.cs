using BepInEx.Logging;
using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Factory;
using Spherewright.Plugin.Game;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class BlueprintStoreSharingRetryTests
{
    [Theory]
    [InlineData("before-placement", false, 0, "not_submitted", 3)]
    [InlineData("after-placement-transient", true, 1, "completed", 1)]
    [InlineData("after-placement-persistent", false, 1, "submitting", 3)]
    [InlineData("after-completion-persistent", false, 1, "pending_construction", 3)]
    public void ActualWindowsSharingLockPreservesThePlacementBarrierAndDurableEvidence(
        string scenario, bool succeeds, int expectedPlacements, string durableStep, int retryCount)
    {
        if (!OperatingSystem.IsWindows()) return;
        const string owner = "blueprint-sharing-test";
        const string session = "blueprint-sharing-session";
        var directory = Path.Combine(Path.GetTempPath(), "Spherewright", "windows-share-test", Guid.NewGuid().ToString("N"));
        using var sessions = new GameSessionTracker { IsCurrentSessionOwned = true, OwnedSaveName = owner, SessionId = session };
        var logger = new ManualLogSource();
        FileStream? held = null;
        var delays = new List<int>();
        string? stagedPath = null;
        byte[]? stagedBytes = null;
        try
        {
            var store = new BlueprintBuildStore(directory, "0.10.35.29151", sessions, logger,
                waitBeforeRetry: milliseconds =>
                {
                    delays.Add(milliseconds);
                    var staged = Assert.Single(Directory.GetFiles(Path.Combine(directory, "foundry"), "*.tmp"));
                    if (stagedPath is null)
                    {
                        stagedPath = staged;
                        stagedBytes = File.ReadAllBytes(staged);
                    }
                    else
                    {
                        Assert.Equal(stagedPath, staged);
                        Assert.Equal(stagedBytes, File.ReadAllBytes(staged));
                    }
                    if (scenario == "after-placement-transient") held!.Dispose();
                });
            var state = BlueprintBuildState.Create(new BlueprintSiteSnapshot
            {
                SessionId = session, PlanetId = 104, CapturedAtGameTick = 200, BlueprintHash = "one-belt",
                NativeCheckPerformed = true, NativeCheckPassed = true, InventorySufficient = true, TechnologySatisfied = true,
                Objects = new List<BlueprintSiteObject> { new() { Index = 0, ItemId = 2001 } },
            });
            state.Begin(session, Guid.NewGuid().ToString(), 1, 200);
            Assert.True(store.TryPut(state));
            var path = Assert.Single(Directory.GetFiles(Path.Combine(directory, "foundry"), "*.json"));
            void Lock() => held = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);

            var placements = 0;
            var stock = 5;
            if (scenario == "before-placement") Lock();
            state.BeforeSubmit(0, 201, stock, "before-placement");
            var persisted = store.TryPut(state);
            if (persisted)
            {
                // Same write barrier as UpdateBlueprintBuildOnMainThread. The native
                // placement and later drone completion are simulated, disk I/O is real.
                placements++;
                stock--;
                state.ConfirmSubmission(0, 8, stock, "after-placement");
                if (scenario.StartsWith("after-placement", StringComparison.Ordinal)) Lock();
                persisted = store.TryPut(state);
            }

            if (persisted)
            {
                state.ConfirmCompletion(0, 10, 202);
                state.Stop("completed");
                if (scenario == "after-completion-persistent") Lock();
                persisted = store.TryPut(state);
            }

            held?.Dispose();
            held = null;
            Assert.Equal(succeeds, persisted);
            Assert.Equal(expectedPlacements, placements);
            Assert.Equal(5 - expectedPlacements, stock);
            Assert.Equal(new[] { 20, 40, 80 }.Take(retryCount), delays);
            Assert.Empty(Directory.GetFiles(Path.Combine(directory, "foundry"), "*.tmp"));
            Assert.Equal(succeeds, store.TryRead(out _));

            var reopened = new BlueprintBuildStore(directory, "0.10.35.29151", sessions, logger);
            Assert.True(reopened.TryRead(out var saved));
            var order = Assert.Single(Assert.Single(saved).Objects);
            Assert.Equal(durableStep, order.State);
            Assert.Equal(durableStep == "pending_construction" || succeeds ? 8 : (int?)null, order.PrebuildId);
            if (!succeeds && durableStep == "submitting")
                Assert.Throws<InvalidOperationException>(() => saved[0].Begin(session, Guid.NewGuid().ToString(), 1, 203));
        }
        finally
        {
            held?.Dispose();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(unchecked((int)0x80070020), true)]
    [InlineData(unchecked((int)0x80070021), true)]
    [InlineData(unchecked((int)0x80070005), false)]
    [InlineData(unchecked((int)0x80070070), false)]
    [InlineData(unchecked((int)0x80070050), false)]
    public void RetryOnlyTheDesignatedWindowsSharingCodes(int hresult, bool allowed) =>
        Assert.Equal(allowed, BlueprintBuildStore.IsSharingConflict(new IOException("fixture", hresult)));
}
