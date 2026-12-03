using Spherewright.Bridge.Core.Diagnostics;
using Spherewright.Contracts.Diagnostics;
using Spherewright.Contracts.Journals;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class LogisticsProgressVersionPolicyTests
{
    private const string Old = "0.10.34.28529";
    private const string Current = "0.10.35.29151";
    private const string Session = "owned-session";
    private const string JournalId = "owned-journal";

    [Fact]
    public void CompleteJournalPermitsANewWindowWithoutCarryingTheOldBaseline()
    {
        var routes = OldRoutes();
        Assert.True(LogisticsProgressVersionPolicy.CanStartFreshVersionWindow(
            Old, Current, Session, JournalId, CompleteJournal(), routes));

        var current = Sample(1010, Session);
        var fresh = LogisticsProgressWindowAnalyzer.Analyze(null, current);
        Assert.Equal(OverseerWindowStates.WarmingUp, fresh.Window.State);
        Assert.False(fresh.ProgressStateKnown);
        Assert.Equal(900, routes[0].LastSample.GameTick);
        Assert.Equal("old-session", routes[0].LastSample.SessionId);
    }

    [Theory]
    [InlineData("missing-link")]
    [InlineData("reversed-tick")]
    [InlineData("pending")]
    [InlineData("error")]
    [InlineData("undurable")]
    [InlineData("sequence-gap")]
    [InlineData("other-session")]
    [InlineData("other-journal")]
    [InlineData("unobserved-transition")]
    [InlineData("old-sample-after-adoption")]
    [InlineData("negative-old-sample")]
    [InlineData("null-route")]
    [InlineData("null-transition")]
    public void UnprovenOrDamagedHistoryCannotOpenANewWindow(string fault)
    {
        var journal = CompleteJournal();
        var routes = OldRoutes();
        switch (fault)
        {
            case "missing-link": journal.VersionTransitions.RemoveAt(2); break;
            case "reversed-tick": journal.VersionTransitions[3].AdoptedAtGameTick = 1001; break;
            case "pending": journal.PersistencePending = true; break;
            case "error": journal.PersistenceError = "write failed"; break;
            case "undurable": journal.DurableThroughSequence = 1; break;
            case "sequence-gap": journal.Entries[1].Sequence = 3; break;
            case "other-session": journal.SessionId = "other"; break;
            case "other-journal": journal.JournalId = "other"; break;
            case "unobserved-transition": journal.CapturedAtGameTick = 1003; break;
            case "old-sample-after-adoption": routes[0].LastSample.GameTick = 1001; break;
            case "negative-old-sample": routes[0].LastSample.GameTick = -1; break;
            case "null-route": routes[0] = null!; break;
            case "null-transition": journal.VersionTransitions[2] = null!; break;
        }

        Assert.False(LogisticsProgressVersionPolicy.CanStartFreshVersionWindow(
            Old, Current, Session, JournalId, journal, routes));
    }

    [Theory]
    [InlineData(Current, Old)]
    [InlineData(Old, Old)]
    [InlineData("0.10.35.29999", Current)]
    [InlineData(Old, "0.10.35.29999")]
    public void DowngradesUnknownVersionsAndSameVersionAreNotMigration(string old, string current) =>
        Assert.False(LogisticsProgressVersionPolicy.CanStartFreshVersionWindow(
            old, current, Session, JournalId, CompleteJournal(), OldRoutes()));

    private static List<LogisticsProgressWindowState> OldRoutes()
    {
        var sample = Sample(900, "old-session");
        return new()
        {
            new LogisticsProgressWindowState
            {
                ProtectedSaveKey = sample.ProtectedSaveKey,
                RouteKey = sample.RouteKey,
                LastSample = sample,
                StagnantSinceGameTick = 900,
                StagnantSinceCapturedAtUtc = sample.CapturedAtUtc,
                StagnantSinceSessionId = sample.SessionId,
            },
        };
    }

    private static LogisticsProgressSample Sample(long tick, string session) => new()
    {
        ProtectedSaveKey = "protected-save", RouteKey = "route", SessionId = session,
        GameTick = tick, CapturedAtUtc = DateTimeOffset.Parse("2026-10-17T00:00:00Z"),
        OrderOutstanding = true, OutstandingOrderMagnitude = 10, ConsumerInputMissing = true,
        SourceInventoryCount = 100, CarrierFleetCount = 2, CarrierProgressFingerprint = "carrier",
    };

    private static GameplayJournalSnapshot CompleteJournal()
    {
        var versions = new[] { Old, "0.10.35.29088", "0.10.35.29104", "0.10.35.29131", "0.10.35.29145", Current };
        return new GameplayJournalSnapshot
        {
            OriginGameVersion = Old, CurrentGameVersion = Current, SessionId = Session,
            JournalId = JournalId, CapturedAtGameTick = 1010, DurableThroughSequence = 2,
            Entries = new() { new GameplayJournalEntry { Sequence = 1 }, new GameplayJournalEntry { Sequence = 2 } },
            VersionTransitions = Enumerable.Range(0, 5).Select(index => new GameplayJournalVersionTransition
            {
                FromGameVersion = versions[index], ToGameVersion = versions[index + 1],
                AdoptedAtGameTick = 1000 + index, DurableThroughSequence = 2, RecordedAtUtc = "2026-10-17T00:00:00Z",
            }).ToList(),
        };
    }
}
