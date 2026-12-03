using System.Security.Cryptography;
using System.Text;
using BepInEx.Logging;
using Spherewright.Bridge.Core.Diagnostics;
using Spherewright.Contracts.Diagnostics;
using Spherewright.Contracts.Journals;
using Spherewright.Plugin.Game;
using Spherewright.Plugin.Transport;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

// The real store and serializer are linked; only Unity/session and protected
// Windows filesystem services are test doubles. These tests do not prove ACLs.
public sealed class OverseerLogisticsProgressStoreVersionTests
{
    private const string Save = "test-owned-save";
    private const string Old = "0.10.34.28529";
    private const string Current = "0.10.35.29151";
    private const string Session = "test-current-session";

    [Fact]
    public void ProvenUpgradePreservesLegacyBytesAndContinuesOnlyTheNewWindowAfterRestart()
    {
        WithDirectory(root =>
        {
            var legacyPath = WriteLegacy(root);
            var original = File.ReadAllBytes(legacyPath);
            var session = NewSession();
            var journal = Journal();
            using (var store = NewStore(root, session, () => journal))
            {
                Assert.True(store.TryObserveBatchOnMainThread(new[] { Sample(1010, "current-route") }, out var first));
                Assert.Equal(OverseerWindowStates.WarmingUp, first!["current-route"].Window.State);
                Assert.False(first["current-route"].ProgressStateKnown);
            }

            var versioned = Directory.GetFiles(Path.GetDirectoryName(legacyPath)!, "logistics-*.json")
                .Single(path => path != legacyPath);
            Assert.Equal(original, File.ReadAllBytes(legacyPath));
            var newDocument = PluginJson.Deserialize<OverseerLogisticsProgressDocument>(File.ReadAllText(versioned))!;
            Assert.Equal(Current, newDocument.GameVersion);
            Assert.Single(newDocument.Routes);
            Assert.Equal("current-route", newDocument.Routes[0].RouteKey);
            Assert.Equal(1010, newDocument.Routes[0].LastSample.GameTick);

            session.SessionId = "new-session";
            journal.SessionId = session.SessionId;
            journal.CapturedAtGameTick = 1610;
            using (var reopened = NewStore(root, session, () => journal))
            {
                var later = Sample(1610, "current-route");
                later.SessionId = session.SessionId;
                Assert.True(reopened.TryObserveBatchOnMainThread(new[] { later }, out var second));
                Assert.Equal(OverseerWindowStates.Ready, second!["current-route"].Window.State);
                Assert.True(second["current-route"].ProgressStateKnown);
                Assert.True(second["current-route"].Window.CrossedSessionBoundary);
            }
            Assert.Equal(original, File.ReadAllBytes(legacyPath));
        });
    }

    [Theory]
    [InlineData("no-journal")]
    [InlineData("wrong-journal")]
    [InlineData("unsupported-source")]
    [InlineData("old-observation-after-adoption")]
    [InlineData("write-failure")]
    public void InvalidMigrationOrPersistenceFailureLeavesTheOriginalUntouched(string fault)
    {
        WithDirectory(root =>
        {
            var legacyPath = WriteLegacy(root, fault == "unsupported-source" ? "0.10.35.29999" : Old,
                fault == "old-observation-after-adoption" ? 1001 : 900);
            var original = File.ReadAllBytes(legacyPath);
            var journal = Journal();
            if (fault == "wrong-journal") journal.JournalId = "another-world";
            if (fault == "write-failure") File.WriteAllText(Path.Combine(Path.GetDirectoryName(legacyPath)!, ".test-only-fail-secure-write"), "fail");
            using var store = NewStore(root, NewSession(), () => fault == "no-journal" ? null : journal);

            Assert.False(store.TryObserveBatchOnMainThread(new[] { Sample(1010, "current-route") }, out var result));
            Assert.Null(result);
            Assert.Equal(original, File.ReadAllBytes(legacyPath));
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(legacyPath)!, "logistics-*.json"));
        });
    }

    [Fact]
    public void SameVersionKeepsTheExistingWindowAndDoesNotCreateAMigrationFile()
    {
        WithDirectory(root =>
        {
            var legacyPath = WriteLegacy(root, Current);
            using var store = NewStore(root, NewSession(), () => null);
            Assert.True(store.TryObserveBatchOnMainThread(new[] { Sample(1500, "old-route") }, out var result));
            Assert.Equal(OverseerWindowStates.Ready, result!["old-route"].Window.State);
            Assert.True(result["old-route"].ProgressStateKnown);
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(legacyPath)!, "logistics-*.json"));
        });
    }

    [Fact]
    public void CorruptCurrentVersionWindowCannotFallBackToLegacyOrSilentlyRestart()
    {
        WithDirectory(root =>
        {
            var legacyPath = WriteLegacy(root);
            var original = File.ReadAllBytes(legacyPath);
            var session = NewSession();
            var journal = Journal();
            using (var store = NewStore(root, session, () => journal))
                Assert.True(store.TryObserveBatchOnMainThread(new[] { Sample(1010, "current-route") }, out _));

            var versioned = Directory.GetFiles(Path.GetDirectoryName(legacyPath)!, "logistics-*.json")
                .Single(path => path != legacyPath);
            File.WriteAllText(versioned, "{ broken", Encoding.UTF8);
            var corrupt = File.ReadAllBytes(versioned);
            using var reopened = NewStore(root, session, () => journal);
            Assert.False(reopened.TryObserveBatchOnMainThread(new[] { Sample(1610, "current-route") }, out var result));
            Assert.Null(result);
            Assert.Equal(original, File.ReadAllBytes(legacyPath));
            Assert.Equal(corrupt, File.ReadAllBytes(versioned));
        });
    }

    private static OverseerLogisticsProgressStore NewStore(string root, GameSessionTracker session,
        Func<GameplayJournalSnapshot?> journal) => new(root, Current, session, new ManualLogSource(), journal);

    private static GameSessionTracker NewSession() => new()
    {
        IsCurrentSessionOwned = true, OwnedSaveName = Save, SessionId = Session,
    };

    private static string WriteLegacy(string root, string version = Old, long tick = 900)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            "spherewright-overseer-logistics-window-v1\n" + Save))).ToLowerInvariant();
        var sample = Sample(tick, "old-route");
        sample.ProtectedSaveKey = key;
        sample.SessionId = "old-session";
        var document = new OverseerLogisticsProgressDocument
        {
            Version = 1, OwnedSaveIdentityHash = key, GameVersion = version,
            Routes = new()
            {
                new LogisticsProgressWindowState
                {
                    ProtectedSaveKey = key, RouteKey = sample.RouteKey, LastSample = sample,
                    StagnantSinceGameTick = tick, StagnantSinceCapturedAtUtc = sample.CapturedAtUtc,
                    StagnantSinceSessionId = sample.SessionId,
                },
            },
        };
        var directory = Path.Combine(root, "overseer");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"logistics-{key}.json");
        File.WriteAllText(path, PluginJson.Serialize(document), new UTF8Encoding(false));
        return path;
    }

    private static LogisticsProgressSample Sample(long tick, string route) => new()
    {
        RouteKey = route, GameTick = tick, CapturedAtUtc = DateTimeOffset.Parse("2026-10-17T00:00:00Z"),
        OrderOutstanding = true, OutstandingOrderMagnitude = 10, ConsumerInputMissing = true,
        SourceInventoryCount = 100, CarrierFleetCount = 2, CarrierProgressFingerprint = "carrier",
    };

    private static GameplayJournalSnapshot Journal()
    {
        var versions = new[] { Old, "0.10.35.29088", "0.10.35.29104", "0.10.35.29131", "0.10.35.29145", Current };
        return new GameplayJournalSnapshot
        {
            OriginGameVersion = Old, CurrentGameVersion = Current, SessionId = Session,
            JournalId = GameplayJournalIdentity.HashOwnedSaveIdentity(Save), CapturedAtGameTick = 1010,
            DurableThroughSequence = 2,
            Entries = new() { new GameplayJournalEntry { Sequence = 1 }, new GameplayJournalEntry { Sequence = 2 } },
            VersionTransitions = Enumerable.Range(0, 5).Select(index => new GameplayJournalVersionTransition
            {
                FromGameVersion = versions[index], ToGameVersion = versions[index + 1],
                AdoptedAtGameTick = 1000 + index, DurableThroughSequence = 2, RecordedAtUtc = "2026-10-17T00:00:00Z",
            }).ToList(),
        };
    }

    private static void WithDirectory(Action<string> run)
    {
        var root = Path.Combine(Path.GetTempPath(), "spherewright-logistics-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { run(root); }
        finally { Directory.Delete(root, recursive: true); }
    }
}
