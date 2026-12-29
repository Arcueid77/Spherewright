using BepInEx.Logging;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.RuntimeDescriptor;
using Spherewright.Plugin.Transport;

namespace Spherewright.Plugin.Game;

internal sealed partial class GameSessionTracker : IDisposable
{
    private readonly bool _writesConfigured;
    private readonly bool _userSaveImportConfigured;
    private readonly string _gameVersion;
    private readonly ManualLogSource _logger;
    private readonly OwnedWorldResumeTicketStore _resumeTickets;
    private readonly FlightCheckpointStore _flightCheckpoints;
    private GameData? _observedData;
    private GameData? _ownedData;
    private string? _expectedOwnedSaveName;
    private string? _ownedSaveName;
    private string? _sessionId;
    private int _lastPlanetId;
    private long _revision;
    private long _ownedSessionStartTick;
    private long? _lastOwnedSaveGameTick;
    private string _ownedSaveState = OwnedSaveStates.None;
    private string? _ownedSaveError;
    private string _writeHealth = WriteHealthStates.Healthy;
    private string? _writeQuarantineActionId;
    private string? _writeQuarantineReason;
    private OwnedWorldResumeTicket? _expectedResumeTicket;
    private OwnedWorldResumeTicket? _pendingJournalResumeTicket;
    private OwnedSaveRecoveryLease? _resumeSourceLease;
    private OwnedSaveRecoveryLease? _resumePrimaryLease;
    private TrialSaveMigrationBinding? _trialPrimaryMigrationBinding;
    private IDisposable? _reauthorizationJournalLease;
    private DateTimeOffset _resumeSourceLeaseAcquiredAtUtc;
    private string? _resumeAdoptionError;
    private FlightCheckpointTicket? _expectedFlightCheckpoint;
    private OwnedSaveRecoveryLease? _flightCheckpointSourceLease;
    private DateTimeOffset _flightCheckpointLeaseAcquiredAtUtc;
    private string? _expectedFlightCheckpointLoadSourceKind;
    private long? _expectedFlightCheckpointSourceGameTick;
    private string? _expectedFlightCheckpointSourceFingerprint;
    private string? _expectedFlightCheckpointSourceContentFingerprint;
    private string? _expectedOriginalReturnContinuationActionId;
    private string? _currentFlightCheckpointId;
    private bool _currentSessionLoadedFromFlightCheckpoint;
    private string? _currentFlightCheckpointLoadSourceKind;
    private long? _currentFlightCheckpointSourceGameTick;
    private string? _currentFlightCheckpointSourceFingerprint;
    private string? _currentFlightCheckpointSourceContentFingerprint;
    private string? _flightCheckpointAdoptionError;

    public GameSessionTracker(
        bool writesConfigured,
        bool userSaveImportConfigured,
        string gameVersion,
        OwnedWorldResumeTicketStore resumeTickets,
        FlightCheckpointStore flightCheckpoints,
        ManualLogSource logger)
    {
        _writesConfigured = writesConfigured;
        _userSaveImportConfigured = userSaveImportConfigured;
        _gameVersion = gameVersion;
        _resumeTickets = resumeTickets;
        _flightCheckpoints = flightCheckpoints;
        _logger = logger;
    }

    public bool GameLoaded { get; private set; }

    public bool IsCurrentSessionOwned =>
        GameLoaded
        && _ownedData is not null
        && ReferenceEquals(_ownedData, _observedData);

    public string? SessionId => _sessionId;

    public string? OwnedSaveName => IsCurrentSessionOwned ? _ownedSaveName : null;

    public bool CurrentOwnedSessionStartedAsNewGame { get; private set; }

    public long Revision => _revision;

    // Original consumed planned-restart watermark, not the later automatic resave.
    // Null for new/imported/manual worlds, legacy tickets and checkpoint/quarantine reloads.
    public long? ConfirmedPlannedResumeMinimumGameTick { get; private set; }

    internal TrialSaveMigrationBinding? TrialPrimaryMigrationBinding =>
        _trialPrimaryMigrationBinding?.MatchesSession(_sessionId, _gameVersion, _ownedSaveName) == true
            ? _trialPrimaryMigrationBinding : null;

    public string WriteHealth => _writeHealth;

    public string? WriteQuarantineActionId => _writeQuarantineActionId;

    public string? WriteQuarantineReason => _writeQuarantineReason;

    public string? ResumeAdoptionError => _resumeAdoptionError;

    public string? FlightCheckpointAdoptionError => _flightCheckpointAdoptionError;

    public string? CurrentFlightCheckpointId => _currentFlightCheckpointId;

    public bool CurrentSessionLoadedFromFlightCheckpoint => _currentSessionLoadedFromFlightCheckpoint;

    internal string? CurrentFlightCheckpointLoadSourceKind => _currentFlightCheckpointLoadSourceKind;
    internal long? CurrentFlightCheckpointSourceGameTick => _currentFlightCheckpointSourceGameTick;
    internal string? CurrentFlightCheckpointSourceFingerprint => _currentFlightCheckpointSourceFingerprint;
    internal string? CurrentFlightCheckpointSourceContentFingerprint => _currentFlightCheckpointSourceContentFingerprint;
    internal OwnedWorldResumeTicketStore ResumeTicketStore => _resumeTickets;

    internal bool TryCaptureCompletedHomeSaveContinuation(OwnedWorldResumeTicket resumeTicket,
        OwnedSaveRecoveryLease source, OwnedSaveRecoveryLease primary, long expectedSourceGameTick,
        bool consumedSavedDataIdentity,
        out CompletedHomeSaveContinuationProof? proof, out string rejection)
        => _flightCheckpoints.TryCaptureCompletedHomeSaveContinuation(resumeTicket, source, primary,
            expectedSourceGameTick, consumedSavedDataIdentity, out proof, out rejection);

    internal bool TryCaptureClosedHomeSaveContinuation(OwnedWorldResumeTicket openedTicket,
        OwnedWorldResumeTicket originalHealthyTicket, string ancestryFingerprint,
        OwnedSaveRecoveryLease source, OwnedSaveRecoveryLease primary, long expectedSourceGameTick,
        out ClosedHomeSaveContinuationProof? proof, out string rejection)
        => _flightCheckpoints.TryCaptureClosedHomeSaveContinuation(openedTicket, originalHealthyTicket,
            ancestryFingerprint, source, primary, expectedSourceGameTick, out proof, out rejection);

    internal bool TryValidateSuccessfulVoyagerHomeLanding(VoyagerJourneyRecord expectedJourney,
        out FlightCheckpointTicket? checkpoint, out string rejection)
        => _flightCheckpoints.TryValidateSuccessfulVoyagerHomeLanding(expectedJourney, out checkpoint, out rejection);

    public OwnedWorldGameplayJournalCheckpoint? PendingResumeGameplayJournalCheckpoint =>
        _pendingJournalResumeTicket?.GameplayJournalCheckpoint;

    public string? PendingResumeSourceGameVersion => _pendingJournalResumeTicket?.GameVersion;

    public bool CanMigratePendingResumeJournal(string sourceVersion) =>
        _pendingJournalResumeTicket is not null && _reauthorizationJournalLease is not null
        && _resumeSourceLease is not null && IsCurrentSessionOwned
        && _pendingJournalResumeTicket.GameVersion == sourceVersion
        && OwnedWorldVersionCompatibilityPolicy.IsSupportedMigration(sourceVersion, _gameVersion);

    public void ReleaseJournalLeaseForVersionMigration(OwnedWorldGameplayJournalCheckpoint checkpoint, string sourceVersion)
    {
        if (!CanMigratePendingResumeJournal(sourceVersion)
            || !ReferenceEquals(checkpoint, _pendingJournalResumeTicket!.GameplayJournalCheckpoint))
            throw new InvalidOperationException("No exact adopted reauthorization journal is available for migration.");
        // Keep the primary lease and pending checkpoint: saving and ordinary writes
        // remain blocked until the new transition is durable and continuity is confirmed.
        _reauthorizationJournalLease!.Dispose();
        _reauthorizationJournalLease = null;
    }

    private Func<OwnedWorldGameplayJournalCheckpoint>? _gameplayJournalCheckpointProvider;

    public void SetGameplayJournalCheckpointProvider(
        Func<OwnedWorldGameplayJournalCheckpoint> gameplayJournalCheckpointProvider)
    {
        if (gameplayJournalCheckpointProvider is null)
        {
            throw new ArgumentNullException(nameof(gameplayJournalCheckpointProvider));
        }

        if (_gameplayJournalCheckpointProvider is not null)
        {
            throw new InvalidOperationException("The gameplay-journal checkpoint provider is already configured.");
        }

        _gameplayJournalCheckpointProvider = gameplayJournalCheckpointProvider;
    }

    public void ExpectNextSessionToBeOwned(string saveName)
    {
        if (string.IsNullOrWhiteSpace(saveName))
        {
            throw new ArgumentException("An owned save name is required.", nameof(saveName));
        }

        if (((GameMain.data is not null || GameMain.isRunning) && !DSPGame.IsMenuDemo)
            || _expectedOwnedSaveName is not null
            || _expectedResumeTicket is not null
            || _expectedFlightCheckpoint is not null)
        {
            throw new InvalidOperationException("An owned new world can only be armed from an idle main menu.");
        }

        _expectedOwnedSaveName = saveName;
        _ownedSaveState = OwnedSaveStates.WaitingForWorld;
        _ownedSaveError = null;
    }

    public void CancelExpectedOwnedSession()
    {
        _expectedOwnedSaveName = null;
        if (!IsCurrentSessionOwned)
        {
            _ownedSaveState = OwnedSaveStates.None;
            _ownedSaveError = null;
        }
    }

    public void UpdateOnMainThread()
    {
        if (_flightCheckpointSourceLease is not null
            && DateTimeOffset.UtcNow - _flightCheckpointLeaseAcquiredAtUtc > TimeSpan.FromMinutes(5))
        {
            CancelExpectedFlightCheckpointSession();
            _flightCheckpointAdoptionError = "The exact checkpoint load exceeded its protected adoption wait; inspect the original action without replay.";
        }
        if (_resumeSourceLease is not null
            && DateTimeOffset.UtcNow - _resumeSourceLeaseAcquiredAtUtc > TimeSpan.FromMinutes(5))
        {
            const string rejection = "Verified recovery did not complete adoption and Journal validation within its bounded wait; no fallback or primary save is allowed.";
            if (_pendingJournalResumeTicket is not null) RejectResumeGameplayJournalContinuityOnMainThread(rejection);
            CancelExpectedResumedSession();
            _resumeAdoptionError = rejection;
        }
        // DSP keeps a synthetic GameData alive for the animated main-menu demo.
        // Treating that demo as a loaded world can consume a pending exact-load
        // expectation before DSPGame.StartGame has created the real save loader.
        var running = GameMain.isRunning && GameMain.data is not null && !DSPGame.IsMenuDemo;
        var currentData = running ? GameMain.data : null;
        if (!running || currentData is null)
        {
            if (GameLoaded || _observedData is not null)
            {
                CancelRemoteResumeAdmission();
                if (_expectedResumeTicket is not null || _pendingJournalResumeTicket is not null
                    || (_ownedSaveState == OwnedSaveStates.WaitingToSave && ConfirmedPlannedResumeMinimumGameTick.HasValue))
                {
                    _resumeAdoptionError = "The recovery world exited before protected adoption completed.";
                    CancelExpectedResumedSession();
                }
                _observedData = null;
                _ownedData = null;
                _ownedSaveName = null;
                _sessionId = null;
                ConfirmedPlannedResumeMinimumGameTick = null;
                _lastPlanetId = 0;
                _revision = 0;
                _lastOwnedSaveGameTick = null;
                _writeHealth = WriteHealthStates.Healthy;
                _writeQuarantineActionId = null;
                _writeQuarantineReason = null;
                _currentFlightCheckpointId = null;
                _currentSessionLoadedFromFlightCheckpoint = false;
                _currentFlightCheckpointLoadSourceKind = null;
                _currentFlightCheckpointSourceGameTick = null;
                _currentFlightCheckpointSourceFingerprint = null;
                _currentFlightCheckpointSourceContentFingerprint = null;
                _pendingJournalResumeTicket = null;
                _trialPrimaryMigrationBinding = null;
                CurrentOwnedSessionStartedAsNewGame = false;
            }

            GameLoaded = false;
            return;
        }

        if (!GameLoaded || !ReferenceEquals(_observedData, currentData))
        {
            if (GameLoaded) CancelRemoteResumeAdmission();
            if (GameLoaded && (_expectedResumeTicket is not null || _pendingJournalResumeTicket is not null
                || (_ownedSaveState == OwnedSaveStates.WaitingToSave && ConfirmedPlannedResumeMinimumGameTick.HasValue)))
            {
                const string rejection = "The recovery GameData changed before the protected primary resave; no primary save is allowed.";
                if (_pendingJournalResumeTicket is not null) RejectResumeGameplayJournalContinuityOnMainThread(rejection);
                CancelExpectedResumedSession();
                _resumeAdoptionError = rejection;
            }
            _observedData = currentData;
            _sessionId = Guid.NewGuid().ToString("D");
            ConfirmedPlannedResumeMinimumGameTick = null;
            _revision = 1;
            _currentFlightCheckpointId = null;
            _currentSessionLoadedFromFlightCheckpoint = false;
            _currentFlightCheckpointLoadSourceKind = null;
            _currentFlightCheckpointSourceGameTick = null;
            _currentFlightCheckpointSourceFingerprint = null;
            _currentFlightCheckpointSourceContentFingerprint = null;
            _writeHealth = WriteHealthStates.Healthy;
            _writeQuarantineActionId = null;
            _writeQuarantineReason = null;
            _lastPlanetId = 0;
            GameLoaded = true;

            if (_expectedOwnedSaveName is not null)
            {
                _ownedData = currentData;
                _ownedSaveName = _expectedOwnedSaveName;
                _expectedOwnedSaveName = null;
                _ownedSaveState = OwnedSaveStates.WaitingToSave;
                _ownedSessionStartTick = GameMain.gameTick;
                _lastOwnedSaveGameTick = null;
                CurrentOwnedSessionStartedAsNewGame = true;
                _logger.LogInfo("Spherewright adopted the newly created ordinary peaceful world");
            }
            else if (_expectedResumeTicket is not null)
            {
                _ownedData = null;
                _ownedSaveName = null;
                _ownedSaveState = OwnedSaveStates.WaitingForWorld;
                _ownedSaveError = null;
                _logger.LogInfo("Spherewright detected the exact one-time owned-world resume load and is validating provenance");
            }
            else if (_expectedFlightCheckpoint is not null)
            {
                _ownedData = null;
                _ownedSaveName = null;
                _ownedSaveState = OwnedSaveStates.WaitingForWorld;
                _ownedSaveError = null;
                _logger.LogInfo("Spherewright detected an exact flight-checkpoint reload and is validating provenance");
            }
            else
            {
                _ownedData = null;
                _ownedSaveName = null;
                _ownedSaveState = OwnedSaveStates.None;
                _ownedSaveError = null;
                _currentFlightCheckpointId = null;
                _currentSessionLoadedFromFlightCheckpoint = false;
                CurrentOwnedSessionStartedAsNewGame = false;
                _logger.LogWarning("Spherewright detected an unowned game session; save and factory reads are blocked");
            }
        }

        if (_expectedFlightCheckpoint is not null && !IsCurrentSessionOwned)
        {
            if (!ExpectedFlightCheckpointSourceMatches(_expectedFlightCheckpoint, out var sourceRejection))
            {
                _flightCheckpointAdoptionError = sourceRejection;
                _expectedFlightCheckpoint = null;
                ReleaseFlightCheckpointSourceLease();
                ClearExpectedFlightCheckpointSource();
                _ownedSaveState = OwnedSaveStates.None;
                _logger.LogError("Spherewright rejected a flight-checkpoint load because its exact source lease changed");
                return;
            }
            if (!TryValidateFlightCheckpointCandidate(currentData, _expectedFlightCheckpoint,
                    _expectedFlightCheckpointLoadSourceKind!, _expectedFlightCheckpointSourceGameTick!.Value,
                    out var pending, out var rejection))
            {
                if (pending)
                {
                    return;
                }

                _flightCheckpointAdoptionError = rejection;
                _expectedFlightCheckpoint = null;
                ReleaseFlightCheckpointSourceLease();
                ClearExpectedFlightCheckpointSource();
                _ownedSaveState = OwnedSaveStates.None;
                _logger.LogError("Spherewright rejected a flight-checkpoint reload because provenance did not match");
                return;
            }

            var ticket = _expectedFlightCheckpoint;
            var sourceKind = _expectedFlightCheckpointLoadSourceKind;
            var sourceGameTick = _expectedFlightCheckpointSourceGameTick;
            var sourceFingerprint = _expectedFlightCheckpointSourceFingerprint;
            var sourceContentFingerprint = _expectedFlightCheckpointSourceContentFingerprint;
            _ownedData = currentData;
            _ownedSaveName = ticket.OwnedSaveName;
            _expectedFlightCheckpoint = null;
            ReleaseFlightCheckpointSourceLease();
            _ownedSaveState = OwnedSaveStates.Saved;
            _ownedSaveError = null;
            _ownedSessionStartTick = GameMain.gameTick;
            _lastOwnedSaveGameTick = sourceKind == "fixed_last_exit" ? sourceGameTick : ticket.SavedGameTick;
            _currentFlightCheckpointId = ticket.CheckpointId;
            _currentSessionLoadedFromFlightCheckpoint = true;
            _currentFlightCheckpointLoadSourceKind = sourceKind;
            _currentFlightCheckpointSourceGameTick = sourceGameTick;
            _currentFlightCheckpointSourceFingerprint = sourceFingerprint;
            _currentFlightCheckpointSourceContentFingerprint = sourceContentFingerprint;
            ClearExpectedFlightCheckpointSource();
            CurrentOwnedSessionStartedAsNewGame = false;
            _logger.LogInfo("Spherewright adopted the exact reusable pre-flight checkpoint without replacing the primary owned save");
        }

        if (_expectedResumeTicket is not null && !IsCurrentSessionOwned)
        {
            if (_savedWorldOpen is not null && (!_savedWorldOpen.LoadObserved || _savedWorldOpen.FirstFailure is not null
                || _resumeAdoptionError is not null)) return;
            if (HasPendingRemoteResumeAdoption && !_remoteResumeLoadCompleteObserved)
                return; // Only the exact Native loader event crosses this boundary.
            if (!TryValidateResumeCandidate(currentData, _expectedResumeTicket,
                    _resumeSourceLease?.Prefix.GameTick, out var pending, out var rejection))
            {
                if (pending)
                {
                    return;
                }

                _resumeAdoptionError = rejection;
                _resumeTickets.Consume(_expectedResumeTicket.ResumeToken);
                _expectedResumeTicket = null;
                CancelRemoteResumeAdmission();
                ReleaseResumeSourceLease();
                _ownedSaveState = OwnedSaveStates.None;
                _logger.LogError("Spherewright rejected an owned-world resume candidate because provenance did not match");
                return;
            }

            var ticket = _expectedResumeTicket;
            _ownedData = currentData;
            _ownedSaveName = ticket.OwnedSaveName;
            _expectedResumeTicket = null;
            _ownedSaveState = OwnedSaveStates.WaitingToSave;
            StopPreviousAutomationForSavedWorldOpen();
            _ownedSaveError = null;
            _ownedSessionStartTick = GameMain.gameTick;
            _lastOwnedSaveGameTick = null;
            if (ticket.GameplayJournalCheckpoint is null)
            {
                _resumeTickets.Consume(ticket.ResumeToken);
            }
            else
            {
                _pendingJournalResumeTicket = ticket;
            }
            CurrentOwnedSessionStartedAsNewGame = false;
            _logger.LogInfo(ticket.GameplayJournalCheckpoint is null
                ? "Spherewright adopted the exact normally saved owned world through legacy one-time restart-resume proof"
                : "Spherewright adopted the exact normally saved owned world and is validating its protected gameplay-journal checkpoint");
        }

        if (!IsCurrentSessionOwned)
        {
            return;
        }

        var localPlanetId = currentData.localPlanet?.id ?? 0;
        if (_lastPlanetId != 0 && localPlanetId != _lastPlanetId)
        {
            _revision++;
        }

        _lastPlanetId = localPlanetId;
        if(!BindLoadedReturnOnlyContinuation())
        {FailRemoteResumeAdmission("return_only_loaded_session_binding_unproved");return;}
        if (!BindLoadedFailedLandingAdmission())
        { FailRemoteResumeAdmission("failed_landing_loaded_session_binding_unproved"); return; }
        GuardReturnOnlyTaskOnMainThread();
        TrySaveOwnedWorldOnMainThread(currentData);
    }

    public void ConfirmResumeGameplayJournalContinuityOnMainThread(
        OwnedWorldGameplayJournalCheckpoint checkpoint)
    {
        var ticket = _pendingJournalResumeTicket;
        if (ticket?.GameplayJournalCheckpoint is null
            || !ReferenceEquals(ticket.GameplayJournalCheckpoint, checkpoint)
            || !IsCurrentSessionOwned)
        {
            throw new InvalidOperationException("No matching resumed gameplay-journal checkpoint is pending.");
        }

        if (_savedWorldOpen is not null)
        {
            ConfirmSavedWorldOpenJournal(ticket, checkpoint);
            return;
        }
        if (OwnedWorldVersionCompatibilityPolicy.IsTrialPrimaryMigration(ticket.GameVersion, _gameVersion)
            && _resumeSourceLease is { } migrationSource
            && migrationSource.Prefix.GameVersion == ticket.GameVersion
            && migrationSource.Prefix.GameTick == ticket.MinimumGameTick
            && migrationSource.Prefix.MatchesExpectedIdentity
            && !string.IsNullOrWhiteSpace(_ownedSaveName)
            && !string.IsNullOrWhiteSpace(_sessionId))
        {
            _trialPrimaryMigrationBinding = new TrialSaveMigrationBinding(
                ticket.GameVersion, _gameVersion, migrationSource.Fingerprint,
                migrationSource.Prefix.GameTick, _ownedSaveName!, _sessionId!);
        }
        _resumeTickets.Consume(ticket.ResumeToken);
        ConfirmedPlannedResumeMinimumGameTick = _pendingRemoteResumeEvidence is null && string.IsNullOrWhiteSpace(ticket.QuarantineActionId)
            ? _resumeSourceLease?.Prefix.GameTick ?? ticket.MinimumGameTick : (long?)null;
        _pendingJournalResumeTicket = null;
        if (_pendingRemoteResumeEvidence is not null)
        {
            if (_pendingRemoteResumeEvidence.JournalJson != PluginJson.Serialize(checkpoint))
                throw new InvalidOperationException("remote_resume_original_journal_checkpoint_changed");
            _remoteResumeJournalConfirmed = true;
            return; // Retain all leases until the strict pre-player admission.
        }
        ReleaseResumeSourceLease();
        _logger.LogInfo("Spherewright confirmed gameplay-journal continuity and consumed the one-time resume ticket");
    }

    public void RejectResumeGameplayJournalContinuityOnMainThread(string rejection)
    {
        if (_savedWorldOpen is not null)
            _savedWorldOpen.ConfirmJournal(GameMain.data, GameMain.gameTick, false, () => { });
        if (_pendingJournalResumeTicket is null)
        {
            return;
        }

        if (_pendingRemoteResumeEvidence is not null) FailRemoteResumeAdmission("remote_resume_original_journal_rejected");
        CancelRemoteResumeAdmission();
        _pendingJournalResumeTicket = null;
        ReleaseResumeSourceLease();
        _ownedData = null;
        ConfirmedPlannedResumeMinimumGameTick = null;
        _ownedSaveName = null;
        _ownedSaveState = OwnedSaveStates.None;
        _ownedSaveError = null;
        _lastOwnedSaveGameTick = null;
        _currentFlightCheckpointId = null;
        _currentSessionLoadedFromFlightCheckpoint = false;
        CurrentOwnedSessionStartedAsNewGame = false;
        _resumeAdoptionError = string.IsNullOrWhiteSpace(rejection)
            ? "The resumed gameplay journal did not match its protected checkpoint."
            : rejection;
        _revision++;
        _logger.LogError("Spherewright rejected resumed-world ownership because gameplay-journal continuity could not be proved");
    }

    public SessionState CaptureOnMainThread()
    {
        UpdateOnMainThread();
        if (!GameLoaded || _observedData is null)
        {
            var idle = new SessionState
            {
                BridgeConnected = true,
                GameLoaded = false,
                OwnedBySpherewright = false,
                AccessRestricted = false,
                GameVersion = _gameVersion,
                Revision = 0,
                PeacefulMode = PeacefulModeStates.Unknown,
                SandboxMode = SandboxModeStates.Unknown,
                WritesAllowed = false,
                WriteHealth = _writeHealth,
                OwnedSaveState = _ownedSaveState,
                OwnedSaveError = _ownedSaveError,
                RestartResumeAvailable = _resumeTickets.HasCurrentTicket,
                RestartResumeToken = _resumeTickets.CurrentResumeToken,
                UserSaveImportConfigured = _userSaveImportConfigured,
                Capabilities = CreateIdleCapabilities(),
            };
            ApplyFlightCheckpointState(idle);
            return idle;
        }

        if (!IsCurrentSessionOwned)
        {
            return new SessionState
            {
                BridgeConnected = true,
                GameLoaded = true,
                OwnedBySpherewright = false,
                AccessRestricted = true,
                GameVersion = _gameVersion,
                SessionId = _sessionId,
                Revision = _revision,
                PeacefulMode = PeacefulModeStates.Unknown,
                SandboxMode = SandboxModeStates.Unknown,
                WritesAllowed = false,
                WriteHealth = _writeHealth,
                WriteQuarantineActionId = _writeQuarantineActionId,
                OwnedSaveState = OwnedSaveStates.None,
                UserSaveImportConfigured = _userSaveImportConfigured,
                Capabilities = CreateUnownedCapabilities(),
            };
        }

        var descriptor = _observedData.gameDesc;
        var peacefulState = descriptor is null
            ? PeacefulModeStates.Unknown
            : descriptor.isPeaceMode
                ? PeacefulModeStates.ConfirmedPeaceful
                : PeacefulModeStates.ConfirmedCombat;
        var sandboxState = descriptor is null
            ? SandboxModeStates.Unknown
            : descriptor.isSandboxMode || GameMain.sandboxToolsEnabled
                ? SandboxModeStates.Enabled
                : SandboxModeStates.ConfirmedDisabled;
        var localPlanet = _observedData.localPlanet;
        var blockers = CreateWriteBlockers(peacefulState);
        var writesAllowed = blockers.Count == 0;

        var performance = GameRuntimePerformanceReader.Capture(_gameVersion, _sessionId, localPlanet?.id,
            _resumeTickets.Admission, out var performanceWarning);
        var owned = new SessionState
        {
            BridgeConnected = true,
            GameLoaded = true,
            OwnedBySpherewright = true,
            AccessRestricted = false,
            GameVersion = _gameVersion,
            SessionId = _sessionId,
            SaveName = _ownedSaveName,
            GameTick = GameMain.gameTick,
            Performance = performance,
            PerformanceWarning = performanceWarning,
            Revision = _revision,
            LocalPlanetId = localPlanet?.id,
            LocalPlanetName = localPlanet?.displayName,
            PeacefulMode = peacefulState,
            SandboxMode = sandboxState,
            ResourceMultiplier = descriptor?.resourceMultiplier,
            WritesAllowed = writesAllowed,
            WriteHealth = _writeHealth,
            WriteQuarantineActionId = _writeQuarantineActionId,
            WriteBlockers = blockers,
            OwnedSaveState = _ownedSaveState,
            OwnedSaveError = _ownedSaveError,
            LastOwnedSaveGameTick = _lastOwnedSaveGameTick,
            RestartResumeAvailable = _resumeTickets.HasCurrentTicket,
            RestartResumeToken = _resumeTickets.CurrentResumeToken,
            CurrentSessionLoadedFromFlightCheckpoint = _currentSessionLoadedFromFlightCheckpoint,
            FlightCheckpointLoadSourceKind = _currentFlightCheckpointLoadSourceKind,
            FlightCheckpointLoadSourceGameTick = _currentFlightCheckpointSourceGameTick,
            FlightCheckpointLoadSourceFileFingerprint = _currentFlightCheckpointSourceFingerprint,
            FlightCheckpointLoadSourceContentFingerprint = _currentFlightCheckpointSourceContentFingerprint,
            UserSaveImportConfigured = _userSaveImportConfigured,
            Capabilities = CreateOwnedCapabilities(writesAllowed, _writeHealth),
        };
        ApplyFlightCheckpointState(owned);
        ApplyReturnOnlyTaskState(owned);
        return owned;
    }

    private List<string> CreateIdleCapabilities()
    {
        var capabilities = new List<string> { "bridge.status", "new-game.create", "owned-game.resume", "action.read" };
        if (_flightCheckpoints.HasCurrentTicket)
        {
            capabilities.Add("flight-checkpoint.reload");
        }

        return capabilities;
    }

    private List<string> CreateUnownedCapabilities()
    {
        var capabilities = new List<string> { "bridge.status", "session.safe-status" };
        if (_userSaveImportConfigured
            && string.Equals(_writeHealth, WriteHealthStates.Healthy, StringComparison.Ordinal))
        {
            capabilities.Add("user-save.import.prepare");
        }

        return capabilities;
    }

    public bool TryGetCurrentUnownedImportCandidateOnMainThread(
        string? requestedSessionId,
        out GameData? data,
        out string rejection)
    {
        UpdateOnMainThread();
        data = null;
        rejection = string.Empty;
        if (!GameLoaded || _observedData is null || GameMain.data is null)
        {
            rejection = "No ordinary game is loaded.";
            return false;
        }

        if (IsCurrentSessionOwned)
        {
            rejection = "The current world is already Spherewright-owned.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(requestedSessionId)
            || !string.Equals(requestedSessionId, _sessionId, StringComparison.Ordinal))
        {
            rejection = "The requested unowned session is stale.";
            return false;
        }

        if (_expectedOwnedSaveName is not null
            || _expectedResumeTicket is not null
            || _expectedFlightCheckpoint is not null)
        {
            rejection = "Another protected world-adoption flow is active.";
            return false;
        }

        if (!ReferenceEquals(_observedData, GameMain.data))
        {
            rejection = "The current world identity changed.";
            return false;
        }

        data = _observedData;
        return true;
    }

    private void ApplyFlightCheckpointState(SessionState state)
    {
        var ticket = _flightCheckpoints.CurrentTicket;
        if (ticket is null
            || (state.OwnedBySpherewright
                && !string.Equals(state.SaveName, ticket.OwnedSaveName, StringComparison.Ordinal)))
        {
            return;
        }

        state.FlightCheckpointAvailable = true;
        state.FlightCheckpointId = ticket.CheckpointId;
        state.FlightCheckpointReloadToken = ticket.ReloadToken;
        state.FlightCheckpointOriginPlanetId = ticket.OriginPlanetId;
        state.FlightCheckpointDestinationPlanetId = ticket.DestinationPlanetId;
        state.FlightCheckpointGameTick = ticket.SavedGameTick;
        if (!state.Capabilities.Contains("flight-checkpoint.reload"))
        {
            state.Capabilities.Add("flight-checkpoint.reload");
        }
    }

    public void IncrementRevisionOnMainThread()
    {
        if (IsCurrentSessionOwned)
        {
            _revision++;
        }
    }

    public bool TryImportCurrentSessionAsOwnedCopyOnMainThread(
        string expectedSessionId,
        long expectedRevision,
        GameData expectedData,
        string newOwnedSaveName,
        string actionId,
        out long? savedGameTick,
        out bool outcomeUnknown,
        out string? rejection)
    {
        savedGameTick = null;
        outcomeUnknown = false;
        rejection = null;
        if (!UserSaveImportSafetyPolicy.IsEnabled(_writesConfigured, _userSaveImportConfigured)
            || !string.Equals(_writeHealth, WriteHealthStates.Healthy, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(newOwnedSaveName)
            || newOwnedSaveName.Length > 96
            || !Guid.TryParse(actionId, out _))
        {
            rejection = "The generated owned-copy identity is invalid or import is disabled.";
            return false;
        }

        if (!TryGetCurrentUnownedImportCandidateOnMainThread(expectedSessionId, out var currentData, out var candidateRejection)
            || currentData is null
            || !UserSaveImportSafetyPolicy.MatchesPreparedCandidate(
                expectedSessionId,
                _sessionId,
                expectedRevision,
                _revision,
                expectedData,
                currentData))
        {
            rejection = string.IsNullOrWhiteSpace(candidateRejection)
                ? "The exact confirmed world or revision changed before save."
                : candidateRejection;
            return false;
        }

        var localPlanet = currentData.localPlanet;
        if (localPlanet is null
            || currentData.localLoadedPlanetFactory is null
            || UnityEngine.Object.FindObjectOfType<GameLoader>() is not null)
        {
            rejection = "The exact confirmed world is no longer ready for a normal save.";
            return false;
        }

        var descriptor = currentData.gameDesc;
        if (descriptor is null
            || !GameplayModePolicy.AllowsNormalActions(
                descriptorAvailable: true,
                descriptor.isPeaceMode,
                descriptor.isSandboxMode,
                GameMain.sandboxToolsEnabled,
                descriptor.resourceMultiplier))
        {
            rejection = "The exact confirmed world no longer satisfies the confirmed peaceful-mode policy.";
            return false;
        }

        try
        {
            var candidatePath = GameSave.SavePath(newOwnedSaveName);
            if (string.IsNullOrWhiteSpace(candidatePath) || File.Exists(candidatePath))
            {
                rejection = "The generated owned-copy identity is not unused.";
                return false;
            }
        }
        catch (Exception exception) when (
            exception is IOException
            || exception is UnauthorizedAccessException
            || exception is ArgumentException
            || exception is NotSupportedException)
        {
            rejection = $"The generated owned-copy target could not be checked ({exception.GetType().Name}).";
            return false;
        }

        var originalGameName = currentData.gameName;
        if (string.IsNullOrWhiteSpace(originalGameName))
        {
            rejection = "The loaded world's internal original identity is unavailable; no save was attempted.";
            return false;
        }

        var expectedSavedTick = GameMain.gameTick;
        var saveReturnedTrue = false;
        try
        {
            GameMain.gameName = newOwnedSaveName;
            var copied = _resumeTickets.Admission.IsTrial
                ? TrialSave.Save(_resumeTickets.Admission, newOwnedSaveName, newOwnedSaveName, replaceOwnedPrimary: false, out saveReturnedTrue)
                : GameSave.SaveCurrentGame(newOwnedSaveName);
            if (!copied)
            {
                GameMain.gameName = originalGameName;
                rejection = "DSP's normal save API returned false; the current world remains unowned.";
                return false;
            }

            saveReturnedTrue = true;
            GameSave.ReadHeader(newOwnedSaveName, false, out var header);
            if (!UserSaveImportSafetyPolicy.HasVerifiedCopyHeader(
                    saveReturnedTrue,
                    expectedSavedTick,
                    header?.gameTick))
            {
                GameMain.gameName = originalGameName;
                outcomeUnknown = true;
                rejection = "The newly saved copy could not prove its exact game tick; no ownership was adopted.";
                QuarantineUnownedImport(actionId, rejection);
                return false;
            }

            _ownedData = currentData;
            _ownedSaveName = newOwnedSaveName;
            _ownedSaveState = OwnedSaveStates.Saved;
            _ownedSaveError = null;
            _ownedSessionStartTick = expectedSavedTick;
            _lastOwnedSaveGameTick = expectedSavedTick;
            _lastPlanetId = localPlanet.id;
            _writeHealth = WriteHealthStates.Healthy;
            _writeQuarantineActionId = null;
            _writeQuarantineReason = null;
            _currentFlightCheckpointId = null;
            _currentSessionLoadedFromFlightCheckpoint = false;
            CurrentOwnedSessionStartedAsNewGame = false;
            _revision++;
            savedGameTick = expectedSavedTick;

            try
            {
                _resumeTickets.ArmFromHealthySavedOwnedSession(
                    newOwnedSaveName,
                    expectedSessionId,
                    localPlanet.id,
                    expectedSavedTick,
                    CaptureGameplayJournalCheckpointOnMainThread());
            }
            catch (Exception exception)
            {
                _logger.LogWarning($"Spherewright imported the owned copy but could not arm restart-resume ({exception.GetType().Name})");
            }

            _logger.LogInfo("Spherewright adopted an explicitly confirmed normal-save copy; the original save identity was not logged or modified");
            return true;
        }
        catch (Exception exception)
        {
            if (!IsCurrentSessionOwned && ReferenceEquals(GameMain.data, expectedData))
            {
                GameMain.gameName = originalGameName;
            }

            outcomeUnknown = saveReturnedTrue;
            rejection = saveReturnedTrue
                ? $"The owned-copy save completed but verification failed ({TrialSave.FailureReason(exception)}). No ownership was adopted."
                : $"DSP rejected the normal owned-copy save ({TrialSave.FailureReason(exception)}). The current world remains unowned.";
            if (outcomeUnknown)
            {
                QuarantineUnownedImport(actionId, rejection);
            }

            _logger.LogError($"Spherewright user-save import failed without exposing either save identity ({exception.GetType().Name})");
            return false;
        }
    }

    private void QuarantineUnownedImport(string actionId, string reason)
    {
        _writeHealth = WriteHealthStates.Quarantined;
        _writeQuarantineActionId = actionId;
        _writeQuarantineReason = reason;
        _logger.LogError("Spherewright quarantined current-session save import after an unproved owned-copy outcome");
    }

    private static List<string> CreateOwnedCapabilities(bool writesAllowed, string writeHealth)
    {
        var capabilities = new List<string>
        {
            "bridge.status",
            "session.read",
            "player.read",
            "progression.read",
            "gameplay-journal.read",
            "assembler.read",
            "build-catalog.read",
            "recipe-catalog.read",
            "resource.read",
            "factory.read",
            "power.read",
            "overseer.read",
            "action.read",
        };
        if (writesAllowed)
        {
            capabilities.Add("normal-game.prepare");
        }

        if (string.Equals(writeHealth, WriteHealthStates.Quarantined, StringComparison.Ordinal))
        {
            capabilities.Add("quarantine.reconcile");
        }

        return capabilities;
    }

    private void TrySaveOwnedWorldOnMainThread(GameData currentData)
    {
        if (!RemoteResumeAllowsPrimaryResave()) return;
        if (!string.Equals(_ownedSaveState, OwnedSaveStates.WaitingToSave, StringComparison.Ordinal)
            || _pendingJournalResumeTicket is not null
            || !string.Equals(_writeHealth, WriteHealthStates.Healthy, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(_ownedSaveName)
            || currentData.localLoadedPlanetFactory is null
            || GameMain.gameTick < _ownedSessionStartTick + 30)
        {
            return;
        }

        TrySaveOwnedWorldNowOnMainThread(out _);
    }

    public void QuarantineWritesOnMainThread(string actionId, string reason)
    {
        if (!IsCurrentSessionOwned || string.Equals(_writeHealth, WriteHealthStates.Quarantined, StringComparison.Ordinal))
        {
            return;
        }

        _writeHealth = WriteHealthStates.Quarantined;
        _writeQuarantineActionId = string.IsNullOrWhiteSpace(actionId) ? null : actionId;
        _writeQuarantineReason = string.IsNullOrWhiteSpace(reason) ? "A write outcome could not be proven." : reason;
        _revision++;
        try
        {
            if (!string.IsNullOrWhiteSpace(_ownedSaveName)
                && !string.IsNullOrWhiteSpace(_sessionId)
                && _lastPlanetId > 0
                && !string.IsNullOrWhiteSpace(_writeQuarantineActionId))
            {
                _resumeTickets.ArmFromQuarantinedOwnedSession(
                    _ownedSaveName!,
                    _sessionId!,
                    _lastPlanetId,
                    GameMain.gameTick,
                    _writeQuarantineActionId!,
                    CaptureGameplayJournalCheckpointOnMainThread(),
                    UnaccountedObservedProgressFloorForTicket());
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning($"Spherewright could not arm restart-resume after quarantine ({exception.GetType().Name})");
        }
        _logger.LogError("Spherewright quarantined writes for the current owned session");
    }

    public void ExpectNextSessionToBeResumed(OwnedWorldResumeTicket ticket, OwnedSaveRecoveryLease? sourceLease = null,
        bool reauthorizingExpiredPrimary = false, IDisposable? journalLease = null,
        bool reauthorizingFixedAutosave0 = false, OwnedSaveRecoveryLease? primaryLease = null,
        VoyagerRemoteResumeEvidence? remoteEvidence = null, string? remoteResumeActionId = null,
        OwnedWorldResumeSourceKind resumeSource = OwnedWorldResumeSourceKind.None,
        VoyagerRecoveryAuthorization? recoveryAuthorization = null,
        bool savedWorldOpenOnly = false, string? savedWorldOpenActionId = null,
        long? savedWorldOpenKnownProgressGameTick = null, bool exactLastExitOpen = false,
        bool homePrimaryDiscard = false, bool trialRestart = false,
        CompletedHomeSaveContinuationProof? completedHomeSaveContinuation = null,
        ClosedHomeSaveContinuationProof? closedHomeSaveContinuation = null,
        AcceptedOpenedProgressLossProof? acceptedOpenedProgressLossProof = null,
        bool verifyFixedAutosaveNativeWorldIdentity = false)
    {
        if (ticket is null)
        {
            throw new ArgumentNullException(nameof(ticket));
        }

        if (((GameMain.data is not null || GameMain.isRunning) && !DSPGame.IsMenuDemo)
            || _expectedOwnedSaveName is not null
            || _expectedResumeTicket is not null
            || _expectedFlightCheckpoint is not null
            || _pendingJournalResumeTicket is not null
            || _resumeSourceLease is not null)
        {
            throw new InvalidOperationException("An owned world can only be resumed from an idle main menu.");
        }

        if (reauthorizingFixedAutosave0 && (!reauthorizingExpiredPrimary || primaryLease is null))
            throw new InvalidOperationException("Fixed AutoSave0 recovery requires verified protected provenance, explicit authority and the primary lease.");
        if (!savedWorldOpenOnly && !homePrimaryDiscard && !reauthorizingFixedAutosave0 && primaryLease is not null && remoteEvidence is null)
            throw new InvalidOperationException("A primary overwrite-target lease belongs only to fixed AutoSave0 recovery.");
        if (reauthorizingExpiredPrimary && (sourceLease is null || journalLease is null))
            throw new InvalidOperationException("Protected reauthorization requires verified source and original-Journal leases.");
        if (reauthorizingFixedAutosave0 && (ticket.GameVersion != _gameVersion
            || sourceLease!.Prefix.GameVersion != _gameVersion || !sourceLease.Prefix.Peaceful
            || !primaryLease!.Prefix.MatchesExpectedIdentity || !primaryLease.Prefix.Peaceful
            || primaryLease.Prefix.GameVersion != _gameVersion || primaryLease.Prefix.GameTick != ticket.MinimumGameTick
            || verifyFixedAutosaveNativeWorldIdentity && !sourceLease.HasSameNativeWorldIdentity(primaryLease)))
            throw new InvalidOperationException("Fixed AutoSave0 must preserve the current native version and peaceful world.");
        if (reauthorizingExpiredPrimary
            ? !OwnedWorldVersionCompatibilityPolicy.AllowsReauthorization(ticket.GameVersion, _gameVersion)
            : ticket.GameVersion != _gameVersion)
            throw new InvalidOperationException("The source game version is not permitted for this resume mode.");
        if (remoteEvidence is not null && !RemoteResumeLeaseHandoffMatches(ticket, sourceLease, primaryLease,
            journalLease, remoteEvidence, remoteResumeActionId, resumeSource, reauthorizingExpiredPrimary, reauthorizingFixedAutosave0))
            throw new InvalidOperationException("remote_resume_full_lease_handoff_unproved");
        if (recoveryAuthorization is not null && (remoteEvidence?.RecoveryProposal is not { } proposal
            || recoveryAuthorization.ResumeActionId != remoteResumeActionId
            || recoveryAuthorization.EvidenceFingerprint != remoteEvidence.Fingerprint
            || string.IsNullOrEmpty(recoveryAuthorization.ConfirmationDigest)
            || recoveryAuthorization.ConfirmedAtUtc == default || recoveryAuthorization.ConfirmedAtUtc > DateTimeOffset.UtcNow
            || recoveryAuthorization.Proposal.DeadlineUtc != proposal.DeadlineUtc
            || recoveryAuthorization.Proposal.Scope != proposal.Scope
            || recoveryAuthorization.Proposal.MaximumChargeGameTicks != proposal.MaximumChargeGameTicks
            || recoveryAuthorization.Proposal.AdditionalVoyagerGameTicks != proposal.AdditionalVoyagerGameTicks
            || recoveryAuthorization.Proposal.MaximumChargeWallSeconds != proposal.MaximumChargeWallSeconds)
            || remoteEvidence?.RecoveryProposal is not null && recoveryAuthorization is null)
            throw new InvalidOperationException("remote_resume_recovery_authorization_handoff_unproved");
        if(exactLastExitOpen && !savedWorldOpenOnly)
            throw new InvalidOperationException("saved_world_open_exact_mode_without_open_only_scope");
        if (savedWorldOpenOnly && (remoteEvidence is not null || recoveryAuthorization is not null))
            throw new InvalidOperationException("saved_world_open_lease_handoff_unproved");
        if(savedWorldOpenOnly && SavedWorldOpenLeaseHandoff.Validate(ticket,sourceLease,journalLease,primaryLease,
            resumeSource,reauthorizingExpiredPrimary,savedWorldOpenActionId,savedWorldOpenKnownProgressGameTick,
            _gameVersion,exactLastExitOpen) is {} openRejection)
            throw new InvalidOperationException(openRejection);
        if (acceptedOpenedProgressLossProof is not null
            && (!savedWorldOpenOnly || exactLastExitOpen || sourceLease is null || primaryLease is null
                || !acceptedOpenedProgressLossProof.IsStructurallyValid
                || acceptedOpenedProgressLossProof.OpenActionId != savedWorldOpenActionId
                || acceptedOpenedProgressLossProof.OpenedSourceGameTick != sourceLease.Prefix.GameTick
                || acceptedOpenedProgressLossProof.AcceptedProgressFloorGameTick != savedWorldOpenKnownProgressGameTick
                || acceptedOpenedProgressLossProof.OpenedSourceFileFingerprint != sourceLease.Fingerprint
                || acceptedOpenedProgressLossProof.OpenedSourceContentFingerprint != sourceLease.ContentFingerprint
                || acceptedOpenedProgressLossProof.LastExitGameTick != primaryLease.Prefix.GameTick
                || acceptedOpenedProgressLossProof.LastExitFileFingerprint != primaryLease.Fingerprint))
            throw new InvalidOperationException("accepted_opened_primary_progress_loss_handoff_unproved");
        if (completedHomeSaveContinuation is not null
            && (!savedWorldOpenOnly || !exactLastExitOpen || sourceLease is null
                || !completedHomeSaveContinuation.MatchesOpenedSource(savedWorldOpenActionId!,
                    sourceLease.Prefix.GameTick, ticket.MinimumGameTick,
                    sourceLease.Fingerprint, sourceLease.ContentFingerprint)))
            throw new InvalidOperationException("completed_home_save_open_binding_unproved");
        if (closedHomeSaveContinuation is not null
            && (!savedWorldOpenOnly || !exactLastExitOpen || sourceLease is null
                || !closedHomeSaveContinuation.IsValid
                || closedHomeSaveContinuation.OpenActionId != savedWorldOpenActionId
                || closedHomeSaveContinuation.OpenedSessionId.Length != 0
                || closedHomeSaveContinuation.SourceGameTick != sourceLease.Prefix.GameTick
                || closedHomeSaveContinuation.SourceGameTick < ticket.MinimumGameTick
                || closedHomeSaveContinuation.SourceFileFingerprint != sourceLease.Fingerprint
                || closedHomeSaveContinuation.SourceContentFingerprint != sourceLease.ContentFingerprint
                || closedHomeSaveContinuation.HomePlanetId <= 0))
            throw new InvalidOperationException("closed_home_save_open_binding_unproved");
        if (homePrimaryDiscard && (savedWorldOpenOnly || reauthorizingFixedAutosave0 || remoteEvidence is not null
            || recoveryAuthorization is not null || resumeSource != OwnedWorldResumeSourceKind.OwnedPrimary
            || sourceLease is null || journalLease is null || !reauthorizingExpiredPrimary
            || ticket.GameplayJournalCheckpoint is null || ticket.SavedWorldOpenOnly == true
            || string.IsNullOrWhiteSpace(ticket.QuarantineActionId) || ticket.GameVersion != _gameVersion
            || !sourceLease.Prefix.MatchesExpectedIdentity || !sourceLease.Prefix.Peaceful
            || sourceLease.Prefix.GameVersion != _gameVersion || !CanResumeHomePrimaryAfterDiscard(ticket)
            || primaryLease is not null && (primaryLease.Prefix.GameTick > sourceLease.Prefix.GameTick
                || !primaryLease.Prefix.Peaceful || !sourceLease.HasSameNativeWorldIdentity(primaryLease))))
            throw new InvalidOperationException("Home discard requires the exact protected same-world primary and a closed travel context.");
        if (trialRestart && (!_resumeTickets.Admission.IsTrial || reauthorizingExpiredPrimary || remoteEvidence is not null
            || sourceLease is null || ticket.GameplayJournalCheckpoint is null || !sourceLease.Prefix.MatchesExpectedIdentity
            || !sourceLease.Prefix.Peaceful || sourceLease.Prefix.GameVersion != _gameVersion
            || sourceLease.Prefix.GameTick < ticket.MinimumGameTick
            || resumeSource != (string.IsNullOrWhiteSpace(ticket.QuarantineActionId)
                ? OwnedWorldResumeSourceKind.OwnedPrimary : OwnedWorldResumeSourceKind.LastExit)))
            throw new InvalidOperationException("Trial restart requires the exact same-version leased source.");
        if (!trialRestart && !savedWorldOpenOnly && !homePrimaryDiscard && remoteEvidence is null && sourceLease is not null && (ticket.GameplayJournalCheckpoint is null
            || !string.IsNullOrWhiteSpace(ticket.QuarantineActionId)
            || !sourceLease.Prefix.MatchesExpectedIdentity
            || !OwnedWorldReauthorizationPolicy.AllowsLeaseTick(sourceLease.Prefix.GameTick,
                ticket.MinimumGameTick, reauthorizingExpiredPrimary, reauthorizingFixedAutosave0)))
            throw new InvalidOperationException("Verified recovery requires its mode-specific tick and a healthy Journal-bearing ticket.");

        ResetSavedWorldOpen(clearFailure: true);
        if (savedWorldOpenOnly)
        {
            _savedOpenPreparedKnownProgressGameTick = savedWorldOpenKnownProgressGameTick;
            _savedOpenObservedProgressFloor = OwnedWorldResumeTicketStore.RetainOpenedObservedProgressFloor(
                ticket, sourceLease!.Prefix.GameTick, savedWorldOpenKnownProgressGameTick!.Value);
            _savedWorldOpen = new SavedWorldOpenGuard(savedWorldOpenActionId!, sourceLease.Prefix.GameTick);
            _savedOpenAcceptedProgressLossProof = acceptedOpenedProgressLossProof?.Copy();
            _expectedCompletedHomeSaveContinuation = completedHomeSaveContinuation?.Copy();
            _expectedClosedHomeSaveContinuation = closedHomeSaveContinuation?.Copy();
        }
        else
        {
            _expectedCompletedHomeSaveContinuation = null;
            _expectedClosedHomeSaveContinuation = null;
        }
        _openedCompletedHomeSaveContinuation = null;
        _expectedResumeTicket = ticket;
        _pendingRemoteResumeEvidence = remoteEvidence;
        _pendingRemoteResumeActionId = remoteResumeActionId;
        _pendingRecoveryAuthorization = recoveryAuthorization;
        _remoteResumeJournalConfirmed = false;
        _remoteResumeAdmitted = false;
        _remoteResumeAdoption = null;
        if(remoteEvidence?.ReturnOnlyContinuation==true)_returnOnlySessionBindingFailure=null;
        _resumeSourceLease = sourceLease;
        _resumePrimaryLease = primaryLease;
        _reauthorizationJournalLease = journalLease;
        _resumeSourceLeaseAcquiredAtUtc = DateTimeOffset.UtcNow;
        _ownedSaveState = OwnedSaveStates.WaitingForWorld;
        _ownedSaveError = null;
        _resumeAdoptionError = null;
    }

    internal bool CanResumeHomePrimaryAfterDiscard(OwnedWorldResumeTicket ticket)
    {
        if (ticket.ExpectedPlanetId <= 0 || _flightCheckpoints.HasUnreconciledReload || RequiresRemoteResumeEvidence)
            return false;
        var journey = _flightCheckpoints.VoyagerJourney;
        return journey is null || (journey.Phase is "completed" or "recovered_closed" or "prelaunch_failed")
            && journey.OwnedSaveName == ticket.OwnedSaveName && journey.HomePlanetId == ticket.ExpectedPlanetId;
    }

    public void CancelExpectedResumedSession()
    {
        ResetSavedWorldOpen();
        CancelRemoteResumeAdmission();
        _expectedResumeTicket = null;
        ReleaseResumeSourceLease();
        if (!IsCurrentSessionOwned)
        {
            _ownedSaveState = OwnedSaveStates.None;
            _ownedSaveError = null;
        }
    }

    private void ReleaseResumeSourceLease()
    {
        try { _resumeSourceLease?.Dispose(); }
        finally
        {
            _resumeSourceLease = null;
            try { _reauthorizationJournalLease?.Dispose(); }
            finally
            {
                _reauthorizationJournalLease = null;
                try { _resumePrimaryLease?.Dispose(); }
                finally { _resumePrimaryLease = null; }
            }
        }
    }

    public void Dispose()
    {
        ResetSavedWorldOpen();
        CancelRemoteResumeAdmission();
        ReleaseResumeSourceLease();
        ReleaseFlightCheckpointSourceLease();
    }

    private void ReleaseFlightCheckpointSourceLease()
    {
        _flightCheckpointSourceLease?.Dispose();
        _flightCheckpointSourceLease = null;
        _flightCheckpointLeaseAcquiredAtUtc = default;
    }

    public void MarkCurrentSessionFlightCheckpoint(FlightCheckpointTicket ticket)
    {
        if (ticket is null
            || !IsCurrentSessionOwned
            || !string.Equals(_sessionId, ticket.SourceSessionId, StringComparison.Ordinal)
            || !string.Equals(_ownedSaveName, ticket.OwnedSaveName, StringComparison.Ordinal)
            || _revision != ticket.SourceRevision
            || GameMain.localPlanet?.id != ticket.OriginPlanetId
            || GameMain.gameTick < ticket.SavedGameTick)
        {
            throw new InvalidOperationException("The completed flight checkpoint does not match the current owned session.");
        }

        _currentFlightCheckpointId = ticket.CheckpointId;
        _currentSessionLoadedFromFlightCheckpoint = false;
        _flightCheckpointAdoptionError = null;
    }

    public void ForgetCurrentFlightCheckpoint(string checkpointId)
    {
        if (!string.IsNullOrWhiteSpace(checkpointId)
            && string.Equals(_currentFlightCheckpointId, checkpointId, StringComparison.Ordinal))
        {
            _currentFlightCheckpointId = null;
            _currentSessionLoadedFromFlightCheckpoint = false;
            _flightCheckpointAdoptionError = null;
        }
    }

    public bool CanReuseFlightCheckpointForCurrentSession(FlightCheckpointTicket ticket)
    {
        if (ticket is null
            || !IsCurrentSessionOwned
            || !string.Equals(_ownedSaveName, ticket.OwnedSaveName, StringComparison.Ordinal)
            || !string.Equals(_currentFlightCheckpointId, ticket.CheckpointId, StringComparison.Ordinal)
            || GameMain.localPlanet?.id != ticket.OriginPlanetId)
        {
            return false;
        }

        if (_currentSessionLoadedFromFlightCheckpoint)
        {
            return _revision == 1 && GameMain.gameTick >= ticket.SavedGameTick;
        }

        return string.Equals(_sessionId, ticket.SourceSessionId, StringComparison.Ordinal)
            && _revision == ticket.SourceRevision + 1
            && GameMain.gameTick >= ticket.SavedGameTick;
    }

    public void ExpectNextSessionToBeLoadedFromFlightCheckpoint(FlightCheckpointTicket ticket, OwnedSaveRecoveryLease checkpointLease,
        string loadSourceKind = "flight_checkpoint", string? continuationActionId = null)
    {
        if (ticket is null)
        {
            throw new ArgumentNullException(nameof(ticket));
        }

        var activeOrdinaryGame = (GameMain.data is not null || GameMain.isRunning) && !DSPGame.IsMenuDemo;
        if (_expectedOwnedSaveName is not null
            || _expectedResumeTicket is not null
            || _expectedFlightCheckpoint is not null
            || (activeOrdinaryGame
                && (!IsCurrentSessionOwned
                    || !string.Equals(_ownedSaveName, ticket.OwnedSaveName, StringComparison.Ordinal))))
        {
            throw new InvalidOperationException("The exact flight checkpoint can only replace its owned game or load from an idle main menu.");
        }

        _expectedFlightCheckpoint = ticket;
        _flightCheckpointSourceLease = checkpointLease ?? throw new ArgumentNullException(nameof(checkpointLease));
        _expectedFlightCheckpointLoadSourceKind = loadSourceKind;
        _expectedFlightCheckpointSourceGameTick = checkpointLease.Prefix.GameTick;
        _expectedFlightCheckpointSourceFingerprint = checkpointLease.Fingerprint;
        _expectedFlightCheckpointSourceContentFingerprint = checkpointLease.ContentFingerprint;
        _expectedOriginalReturnContinuationActionId = continuationActionId;
        _flightCheckpointLeaseAcquiredAtUtc = DateTimeOffset.UtcNow;
        _ownedSaveState = OwnedSaveStates.WaitingForWorld;
        _ownedSaveError = null;
        _flightCheckpointAdoptionError = null;
    }

    public void CancelExpectedFlightCheckpointSession()
    {
        _expectedFlightCheckpoint = null;
        ReleaseFlightCheckpointSourceLease();
        ClearExpectedFlightCheckpointSource();
        if (!IsCurrentSessionOwned)
        {
            _ownedSaveState = OwnedSaveStates.None;
            _ownedSaveError = null;
        }
        else
        {
            _ownedSaveState = _lastOwnedSaveGameTick.HasValue
                ? OwnedSaveStates.Saved
                : OwnedSaveStates.WaitingToSave;
        }
    }

    private bool ExpectedFlightCheckpointSourceMatches(FlightCheckpointTicket ticket, out string rejection)
    {
        rejection = "The exact native checkpoint source lease is missing or changed.";
        var source = _flightCheckpointSourceLease;
        if (source is null || _expectedFlightCheckpointLoadSourceKind is null
            || source.Prefix.GameTick != _expectedFlightCheckpointSourceGameTick
            || source.Fingerprint != _expectedFlightCheckpointSourceFingerprint
            || source.ContentFingerprint != _expectedFlightCheckpointSourceContentFingerprint)
            return false;
        if (_expectedFlightCheckpointLoadSourceKind == "fixed_last_exit")
        {
            if (string.IsNullOrWhiteSpace(_expectedOriginalReturnContinuationActionId)
                || ticket.ReloadActionId != _expectedOriginalReturnContinuationActionId
                || source.Prefix.GameTick < ticket.SavedGameTick
                || source.Prefix.GameTick > ticket.SavedGameTick + 3600L)
                return false;
        }
        else if (_expectedFlightCheckpointLoadSourceKind != "flight_checkpoint"
            || source.Prefix.GameTick != ticket.SavedGameTick
            || source.Fingerprint != ticket.CheckpointFileFingerprint)
            return false;
        rejection = string.Empty;
        return true;
    }

    private void ClearExpectedFlightCheckpointSource()
    {
        _expectedFlightCheckpointLoadSourceKind = null;
        _expectedFlightCheckpointSourceGameTick = null;
        _expectedFlightCheckpointSourceFingerprint = null;
        _expectedFlightCheckpointSourceContentFingerprint = null;
        _expectedOriginalReturnContinuationActionId = null;
    }

    public bool TryClearQuarantineOnMainThread(
        string expectedActionId,
        string expectedReason,
        out string? rejection)
    {
        rejection = null;
        if (_savedWorldOpen is not null)
        {
            rejection = "Saved-world opening grants no automatic-task authority; fresh scoped execution admission is required.";
            return false;
        }
        if (!IsCurrentSessionOwned
            || !string.Equals(_writeHealth, WriteHealthStates.Quarantined, StringComparison.Ordinal))
        {
            rejection = "The current owned session is not quarantined.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(_writeQuarantineActionId)
            || !string.Equals(_writeQuarantineActionId, expectedActionId, StringComparison.Ordinal)
            || !string.Equals(_writeQuarantineReason, expectedReason, StringComparison.Ordinal))
        {
            rejection = "The quarantined action identity or reason changed after reconciliation was prepared.";
            return false;
        }

        var resumeToken = _resumeTickets.CurrentResumeToken;
        _writeHealth = WriteHealthStates.Healthy;
        _writeQuarantineActionId = null;
        _writeQuarantineReason = null;
        _revision++;
        if (!string.IsNullOrWhiteSpace(resumeToken))
        {
            _resumeTickets.Consume(resumeToken!);
        }
        _logger.LogInfo("Spherewright cleared write quarantine after exact action reconciliation");
        return true;
    }

    private static bool TryValidateFlightCheckpointCandidate(
        GameData currentData,
        FlightCheckpointTicket ticket,
        string loadSourceKind,
        long loadSourceGameTick,
        out bool pending,
        out string rejection)
    {
        pending = false;
        rejection = string.Empty;
        if (UnityEngine.Object.FindObjectOfType<GameLoader>() is not null)
        {
            pending = true;
            rejection = "DSP is still running the exact flight-checkpoint loader.";
            return false;
        }

        var localPlanet = currentData.localPlanet;
        if (localPlanet is null)
        {
            // GameLoader publishes a new GameData before it has populated the
            // save identity, local planet, and final DSPGame.LoadFile state.
            // Keep the exact expectation armed until the world has crossed
            // that native readiness boundary; validating earlier rejects a
            // legitimate checkpoint on its transient loader values.
            pending = true;
            rejection = "The flight-checkpoint origin planet is still loading.";
            return false;
        }

        if (!OwnedWorldProvenancePolicy.MatchesProtectedSaveIdentity(
                ticket.OwnedSaveName,
                currentData.gameName))
        {
            rejection = "The flight checkpoint did not contain the exact primary owned-save identity.";
            return false;
        }

        var minimumLoadedTick = loadSourceKind == "fixed_last_exit" ? loadSourceGameTick : ticket.SavedGameTick;
        if (GameMain.gameTick < minimumLoadedTick)
        {
            rejection = "The loaded flight source is older than its exact protected source lease.";
            return false;
        }

        // GameData.Import deliberately clears DSPGame.LoadFile before it reads
        // the saved tick, so that transient field cannot be a post-load proof.
        // Commit already revalidates the exact internal file/header and is the
        // only path that arms this ticket before calling StartGame with that
        // name. Bound adoption to the first minute of resumed simulation as an
        // additional final-state guard against a different later save of the
        // same primary owned world.
        if (GameMain.gameTick > minimumLoadedTick + 3600L)
        {
            rejection = "The loaded flight candidate advanced beyond the bounded adoption window.";
            return false;
        }

        var descriptor = currentData.gameDesc;
        if (descriptor is null
            || !GameplayModePolicy.AllowsNormalActions(
                descriptorAvailable: true,
                descriptor.isPeaceMode,
                descriptor.isSandboxMode,
                GameMain.sandboxToolsEnabled,
                descriptor.resourceMultiplier))
        {
            rejection = "The flight checkpoint did not prove a readable peaceful-mode setting.";
            return false;
        }

        if (localPlanet.id != ticket.OriginPlanetId)
        {
            rejection = "The loaded planet does not match the protected flight-checkpoint origin.";
            return false;
        }

        return true;
    }

    private bool TryValidateResumeCandidate(
        GameData currentData,
        OwnedWorldResumeTicket ticket,
        long? recoveryCandidateGameTick,
        out bool pending,
        out string rejection)
    {
        pending = false;
        rejection = string.Empty;
        if (!OwnedWorldProvenancePolicy.MatchesProtectedSaveIdentity(
                ticket.OwnedSaveName,
                currentData.gameName))
        {
            rejection = "The resumed payload did not contain the exact high-entropy owned save identity.";
            return false;
        }

        if (!OwnedWorldRecoveryPolicy.AllowsAdoption(GameMain.gameTick,
                recoveryCandidateGameTick ?? ticket.MinimumGameTick, recoveryCandidateGameTick.HasValue))
        {
            rejection = "The resumed payload did not match the authenticated ticket or exact recovery candidate tick window.";
            return false;
        }

        var descriptor = currentData.gameDesc;
        if (descriptor is null
            || !GameplayModePolicy.AllowsNormalActions(
                descriptorAvailable: true,
                descriptor.isPeaceMode,
                descriptor.isSandboxMode,
                GameMain.sandboxToolsEnabled,
                descriptor.resourceMultiplier))
        {
            rejection = "The resumed payload did not prove a readable peaceful-mode setting.";
            return false;
        }

        if(_savedOpenAnyNativeLocation && _savedWorldOpen is {} savedSource)
        {
            if(savedSource.MatchesObservedPausedSource(currentData,GameMain.gameTick,GameMain.isPaused)
                && ObserveConsistentSavedNativeLocation()==true
                && (_expectedCompletedHomeSaveContinuation is not { } homeSave
                    || currentData.localPlanet?.id == homeSave.HomePlanetId
                        && GameMain.mainPlayer?.planetId == homeSave.HomePlanetId))return true;
            rejection="The exact observed paused saved-world location or load boundary changed.";
            return false;
        }

        var localPlanet = currentData.localPlanet;
        if (localPlanet is null)
        {
            pending = true;
            rejection = "The resumed local planet is still loading.";
            return false;
        }

        if (localPlanet.id != ExpectedResumePlanet(ticket))
        {
            rejection = "The resumed local planet does not match the authenticated source-session ticket.";
            return false;
        }

        return true;
    }

    private OwnedWorldGameplayJournalCheckpoint CaptureGameplayJournalCheckpointOnMainThread()
    {
        if (_gameplayJournalCheckpointProvider is null)
        {
            throw new InvalidOperationException("The gameplay-journal checkpoint provider is unavailable.");
        }

        return _gameplayJournalCheckpointProvider();
    }
}
