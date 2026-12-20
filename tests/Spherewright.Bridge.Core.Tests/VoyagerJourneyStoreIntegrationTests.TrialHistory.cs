using BepInEx.Logging;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Plugin.RuntimeDescriptor;
using Spherewright.Plugin.Transport;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed partial class VoyagerJourneyStoreIntegrationTests
{
    [Fact]
    public void ExactApprovedTrialReadsCompletedPriorVersionHistoryWithoutChangingEitherWitness()
    {
        using var fixture = CompletedRetiredHistory();
        var journeyBytes = File.ReadAllBytes(fixture.JourneyPath);
        var ticketBytes = File.ReadAllBytes(fixture.TicketPath);
        var expectedRecord = File.ReadAllText(fixture.JourneyPath);
        var admission = GameVersionAdmission.Evaluate(
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion,
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion);

        var reopened = new FlightCheckpointStore("synthetic-trial-bridge",
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion, new ManualLogSource(), fixture.Handoff, admission);

        Assert.True(admission.IsTrial);
        Assert.Null(reopened.VoyagerJourneyLoadError);
        Assert.True(reopened.HasReadOnlyPriorVersionVoyagerHistory);
        Assert.Null(reopened.CurrentTicket);
        Assert.Equal(expectedRecord, PluginJson.Serialize(reopened.VoyagerJourney));

        var changed = reopened.VoyagerJourney!;
        changed.SpentGameTicks++;
        Assert.False(reopened.TryPersistVoyagerJourney(changed, out var rejection));
        Assert.Contains("read-only", rejection, StringComparison.OrdinalIgnoreCase);

        var draft = reopened.CreateDraft(Fixture.Identity, Fixture.SourceSessionId, 2, 101, 201,
            "synthetic-player", "synthetic-catalogue", 1, 2, Guid.NewGuid().ToString("D"));
        var checkpointRejection = Assert.Throws<InvalidOperationException>(() => reopened.PersistCompletedCheckpoint(draft, 151));
        Assert.Contains("retired checkpoint", checkpointRejection.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(journeyBytes, File.ReadAllBytes(fixture.JourneyPath));
        Assert.Equal(ticketBytes, File.ReadAllBytes(fixture.TicketPath));
    }

    [Fact]
    public void OldCompletedHistoryRemainsQuarantinedWithoutTheExactTrialAdmission()
    {
        using var fixture = CompletedRetiredHistory();
        var journeyBytes = File.ReadAllBytes(fixture.JourneyPath);
        var ticketBytes = File.ReadAllBytes(fixture.TicketPath);
        var admission = GameVersionAdmission.Evaluate(
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion, null);

        var reopened = new FlightCheckpointStore("synthetic-unapproved-bridge",
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion, new ManualLogSource(), fixture.Handoff, admission);

        Assert.False(admission.IsTrial);
        Assert.Null(reopened.VoyagerJourney);
        Assert.False(string.IsNullOrWhiteSpace(reopened.VoyagerJourneyLoadError));
        Assert.False(reopened.HasReadOnlyPriorVersionVoyagerHistory);
        Assert.Equal(journeyBytes, File.ReadAllBytes(fixture.JourneyPath));
        Assert.Equal(ticketBytes, File.ReadAllBytes(fixture.TicketPath));
    }

    [Theory]
    [InlineData("active")]
    [InlineData("pending")]
    [InlineData("native_launch")]
    [InlineData("recovery_tick")]
    [InlineData("action")]
    [InlineData("success_tick")]
    [InlineData("retired_tick")]
    [InlineData("route")]
    public void CompletedHistoryRequiresTheExactRetiredCheckpointActionAndTickChain(string mismatch)
    {
        using var fixture = CompletedRetiredHistory();
        var ticket = PluginJson.Deserialize<FlightCheckpointTicket>(File.ReadAllText(fixture.TicketPath))!;
        switch (mismatch)
        {
            case "active": ticket.LifecycleState = FlightCheckpointLifecycleStates.Active; break;
            case "pending": ticket.ReloadPending = true; break;
            case "native_launch": ticket.NativeLaunchArmed = false; break;
            case "recovery_tick": ticket.RecoveryRequiredAtGameTick = 149; break;
            case "action": ticket.LastAttemptActionId = Guid.NewGuid().ToString("D"); break;
            case "success_tick": ticket.SuccessfulFlightAtGameTick++; break;
            case "retired_tick": ticket.RetiredAtGameTick++; break;
            case "route": ticket.DestinationPlanetId++; break;
            default: throw new ArgumentException(nameof(mismatch));
        }
        File.WriteAllText(fixture.TicketPath, PluginJson.Serialize(ticket));
        var journeyBytes = File.ReadAllBytes(fixture.JourneyPath);
        var ticketBytes = File.ReadAllBytes(fixture.TicketPath);
        var admission = GameVersionAdmission.Evaluate(
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion,
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion);

        var reopened = new FlightCheckpointStore("synthetic-mismatched-bridge",
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion, new ManualLogSource(), fixture.Handoff, admission);

        Assert.Null(reopened.VoyagerJourney);
        Assert.False(string.IsNullOrWhiteSpace(reopened.VoyagerJourneyLoadError));
        Assert.False(reopened.HasReadOnlyPriorVersionVoyagerHistory);
        Assert.Equal(journeyBytes, File.ReadAllBytes(fixture.JourneyPath));
        Assert.Equal(ticketBytes, File.ReadAllBytes(fixture.TicketPath));
    }

    [Theory]
    [InlineData("source_version")]
    [InlineData("action")]
    [InlineData("checkpoint")]
    [InlineData("not_completed")]
    public void CompletedHistoryRequiresExactOldVersionAndCompleteJourneyBindings(string mismatch)
    {
        using var fixture = CompletedRetiredHistory();
        var record = PluginJson.Deserialize<VoyagerJourneyRecord>(File.ReadAllText(fixture.JourneyPath))!;
        switch (mismatch)
        {
            case "source_version": record.GameVersion = "0.10.35.29145"; break;
            case "action": record.LastAccountedFlightActionId = Guid.NewGuid().ToString("D"); break;
            case "checkpoint": record.ActiveCheckpointId = Guid.NewGuid().ToString("D"); break;
            case "not_completed": record.Phase = "home_awaiting_save"; break;
            default: throw new ArgumentException(nameof(mismatch));
        }
        File.WriteAllText(fixture.JourneyPath, PluginJson.Serialize(record));
        var journeyBytes = File.ReadAllBytes(fixture.JourneyPath);
        var ticketBytes = File.ReadAllBytes(fixture.TicketPath);
        var admission = GameVersionAdmission.Evaluate(
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion,
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion);

        var reopened = new FlightCheckpointStore("synthetic-invalid-history-bridge",
            OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion, new ManualLogSource(), fixture.Handoff, admission);

        Assert.Null(reopened.VoyagerJourney);
        Assert.False(string.IsNullOrWhiteSpace(reopened.VoyagerJourneyLoadError));
        Assert.False(reopened.HasReadOnlyPriorVersionVoyagerHistory);
        Assert.Equal(journeyBytes, File.ReadAllBytes(fixture.JourneyPath));
        Assert.Equal(ticketBytes, File.ReadAllBytes(fixture.TicketPath));
    }

    private static Fixture CompletedRetiredHistory()
    {
        var fixture = new Fixture(returnLeg: true, returnedHome: true);
        fixture.WriteSyntheticPrimaryProof(150);
        Assert.True(fixture.Store.TryRetireAfterPrimarySave(Fixture.Identity, 150, out var retired, out var retirementRejection),
            retirementRejection);
        Assert.True(retired);
        var ticket = PluginJson.Deserialize<FlightCheckpointTicket>(File.ReadAllText(fixture.TicketPath))!;
        ticket.NativeLaunchArmed = true;
        File.WriteAllText(fixture.TicketPath, PluginJson.Serialize(ticket));
        Assert.True(fixture.CompleteNormalSave(fixture.PrimaryFingerprint(), out var completionRejection), completionRejection);
        Assert.Equal("completed", fixture.Store.VoyagerJourney!.Phase);
        return fixture;
    }
}
