using BepInEx.Logging;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Plugin.Game;
using Spherewright.Plugin.RuntimeDescriptor;
using Spherewright.Plugin.Transport;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed partial class VoyagerJourneyStoreIntegrationTests
{
    [Fact]
    public void ExactTrialArchiveIsDurableIdempotentAndPreservesBothOriginalFiles()
    {
        using var fixture = CompletedRetiredHistory();
        var originalJourney = File.ReadAllBytes(fixture.JourneyPath);
        var originalTicket = File.ReadAllBytes(fixture.TicketPath);
        var store = OpenTrialStore(fixture);

        Assert.True(store.TryArchivePriorVersionVoyagerHistoryForNewFlight(out var firstRejection), firstRejection);
        Assert.True(store.TryArchivePriorVersionVoyagerHistoryForNewFlight(out var retryRejection), retryRejection);

        var archiveDirectory = GetOnlyHistoryArchiveDirectory(fixture);
        Assert.Equal(originalJourney, File.ReadAllBytes(Path.Combine(archiveDirectory, "journey.json")));
        Assert.Equal(originalTicket, File.ReadAllBytes(Path.Combine(archiveDirectory, "retired-checkpoint.json")));
        Assert.True(File.Exists(Path.Combine(archiveDirectory, "manifest.json")));
        Assert.Equal(originalJourney, File.ReadAllBytes(fixture.JourneyPath));
        Assert.Equal(originalTicket, File.ReadAllBytes(fixture.TicketPath));
    }

    [Fact]
    public void InterruptedManifestLastArchiveCanResumeFromTheExactOriginalPair()
    {
        using var fixture = CompletedRetiredHistory();
        var originalJourney = File.ReadAllBytes(fixture.JourneyPath);
        var originalTicket = File.ReadAllBytes(fixture.TicketPath);
        var firstProcess = OpenTrialStore(fixture);
        Assert.True(firstProcess.TryArchivePriorVersionVoyagerHistoryForNewFlight(out var firstRejection), firstRejection);
        var archiveDirectory = GetOnlyHistoryArchiveDirectory(fixture);
        File.Delete(Path.Combine(archiveDirectory, "manifest.json"));

        var reopened = OpenTrialStore(fixture);
        Assert.True(reopened.HasReadOnlyPriorVersionVoyagerHistory);
        Assert.True(reopened.TryArchivePriorVersionVoyagerHistoryForNewFlight(out var resumeRejection), resumeRejection);
        Assert.True(File.Exists(Path.Combine(archiveDirectory, "manifest.json")));
        Assert.Equal(originalJourney, File.ReadAllBytes(Path.Combine(archiveDirectory, "journey.json")));
        Assert.Equal(originalTicket, File.ReadAllBytes(Path.Combine(archiveDirectory, "retired-checkpoint.json")));
        Assert.Equal(originalJourney, File.ReadAllBytes(fixture.JourneyPath));
        Assert.Equal(originalTicket, File.ReadAllBytes(fixture.TicketPath));
    }

    [Fact]
    public void ColdReadWithMissingMainCheckpointCanUseOnlyTheCompleteArchiveWitness()
    {
        using var fixture = CompletedRetiredHistory();
        var originalJourney = File.ReadAllBytes(fixture.JourneyPath);
        var store = OpenTrialStore(fixture);
        Assert.True(store.TryArchivePriorVersionVoyagerHistoryForNewFlight(out var archiveRejection), archiveRejection);
        File.Delete(fixture.TicketPath);

        var reopened = OpenTrialStore(fixture);

        Assert.Null(reopened.VoyagerJourneyLoadError);
        Assert.True(reopened.HasReadOnlyPriorVersionVoyagerHistory);
        Assert.Null(reopened.CurrentTicket);
        Assert.Equal("completed", reopened.VoyagerJourney!.Phase);
        Assert.Equal(originalJourney, File.ReadAllBytes(fixture.JourneyPath));
    }

    [Fact]
    public void ArchivedHistoryAllowsAnIndependentOrdinaryFlightCheckpoint()
    {
        using var fixture = CompletedRetiredHistory();
        var originalJourney = File.ReadAllBytes(fixture.JourneyPath);
        var store = OpenTrialStore(fixture);
        Assert.True(store.TryArchivePriorVersionVoyagerHistoryForNewFlight(out var archiveRejection), archiveRejection);

        var ticket = PersistTrialCheckpoint(store, null);

        Assert.Null(ticket.VoyagerJourneyId);
        Assert.Equal(originalJourney, File.ReadAllBytes(fixture.JourneyPath));
        Assert.True(store.HasReadOnlyPriorVersionVoyagerHistory);
        Assert.Equal(ticket.CheckpointId, store.CurrentTicket!.CheckpointId);
        Assert.Equal("completed", store.VoyagerJourney!.Phase);

        var reopened = OpenTrialStore(fixture);
        Assert.Null(reopened.VoyagerJourneyLoadError);
        Assert.True(reopened.HasReadOnlyPriorVersionVoyagerHistory);
        Assert.Equal("completed", reopened.VoyagerJourney!.Phase);
        Assert.Equal(ticket.CheckpointId, reopened.CurrentTicket!.CheckpointId);
        Assert.Equal(originalJourney, File.ReadAllBytes(fixture.JourneyPath));
    }

    [Fact]
    public void CheckpointFirstCrashResumesFromArchiveAndStartsANewVoyagerWithFreshBudget()
    {
        using var fixture = CompletedRetiredHistory();
        var originalJourney = File.ReadAllBytes(fixture.JourneyPath);
        var originalTicket = File.ReadAllBytes(fixture.TicketPath);
        var store = OpenTrialStore(fixture);
        Assert.True(store.TryArchivePriorVersionVoyagerHistoryForNewFlight(out var archiveRejection), archiveRejection);

        // Match StartVoyagerFlightOnMainThread's durable order: ticket first,
        // then a distinct outbound journey. Reopen between those writes.
        var ticket = PersistTrialCheckpoint(store, Guid.NewGuid().ToString("D"));
        var archiveDirectory = GetOnlyHistoryArchiveDirectory(fixture);
        var archivedTicket = File.ReadAllBytes(Path.Combine(archiveDirectory, "retired-checkpoint.json"));
        Assert.Equal(originalTicket, archivedTicket);

        var reopened = OpenTrialStore(fixture);
        Assert.Null(reopened.VoyagerJourneyLoadError);
        Assert.True(reopened.HasReadOnlyPriorVersionVoyagerHistory);
        Assert.Equal("completed", reopened.VoyagerJourney!.Phase);
        Assert.Equal(originalJourney, File.ReadAllBytes(fixture.JourneyPath));
        Assert.Equal(ticket.CheckpointId, reopened.CurrentTicket!.CheckpointId);
        Assert.Equal(ticket.VoyagerJourneyId, reopened.CurrentTicket.VoyagerJourneyId);

        var nextJourney = NewTrialVoyagerJourney(ticket, maximumGameTicks: 72000, returnReserveTicks: 18000,
            returnEnergyFloor: 23_000_000d);
        Assert.True(reopened.TryPersistVoyagerJourney(nextJourney, out var journeyRejection), journeyRejection);
        Assert.False(reopened.HasReadOnlyPriorVersionVoyagerHistory);
        Assert.Equal(PluginJson.Serialize(nextJourney), PluginJson.Serialize(reopened.VoyagerJourney));
        Assert.Equal(archivedTicket, File.ReadAllBytes(Path.Combine(archiveDirectory, "retired-checkpoint.json")));
        Assert.Equal(originalJourney, File.ReadAllBytes(Path.Combine(archiveDirectory, "journey.json")));
    }

    [Fact]
    public void ArchivedHistoryCannotHideOrReplaceAStartedNewCheckpoint()
    {
        using var fixture = CompletedRetiredHistory();
        var originalJourney = File.ReadAllBytes(fixture.JourneyPath);
        var store = OpenTrialStore(fixture);
        Assert.True(store.TryArchivePriorVersionVoyagerHistoryForNewFlight(out var archiveRejection), archiveRejection);
        var ticket = PersistTrialCheckpoint(store, Guid.NewGuid().ToString("D"));
        var actionId = Guid.NewGuid().ToString("D");
        Assert.True(store.TryMarkAttemptStarted(ticket.CheckpointId, actionId, ticket.SavedGameTick + 1, out var startRejection),
            startRejection);
        var startedTicket = File.ReadAllBytes(fixture.TicketPath);

        var nextJourney = NewTrialVoyagerJourney(ticket, actionId, maximumGameTicks: 72000,
            returnReserveTicks: 18000, returnEnergyFloor: 23_000_000d);
        Assert.False(store.TryPersistVoyagerJourney(nextJourney, out var rejection));
        Assert.Contains("unstarted checkpoint", rejection, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(originalJourney, File.ReadAllBytes(fixture.JourneyPath));
        Assert.Equal(startedTicket, File.ReadAllBytes(fixture.TicketPath));
        Assert.Equal(ticket.CheckpointId, store.CurrentTicket!.CheckpointId);
        Assert.Equal(actionId, store.CurrentTicket.LastAttemptActionId);

        var replacementDraft = store.CreateDraft(Fixture.Identity, Fixture.SourceSessionId, 3, 101, 202,
            "synthetic-replacement-player", "synthetic-replacement-star-state", 1, 2,
            Guid.NewGuid().ToString("D"));
        Assert.Throws<InvalidOperationException>(() => store.PersistCompletedCheckpoint(replacementDraft, 12345));
        Assert.Equal(startedTicket, File.ReadAllBytes(fixture.TicketPath));

        var reopened = OpenTrialStore(fixture);
        Assert.True(reopened.HasReadOnlyPriorVersionVoyagerHistory);
        Assert.Equal(ticket.CheckpointId, reopened.CurrentTicket!.CheckpointId);
        Assert.Equal(actionId, reopened.CurrentTicket.LastAttemptActionId);
        Assert.Equal(originalJourney, File.ReadAllBytes(fixture.JourneyPath));
    }

    [Fact]
    public void CurrentNewTicketChangedAfterOpenCannotBeHiddenByTheOldHistoryArchive()
    {
        using var fixture = CompletedRetiredHistory();
        var originalJourney = File.ReadAllBytes(fixture.JourneyPath);
        var writer = OpenTrialStore(fixture);
        Assert.True(writer.TryArchivePriorVersionVoyagerHistoryForNewFlight(out var archiveRejection), archiveRejection);
        var ticket = PersistTrialCheckpoint(writer, null);

        var store = OpenTrialStore(fixture);
        Assert.Null(store.VoyagerJourneyLoadError);
        Assert.True(store.HasReadOnlyPriorVersionVoyagerHistory);
        Assert.Equal(ticket.CheckpointId, store.CurrentTicket!.CheckpointId);
        var changedTicket = PluginJson.Deserialize<FlightCheckpointTicket>(File.ReadAllText(fixture.TicketPath))!;
        changedTicket.LastAttemptActionId = Guid.NewGuid().ToString("D");
        File.WriteAllText(fixture.TicketPath, PluginJson.Serialize(changedTicket));

        Assert.False(store.TryArchivePriorVersionVoyagerHistoryForNewFlight(out var rejection));
        Assert.False(string.IsNullOrWhiteSpace(rejection));
        Assert.Null(store.VoyagerJourneyLoadError);
        Assert.Equal("completed", store.VoyagerJourney!.Phase);
        Assert.Equal(originalJourney, File.ReadAllBytes(fixture.JourneyPath));
        Assert.Equal(changedTicket.LastAttemptActionId,
            PluginJson.Deserialize<FlightCheckpointTicket>(File.ReadAllText(fixture.TicketPath))!.LastAttemptActionId);
    }

    [Theory]
    [InlineData("archive_checkpoint")]
    [InlineData("main_checkpoint")]
    public void ChangedHistoryWitnessOrArchiveFailsClosedWithoutReplacingOriginals(string changed)
    {
        using var fixture = CompletedRetiredHistory();
        var originalJourney = File.ReadAllBytes(fixture.JourneyPath);
        var originalTicket = File.ReadAllBytes(fixture.TicketPath);
        var store = OpenTrialStore(fixture);
        Assert.True(store.TryArchivePriorVersionVoyagerHistoryForNewFlight(out var archiveRejection), archiveRejection);
        var archiveDirectory = GetOnlyHistoryArchiveDirectory(fixture);
        if (changed == "archive_checkpoint")
            File.WriteAllBytes(Path.Combine(archiveDirectory, "retired-checkpoint.json"), new byte[] { 1, 2, 3 });
        else
        {
            var ticket = PluginJson.Deserialize<FlightCheckpointTicket>(File.ReadAllText(fixture.TicketPath))!;
            ticket.LastAttemptActionId = Guid.NewGuid().ToString("D");
            File.WriteAllText(fixture.TicketPath, PluginJson.Serialize(ticket));
        }

        Assert.False(store.TryArchivePriorVersionVoyagerHistoryForNewFlight(out var rejection));
        Assert.False(string.IsNullOrWhiteSpace(rejection));
        Assert.Null(store.VoyagerJourneyLoadError);
        Assert.Equal("completed", store.VoyagerJourney!.Phase);
        Assert.Equal(originalJourney, File.ReadAllBytes(fixture.JourneyPath));
        if (changed == "archive_checkpoint") Assert.Equal(originalTicket, File.ReadAllBytes(fixture.TicketPath));
    }

    private static FlightCheckpointStore OpenTrialStore(Fixture fixture)
    {
        var admission = GameVersionAdmission.Evaluate(
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion,
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion);
        Assert.True(admission.IsTrial);
        return new FlightCheckpointStore("synthetic-trial-archive-bridge",
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion, new ManualLogSource(), fixture.Handoff, admission);
    }

    private static FlightCheckpointTicket PersistTrialCheckpoint(FlightCheckpointStore store, string? journeyId)
    {
        var ticket = store.CreateDraft(Fixture.Identity, Fixture.SourceSessionId, 2, 101, 201,
            "synthetic-current-player", "synthetic-current-star-state", 1, 2, journeyId);
        using var save = OwnedSavePrefixReaderTests.Fixture(identity: Fixture.Identity, dataVersion: 13, patch: 23,
            versionPatch: 35, versionBuild: 29659, gameDescVersion: 11, header: 8, environment: 0);
        File.WriteAllBytes(GameSave.SavePath(ticket.CheckpointSaveName), save.ToArray());
        store.PersistCompletedCheckpoint(ticket, 12345);
        return ticket;
    }

    private static VoyagerJourneyRecord NewTrialVoyagerJourney(FlightCheckpointTicket ticket,
        string? actionId = null, long maximumGameTicks = 72000, long returnReserveTicks = 18000,
        double returnEnergyFloor = 23_000_000d)
    {
        var issued = DateTimeOffset.UtcNow;
        return new VoyagerJourneyRecord
        {
            JourneyId = ticket.VoyagerJourneyId!,
            OwnedSaveName = ticket.OwnedSaveName,
            GameVersion = OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion,
            Phase = "outbound",
            HomePlanetId = ticket.OriginPlanetId,
            HomeStarId = ticket.OriginStarId,
            DestinationStarId = ticket.DestinationStarId,
            ActiveActionId = actionId ?? Guid.NewGuid().ToString("D"),
            ActiveCheckpointId = ticket.CheckpointId,
            StartedAtGameTick = ticket.SavedGameTick,
            SpentGameTicks = 0,
            MaximumGameTicks = maximumGameTicks,
            ReturnReserveGameTicks = returnReserveTicks,
            ReturnEnergyFloorJoules = returnEnergyFloor,
            WithdrawalReserveJoules = 11_000_000d,
            ReturnCoreEnergyMinimumJoules = 8_500_000d,
            ExtraWarperReserve = 1,
            IssuedAtUtc = issued,
            MaximumRoundTripWallSeconds = 600,
            DeadlineUtc = issued.AddSeconds(600),
        };
    }

    private static string GetOnlyHistoryArchiveDirectory(Fixture fixture)
    {
        var archiveRoot = Path.Combine(fixture.Handoff, "voyager-history");
        var directories = Directory.GetDirectories(archiveRoot, "completed-*");
        Assert.Single(directories);
        return directories[0];
    }
}
