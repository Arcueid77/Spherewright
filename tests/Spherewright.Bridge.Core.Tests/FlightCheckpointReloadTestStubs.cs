using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.RuntimeDescriptor;

namespace Spherewright.Plugin.Game;

// TEST ONLY. Production recovery coordinator/store execute against these copied
// native/session facts. They do not prove Unity adoption, real saves or Windows ACLs.
internal static partial class DSPGame
{
    // Counts entry even when the native substitute throws before a load completes.
    internal static int DispatchCalls;
}

internal sealed partial class GameSessionTracker
{
    internal OwnedWorldResumeTicketStore ResumeTicketStore { get; set; } = null!;
    private string? _currentFlightCheckpointLoadSourceKind;
    private long? _currentFlightCheckpointSourceGameTick;
    private string? _currentFlightCheckpointSourceFingerprint;
    private string? _currentFlightCheckpointSourceContentFingerprint;
    private string? _expectedFlightCheckpointLoadSourceKind;
    private long? _expectedFlightCheckpointSourceGameTick;
    private string? _expectedFlightCheckpointSourceFingerprint;
    private string? _expectedFlightCheckpointSourceContentFingerprint;
    private string? _expectedOriginalReturnContinuationActionId;
    internal long? CurrentFlightCheckpointSourceGameTick => _currentFlightCheckpointSourceGameTick;
    internal string? CurrentFlightCheckpointSourceFingerprint => _currentFlightCheckpointSourceFingerprint;
    internal string? CurrentFlightCheckpointSourceContentFingerprint => _currentFlightCheckpointSourceContentFingerprint;
    internal string? CurrentFlightCheckpointLoadSourceKind => _currentFlightCheckpointLoadSourceKind;
    internal string? FlightCheckpointAdoptionError { get; set; }
    internal FlightCheckpointTicket? ExpectedFlightCheckpoint { get; private set; }
    internal int FlightExpectationCalls { get; private set; }
    internal int FlightExpectationCancellationCalls { get; private set; }
    internal int QuarantineCalls { get; private set; }
    internal int ClearQuarantineCalls { get; private set; }
    internal string? QuarantineReason { get; private set; }

    internal void ExpectNextSessionToBeLoadedFromFlightCheckpoint(
        FlightCheckpointTicket ticket, OwnedSaveRecoveryLease checkpointLease,
        string loadSourceKind = "flight_checkpoint", string? continuationActionId = null)
    {
        if (ExpectedFlightCheckpoint is not null) throw new InvalidOperationException("Test expectation is already armed.");
        ExpectedFlightCheckpoint = ticket;
        SourceLease = checkpointLease;
        _expectedFlightCheckpointLoadSourceKind = loadSourceKind;
        _expectedFlightCheckpointSourceGameTick = checkpointLease.Prefix.GameTick;
        _expectedFlightCheckpointSourceFingerprint = checkpointLease.Fingerprint;
        _expectedFlightCheckpointSourceContentFingerprint = checkpointLease.ContentFingerprint;
        _expectedOriginalReturnContinuationActionId = continuationActionId;
        FlightExpectationCalls++;
        FlightCheckpointAdoptionError = null;
    }

    internal void CancelExpectedFlightCheckpointSession()
    {
        FlightExpectationCancellationCalls++;
        FinishExpectedFlightCheckpointAdoptionForTest();
    }

    internal void FinishExpectedFlightCheckpointAdoptionForTest()
    {
        ExpectedFlightCheckpoint = null;
        _currentFlightCheckpointLoadSourceKind = _expectedFlightCheckpointLoadSourceKind;
        _currentFlightCheckpointSourceGameTick = _expectedFlightCheckpointSourceGameTick;
        _currentFlightCheckpointSourceFingerprint = _expectedFlightCheckpointSourceFingerprint;
        _currentFlightCheckpointSourceContentFingerprint = _expectedFlightCheckpointSourceContentFingerprint;
        Snapshot.FlightCheckpointLoadSourceKind = _currentFlightCheckpointLoadSourceKind;
        Snapshot.FlightCheckpointLoadSourceGameTick = _currentFlightCheckpointSourceGameTick;
        Snapshot.FlightCheckpointLoadSourceFileFingerprint = _currentFlightCheckpointSourceFingerprint;
        Snapshot.FlightCheckpointLoadSourceContentFingerprint = _currentFlightCheckpointSourceContentFingerprint;
        _expectedFlightCheckpointLoadSourceKind = null;
        _expectedFlightCheckpointSourceGameTick = null;
        _expectedFlightCheckpointSourceFingerprint = null;
        _expectedFlightCheckpointSourceContentFingerprint = null;
        _expectedOriginalReturnContinuationActionId = null;
        SourceLease?.Dispose();
        SourceLease = null;
    }

    private void DisposeFlightCheckpointExpectation() => ExpectedFlightCheckpoint = null;

    internal void QuarantineWritesOnMainThread(string actionId, string reason)
    {
        QuarantineCalls++;
        if (!IsCurrentSessionOwned || Snapshot.WriteHealth == WriteHealthStates.Quarantined) return;
        Snapshot.WriteHealth = WriteHealthStates.Quarantined;
        Snapshot.WriteQuarantineActionId = actionId;
        Snapshot.WritesAllowed = false;
        QuarantineReason = reason;
        UpdatePausedSaveQuarantineShell(actionId, reason);
    }

    internal bool TryClearQuarantineOnMainThread(string expectedActionId, string expectedReason, out string? rejection)
    {
        ClearQuarantineCalls++;
        rejection = null;
        if (!IsCurrentSessionOwned || Snapshot.WriteHealth != WriteHealthStates.Quarantined
            || !string.Equals(Snapshot.WriteQuarantineActionId, expectedActionId, StringComparison.Ordinal)
            || !string.Equals(QuarantineReason, expectedReason, StringComparison.Ordinal))
        {
            rejection = "Test quarantine identity or reason does not match the original action.";
            return false;
        }
        Snapshot.WriteHealth = WriteHealthStates.Healthy;
        _writeHealth = WriteHealthStates.Healthy;
        _writeQuarantineActionId = _writeQuarantineReason = null;
        Snapshot.WriteQuarantineActionId = null;
        Snapshot.WritesAllowed = true;
        Snapshot.WriteBlockers.RemoveAll(b => b.Code == Spherewright.Contracts.Errors.BridgeErrorCodes.WriteSubsystemQuarantined);
        QuarantineReason = null;
        return true;
    }
}

internal sealed partial class NormalGameActionCoordinator
{
    internal bool ReloadAllowed { get; set; } = true;
    internal bool HasFailedFlight { get; set; } = true;
    internal string? FailedFlightCheckpointId { get; set; }
    internal Action? BeforeCanReload { get; set; }
    internal int ReloadStartingCalls { get; private set; }
    internal string? ReloadStartingCheckpointId { get; private set; }

    internal bool CanReloadFlightCheckpointOnMainThread(FlightCheckpointTicket ticket, out string rejection)
    {
        BeforeCanReload?.Invoke();
        rejection = ReloadAllowed ? string.Empty : "A synthetic unrelated action still owns the write channel.";
        return ReloadAllowed;
    }

    internal bool HasRecoveryRequiredFlightOnMainThread(string checkpointId) =>
        HasFailedFlight && string.Equals(checkpointId, FailedFlightCheckpointId, StringComparison.Ordinal);

    internal void NotifyFlightCheckpointReloadStartingOnMainThread(FlightCheckpointTicket ticket)
    {
        ReloadStartingCalls++;
        ReloadStartingCheckpointId = ticket.CheckpointId;
    }
}
