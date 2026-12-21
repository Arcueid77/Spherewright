using System.Text;
using BepInEx.Logging;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Journals;
using Spherewright.Plugin.Game;
using Spherewright.Plugin.RuntimeDescriptor;
using Spherewright.Plugin.Transport;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class VoyagerOriginalReturnContinuationStoreTests
{
    [Fact]
    public void ExactFixedLastExitCanRegisterWithOuterPlanDigestAndRetainsOriginalBudget()
    {
        using var fixture = new Fixture();
        var deadline = DateTimeOffset.UtcNow.AddMinutes(35);
        Assert.True(fixture.Store.TryOpenOriginalReturnContinuationSource(fixture.Credentials,
            fixture.JourneyId, fixture.FailedReturnActionId, fixture.Ticket.CheckpointId,
            fixture.Ticket.SavedGameTick, fixture.Ticket.CheckpointFileFingerprint, deadline,
            out var source, out var failure), PluginJson.Serialize(failure));
        Assert.NotNull(source);
        using (source)
        {
            var outerPlanDigest = CanonicalStateHash.Combine("synthetic-outer-plan", source!.Fingerprint,
                fixture.Ticket.CheckpointFileFingerprint, deadline, source.Journey.SpentGameTicks,
                source.Journey.MaximumGameTicks, source.Journey.ReturnReserveGameTicks);
            Assert.NotEqual(source.Fingerprint, outerPlanDigest);

            Assert.True(fixture.Store.TryRegisterOriginalReturnContinuation(source,
                Guid.NewGuid().ToString("D"), explicitlyConfirmed: true, outerPlanDigest,
                source.Fingerprint, DateTimeOffset.UtcNow, out var rejection), rejection);

            var continuation = Assert.IsType<VoyagerOriginalReturnContinuationRecord>(
                fixture.Store.VoyagerJourney!.OriginalReturnContinuation);
            Assert.Equal(outerPlanDigest, continuation.PlanDigest);
            Assert.Equal(source.SourceFingerprint, continuation.SourceFingerprint);
            Assert.Equal(source.SourceContentFingerprint, continuation.SourceContentFingerprint);
            Assert.Equal(source.Journey.SpentGameTicks, continuation.OriginalSpentGameTicks);
            Assert.Equal(source.Journey.MaximumGameTicks, continuation.OriginalMaximumGameTicks);
            Assert.Equal(source.Journey.ReturnReserveGameTicks, continuation.OriginalReturnReserveGameTicks);
            Assert.Equal(source.Journey.DeadlineUtc, continuation.OriginalDeadlineUtc);
            Assert.Equal(deadline, continuation.DeadlineUtc);
            Assert.Equal("pending_native_load", continuation.State);
        }
    }

    [Theory]
    [InlineData("wrong-action")]
    [InlineData("wrong-checkpoint-fingerprint")]
    [InlineData("wrong-last-exit-tick")]
    public void OriginalReturnSourceRejectsChangedLineageOrTheNewerFailedBranchLastExit(string fault)
    {
        using var fixture = new Fixture();
        var expectedAction = fixture.FailedReturnActionId;
        var expectedCheckpointFingerprint = fixture.Ticket.CheckpointFileFingerprint;
        long expectedCheckpointTick = fixture.Ticket.SavedGameTick;
        if (fault == "wrong-action") expectedAction = Guid.NewGuid().ToString("D");
        if (fault == "wrong-checkpoint-fingerprint") expectedCheckpointFingerprint = "sha256:other-checkpoint";
        if (fault == "wrong-last-exit-tick") Fixture.WriteSave(GameSave.LastExit, 900);

        var opened = fixture.Store.TryOpenOriginalReturnContinuationSource(fixture.Credentials,
            fixture.JourneyId, expectedAction, fixture.Ticket.CheckpointId, expectedCheckpointTick,
            expectedCheckpointFingerprint, DateTimeOffset.UtcNow.AddMinutes(30), out var source, out _);

        Assert.False(opened);
        Assert.Null(source);
        Assert.Null(fixture.Store.VoyagerJourney!.OriginalReturnContinuation);
        Assert.Equal(fixture.FailedReturnActionId, fixture.ReadVoyagerJourney().ActiveActionId);
    }

    [Fact]
    public void ConfirmationCannotBindAnotherSourceEvidenceFingerprint()
    {
        using var fixture = new Fixture();
        Assert.True(fixture.Store.TryOpenOriginalReturnContinuationSource(fixture.Credentials,
            fixture.JourneyId, fixture.FailedReturnActionId, fixture.Ticket.CheckpointId,
            fixture.Ticket.SavedGameTick, fixture.Ticket.CheckpointFileFingerprint,
            DateTimeOffset.UtcNow.AddMinutes(30), out var source, out var failure), PluginJson.Serialize(failure));
        Assert.NotNull(source);
        using (source)
        {
            var outerPlanDigest = CanonicalStateHash.Combine("synthetic-outer-plan", source!.Fingerprint);
            Assert.False(fixture.Store.TryRegisterOriginalReturnContinuation(source,
                Guid.NewGuid().ToString("D"), explicitlyConfirmed: true, outerPlanDigest,
                "sha256:other-source-evidence", DateTimeOffset.UtcNow, out _));
            Assert.Null(fixture.Store.VoyagerJourney!.OriginalReturnContinuation);
        }
    }

    private sealed class Fixture : IDisposable
    {
        private const string Identity = "synthetic-original-return-world";
        private const string Version = "0.10.35.29659";
        private const long PrimaryTick = 90;
        private const long CheckpointTick = 100;
        private const long LastExitTick = 102;
        private readonly string _root = Path.Combine(Path.GetTempPath(), "spherewright-original-return-" + Guid.NewGuid().ToString("N"));
        private readonly string _previousRoot = GameSave.Root;

        internal Fixture()
        {
            Directory.CreateDirectory(Runtime);
            Directory.CreateDirectory(Handoff);
            GameSave.Root = _root;
            WriteSave(Identity, PrimaryTick);
            WriteSave(GameSave.LastExit, LastExitTick);

            Store = NewFlightStore();
            Ticket = Store.CreateDraft(Identity, Guid.NewGuid().ToString("D"), 1, 402, 101,
                "synthetic-player", "synthetic-stars", 2, 1, JourneyId);
            WriteSave(Ticket.CheckpointSaveName, CheckpointTick);
            Store.PersistCompletedCheckpoint(Ticket, CheckpointTick);
            Assert.True(Store.TryMarkAttemptStarted(Ticket.CheckpointId, FailedReturnActionId, 101, out var started), started);
            Assert.True(Store.TryArmVoyagerNativeLaunch(Ticket.CheckpointId, FailedReturnActionId, out var armed), armed);
            Assert.True(Store.TryMarkRecoveryRequired(Ticket.CheckpointId, FailedReturnActionId, 180, out var failed), failed);
            Assert.True(Store.TryMarkReloadStarted(Ticket.CheckpointId, Guid.NewGuid().ToString("D"), out var pending), pending);
            Assert.True(Store.TryMarkReloadReconciled(Ticket.CheckpointId, Store.CurrentTicket!.ReloadActionId, out var reconciled), reconciled);

            var now = DateTimeOffset.UtcNow;
            var journalId = GameplayJournalIdentity.HashOwnedSaveIdentity(Identity);
            var cut = new OwnedWorldGameplayJournalCheckpoint
            {
                Version = OwnedWorldGameplayJournalCheckpoint.CurrentVersion,
                JournalId = journalId,
                TrackingMode = GameplayJournalTrackingModes.AttachedExistingSave,
                HistoricalCoverageComplete = true,
                TrackingStartedAtGameTick = PrimaryTick,
                MinimumDurableThroughSequence = 2,
            };
            Credentials = new OwnedWorldResumeTicketStore(Runtime, Handoff, "synthetic-bridge", Version,
                new ManualLogSource(), GameVersionAdmission.Evaluate(Version, Version));
            Credentials.ArmFromQuarantinedOwnedSession(Identity, Guid.NewGuid().ToString("D"), 402,
                LastExitTick, FailedReturnActionId, cut);
            var resumeToken = Credentials.CurrentResumeToken!;
            WriteJournal(journalId);

            var journey = new VoyagerJourneyRecord
            {
                Version = 1,
                JourneyId = JourneyId,
                OwnedSaveName = Identity,
                GameVersion = Version,
                Phase = "remote_landed",
                HomePlanetId = 101,
                HomeStarId = 1,
                DestinationStarId = 2,
                RemotePlanetId = 402,
                ReturnLeg = true,
                ActiveActionId = FailedReturnActionId,
                ActiveCheckpointId = Ticket.CheckpointId,
                StartedAtGameTick = 20,
                SpentGameTicks = 250,
                LastAccountedGameTick = 180,
                LastAccountedFlightActionId = FailedReturnActionId,
                SpentGameTicksIsConservative = false,
                MaximumGameTicks = 18000,
                PlannedSurfaceWorkGameTicks = 0,
                ReturnReserveGameTicks = 3600,
                ReturnEnergyFloorJoules = 1000,
                WithdrawalReserveJoules = 500,
                ReturnCoreEnergyMinimumJoules = 100,
                ExtraWarperReserve = 0,
                IssuedAtUtc = now.AddHours(-2),
                DeadlineUtc = now.AddHours(-2).AddSeconds(600),
                MaximumRoundTripWallSeconds = 600,
                LastLandedGameTick = CheckpointTick,
            };
            File.WriteAllText(JourneyPath, PluginJson.Serialize(journey), Encoding.UTF8);
            Store = NewFlightStore();
            Assert.NotNull(Store.VoyagerJourney);
            Assert.True(Credentials.TryGetSavedWorldOpenProvenance(resumeToken, out var ticket, out _, out _));
            Assert.NotNull(ticket);
            Assert.Null(ticket!.SavedWorldOpenOnly);
            Assert.Equal(FailedReturnActionId, ticket.QuarantineActionId);
        }

        internal string JourneyId { get; } = Guid.NewGuid().ToString("D");
        internal string FailedReturnActionId { get; } = Guid.NewGuid().ToString("D");
        internal FlightCheckpointStore Store { get; private set; } = null!;
        internal FlightCheckpointTicket Ticket { get; }
        internal OwnedWorldResumeTicketStore Credentials { get; }
        private string Runtime => Path.Combine(_root, "runtime");
        private string Handoff => Path.Combine(_root, "handoff");
        private string JourneyPath => Path.Combine(Handoff, "voyager-journey.json");

        private FlightCheckpointStore NewFlightStore() => new("synthetic-bridge", Version,
            new ManualLogSource(), Handoff, GameVersionAdmission.Evaluate(Version, Version));

        internal VoyagerJourneyRecord ReadVoyagerJourney() =>
            PluginJson.Deserialize<VoyagerJourneyRecord>(File.ReadAllText(JourneyPath))!;

        private void WriteJournal(string journalId)
        {
            var directory = Path.Combine(Runtime, "journals");
            Directory.CreateDirectory(directory);
            var journal = new GameplayJournalDocument
            {
                Version = 1,
                JournalId = journalId,
                OwnedSaveIdentityHash = journalId,
                GameVersion = Version,
                TrackingMode = GameplayJournalTrackingModes.AttachedExistingSave,
                HistoricalCoverageComplete = true,
                CreatedAtActualTime = "synthetic-original-return",
                TrackingStartedAtGameTick = PrimaryTick,
                Entries = new List<GameplayJournalEntry> { new() { Sequence = 1 }, new() { Sequence = 2 } },
            };
            File.WriteAllText(Path.Combine(directory, "gameplay-" + journalId + ".json"),
                PluginJson.Serialize(journal), Encoding.UTF8);
        }

        internal static void WriteSave(string name, long tick)
        {
            using var fixture = OwnedSavePrefixReaderTests.Fixture(identity: Identity,
                patch: 23, versionPatch: 35, versionBuild: 29659, gameDescVersion: 11, header: 8);
            var prefix = fixture.ToArray();
            var bytes = new byte[prefix.Length - sizeof(int) + 44];
            Buffer.BlockCopy(prefix, 0, bytes, 0, prefix.Length - sizeof(int));
            var nativeIdentityOffset = prefix.Length - sizeof(int);
            Buffer.BlockCopy(BitConverter.GetBytes(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).Ticks),
                0, bytes, nativeIdentityOffset, sizeof(long));
            Buffer.BlockCopy(BitConverter.GetBytes(4), 0, bytes, nativeIdentityOffset + 32, sizeof(int));
            Buffer.BlockCopy(BitConverter.GetBytes((long)bytes.Length), 0, bytes, 6, sizeof(long));
            var path = GameSave.SavePath(name);
            File.WriteAllBytes(path, bytes);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Write);
            stream.Position = 37;
            using var writer = new BinaryWriter(stream);
            writer.Write(tick);
        }

        public void Dispose()
        {
            GameSave.Root = _previousRoot;
            var full = Path.GetFullPath(_root);
            var parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(Path.GetDirectoryName(full), parent, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(full).StartsWith("spherewright-original-return-", StringComparison.Ordinal))
                throw new InvalidOperationException("Refusing to delete a test directory outside its exact temporary parent.");
            if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
        }
    }
}
