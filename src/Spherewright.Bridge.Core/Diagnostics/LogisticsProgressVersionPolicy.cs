using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Journals;

namespace Spherewright.Bridge.Core.Diagnostics;

/// <summary>
/// An older protected logistics observation is evidence, not a current-version
/// counter. Start a separate empty window only after the owned Journal proves
/// every intervening native-version adoption.
/// </summary>
public static class LogisticsProgressVersionPolicy
{
    public static bool CanStartFreshVersionWindow(string storedVersion, string runtimeVersion,
        string sessionId, string journalId, GameplayJournalSnapshot? journal,
        IReadOnlyList<LogisticsProgressWindowState>? routes)
    {
        if (string.IsNullOrWhiteSpace(storedVersion) || string.IsNullOrWhiteSpace(runtimeVersion)
            || storedVersion == runtimeVersion || string.IsNullOrWhiteSpace(sessionId)
            || string.IsNullOrWhiteSpace(journalId) || journal is null
            || journal.SessionId != sessionId || journal.JournalId != journalId
            || journal.CurrentGameVersion != runtimeVersion || journal.PersistencePending
            || !string.IsNullOrWhiteSpace(journal.PersistenceError) || journal.CapturedAtGameTick < 0
            || journal.Entries is null || journal.Entries.Any(entry => entry is null)
            || journal.DurableThroughSequence != journal.Entries.Count
            || !GameplayJournalContinuityPolicy.HasContinuousSequence(journal.Entries.Select(entry => entry.Sequence).ToArray())
            || !OwnedWorldVersionCompatibilityPolicy.JournalMatches(journal.OriginGameVersion,
                journal.VersionTransitions, journal.Entries.Count, runtimeVersion)
            || journal.VersionTransitions.Count == 0 || routes is null)
            return false;

        var first = journal.VersionTransitions.FindIndex(change => change.FromGameVersion == storedVersion);
        if (first < 0) return false;
        var firstAdoptionTick = journal.VersionTransitions[first].AdoptedAtGameTick;
        if (routes.Any(route => route is null || route.LastSample is null
            || route.LastSample.GameTick < 0 || route.LastSample.GameTick > firstAdoptionTick))
            return false;

        return journal.VersionTransitions.Skip(first).All(change =>
            change.AdoptedAtGameTick <= journal.CapturedAtGameTick);
    }
}
