using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using BepInEx.Logging;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Journals;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Game;
using Spherewright.Plugin.Security;
using Spherewright.Plugin.Transport;

namespace Spherewright.Plugin.RuntimeDescriptor;

internal sealed partial class OwnedWorldResumeTicketStore
{
    internal GameVersionAdmission Admission { get; }
    public string CurrentGameVersion => _gameVersion;
    internal const int MaximumReauthorizationJournalBytes = 16 * 1024 * 1024;
    private const int TicketVersion = 1;
    private readonly string _ticketPath;
    private readonly string _handoffTicketPath;
    private readonly string _runtimeDirectory;
    private readonly string _bridgeInstanceId;
    private readonly string _gameVersion;
    private readonly ManualLogSource _logger;
    private OwnedWorldResumeTicket? _currentTicket;
    private string? _currentTicketPath;

    public OwnedWorldResumeTicketStore(
        string configuredRuntimeDirectory,
        string bridgeInstanceId,
        string gameVersion,
        ManualLogSource logger, GameVersionAdmission admission)
        : this(RuntimeDescriptorPublisher.ResolveRuntimeDirectory(configuredRuntimeDirectory),
            Path.Combine(Path.GetDirectoryName(typeof(OwnedWorldResumeTicketStore).Assembly.Location)
                ?? throw new InvalidOperationException("The Spherewright Plugin directory is unavailable."), "runtime-handoff"),
            bridgeInstanceId, gameVersion, logger, admission)
    {
    }

    internal OwnedWorldResumeTicketStore(string runtimeDirectory, string handoffDirectory,
        string bridgeInstanceId, string gameVersion, ManualLogSource logger, GameVersionAdmission? admission = null)
    {
        Admission = admission ?? GameVersionAdmission.Evaluate(gameVersion, null);
        if (Admission.GameVersion != gameVersion && admission is not null)
            throw new ArgumentException("Runtime version differs from admission.", nameof(admission));
        _runtimeDirectory = runtimeDirectory;
        _ticketPath = Path.Combine(_runtimeDirectory, "owned-world-resume.json");
        WindowsCurrentUserSecurity.EnsureSecureDirectory(handoffDirectory);
        _handoffTicketPath = Path.Combine(handoffDirectory, "owned-world-resume.json");
        _bridgeInstanceId = bridgeInstanceId;
        _gameVersion = gameVersion;
        _logger = logger;
        _logger.LogInfo("Spherewright initialized the protected owned-world resume ticket store");
        _currentTicket = ReadFromDisk();
    }

    public string? CurrentResumeToken => _currentTicket?.ResumeToken;

    public bool HasCurrentTicket => _currentTicket is not null;

    public void ArmFromHealthySavedOwnedSession(
        string ownedSaveName,
        string sessionId,
        int planetId,
        long minimumGameTick,
        OwnedWorldGameplayJournalCheckpoint gameplayJournalCheckpoint,
        string openedHomeContinuationOpenActionId = "",
        string openedHomeContinuationSaveActionId = "",
        string openedHomeContinuationSaveFingerprint = "",
        long? savedWorldOpenComparisonGameTick = null,
        string savedWorldOpenComparisonFileFingerprint = "",
        AcceptedOpenedProgressLossProof? acceptedProgressLossProof = null)
    {
        acceptedProgressLossProof ??= _currentTicket is { } existing && existing.OwnedSaveName == ownedSaveName
            ? existing.AcceptedOpenedProgressLossProof?.Copy() : null;
        Arm(
            ownedSaveName,
            sessionId,
            planetId,
            minimumGameTick,
            gameplayJournalCheckpoint,
            quarantineActionId: string.Empty,
            openedHomeContinuationOpenActionId: openedHomeContinuationOpenActionId,
            openedHomeContinuationSaveActionId: openedHomeContinuationSaveActionId,
            openedHomeContinuationSaveFingerprint: openedHomeContinuationSaveFingerprint,
            savedWorldOpenComparisonGameTick: savedWorldOpenComparisonGameTick,
            savedWorldOpenComparisonFileFingerprint: savedWorldOpenComparisonFileFingerprint,
            acceptedProgressLossProof: acceptedProgressLossProof);
        _logger.LogInfo("Spherewright armed a one-time exact planned-restart ticket from a healthy owned save");
    }

    public void ArmFromQuarantinedOwnedSession(
        string ownedSaveName,
        string sessionId,
        int planetId,
        long minimumGameTick,
        string quarantineActionId,
        OwnedWorldGameplayJournalCheckpoint gameplayJournalCheckpoint,
        long? unaccountedObservedProgressGameTickFloor = null)
    {
        if (string.IsNullOrWhiteSpace(quarantineActionId))
        {
            throw new InvalidOperationException("A quarantined owned session requires its exact action identity.");
        }

        Arm(ownedSaveName, sessionId, planetId, minimumGameTick, gameplayJournalCheckpoint, quarantineActionId,
            savedWorldOpenOnly: unaccountedObservedProgressGameTickFloor.HasValue,
            observedProgressGameTickFloor: unaccountedObservedProgressGameTickFloor);
        _logger.LogInfo("Spherewright armed a one-time exact quarantine-recovery ticket");
    }

    private void Arm(
        string ownedSaveName,
        string sessionId,
        int planetId,
        long minimumGameTick,
        OwnedWorldGameplayJournalCheckpoint gameplayJournalCheckpoint,
        string quarantineActionId, bool savedWorldOpenOnly = false,
        long? observedProgressGameTickFloor = null,
        CompletedHomeSaveContinuationProof? completedHomeSaveContinuation = null,
        ClosedHomeSaveContinuationProof? closedHomeSaveContinuation = null,
        bool? savedWorldOpenExactLastExit = null,
        string savedWorldOpenSourceFileFingerprint = "",
        string savedWorldOpenSourceContentFingerprint = "",
        string openedHomeContinuationOpenActionId = "",
        string openedHomeContinuationSaveActionId = "",
        string openedHomeContinuationSaveFingerprint = "",
        long? savedWorldOpenComparisonGameTick = null,
        string savedWorldOpenComparisonFileFingerprint = "",
        AcceptedOpenedProgressLossProof? acceptedProgressLossProof = null)
    {
        if (string.IsNullOrWhiteSpace(ownedSaveName)
            || string.IsNullOrWhiteSpace(sessionId)
            || planetId <= 0
            || minimumGameTick < 0
            || observedProgressGameTickFloor.HasValue && (!savedWorldOpenOnly || observedProgressGameTickFloor < minimumGameTick)
            || gameplayJournalCheckpoint is null
            || gameplayJournalCheckpoint.Version != OwnedWorldGameplayJournalCheckpoint.CurrentVersion
            || !string.Equals(
                gameplayJournalCheckpoint.JournalId,
                GameplayJournalIdentity.HashOwnedSaveIdentity(ownedSaveName),
                StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(gameplayJournalCheckpoint.TrackingMode)
            || gameplayJournalCheckpoint.TrackingStartedAtGameTick < 0
            || gameplayJournalCheckpoint.MinimumDurableThroughSequence < 0
            || (!string.IsNullOrEmpty(openedHomeContinuationOpenActionId)
                || !string.IsNullOrEmpty(openedHomeContinuationSaveActionId)
                || !string.IsNullOrEmpty(openedHomeContinuationSaveFingerprint))
                && (!Guid.TryParse(openedHomeContinuationOpenActionId, out _)
                    || !Guid.TryParse(openedHomeContinuationSaveActionId, out _)
                    || openedHomeContinuationOpenActionId == openedHomeContinuationSaveActionId
                    || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(openedHomeContinuationSaveFingerprint))
            || savedWorldOpenComparisonGameTick.HasValue != !string.IsNullOrEmpty(savedWorldOpenComparisonFileFingerprint)
            || savedWorldOpenComparisonGameTick is < 0
            || !string.IsNullOrEmpty(savedWorldOpenComparisonFileFingerprint)
                && !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(savedWorldOpenComparisonFileFingerprint)
            || acceptedProgressLossProof is not null && !acceptedProgressLossProof.IsStructurallyValid)
        {
            throw new InvalidOperationException("A complete owned-session identity is required to arm restart-resume.");
        }

        var supersededTokens = CaptureReplicaTokens();
        var issuedAt = DateTimeOffset.UtcNow;
        var ticket = new OwnedWorldResumeTicket
        {
            Version = TicketVersion,
            ResumeToken = CreateToken(),
            OwnedSaveName = ownedSaveName,
            SourceSessionId = sessionId,
            SourceProcessId = Process.GetCurrentProcess().Id,
            SourceBridgeInstanceId = _bridgeInstanceId,
            GameVersion = _gameVersion,
            ExpectedPlanetId = planetId,
            MinimumGameTick = minimumGameTick,
            GameplayJournalCheckpoint = gameplayJournalCheckpoint,
            QuarantineActionId = quarantineActionId,
            SavedWorldOpenOnly = savedWorldOpenOnly ? true : (bool?)null,
            SavedWorldOpenExactLastExit = savedWorldOpenExactLastExit,
            SavedWorldOpenSourceFileFingerprint = savedWorldOpenSourceFileFingerprint,
            SavedWorldOpenSourceContentFingerprint = savedWorldOpenSourceContentFingerprint,
            OpenedHomeContinuationOpenActionId = openedHomeContinuationOpenActionId,
            OpenedHomeContinuationSaveActionId = openedHomeContinuationSaveActionId,
            OpenedHomeContinuationSaveFingerprint = openedHomeContinuationSaveFingerprint,
            SavedWorldOpenComparisonGameTick = savedWorldOpenComparisonGameTick,
            SavedWorldOpenComparisonFileFingerprint = savedWorldOpenComparisonFileFingerprint,
            ObservedProgressGameTickFloor = observedProgressGameTickFloor,
            AcceptedOpenedProgressLossProof = acceptedProgressLossProof?.Copy(),
            CompletedHomeSaveContinuation = completedHomeSaveContinuation?.Copy(),
            ClosedHomeSaveContinuation = closedHomeSaveContinuation?.Copy(),
            IssuedAtUtc = issuedAt,
            ExpiresAtUtc = issuedAt.AddHours(24),
        };
        Persist(ticket);
        _currentTicket = ticket;
        _currentTicketPath = null;
        foreach (var supersededToken in supersededTokens.Where(token =>
                     !FixedTimeEquals(token, ticket.ResumeToken)))
        {
            if (!PersistConsumptionTombstone(supersededToken))
            {
                throw new IOException("A superseded resume-ticket generation could not be durably tombstoned.");
            }

            DeleteTicketReplicaIfMatching(_ticketPath, supersededToken);
            DeleteTicketReplicaIfMatching(_handoffTicketPath, supersededToken);
        }
    }

    public bool TryGetActiveTicket(
        string resumeToken,
        out OwnedWorldResumeTicket? ticket,
        out string rejection)
    {
        ticket = null;
        rejection = string.Empty;
        if (string.IsNullOrWhiteSpace(resumeToken))
        {
            rejection = "A resume token is required.";
            return false;
        }

        var candidate = _currentTicket ?? ReadFromDisk();
        if (candidate is null)
        {
            rejection = "No one-time owned-world resume ticket exists.";
            return false;
        }

        if (candidate.SavedWorldOpenOnly == true || candidate.ObservedProgressGameTickFloor.HasValue || IsConsumed(candidate.ResumeToken)
            || candidate.Version != TicketVersion
            || candidate.AcceptedOpenedProgressLossProof is { } acceptedProof && !acceptedProof.IsStructurallyValid
            || !FixedTimeEquals(candidate.ResumeToken, resumeToken)
            || !string.Equals(candidate.GameVersion, _gameVersion, StringComparison.Ordinal)
            || candidate.ExpiresAtUtc <= DateTimeOffset.UtcNow
            || string.IsNullOrWhiteSpace(candidate.OwnedSaveName)
            || string.IsNullOrWhiteSpace(candidate.SourceSessionId)
            || candidate.ExpectedPlanetId <= 0
            || candidate.MinimumGameTick < 0)
        {
            rejection = "The one-time owned-world resume ticket is consumed, invalid, expired, or belongs to another game version.";
            return false;
        }

        if (!TryValidateGameplayJournalContinuity(candidate, out rejection))
        {
            return false;
        }

        _currentTicket = candidate;
        ticket = candidate;
        return true;
    }

    private bool TryValidateGameplayJournalContinuity(
        OwnedWorldResumeTicket ticket,
        out string rejection) => TryValidateGameplayJournalContinuity(ticket, false, out _, out rejection);

    private bool TryValidateGameplayJournalContinuity(
        OwnedWorldResumeTicket ticket,
        bool requireExactCheckpoint,
        out string journalFingerprint,
        out string rejection,
        bool requireBoundedJournal = false) => TryValidateGameplayJournalContinuity(ticket.OwnedSaveName, ticket.GameVersion,
            ticket.GameplayJournalCheckpoint, requireExactCheckpoint, out journalFingerprint, out rejection, requireBoundedJournal);

    private bool TryValidateGameplayJournalContinuity(
        OwnedWorldResumeTicket ticket,
        bool requireExactCheckpoint,
        out string journalFingerprint,
        out long maximumJournalGameTick,
        out string rejection,
        bool requireBoundedJournal = false) => TryValidateGameplayJournalContinuity(ticket.OwnedSaveName, ticket.GameVersion,
            ticket.GameplayJournalCheckpoint, requireExactCheckpoint, out journalFingerprint, out maximumJournalGameTick,
            out rejection, requireBoundedJournal);

    private bool TryValidateGameplayJournalContinuity(string ownedSaveName, string gameVersion,
        OwnedWorldGameplayJournalCheckpoint? checkpoint, bool requireExactCheckpoint,
        out string journalFingerprint, out string rejection, bool requireBoundedJournal = false)
        => TryValidateGameplayJournalContinuity(ownedSaveName, gameVersion, checkpoint, requireExactCheckpoint,
            out journalFingerprint, out _, out rejection, requireBoundedJournal);

    private bool TryValidateGameplayJournalContinuity(string ownedSaveName, string gameVersion,
        OwnedWorldGameplayJournalCheckpoint? checkpoint, bool requireExactCheckpoint,
        out string journalFingerprint, out long maximumJournalGameTick, out string rejection,
        bool requireBoundedJournal = false)
    {
        journalFingerprint = string.Empty;
        maximumJournalGameTick = 0;
        rejection = string.Empty;
        if (checkpoint is null)
        {
            // Version-1 tickets issued before the continuity checkpoint was
            // introduced remain compatible. Every newly armed ticket carries
            // the checkpoint and therefore takes the strict path below.
            return !requireExactCheckpoint;
        }

        try
        {
            var identityHash = GameplayJournalIdentity.HashOwnedSaveIdentity(ownedSaveName);
            if (checkpoint.Version != OwnedWorldGameplayJournalCheckpoint.CurrentVersion
                || !string.Equals(checkpoint.JournalId, identityHash, StringComparison.Ordinal))
            {
                rejection = "The protected gameplay journal checkpoint does not match the owned-world ticket.";
                return false;
            }

            var path = Path.Combine(_runtimeDirectory, "journals", $"gameplay-{identityHash}.json");
            if (!File.Exists(path))
            {
                rejection = "The protected gameplay journal required by this resume ticket is unavailable.";
                return false;
            }

            string json;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                if ((requireExactCheckpoint || requireBoundedJournal)
                    && stream.Length > MaximumReauthorizationJournalBytes)
                    throw new IOException("Journal exceeds the bounded reauthorization limit.");
                json = reader.ReadToEnd();
            }
            var document = PluginJson.Deserialize<GameplayJournalDocument>(json);
            if (document is null
                || document.Version != 1
                || !string.Equals(document.OwnedSaveIdentityHash, identityHash, StringComparison.Ordinal)
                || !OwnedWorldVersionCompatibilityPolicy.JournalMatches(document.GameVersion,
                    document.VersionTransitions, document.Entries?.Count ?? -1, gameVersion)
                || document.Entries is null
                || document.Entries.Any(entry => entry is null)
                || requireBoundedJournal && document.Entries.Any(entry => entry.GameTick < 0)
                || !GameplayJournalContinuityPolicy.MatchesCheckpoint(
                    checkpoint.JournalId,
                    checkpoint.TrackingMode,
                    checkpoint.HistoricalCoverageComplete,
                    checkpoint.TrackingStartedAtGameTick,
                    checkpoint.MinimumDurableThroughSequence,
                    document.JournalId,
                    document.TrackingMode,
                    document.HistoricalCoverageComplete,
                    document.TrackingStartedAtGameTick,
                    document.Entries.Select(entry => entry.Sequence).ToArray()))
            {
                rejection = "The protected gameplay journal is missing, truncated, or does not match this resume ticket.";
                return false;
            }

            if (requireExactCheckpoint && document.Entries.Count != checkpoint.MinimumDurableThroughSequence)
            {
                rejection = "Journal progress differs from the saved checkpoint; reauthorization must not roll back later history.";
                return false;
            }
            maximumJournalGameTick = document.Entries.Select(entry => entry.GameTick).DefaultIfEmpty(0).Max();
            journalFingerprint = HashToken(json);
            return true;
        }
        catch (Exception exception) when (
            exception is IOException
            || exception is UnauthorizedAccessException
            || exception is Newtonsoft.Json.JsonException
            || exception is ArgumentException)
        {
            rejection = $"The protected gameplay journal continuity check failed ({exception.GetType().Name}).";
            return false;
        }
    }

    public void Consume(string resumeToken) => TryConsume(resumeToken);

    public bool TryConsume(string resumeToken) => TryConsume(resumeToken, null);

    private bool TryConsume(string resumeToken, VoyagerRecoveryAuthorization? authorization)
    {
        var current = _currentTicket ?? ReadFromDisk();
        if (current is null || !FixedTimeEquals(current.ResumeToken, resumeToken))
        {
            return false;
        }

        if (!PersistConsumptionTombstone(resumeToken, current.GameVersion, authorization))
        {
            _logger.LogError("Spherewright did not consume the owned-world resume ticket because no durable tombstone could be written");
            return false;
        }

        _currentTicket = null;
        _currentTicketPath = null;
        DeleteTicketReplicaIfMatching(_ticketPath, resumeToken);
        DeleteTicketReplicaIfMatching(_handoffTicketPath, resumeToken);
        return true;
    }

    public FileStream OpenRemoteResumeJournalLease(OwnedWorldResumeTicket ticket, out string fingerprint,
        bool requireExactCheckpoint = false)
    {
        var identity = GameplayJournalIdentity.HashOwnedSaveIdentity(ticket.OwnedSaveName);
        var path = Path.Combine(_runtimeDirectory, "journals", $"gameplay-{identity}.json");
        if (requireExactCheckpoint && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The exact Journal must be a regular protected file.");
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (stream.Length > 16L * 1024 * 1024 || ticket.GameplayJournalCheckpoint is null
                || !TryValidateGameplayJournalContinuity(ticket, requireExactCheckpoint, out fingerprint, out var rejection))
                throw new InvalidDataException("remote_resume_journal_evidence_unproved");
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    public bool TryCaptureRemoteCredential(string token, out string fingerprint, out string rejection)
    {
        fingerprint = string.Empty; rejection = string.Empty;
        try
        {
            using var runtime = new FileStream(_ticketPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var handoff = new FileStream(_handoffTicketPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (runtime.Length > 65536 || handoff.Length > 65536) throw new InvalidDataException("Credential exceeds its finite bound.");
            using var runtimeReader = new StreamReader(runtime, Encoding.UTF8, true);
            using var handoffReader = new StreamReader(handoff, Encoding.UTF8, true);
            var runtimeJson = runtimeReader.ReadToEnd(); var handoffJson = handoffReader.ReadToEnd();
            var first = PluginJson.Deserialize<OwnedWorldResumeTicket>(runtimeJson);
            var second = PluginJson.Deserialize<OwnedWorldResumeTicket>(handoffJson);
            if (first is null || second is null || first.Version != TicketVersion
                || first.ExpiresAtUtc <= DateTimeOffset.UtcNow || first.GameVersion != _gameVersion
                || string.IsNullOrEmpty(first.QuarantineActionId) || first.GameplayJournalCheckpoint is null
                || !FixedTimeEquals(first.ResumeToken, token) || IsConsumed(token)
                || PluginJson.Serialize(first) != PluginJson.Serialize(second)
                || _currentTicket is null || PluginJson.Serialize(first) != PluginJson.Serialize(_currentTicket))
                throw new InvalidDataException("The active credential replicas changed.");
            fingerprint = CanonicalStateHash.Combine("remote-active-credential-v1", HashToken(runtimeJson), HashToken(handoffJson));
            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is Newtonsoft.Json.JsonException)
        { rejection = "remote_resume_active_credential_changed:" + exception.GetType().Name; return false; }
    }

    public bool TryOpenRemoteCredential(string token, out RemoteResumeCredentialLease? proof, out string rejection)
    {
        proof = null; rejection = string.Empty;
        FileStream? runtime = null; FileStream? handoff = null;
        try
        {
            if ((File.GetAttributes(_ticketPath) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(_handoffTicketPath) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Active credentials must be regular protected files.");
            runtime = new FileStream(_ticketPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            handoff = new FileStream(_handoffTicketPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (runtime.Length < 1 || runtime.Length > 65536 || handoff.Length < 1 || handoff.Length > 65536)
                throw new InvalidDataException("Active credentials exceed their finite bound.");
            var firstBytes = ReadConsumptionBytes(runtime); var secondBytes = ReadConsumptionBytes(handoff);
            if (!firstBytes.SequenceEqual(secondBytes))
                throw new InvalidDataException("Active credential replicas must have identical bounded bytes.");
            _ = new UTF8Encoding(false, true).GetString(firstBytes);
            if (!TryCaptureRemoteCredential(token, out var fingerprint, out rejection)) return false;
            proof = new RemoteResumeCredentialLease(fingerprint,
                CanonicalStateHash.Combine("remote-active-credential-raw-v1", HashBytes(firstBytes), HashBytes(secondBytes)), runtime, handoff);
            runtime = null; handoff = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is InvalidDataException
            || exception is UnauthorizedAccessException || exception is ArgumentException || exception is Newtonsoft.Json.JsonException)
        { rejection = "remote_resume_active_credential_changed:" + exception.GetType().Name; return false; }
        finally { runtime?.Dispose(); handoff?.Dispose(); }
    }

    public bool TryConsumeRemoteCredential(string token, string expectedFingerprint,
        VoyagerRecoveryAuthorization? authorization = null, RemoteResumeCredentialLease? protectedCredential = null)
    {
        // This is the single normal durable-consumption boundary. Until here the
        // fresh-mode active pair is held read-only; release permits deletion only
        // after all other proofs are complete. Recapture before the tombstones.
        if (protectedCredential is not null)
        {
            var matches = !protectedCredential.IsDisposed && FixedTimeEquals(expectedFingerprint, protectedCredential.Fingerprint);
            var expectedRaw = protectedCredential.RawFingerprint;
            protectedCredential.Dispose();
            if (!matches) return false;
            if (!TryOpenRemoteCredential(token, out var fresh, out _)) return false;
            using (fresh)
                if (!FixedTimeEquals(expectedRaw, fresh!.RawFingerprint)) return false;
        }
        return TryCaptureRemoteCredential(token, out var actual, out _)
            && FixedTimeEquals(expectedFingerprint, actual) && TryConsume(token, authorization);
    }

    public bool TryOpenImmediateFailedRemoteProof(string priorToken, OwnedWorldResumeTicket currentTicket,
        out ConsumedRemoteResumeProof? proof, out string rejection)
        => TryOpenImmediateRemoteConsumption(priorToken, currentTicket, out proof, out rejection);

    public bool TryOpenImmediateRemoteConsumption(string priorToken, OwnedWorldResumeTicket currentTicket,
        out ConsumedRemoteResumeProof? proof, out string rejection)
    {
        proof = null; rejection = string.Empty;
        if (string.IsNullOrWhiteSpace(priorToken) || priorToken.Length > 256
            || FixedTimeEquals(priorToken, currentTicket.ResumeToken) || string.IsNullOrEmpty(currentTicket.QuarantineActionId))
        { rejection = "remote_reauthorization_immediate_credential_invalid"; return false; }
        if (!TryOpenFixedConsumptionProof(HashToken(priorToken), currentTicket.QuarantineActionId, null,
                out var immediate, out rejection) || immediate is null) return false;
        if (currentTicket.IssuedAtUtc == default || currentTicket.IssuedAtUtc > DateTimeOffset.UtcNow
            || currentTicket.ExpiresAtUtc <= DateTimeOffset.UtcNow || currentTicket.ExpiresAtUtc <= currentTicket.IssuedAtUtc
            || immediate.ConsumedAtUtc > currentTicket.IssuedAtUtc)
        { immediate.Dispose(); rejection = "remote_reauthorization_consumption_order_unproved"; return false; }
        // No ancestor is opened and no historical opaque commitment is claimed.
        proof = immediate;
        return true;
    }

    public bool TryOpenPriorFailedResumeProof(string priorToken, string quarantineActionId,
        out ConsumedRemoteResumeProof? proof, out string rejection, bool requireV2Predecessor = false,
        bool requireV3Predecessor = false)
    {
        proof = null; rejection = string.Empty;
        if (string.IsNullOrWhiteSpace(priorToken) || priorToken.Length > 256
            || requireV3Predecessor && !requireV2Predecessor
            || (_currentTicket is not null && FixedTimeEquals(priorToken, _currentTicket.ResumeToken)))
        { rejection = "remote_resume_prior_credential_invalid"; return false; }
        var tokenHash = HashToken(priorToken);
        if (!TryOpenFixedConsumptionProof(tokenHash, quarantineActionId, !requireV2Predecessor,
            out var immediate, out rejection)) return false;
        if (!requireV2Predecessor) { proof = immediate; return true; }
        ConsumedRemoteResumeProof? ancestor = null; ConsumedRemoteResumeProof? oldest = null;
        try
        {
            var ancestorHash = immediate!.Authorization.PriorConsumedResumeTokenHash;
            if (!OwnedWorldRecoveryPolicy.IsCanonicalFingerprint("sha256:" + ancestorHash)
                || FixedTimeEquals(tokenHash, ancestorHash!))
            { rejection = "remote_resume_fixed_v2_ancestor_unproved"; return false; }
            if (!TryOpenFixedConsumptionProof(ancestorHash!, null, !requireV3Predecessor, out ancestor, out rejection)) return false;
            if (ancestor!.Authorization.ResumeActionId == immediate.Authorization.ResumeActionId
                || ancestor.ConsumedAtUtc > immediate.Authorization.ConfirmedAtUtc)
            { rejection = "remote_resume_fixed_v2_authorization_order_unproved"; return false; }
            if (requireV3Predecessor)
            {
                var oldestHash = ancestor.Authorization.PriorConsumedResumeTokenHash;
                if (!OwnedWorldRecoveryPolicy.IsCanonicalFingerprint("sha256:" + oldestHash)
                    || FixedTimeEquals(oldestHash!, tokenHash) || FixedTimeEquals(oldestHash!, ancestorHash!))
                { rejection = "remote_resume_fixed_v3_ancestor_unproved"; return false; }
                // Exactly the third fixed pair. A fourth generation has a marked
                // oldest record and is rejected here, never followed recursively.
                if (!TryOpenFixedConsumptionProof(oldestHash!, null, true, out oldest, out rejection)) return false;
                if (oldest!.Authorization.ResumeActionId == immediate.Authorization.ResumeActionId
                    || oldest.Authorization.ResumeActionId == ancestor.Authorization.ResumeActionId
                    || oldest.ConsumedAtUtc > ancestor.Authorization.ConfirmedAtUtc)
                { rejection = "remote_resume_fixed_v3_authorization_order_unproved"; return false; }
                ancestor.AttachLegacyAncestor(oldest); oldest = null;
                immediate.AttachFixedV3Ancestor(ancestor); ancestor = null;
            }
            else { immediate.AttachLegacyAncestor(ancestor); ancestor = null; }
            proof = immediate; immediate = null;
            return true;
        }
        finally { oldest?.Dispose(); ancestor?.Dispose(); immediate?.Dispose(); }
    }

    private bool TryOpenFixedConsumptionProof(string tokenHash, string? quarantineActionId, bool? requireLegacy,
        out ConsumedRemoteResumeProof? proof, out string rejection)
    {
        proof = null; rejection = string.Empty;
        FileStream? runtime = null; FileStream? handoff = null;
        try
        {
            var handoffDirectory = Path.GetDirectoryName(_handoffTicketPath)!;
            var firstPath = GetTombstonePath(_runtimeDirectory, tokenHash);
            var secondPath = GetTombstonePath(handoffDirectory, tokenHash);
            if ((File.GetAttributes(firstPath) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(secondPath) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The fixed proof replicas must be regular files.");
            runtime = new FileStream(firstPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            handoff = new FileStream(secondPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (runtime.Length < 1 || runtime.Length > 65536 || handoff.Length < 1 || handoff.Length > 65536)
                throw new InvalidDataException("The fixed proof exceeds its finite bound.");
            var firstBytes = ReadConsumptionBytes(runtime); var secondBytes = ReadConsumptionBytes(handoff);
            if (!firstBytes.SequenceEqual(secondBytes)) throw new InvalidDataException("The prior consumption bytes differ.");
            var utf8 = new UTF8Encoding(false, true);
            var firstJson = utf8.GetString(firstBytes); var secondJson = utf8.GetString(secondBytes);
            var first = PluginJson.Deserialize<OwnedWorldResumeConsumptionTombstone>(firstJson);
            var second = PluginJson.Deserialize<OwnedWorldResumeConsumptionTombstone>(secondJson);
            var authorization = first?.RecoveryAuthorization;
            if (!string.Equals(firstJson, secondJson, StringComparison.Ordinal)
                || first is null || second is null || first.Version != 1 || second.Version != 1
                || !FixedTimeEquals(first.ResumeTokenHash, tokenHash) || !FixedTimeEquals(second.ResumeTokenHash, tokenHash)
                || first.GameVersion != _gameVersion || second.GameVersion != _gameVersion
                || first.ConsumedAtUtc == default || authorization is null
                || (requireLegacy.HasValue && (requireLegacy.Value ? authorization.PriorConsumedResumeTokenHash is not null
                    : authorization.PriorConsumedResumeTokenHash is null))
                || !Guid.TryParse(authorization.ResumeActionId, out _)
                || (quarantineActionId is not null && !string.Equals(authorization.ResumeActionId, quarantineActionId, StringComparison.Ordinal))
                || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(authorization.EvidenceFingerprint)
                || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(authorization.ConfirmationDigest)
                || authorization.ConfirmedAtUtc == default || authorization.ConfirmedAtUtc > first.ConsumedAtUtc
                || authorization.InheritedWindowConfirmedAtUtc.HasValue
                    && (authorization.InheritedWindowConfirmedAtUtc == default(DateTimeOffset)
                        || authorization.InheritedWindowConfirmedAtUtc > authorization.ConfirmedAtUtc)
                || authorization.Proposal is not { } proposal
                || proposal.DeadlineUtc <= authorization.ConfirmedAtUtc
                || proposal.Scope != VoyagerRecoveryWindowProposal.TaskScope
                || proposal.MaximumChargeGameTicks < 1 || proposal.MaximumChargeGameTicks > 18000
                || proposal.AdditionalVoyagerGameTicks < 0
                || proposal.AdditionalVoyagerGameTicks > VoyagerRecoveryWindowPolicy.MaximumAdditionalVoyagerGameTicks
                || double.IsNaN(proposal.MaximumChargeWallSeconds) || double.IsInfinity(proposal.MaximumChargeWallSeconds)
                || proposal.MaximumChargeWallSeconds <= 0d || proposal.MaximumChargeWallSeconds > 300d)
                throw new InvalidDataException("The fixed prior consumption proof is incomplete, changed or already a compatibility hop.");
            // This is consumption/authorization evidence, never a durable action outcome.
            proof = new ConsumedRemoteResumeProof(tokenHash, authorization,
                CanonicalStateHash.Combine("prior-remote-consumption-v1", tokenHash, HashToken(firstJson), HashToken(secondJson)),
                runtime, handoff) { ConsumedAtUtc = first.ConsumedAtUtc };
            runtime = null; handoff = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is Newtonsoft.Json.JsonException)
        { rejection = "remote_resume_prior_consumption_unproved:" + exception.GetType().Name; return false; }
        finally { runtime?.Dispose(); handoff?.Dispose(); }
    }

    private static byte[] ReadConsumptionBytes(FileStream stream)
    {
        var bytes = new byte[(int)stream.Length]; var offset = 0;
        while (offset < bytes.Length)
        {
            var read = stream.Read(bytes, offset, bytes.Length - offset);
            if (read == 0) throw new InvalidDataException("The bounded consumption proof was truncated.");
            offset += read;
        }
        return bytes;
    }

    // Unlike TryGetActiveTicket this grants no loading capability. It only authenticates
    // provenance for a fresh short-lived plan. Commit still requires its mode-specific
    // explicit conversation authority and exact disclosure digest, never implicit fallback.
    public bool TryGetExpiredPrimaryProvenance(string resumeToken,
        out OwnedWorldResumeTicket? ticket, out string fingerprint, out string rejection)
        => TryGetProtectedProvenance(resumeToken, false, out ticket, out fingerprint, out rejection);

    public bool TryGetSavedWorldOpenProvenance(string resumeToken,
        out OwnedWorldResumeTicket? ticket, out string fingerprint, out string rejection)
        => TryGetProtectedProvenance(resumeToken, false, out ticket, out fingerprint, out rejection,
            savedWorldOpenOnly: true);

    public void ArmFromOpenedSavedWorld(string ownedSaveName, string sessionId, int planetId,
        long savedGameTick, string openActionId, OwnedWorldGameplayJournalCheckpoint checkpoint,
        OwnedWorldResumeTicket? previousTicket = null, long? preparedKnownProgressGameTick = null,
        CompletedHomeSaveContinuationProof? completedHomeSaveContinuation = null,
        ClosedHomeSaveContinuationProof? closedHomeSaveContinuation = null,
        bool exactLastExitOpen = false, string sourceFileFingerprint = "", string sourceContentFingerprint = "",
        long? comparisonGameTick = null, string comparisonFileFingerprint = "",
        AcceptedOpenedProgressLossProof? acceptedProgressLossProof = null)
    {
        if (!Guid.TryParse(openActionId, out _)) throw new InvalidOperationException("Exact saved-world opening action required.");
        var openedHomeSaveProof = completedHomeSaveContinuation?.WithOpenedAction(openActionId, sessionId);
        var openedClosedHomeSaveProof = closedHomeSaveContinuation?.WithOpenedAction(openActionId, sessionId);
        if (openedHomeSaveProof is not null
            && (!openedHomeSaveProof.IsValid
                || openedHomeSaveProof.HomePlanetId != planetId
                || openedHomeSaveProof.SourceGameTick != savedGameTick))
            throw new InvalidOperationException("Completed-home Save scope does not match the exact Native opened source.");
        if (openedClosedHomeSaveProof is not null
            && (!openedClosedHomeSaveProof.IsValid
                || openedClosedHomeSaveProof.HomePlanetId != planetId
                || openedClosedHomeSaveProof.SourceGameTick != savedGameTick))
            throw new InvalidOperationException("Closed-home Save scope does not match the exact Native opened source.");
        // This new credential proves owned-file access only. Active automation
        // and all existing execution/remote-recovery modes explicitly reject it.
        long? observedFloor = null;
        if (previousTicket is not null || preparedKnownProgressGameTick.HasValue)
        {
            if (previousTicket is null || preparedKnownProgressGameTick is not { } known
                || known < previousTicket.MinimumGameTick || previousTicket.MinimumGameTick < 0
                || previousTicket.OwnedSaveName != ownedSaveName
                || previousTicket.ExpectedPlanetId != planetId && completedHomeSaveContinuation is null && closedHomeSaveContinuation is null
                || previousTicket.GameVersion != _gameVersion)
                throw new InvalidOperationException("Saved-world observed-time provenance is incomplete or changed.");
            observedFloor = RetainOpenedObservedProgressFloor(previousTicket, savedGameTick, known);
        }
        if (acceptedProgressLossProof is not null
            && (exactLastExitOpen || previousTicket is null || preparedKnownProgressGameTick is not { } knownFloor
                || !acceptedProgressLossProof.IsStructurallyValid
                || acceptedProgressLossProof.OpenActionId != openActionId
                || acceptedProgressLossProof.PreviousResumeTokenHash != HashToken(previousTicket.ResumeToken)
                || acceptedProgressLossProof.OpenedSourceGameTick != savedGameTick
                || acceptedProgressLossProof.AcceptedProgressFloorGameTick != knownFloor
                || acceptedProgressLossProof.OpenedSourceFileFingerprint != sourceFileFingerprint
                || acceptedProgressLossProof.OpenedSourceContentFingerprint != sourceContentFingerprint
                || acceptedProgressLossProof.LastExitGameTick != comparisonGameTick
                || acceptedProgressLossProof.LastExitFileFingerprint != comparisonFileFingerprint))
            throw new InvalidOperationException("accepted_opened_primary_progress_loss_ticket_binding_changed");
        if (acceptedProgressLossProof is not null)
        {
            // This is the first durable ticket that records the owner's exact
            // accepted-loss disclosure. A markerless opened-only ticket may
            // have no historical observation yet; the accepted floor must be
            // retained without changing the ordinary no-loss reopen behavior.
            observedFloor = acceptedProgressLossProof.AcceptedProgressFloorGameTick;
        }
        Arm(ownedSaveName, sessionId, planetId, savedGameTick, checkpoint, openActionId,
            savedWorldOpenOnly: true, observedProgressGameTickFloor: observedFloor,
            completedHomeSaveContinuation: openedHomeSaveProof,
            closedHomeSaveContinuation: openedClosedHomeSaveProof,
            savedWorldOpenExactLastExit: exactLastExitOpen,
            savedWorldOpenSourceFileFingerprint: sourceFileFingerprint,
            savedWorldOpenSourceContentFingerprint: sourceContentFingerprint,
            savedWorldOpenComparisonGameTick: comparisonGameTick,
            savedWorldOpenComparisonFileFingerprint: comparisonFileFingerprint,
            acceptedProgressLossProof: acceptedProgressLossProof);
    }

    internal AcceptedOpenedProgressLossProof? CreateAcceptedOpenedProgressLossProof(
        OwnedWorldResumeTicket previousTicket, string previousProvenanceFingerprint,
        string openActionId, string confirmationDigest, PrepareOwnedWorldResumeRequest request,
        OwnedSaveRecoveryLease source, OwnedSaveRecoveryLease? lastExit, long effectiveProgressFloor)
    {
        if (previousTicket is null || request is null || source is null || lastExit is null
            || request.RecoveryMode != OwnedWorldResumeModes.OpenSavedPrimary
            || previousTicket.SavedWorldOpenOnly == true && previousTicket.SavedWorldOpenExactLastExit == true
            || !request.AcceptUnstoredProgressLoss
            || request.MinimumRecoveryGameTick != effectiveProgressFloor
            || request.ExpectedRecoveryGameTick != source.Prefix.GameTick
            || effectiveProgressFloor <= source.Prefix.GameTick
            || !Guid.TryParse(openActionId, out _)
            || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(previousProvenanceFingerprint)
            || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(confirmationDigest)
            || previousTicket.GameplayJournalCheckpoint is null
            || previousTicket.OwnedSaveName.Length == 0
            || previousTicket.GameVersion != source.Prefix.GameVersion || source.Prefix.GameVersion != _gameVersion
            || !source.Prefix.MatchesExpectedIdentity || !lastExit.Prefix.MatchesExpectedIdentity
            || !source.Prefix.Peaceful || !lastExit.Prefix.Peaceful
            || !source.HasSameNativeWorldIdentity(lastExit))
            return null;

        return new AcceptedOpenedProgressLossProof
        {
            OpenActionId = openActionId,
            PreviousResumeTokenHash = HashToken(previousTicket.ResumeToken),
            PreviousTicketProvenanceFingerprint = previousProvenanceFingerprint,
            ConfirmationDigest = confirmationDigest,
            AcceptedUnstoredProgressLoss = request.AcceptUnstoredProgressLoss,
            MinimumRecoveryGameTick = request.MinimumRecoveryGameTick!.Value,
            ExpectedRecoveryGameTick = request.ExpectedRecoveryGameTick!.Value,
            OpenedSourceGameTick = source.Prefix.GameTick,
            AcceptedProgressFloorGameTick = effectiveProgressFloor,
            DiscardedUnstoredProgressGameTicks = effectiveProgressFloor - source.Prefix.GameTick,
            OpenedSourceFileFingerprint = source.Fingerprint,
            OpenedSourceContentFingerprint = source.ContentFingerprint,
            LastExitGameTick = lastExit.Prefix.GameTick,
            LastExitFileFingerprint = lastExit.Fingerprint,
            PreviousJournalCheckpointFingerprint = CanonicalStateHash.Combine("accepted-open-progress-loss-journal-v1",
                PluginJson.Serialize(previousTicket.GameplayJournalCheckpoint)),
        };
    }

    internal bool TryValidateAcceptedOpenedProgressLossProof(OwnedWorldResumeTicket ticket, out string rejection)
    {
        rejection = "accepted_opened_primary_progress_loss_proof_unavailable";
        var proof = ticket?.AcceptedOpenedProgressLossProof;
        if (ticket is null || proof is null || !proof.IsStructurallyValid)
        { rejection = "accepted_opened_primary_progress_loss_proof_missing_or_invalid"; return false; }
        if (ticket.SavedWorldOpenOnly != true || ticket.SavedWorldOpenExactLastExit == true
            || ticket.SavedWorldOpenActionTerminalCompleted != true
            || ticket.SavedWorldOpenActionTerminalGameTick != ticket.MinimumGameTick)
        { rejection = "accepted_opened_primary_progress_loss_terminal_or_mode_binding_changed"; return false; }
        if (proof.OpenActionId != ticket.QuarantineActionId || proof.OpenedSourceGameTick != ticket.MinimumGameTick
            || proof.AcceptedProgressFloorGameTick != ticket.ObservedProgressGameTickFloor)
        { rejection = "accepted_opened_primary_progress_loss_action_or_tick_binding_changed"; return false; }
        if (proof.OpenedSourceFileFingerprint != ticket.SavedWorldOpenSourceFileFingerprint
            || proof.OpenedSourceContentFingerprint != ticket.SavedWorldOpenSourceContentFingerprint)
        { rejection = "accepted_opened_primary_progress_loss_source_binding_changed"; return false; }
        if (proof.LastExitGameTick != ticket.SavedWorldOpenComparisonGameTick
            || proof.LastExitFileFingerprint != ticket.SavedWorldOpenComparisonFileFingerprint
            || ticket.GameplayJournalCheckpoint is null)
        { rejection = "accepted_opened_primary_progress_loss_comparison_or_journal_binding_changed"; return false; }
        try
        {
            var handoff = Path.GetDirectoryName(_handoffTicketPath)!;
            var attempt = ReadExactFileAccessPair<OwnedWorldReauthorizationAttempt>(
                GetReauthorizationAttemptPath(_runtimeDirectory, proof.PreviousResumeTokenHash),
                GetReauthorizationAttemptPath(handoff, proof.PreviousResumeTokenHash));
            var consumed = ReadExactFileAccessPair<OwnedWorldResumeConsumptionTombstone>(
                GetTombstonePath(_runtimeDirectory, proof.PreviousResumeTokenHash),
                GetTombstonePath(handoff, proof.PreviousResumeTokenHash));
            var previousJournalHash = string.Empty;
            if (attempt?.Ticket is { } previousTicket
                && !TryValidateGameplayJournalContinuity(previousTicket, true, out previousJournalHash, out _))
            { rejection = "accepted_opened_primary_progress_loss_previous_journal_changed"; return false; }
            var recomputedPreviousProvenance = attempt?.Ticket is { } recordedPreviousTicket
                ? CanonicalStateHash.Combine("saved-world-file-access-v1", PluginJson.Serialize(recordedPreviousTicket),
                    previousJournalHash, _gameVersion)
                : string.Empty;
            if (attempt is null || attempt.Ticket is null || consumed is null || attempt.Version != 1 || consumed.Version != 1)
            { rejection = "accepted_opened_primary_progress_loss_attempt_or_tombstone_missing"; return false; }
            if (attempt.State != "load_may_have_started_reconciliation_required"
                || attempt.ActionId != proof.OpenActionId || attempt.ConfirmationDigest != proof.ConfirmationDigest)
            { rejection = "accepted_opened_primary_progress_loss_attempt_action_binding_changed"; return false; }
            if (attempt.ProvenanceFingerprint != proof.PreviousTicketProvenanceFingerprint
                || recomputedPreviousProvenance != proof.PreviousTicketProvenanceFingerprint)
            { rejection = "accepted_opened_primary_progress_loss_previous_provenance_changed"; return false; }
            if (HashToken(attempt.Ticket.ResumeToken) != proof.PreviousResumeTokenHash
                || attempt.Ticket.OwnedSaveName != ticket.OwnedSaveName
                || attempt.Ticket.ExpectedPlanetId != ticket.ExpectedPlanetId
                || attempt.Ticket.GameVersion != ticket.GameVersion
                || attempt.Ticket.GameplayJournalCheckpoint is null
                || CanonicalStateHash.Combine("accepted-open-progress-loss-journal-v1",
                    PluginJson.Serialize(attempt.Ticket.GameplayJournalCheckpoint)) != proof.PreviousJournalCheckpointFingerprint)
            { rejection = "accepted_opened_primary_progress_loss_previous_ticket_binding_changed"; return false; }
            if (consumed.ResumeTokenHash != proof.PreviousResumeTokenHash
                || consumed.ConsumedAtUtc < attempt.RecordedAtUtc)
            { rejection = "accepted_opened_primary_progress_loss_consumption_tombstone_changed"; return false; }
            rejection = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is System.Security.SecurityException
            || exception is Newtonsoft.Json.JsonException)
        {
            rejection = "accepted_opened_primary_progress_loss_attempt_reconciliation_failed:" + exception.GetType().Name;
            return false;
        }
    }

    internal bool TryMarkSavedWorldOpenActionTerminalCompleted(string actionId, string sessionId,
        long terminalGameTick, out string rejection)
    {
        rejection = "saved_world_open_terminal_ticket_unavailable";
        if (!Guid.TryParse(actionId, out _) || !Guid.TryParse(sessionId, out _) || terminalGameTick < 0)
        { rejection = "saved_world_open_terminal_action_or_session_invalid"; return false; }
        if (CurrentResumeToken is not { } token)
        { rejection = "saved_world_open_terminal_current_ticket_missing"; return false; }
        if (!TryGetSavedWorldOpenProvenance(token, out var ticket, out _, out rejection) || ticket is null) return false;
        if (ticket.SavedWorldOpenOnly != true || ticket.QuarantineActionId != actionId)
        { rejection = "saved_world_open_terminal_ticket_action_changed"; return false; }
        if (ticket.SourceSessionId != sessionId)
        { rejection = "saved_world_open_terminal_session_changed"; return false; }
        if (ticket.MinimumGameTick != terminalGameTick)
        { rejection = "saved_world_open_terminal_tick_changed"; return false; }
        if (ticket.SavedWorldOpenActionTerminalCompleted == true)
        { rejection = "saved_world_open_terminal_already_recorded"; return false; }

        var completedTicket = PluginJson.Deserialize<OwnedWorldResumeTicket>(PluginJson.Serialize(ticket));
        if (completedTicket is null) { rejection = "saved_world_open_terminal_ticket_copy_failed"; return false; }
        completedTicket.SavedWorldOpenActionTerminalCompleted = true;
        completedTicket.SavedWorldOpenActionTerminalGameTick = terminalGameTick;
        if (completedTicket.AcceptedOpenedProgressLossProof is not null
            && !TryValidateAcceptedOpenedProgressLossProof(completedTicket, out rejection)) return false;
        try
        {
            Persist(completedTicket);
            _currentTicket = completedTicket;
            _currentTicketPath = null;
            rejection = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is InvalidOperationException || exception is System.Security.SecurityException)
        {
            rejection = "saved_world_open_terminal_provenance_persist_failed:" + exception.GetType().Name;
            return false;
        }
    }

    internal static long? RetainOpenedObservedProgressFloor(OwnedWorldResumeTicket previousTicket,
        long savedGameTick, long preparedKnownProgressGameTick)
    {
        if (savedGameTick < 0 || previousTicket.MinimumGameTick < 0
            || preparedKnownProgressGameTick < previousTicket.MinimumGameTick
            || previousTicket.ObservedProgressGameTickFloor.HasValue
                && (previousTicket.SavedWorldOpenOnly != true
                    || previousTicket.ObservedProgressGameTickFloor < previousTicket.MinimumGameTick))
            throw new InvalidOperationException("Saved-world observed-time binding is invalid.");
        // Missing historical observation stays unknown. It is never replaced
        // by a later, smaller physical save tick to create automation time.
        if (previousTicket.SavedWorldOpenOnly == true && !previousTicket.ObservedProgressGameTickFloor.HasValue) return null;
        return Math.Max(savedGameTick, Math.Max(preparedKnownProgressGameTick,
            previousTicket.ObservedProgressGameTickFloor ?? previousTicket.MinimumGameTick));
    }

    public bool TryGetFixedAutosaveProvenance(string resumeToken,
        out OwnedWorldResumeTicket? ticket, out string fingerprint, out string rejection)
        => TryGetFixedAutosaveProvenance(resumeToken, out ticket, out fingerprint, out _, out rejection);

    public bool TryGetFixedAutosaveProvenance(string resumeToken,
        out OwnedWorldResumeTicket? ticket, out string fingerprint, out long requiredProgressFloorGameTick,
        out string rejection)
    {
        var valid = TryGetProtectedProvenance(resumeToken, true, out ticket, out fingerprint, out rejection,
            out var maximumJournalGameTick, allowFixedAutosaveJournalTail: true);
        requiredProgressFloorGameTick = valid && ticket is not null
            ? Math.Max(ticket.MinimumGameTick,
                Math.Max(ticket.ObservedProgressGameTickFloor ?? ticket.MinimumGameTick, maximumJournalGameTick))
            : 0;
        return valid;
    }

    public bool TryGetVersionChangedPrimaryProvenance(string resumeToken,
        out OwnedWorldResumeTicket? ticket, out string fingerprint, out string rejection)
        => TryGetProtectedProvenance(resumeToken, true, out ticket, out fingerprint, out rejection,
            versionChangedPrimary: true);

    private bool TryGetProtectedProvenance(string resumeToken, bool requireActiveCredential,
        out OwnedWorldResumeTicket? ticket, out string fingerprint, out string rejection,
        bool versionChangedPrimary = false, bool savedWorldOpenOnly = false,
        bool allowFixedAutosaveJournalTail = false)
        => TryGetProtectedProvenance(resumeToken, requireActiveCredential, out ticket, out fingerprint, out rejection,
            out _, versionChangedPrimary, savedWorldOpenOnly, allowFixedAutosaveJournalTail);

    private bool TryGetProtectedProvenance(string resumeToken, bool requireActiveCredential,
        out OwnedWorldResumeTicket? ticket, out string fingerprint, out string rejection,
        out long maximumJournalGameTick, bool versionChangedPrimary = false, bool savedWorldOpenOnly = false,
        bool allowFixedAutosaveJournalTail = false)
    {
        ticket = null;
        fingerprint = string.Empty;
        maximumJournalGameTick = 0;
        rejection = "Protected recovery provenance is missing, changed, consumed, expired for this mode, or incomplete.";
        try
        {
            if (versionChangedPrimary && !requireActiveCredential) return false;
            if (allowFixedAutosaveJournalTail
                && (!requireActiveCredential || versionChangedPrimary || savedWorldOpenOnly)) return false;
            if (string.IsNullOrWhiteSpace(resumeToken)) return false;
            // A malformed tombstone is still a refusal here; never resurrect consumed provenance.
            var hash = HashToken(resumeToken);
            if (File.Exists(GetTombstonePath(_runtimeDirectory, hash))
                || File.Exists(GetTombstonePath(Path.GetDirectoryName(_handoffTicketPath)!, hash))) return false;
            if (File.Exists(GetReauthorizationAttemptPath(_runtimeDirectory, hash))
                || File.Exists(GetReauthorizationAttemptPath(Path.GetDirectoryName(_handoffTicketPath)!, hash)))
            {
                rejection = "A previous reauthorization attempt needs manual reconciliation; automatic replay is forbidden.";
                return false;
            }
            foreach (var path in new[] { _ticketPath, _handoffTicketPath })
                if (!File.Exists(path) || new FileInfo(path).Length > 65536) return false;
            var runtime = ReadFromPath(_ticketPath);
            var handoff = ReadFromPath(_handoffTicketPath);
            if (runtime is null || handoff is null
                || !string.Equals(PluginJson.Serialize(runtime), PluginJson.Serialize(handoff), StringComparison.Ordinal)
                || (_currentTicket is not null && !string.Equals(PluginJson.Serialize(_currentTicket),
                    PluginJson.Serialize(runtime), StringComparison.Ordinal))
                || runtime.Version != TicketVersion || !FixedTimeEquals(runtime.ResumeToken, resumeToken)
                || (!savedWorldOpenOnly && runtime.SavedWorldOpenOnly == true)
                || !(savedWorldOpenOnly ? string.Equals(runtime.GameVersion, _gameVersion, StringComparison.Ordinal) : versionChangedPrimary
                    ? OwnedWorldPrimaryMigrationPolicy.IsSupportedPair(runtime.GameVersion, _gameVersion)
                    : requireActiveCredential
                    ? string.Equals(runtime.GameVersion, _gameVersion, StringComparison.Ordinal)
                    : OwnedWorldVersionCompatibilityPolicy.AllowsReauthorization(runtime.GameVersion, _gameVersion))
                || string.IsNullOrWhiteSpace(runtime.OwnedSaveName)
                || runtime.OwnedSaveName == "." || runtime.OwnedSaveName == ".."
                || Path.GetFileName(runtime.OwnedSaveName) != runtime.OwnedSaveName
                || runtime.OwnedSaveName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || string.IsNullOrWhiteSpace(runtime.SourceSessionId)
                || runtime.SourceProcessId <= 0 || string.IsNullOrWhiteSpace(runtime.SourceBridgeInstanceId)
                || runtime.ExpectedPlanetId <= 0 || runtime.MinimumGameTick < 0
                || runtime.AcceptedOpenedProgressLossProof is { } acceptedProof && !acceptedProof.IsStructurallyValid
                || runtime.SavedWorldOpenComparisonGameTick.HasValue
                    != !string.IsNullOrEmpty(runtime.SavedWorldOpenComparisonFileFingerprint)
                || runtime.SavedWorldOpenComparisonGameTick is < 0
                || !string.IsNullOrEmpty(runtime.SavedWorldOpenComparisonFileFingerprint)
                    && !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(runtime.SavedWorldOpenComparisonFileFingerprint)
                || (!string.IsNullOrEmpty(runtime.OpenedHomeContinuationOpenActionId)
                    || !string.IsNullOrEmpty(runtime.OpenedHomeContinuationSaveActionId)
                    || !string.IsNullOrEmpty(runtime.OpenedHomeContinuationSaveFingerprint))
                    && (!Guid.TryParse(runtime.OpenedHomeContinuationOpenActionId, out _)
                        || !Guid.TryParse(runtime.OpenedHomeContinuationSaveActionId, out _)
                        || runtime.OpenedHomeContinuationOpenActionId == runtime.OpenedHomeContinuationSaveActionId
                        || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(runtime.OpenedHomeContinuationSaveFingerprint))
                || runtime.CompletedHomeSaveContinuation is { } homeSaveProof
                    && (!savedWorldOpenOnly || runtime.SavedWorldOpenOnly != true || !homeSaveProof.IsValid
                        || homeSaveProof.OpenActionId != runtime.QuarantineActionId
                        || homeSaveProof.OpenedSessionId != runtime.SourceSessionId
                        || homeSaveProof.HomePlanetId != runtime.ExpectedPlanetId
                        || homeSaveProof.SourceGameTick != runtime.MinimumGameTick)
                || runtime.ClosedHomeSaveContinuation is { } closedHomeSaveProof
                    && (!savedWorldOpenOnly || runtime.SavedWorldOpenOnly != true || !closedHomeSaveProof.IsValid
                        || closedHomeSaveProof.OpenActionId != runtime.QuarantineActionId
                        || closedHomeSaveProof.OpenedSessionId != runtime.SourceSessionId
                        || closedHomeSaveProof.HomePlanetId != runtime.ExpectedPlanetId
                        || closedHomeSaveProof.SourceGameTick != runtime.MinimumGameTick)
                || runtime.ObservedProgressGameTickFloor.HasValue
                    && (runtime.SavedWorldOpenOnly != true || runtime.ObservedProgressGameTickFloor < runtime.MinimumGameTick)
                || !(savedWorldOpenOnly
                    ? runtime.GameplayJournalCheckpoint is not null && runtime.IssuedAtUtc != default
                        && runtime.IssuedAtUtc <= DateTimeOffset.UtcNow && runtime.ExpiresAtUtc > runtime.IssuedAtUtc
                    : requireActiveCredential ? OwnedWorldReauthorizationPolicy.AllowsActiveProvenance(
                    string.IsNullOrWhiteSpace(runtime.QuarantineActionId), runtime.GameplayJournalCheckpoint is not null,
                    IsConsumed(resumeToken), runtime.IssuedAtUtc, runtime.ExpiresAtUtc, DateTimeOffset.UtcNow)
                    : OwnedWorldReauthorizationPolicy.AllowsExpiredProvenance(
                    string.IsNullOrWhiteSpace(runtime.QuarantineActionId), runtime.GameplayJournalCheckpoint is not null,
                    IsConsumed(resumeToken), runtime.IssuedAtUtc, runtime.ExpiresAtUtc, DateTimeOffset.UtcNow))) return false;
            if (!TryValidateGameplayJournalContinuity(runtime, !allowFixedAutosaveJournalTail,
                    out var journalHash, out maximumJournalGameTick, out rejection,
                    requireBoundedJournal: allowFixedAutosaveJournalTail)) return false;
            ticket = runtime;
            fingerprint = CanonicalStateHash.Combine(savedWorldOpenOnly ? "saved-world-file-access-v1"
                : versionChangedPrimary ? "active-version-primary-provenance-v1"
                : requireActiveCredential ? allowFixedAutosaveJournalTail
                    ? "active-fixed-autosave0-append-only-journal-v1" : "active-fixed-autosave0-provenance-v1"
                : "expired-primary-provenance-v2", PluginJson.Serialize(runtime), journalHash, _gameVersion);
            rejection = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is System.Security.SecurityException)
        {
            rejection = "Protected recovery provenance could not be read safely; no load is allowed.";
            return false;
        }
    }

    public bool TryConsumeReauthorization(string resumeToken, string expectedFingerprint,
        string actionId, string confirmationDigest, bool requireActiveCredential = false,
        bool versionChangedPrimary = false, bool savedWorldOpenOnly = false,
        VoyagerRecoveryAuthorization? recoveryAuthorization = null,
        bool allowFixedAutosaveJournalTail = false)
    {
        if (recoveryAuthorization is not null && (!savedWorldOpenOnly || requireActiveCredential || versionChangedPrimary
            || recoveryAuthorization.ResumeActionId != actionId || recoveryAuthorization.ConfirmationDigest != confirmationDigest
            || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(recoveryAuthorization.EvidenceFingerprint)
            || recoveryAuthorization.ConfirmedAtUtc == default || recoveryAuthorization.ConfirmedAtUtc > DateTimeOffset.UtcNow
            || DateTimeOffset.UtcNow - recoveryAuthorization.ConfirmedAtUtc > TimeSpan.FromSeconds(2)
            || recoveryAuthorization.InheritedWindowConfirmedAtUtc.HasValue
            || recoveryAuthorization.PriorConsumedResumeTokenHash is not null)) return false;
        if (!Guid.TryParse(actionId, out _) || string.IsNullOrWhiteSpace(confirmationDigest)
            || !TryGetProtectedProvenance(resumeToken, requireActiveCredential, out var ticket, out var currentFingerprint, out _,
                versionChangedPrimary, savedWorldOpenOnly, allowFixedAutosaveJournalTail)
            || !FixedTimeEquals(currentFingerprint, expectedFingerprint)) return false;
        var tokenHash = HashToken(resumeToken);
        var handoffDirectory = Path.GetDirectoryName(_handoffTicketPath)!;
        var attempt = new OwnedWorldReauthorizationAttempt
        {
            Ticket = ticket!, ActionId = actionId, ConfirmationDigest = confirmationDigest,
            ProvenanceFingerprint = expectedFingerprint, RecordedAtUtc = DateTimeOffset.UtcNow,
        };
        // Retain the original proof for human reconciliation even if the process dies
        // after write-ahead consumption and before native load/adoption/normal save.
        var runtimeRecorded = TryPersistAtPath(GetReauthorizationAttemptPath(_runtimeDirectory, tokenHash),
            _runtimeDirectory, attempt, "reauthorization attempt");
        var handoffRecorded = TryPersistAtPath(GetReauthorizationAttemptPath(handoffDirectory, tokenHash),
            handoffDirectory, attempt, "handoff reauthorization attempt");
        if (!runtimeRecorded || !handoffRecorded) return false;
        // Write-ahead consumption precedes the native loader. A crash cannot revive this approval.
        if (!PersistConsumptionTombstone(resumeToken, ticket!.GameVersion, recoveryAuthorization)) return false;
        _currentTicket = null;
        _currentTicketPath = null;
        DeleteTicketReplicaIfMatching(_ticketPath, resumeToken);
        DeleteTicketReplicaIfMatching(_handoffTicketPath, resumeToken);
        return true;
    }

    public FileStream OpenReauthorizationJournalLease(OwnedWorldResumeTicket ticket, string provenance,
        bool requireActiveCredential = false, bool versionChangedPrimary = false, bool savedWorldOpenOnly = false,
        bool allowFixedAutosaveJournalTail = false)
    {
        var identity = GameplayJournalIdentity.HashOwnedSaveIdentity(ticket.OwnedSaveName);
        var stream = new FileStream(Path.Combine(_runtimeDirectory, "journals", $"gameplay-{identity}.json"),
            FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (!TryGetProtectedProvenance(ticket.ResumeToken, requireActiveCredential, out _, out var fresh, out _,
                    versionChangedPrimary, savedWorldOpenOnly, allowFixedAutosaveJournalTail)
                || !FixedTimeEquals(provenance, fresh))
                throw new IOException("The exact journal changed before its protected load lease.");
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    // Refuse before write-ahead consumption if the exact expired-primary Journal
    // cannot durably append the real next adoption while staying within the same
    // bounded format accepted by reauthorization reads.
    public bool CanAppendExpiredPrimaryJournalTransition(OwnedWorldResumeTicket ticket,
        string expectedProvenance, long adoptedAtGameTick)
    {
        if (ticket?.GameplayJournalCheckpoint is not { } checkpoint || adoptedAtGameTick < 0
            || string.IsNullOrWhiteSpace(expectedProvenance)
            || ticket.GameVersion == _gameVersion
            || !OwnedWorldVersionCompatibilityPolicy.IsSupportedMigration(ticket.GameVersion, _gameVersion)
            || !TryGetExpiredPrimaryProvenance(ticket.ResumeToken, out var currentTicket,
                out var currentProvenance, out _)
            || currentTicket is null
            || !FixedTimeEquals(expectedProvenance, currentProvenance)
            || !string.Equals(PluginJson.Serialize(ticket), PluginJson.Serialize(currentTicket), StringComparison.Ordinal))
            return false;

        try
        {
            var identityHash = GameplayJournalIdentity.HashOwnedSaveIdentity(ticket.OwnedSaveName);
            var path = Path.Combine(_runtimeDirectory, "journals", $"gameplay-{identityHash}.json");
            string json;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                if (stream.Length > MaximumReauthorizationJournalBytes) return false;
                json = reader.ReadToEnd();
            }

            var document = PluginJson.Deserialize<GameplayJournalDocument>(json);
            if (document is null || document.Version != 1
                || !string.Equals(document.JournalId, identityHash, StringComparison.Ordinal)
                || !string.Equals(document.OwnedSaveIdentityHash, identityHash, StringComparison.Ordinal)
                || document.Entries is null || document.VersionTransitions is null
                || document.Entries.Any(entry => entry is null)
                || !GameplayJournalContinuityPolicy.HasContinuousSequence(
                    document.Entries.Select(entry => entry.Sequence).ToArray())
                || !OwnedWorldVersionCompatibilityPolicy.JournalMatches(document.GameVersion,
                    document.VersionTransitions, document.Entries.Count, ticket.GameVersion)
                || !GameplayJournalContinuityPolicy.MatchesCheckpoint(
                    checkpoint.JournalId,
                    checkpoint.TrackingMode,
                    checkpoint.HistoricalCoverageComplete,
                    checkpoint.TrackingStartedAtGameTick,
                    checkpoint.MinimumDurableThroughSequence,
                    document.JournalId,
                    document.TrackingMode,
                    document.HistoricalCoverageComplete,
                    document.TrackingStartedAtGameTick,
                    document.Entries.Select(entry => entry.Sequence).ToArray())
                || document.Entries.Count != checkpoint.MinimumDurableThroughSequence)
                return false;

            var transition = new GameplayJournalVersionTransition
            {
                FromGameVersion = ticket.GameVersion,
                ToGameVersion = _gameVersion,
                AdoptedAtGameTick = adoptedAtGameTick,
                DurableThroughSequence = checkpoint.MinimumDurableThroughSequence,
                RecordedAtUtc = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            };
            if (!OwnedWorldVersionCompatibilityPolicy.CanAppendTransition(document.GameVersion,
                document.VersionTransitions, document.Entries.Count, ticket.GameVersion, _gameVersion, transition))
                return false;

            document.VersionTransitions.Add(transition);
            return Encoding.UTF8.GetByteCount(PluginJson.Serialize(document)) <= MaximumReauthorizationJournalBytes;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is Newtonsoft.Json.JsonException)
        {
            return false;
        }
    }

    private IReadOnlyList<string> CaptureReplicaTokens()
    {
        var tokens = new List<string>();
        if (_currentTicket is not null)
        {
            tokens.Add(_currentTicket.ResumeToken);
        }

        var runtime = ReadFromPath(_ticketPath);
        var handoff = ReadFromPath(_handoffTicketPath);
        if (runtime is not null)
        {
            tokens.Add(runtime.ResumeToken);
        }

        if (handoff is not null)
        {
            tokens.Add(handoff.ResumeToken);
        }

        return tokens
            .Where(token => !string.IsNullOrWhiteSpace(token))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private void DeleteTicketReplicaIfMatching(string path, string resumeToken)
    {
        if (TicketPathMatchesToken(path, resumeToken))
        {
            DeleteTicketPath(path);
        }
    }

    private bool PersistConsumptionTombstone(string resumeToken, string? sourceGameVersion = null,
        VoyagerRecoveryAuthorization? authorization = null)
    {
        if (string.IsNullOrWhiteSpace(resumeToken))
        {
            return false;
        }

        var tokenHash = HashToken(resumeToken);
        var tombstone = new OwnedWorldResumeConsumptionTombstone
        {
            Version = 1,
            ResumeTokenHash = tokenHash,
            // Preserve source compatibility even if an older Plugin is later restarted.
            // New readers treat consumption as irreversible across all runtime versions.
            GameVersion = sourceGameVersion ?? _gameVersion,
            ConsumedAtUtc = DateTimeOffset.UtcNow,
            RecoveryAuthorization = authorization,
        };
        var handoffDirectory = Path.GetDirectoryName(_handoffTicketPath)
            ?? throw new InvalidOperationException("The owned-world handoff directory is unavailable.");
        WindowsCurrentUserSecurity.EnsureSecureDirectory(_runtimeDirectory);
        WindowsCurrentUserSecurity.EnsureSecureDirectory(handoffDirectory);
        var runtimePersisted = TryPersistAtPath(
            GetTombstonePath(_runtimeDirectory, tokenHash),
            _runtimeDirectory,
            tombstone,
            "runtime consumption tombstone");
        var handoffPersisted = TryPersistAtPath(
            GetTombstonePath(handoffDirectory, tokenHash),
            handoffDirectory,
            tombstone,
            "handoff consumption tombstone");
        return runtimePersisted || handoffPersisted;
    }

    private void DeleteTicketPath(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            _logger.LogWarning($"Spherewright could not consume its owned-world resume ticket ({exception.GetType().Name})");
        }
    }

    private static bool TicketPathMatchesToken(string path, string resumeToken)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            var candidate = PluginJson.Deserialize<OwnedWorldResumeTicket>(File.ReadAllText(path));
            return candidate is not null && FixedTimeEquals(candidate.ResumeToken, resumeToken);
        }
        catch (Exception exception) when (
            exception is IOException
            || exception is UnauthorizedAccessException
            || exception is Newtonsoft.Json.JsonException
            || exception is ArgumentException)
        {
            return false;
        }
    }

    private OwnedWorldResumeTicket? ReadFromDisk()
    {
        var runtimeTicket = ReadFromPath(_ticketPath);
        var handoffTicket = ReadFromPath(_handoffTicketPath);
        var candidates = new[]
            {
                new { Ticket = runtimeTicket, Path = _ticketPath, Priority = 1 },
                new { Ticket = handoffTicket, Path = _handoffTicketPath, Priority = 0 },
            }
            .Where(candidate => candidate.Ticket is not null && !IsConsumed(candidate.Ticket.ResumeToken))
            .OrderByDescending(candidate => candidate.Ticket!.IssuedAtUtc)
            .ThenByDescending(candidate => candidate.Priority)
            .ToArray();
        if (candidates.Length == 0)
        {
            _currentTicketPath = null;
            return null;
        }

        _currentTicketPath = candidates[0].Path;
        return candidates[0].Ticket;
    }

    private bool IsConsumed(string resumeToken)
    {
        if (string.IsNullOrWhiteSpace(resumeToken))
        {
            return false;
        }

        var tokenHash = HashToken(resumeToken);
        var handoffDirectory = Path.GetDirectoryName(_handoffTicketPath);
        return File.Exists(GetReauthorizationAttemptPath(_runtimeDirectory, tokenHash))
            || (!string.IsNullOrWhiteSpace(handoffDirectory)
                && File.Exists(GetReauthorizationAttemptPath(handoffDirectory!, tokenHash)))
            || TombstoneMatches(GetTombstonePath(_runtimeDirectory, tokenHash), tokenHash)
            || (!string.IsNullOrWhiteSpace(handoffDirectory)
                && TombstoneMatches(GetTombstonePath(handoffDirectory!, tokenHash), tokenHash));
    }

    private bool TombstoneMatches(string path, string tokenHash)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            var tombstone = PluginJson.Deserialize<OwnedWorldResumeConsumptionTombstone>(File.ReadAllText(path));
            if (tombstone is null || tombstone.Version != 1 || !FixedTimeEquals(tombstone.ResumeTokenHash, tokenHash))
                _logger.LogWarning("Spherewright rejected malformed consumption evidence; the token remains fenced");
            return true; // Protected hash-addressed file presence is fail-closed, independent of runtime version.
        }
        catch (Exception exception) when (
            exception is IOException
            || exception is UnauthorizedAccessException
            || exception is Newtonsoft.Json.JsonException
            || exception is ArgumentException)
        {
            _logger.LogWarning($"Spherewright could not read an owned-world resume consumption tombstone ({exception.GetType().Name})");
            return true;
        }
    }

    private OwnedWorldResumeTicket? ReadFromPath(string path)
    {
        try
        {
            string json;
            using (var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                json = reader.ReadToEnd();
            }

            var ticket = PluginJson.Deserialize<OwnedWorldResumeTicket>(json);
            if (ticket is null)
            {
                _logger.LogWarning("Spherewright ignored an empty owned-world resume ticket payload");
                return null;
            }

            _logger.LogInfo("Spherewright loaded an owned-world restart-resume ticket from the protected runtime directory");
            return ticket;
        }
        catch (FileNotFoundException)
        {
            _logger.LogInfo("Spherewright found no owned-world resume ticket at a fixed protected path");
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            _logger.LogInfo("Spherewright found no owned-world resume directory at the fixed protected path");
            return null;
        }
        catch (Exception exception) when (
            exception is IOException
            || exception is UnauthorizedAccessException
            || exception is Newtonsoft.Json.JsonException
            || exception is ArgumentException)
        {
            _logger.LogWarning($"Spherewright ignored an unreadable owned-world resume ticket ({exception.GetType().Name})");
            return null;
        }
    }

    private void Persist(OwnedWorldResumeTicket ticket)
    {
        WindowsCurrentUserSecurity.EnsureSecureDirectory(_runtimeDirectory);
        var handoffDirectory = Path.GetDirectoryName(_handoffTicketPath)
            ?? throw new InvalidOperationException("The owned-world handoff directory is unavailable.");
        WindowsCurrentUserSecurity.EnsureSecureDirectory(handoffDirectory);
        var runtimePersisted = TryPersistAtPath(
            _ticketPath,
            _runtimeDirectory,
            ticket,
            "runtime resume-ticket replica");
        var handoffPersisted = TryPersistAtPath(
            _handoffTicketPath,
            handoffDirectory,
            ticket,
            "handoff resume-ticket replica");
        if (!runtimePersisted && !handoffPersisted)
        {
            throw new IOException("No protected owned-world resume ticket replica could be persisted.");
        }

        if (!runtimePersisted || !handoffPersisted)
        {
            _logger.LogWarning("Spherewright armed the resume ticket with one durable replica; startup generation selection will prefer the newest surviving ticket");
        }
    }

    private static void PersistAtPath(
        string destinationPath,
        string directory,
        object payload)
    {
        var temporaryPath = Path.Combine(directory, $".owned-world-resume-{Guid.NewGuid():N}.tmp");
        var bytes = new UTF8Encoding(false).GetBytes(PluginJson.Serialize(payload));
        WindowsCurrentUserSecurity.WriteSecureNewFile(temporaryPath, bytes);
        try
        {
            if (File.Exists(destinationPath))
            {
                File.Replace(temporaryPath, destinationPath, null, true);
            }
            else
            {
                File.Move(temporaryPath, destinationPath);
            }
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private bool TryPersistAtPath(
        string destinationPath,
        string directory,
        object payload,
        string replicaName)
    {
        try
        {
            PersistAtPath(destinationPath, directory, payload);
            return true;
        }
        catch (Exception exception) when (
            exception is IOException
            || exception is UnauthorizedAccessException
            || exception is ArgumentException)
        {
            _logger.LogWarning($"Spherewright could not persist its {replicaName} ({exception.GetType().Name})");
            return false;
        }
    }

    private static string GetTombstonePath(string directory, string tokenHash) =>
        Path.Combine(directory, $"owned-world-resume-consumed-{tokenHash}.json");

    private static string GetReauthorizationAttemptPath(string directory, string tokenHash) =>
        Path.Combine(directory, $"owned-world-reauthorization-attempt-{tokenHash}.json");

    private static string HashToken(string token)
        => HashBytes(Encoding.UTF8.GetBytes(token ?? string.Empty));

    private static string HashBytes(byte[] value)
    {
        using (var sha256 = SHA256.Create())
        {
            var bytes = sha256.ComputeHash(value);
            return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
        }
    }

    private static string CreateToken()
    {
        var bytes = new byte[32];
        using (var random = RandomNumberGenerator.Create())
        {
            random.GetBytes(bytes);
        }

        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left ?? string.Empty);
        var rightBytes = Encoding.UTF8.GetBytes(right ?? string.Empty);
        var difference = leftBytes.Length ^ rightBytes.Length;
        var length = Math.Max(leftBytes.Length, rightBytes.Length);
        for (var index = 0; index < length; index++)
        {
            var leftValue = index < leftBytes.Length ? leftBytes[index] : (byte)0;
            var rightValue = index < rightBytes.Length ? rightBytes[index] : (byte)0;
            difference |= leftValue ^ rightValue;
        }

        return difference == 0;
    }
}

internal sealed class OwnedWorldResumeTicket
{
    public int Version { get; set; }

    public string ResumeToken { get; set; } = string.Empty;

    public string OwnedSaveName { get; set; } = string.Empty;

    public string SourceSessionId { get; set; } = string.Empty;

    public int SourceProcessId { get; set; }

    public string SourceBridgeInstanceId { get; set; } = string.Empty;

    public string GameVersion { get; set; } = string.Empty;

    public int ExpectedPlanetId { get; set; }

    public long MinimumGameTick { get; set; }

    public OwnedWorldGameplayJournalCheckpoint? GameplayJournalCheckpoint { get; set; }

    public string QuarantineActionId { get; set; } = string.Empty;

    public bool? SavedWorldOpenOnly { get; set; }
    public bool ShouldSerializeSavedWorldOpenOnly() => SavedWorldOpenOnly.HasValue;

    public bool? SavedWorldOpenExactLastExit { get; set; }
    public bool ShouldSerializeSavedWorldOpenExactLastExit() => SavedWorldOpenExactLastExit.HasValue;

    public string SavedWorldOpenSourceFileFingerprint { get; set; } = string.Empty;
    public string SavedWorldOpenSourceContentFingerprint { get; set; } = string.Empty;
    public long? SavedWorldOpenComparisonGameTick { get; set; }
    public string SavedWorldOpenComparisonFileFingerprint { get; set; } = string.Empty;
    public AcceptedOpenedProgressLossProof? AcceptedOpenedProgressLossProof { get; set; }
    public bool? SavedWorldOpenActionTerminalCompleted { get; set; }
    public bool ShouldSerializeSavedWorldOpenActionTerminalCompleted() => SavedWorldOpenActionTerminalCompleted.HasValue;
    public long? SavedWorldOpenActionTerminalGameTick { get; set; }
    public bool ShouldSerializeSavedWorldOpenActionTerminalGameTick() => SavedWorldOpenActionTerminalGameTick.HasValue;

    public string OpenedHomeContinuationOpenActionId { get; set; } = string.Empty;
    public string OpenedHomeContinuationSaveActionId { get; set; } = string.Empty;
    public string OpenedHomeContinuationSaveFingerprint { get; set; } = string.Empty;

    // A time-accounting observation, never a Load or automation permission.
    // MinimumGameTick still describes the current physical save timeline.
    public long? ObservedProgressGameTickFloor { get; set; }
    public bool ShouldSerializeObservedProgressGameTickFloor() => ObservedProgressGameTickFloor.HasValue;

    public CompletedHomeSaveContinuationProof? CompletedHomeSaveContinuation { get; set; }

    public ClosedHomeSaveContinuationProof? ClosedHomeSaveContinuation { get; set; }

    public DateTimeOffset IssuedAtUtc { get; set; }

    public DateTimeOffset ExpiresAtUtc { get; set; }
}

internal sealed class AcceptedOpenedProgressLossProof
{
    public int Version { get; set; } = 1;
    public string OpenActionId { get; set; } = string.Empty;
    public string PreviousResumeTokenHash { get; set; } = string.Empty;
    public string PreviousTicketProvenanceFingerprint { get; set; } = string.Empty;
    public string ConfirmationDigest { get; set; } = string.Empty;
    public bool AcceptedUnstoredProgressLoss { get; set; }
    public long MinimumRecoveryGameTick { get; set; }
    public long ExpectedRecoveryGameTick { get; set; }
    public long OpenedSourceGameTick { get; set; }
    public long AcceptedProgressFloorGameTick { get; set; }
    public long DiscardedUnstoredProgressGameTicks { get; set; }
    public string OpenedSourceFileFingerprint { get; set; } = string.Empty;
    public string OpenedSourceContentFingerprint { get; set; } = string.Empty;
    public long LastExitGameTick { get; set; }
    public string LastExitFileFingerprint { get; set; } = string.Empty;
    public string PreviousJournalCheckpointFingerprint { get; set; } = string.Empty;

    public bool IsStructurallyValid => Version == 1 && Guid.TryParse(OpenActionId, out _)
        && PreviousResumeTokenHash.Length == 64 && PreviousResumeTokenHash.All(Uri.IsHexDigit)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(PreviousTicketProvenanceFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(ConfirmationDigest)
        && AcceptedUnstoredProgressLoss && MinimumRecoveryGameTick == AcceptedProgressFloorGameTick
        && ExpectedRecoveryGameTick == OpenedSourceGameTick
        && OpenedSourceGameTick >= 0 && AcceptedProgressFloorGameTick > OpenedSourceGameTick
        && DiscardedUnstoredProgressGameTicks == AcceptedProgressFloorGameTick - OpenedSourceGameTick
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(OpenedSourceFileFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(OpenedSourceContentFingerprint)
        && LastExitGameTick >= 0 && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(LastExitFileFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(PreviousJournalCheckpointFingerprint);

    public AcceptedOpenedProgressLossProof Copy() => PluginJson.Deserialize<AcceptedOpenedProgressLossProof>(
        PluginJson.Serialize(this))!;
}

internal sealed class CompletedHomeSaveContinuationProof
{
    public int Version { get; set; } = 1;
    public string OpenActionId { get; set; } = string.Empty;
    public string OpenedSessionId { get; set; } = string.Empty;
    public string JourneyId { get; set; } = string.Empty;
    public string ReturnActionId { get; set; } = string.Empty;
    public string OriginalFailedActionId { get; set; } = string.Empty;
    public string NativeContinuationActionId { get; set; } = string.Empty;
    public string CheckpointId { get; set; } = string.Empty;
    public string CheckpointFingerprint { get; set; } = string.Empty;
    public long CheckpointGameTick { get; set; }
    public long NativeHealthVerifiedGameTick { get; set; }
    public long LastAttemptStartedGameTick { get; set; }
    public long SuccessfulFlightGameTick { get; set; }
    public long LastLandedGameTick { get; set; }
    public int HomePlanetId { get; set; }
    public long SourceGameTick { get; set; }
    public string SourceFileFingerprint { get; set; } = string.Empty;
    public string SourceContentFingerprint { get; set; } = string.Empty;
    public string JournalId { get; set; } = string.Empty;
    public long JournalMinimumDurableThroughSequence { get; set; }
    public string PlanDigest { get; set; } = string.Empty;

    public bool IsValid => Version == 1 && Guid.TryParse(OpenActionId, out _)
        && (string.IsNullOrEmpty(OpenedSessionId) || Guid.TryParse(OpenedSessionId, out _))
        && Guid.TryParse(JourneyId, out _) && Guid.TryParse(ReturnActionId, out _)
        && Guid.TryParse(OriginalFailedActionId, out _) && Guid.TryParse(NativeContinuationActionId, out _)
        && OpenActionId != ReturnActionId && OpenActionId != OriginalFailedActionId
        && OpenActionId != NativeContinuationActionId && ReturnActionId != OriginalFailedActionId
        && ReturnActionId != NativeContinuationActionId
        && OriginalFailedActionId != NativeContinuationActionId && !string.IsNullOrWhiteSpace(CheckpointId)
        && !string.IsNullOrWhiteSpace(CheckpointFingerprint) && CheckpointGameTick >= 0
        && NativeHealthVerifiedGameTick >= 0 && LastAttemptStartedGameTick >= 0
        && SuccessfulFlightGameTick >= 0
        && NativeHealthVerifiedGameTick <= LastAttemptStartedGameTick
        && LastAttemptStartedGameTick <= SuccessfulFlightGameTick
        && SuccessfulFlightGameTick >= CheckpointGameTick && LastLandedGameTick == SuccessfulFlightGameTick
        && HomePlanetId > 0 && SourceGameTick >= LastLandedGameTick
        && !string.IsNullOrWhiteSpace(SourceFileFingerprint)
        && !string.IsNullOrWhiteSpace(SourceContentFingerprint)
        && !string.IsNullOrWhiteSpace(JournalId) && JournalMinimumDurableThroughSequence >= 0
        && !string.IsNullOrWhiteSpace(PlanDigest);

    public bool MatchesOpenedSource(string actionId,long sourceGameTick,long minimumTicketGameTick,
        string sourceFileFingerprint,string sourceContentFingerprint) => IsValid
        && OpenActionId == actionId && SourceGameTick == sourceGameTick && SourceGameTick >= minimumTicketGameTick
        && SourceFileFingerprint == sourceFileFingerprint && SourceContentFingerprint == sourceContentFingerprint;

    public CompletedHomeSaveContinuationProof WithOpenedAction(string actionId, string sessionId)
    {
        var copy = Copy();
        copy.OpenActionId = actionId;
        copy.OpenedSessionId = sessionId;
        return copy;
    }

    public CompletedHomeSaveContinuationProof WithOpenAction(string actionId)
    {
        var copy = Copy();
        copy.OpenActionId = actionId;
        return copy;
    }

    public CompletedHomeSaveContinuationProof Copy() => PluginJson.Deserialize<CompletedHomeSaveContinuationProof>(
        PluginJson.Serialize(this))!;
}

internal sealed class ClosedHomeSaveContinuationProof
{
    public int Version { get; set; } = 1;
    public string OpenActionId { get; set; } = string.Empty;
    public string OpenedSessionId { get; set; } = string.Empty;
    public string JourneyId { get; set; } = string.Empty;
    public string ReturnActionId { get; set; } = string.Empty;
    public string OriginalFailedActionId { get; set; } = string.Empty;
    public string NativeContinuationActionId { get; set; } = string.Empty;
    public string CompletedSaveActionId { get; set; } = string.Empty;
    public string CompletedSaveFingerprint { get; set; } = string.Empty;
    public long CompletedSaveGameTick { get; set; }
    public string PriorOpenActionId { get; set; } = string.Empty;
    public string CheckpointId { get; set; } = string.Empty;
    public string CheckpointFingerprint { get; set; } = string.Empty;
    public long CheckpointGameTick { get; set; }
    public long NativeHealthVerifiedGameTick { get; set; }
    public long LastAttemptStartedGameTick { get; set; }
    public long SuccessfulFlightGameTick { get; set; }
    public long LastLandedGameTick { get; set; }
    public int HomePlanetId { get; set; }
    public long OriginalTicketMinimumGameTick { get; set; }
    public string OriginalTicketFingerprint { get; set; } = string.Empty;
    public string AncestryFingerprint { get; set; } = string.Empty;
    public string JourneyFingerprint { get; set; } = string.Empty;
    public string CheckpointRecordFingerprint { get; set; } = string.Empty;
    public long CurrentPrimaryGameTick { get; set; }
    public string CurrentPrimaryFileFingerprint { get; set; } = string.Empty;
    public long SourceGameTick { get; set; }
    public string SourceFileFingerprint { get; set; } = string.Empty;
    public string SourceContentFingerprint { get; set; } = string.Empty;
    public string JournalId { get; set; } = string.Empty;
    public long JournalMinimumDurableThroughSequence { get; set; }
    public string PlanDigest { get; set; } = string.Empty;

    public bool IsValid => Version == 1
        && (string.IsNullOrEmpty(OpenActionId) || Guid.TryParse(OpenActionId, out _))
        && (string.IsNullOrEmpty(OpenedSessionId) || Guid.TryParse(OpenedSessionId, out _))
        && Guid.TryParse(JourneyId, out _) && Guid.TryParse(ReturnActionId, out _)
        && Guid.TryParse(OriginalFailedActionId, out _) && Guid.TryParse(NativeContinuationActionId, out _)
        && Guid.TryParse(CompletedSaveActionId, out _) && Guid.TryParse(PriorOpenActionId, out _)
        && ReturnActionId != OriginalFailedActionId && ReturnActionId != NativeContinuationActionId
        && OriginalFailedActionId != NativeContinuationActionId
        && CompletedSaveActionId != PriorOpenActionId && !string.IsNullOrWhiteSpace(CheckpointId)
        && !string.IsNullOrWhiteSpace(JournalId) && HomePlanetId > 0
        && CheckpointGameTick >= 0 && NativeHealthVerifiedGameTick >= 0 && LastAttemptStartedGameTick >= 0
        && SuccessfulFlightGameTick >= 0 && LastLandedGameTick == SuccessfulFlightGameTick
        && NativeHealthVerifiedGameTick <= LastAttemptStartedGameTick
        && LastAttemptStartedGameTick <= LastLandedGameTick
        && CheckpointGameTick <= LastLandedGameTick && CompletedSaveGameTick >= LastLandedGameTick
        && OriginalTicketMinimumGameTick >= CompletedSaveGameTick
        && CurrentPrimaryGameTick >= OriginalTicketMinimumGameTick
        && SourceGameTick >= CurrentPrimaryGameTick && SourceGameTick >= OriginalTicketMinimumGameTick
        && JournalMinimumDurableThroughSequence >= 0
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(CompletedSaveFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(CheckpointFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(OriginalTicketFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(AncestryFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(JourneyFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(CheckpointRecordFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(CurrentPrimaryFileFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(SourceFileFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(SourceContentFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(PlanDigest);

    public bool MatchesOpenedSource(string actionId, string sessionId, long sourceGameTick, long minimumTicketGameTick,
        string sourceFileFingerprint, string sourceContentFingerprint) => IsValid
        && OpenActionId == actionId && OpenedSessionId == sessionId && SourceGameTick == sourceGameTick
        && SourceGameTick >= minimumTicketGameTick && SourceFileFingerprint == sourceFileFingerprint
        && SourceContentFingerprint == sourceContentFingerprint;

    public ClosedHomeSaveContinuationProof WithOpenAction(string actionId)
    {
        var copy = Copy();
        copy.OpenActionId = actionId;
        return copy;
    }

    public ClosedHomeSaveContinuationProof WithOpenedAction(string actionId, string sessionId)
    {
        var copy = Copy();
        copy.OpenActionId = actionId;
        copy.OpenedSessionId = sessionId;
        return copy;
    }

    public CompletedHomeSaveContinuationProof AsCompletedHomeSaveProofEcho() => new()
    {
        JourneyId = JourneyId,
        ReturnActionId = ReturnActionId,
        OriginalFailedActionId = OriginalFailedActionId,
        NativeContinuationActionId = NativeContinuationActionId,
        CheckpointId = CheckpointId,
        CheckpointFingerprint = CheckpointFingerprint,
        CheckpointGameTick = CheckpointGameTick,
        NativeHealthVerifiedGameTick = NativeHealthVerifiedGameTick,
        LastAttemptStartedGameTick = LastAttemptStartedGameTick,
        SuccessfulFlightGameTick = SuccessfulFlightGameTick,
        LastLandedGameTick = LastLandedGameTick,
        HomePlanetId = HomePlanetId,
        SourceGameTick = SourceGameTick,
        SourceFileFingerprint = SourceFileFingerprint,
        SourceContentFingerprint = SourceContentFingerprint,
        JournalId = JournalId,
        JournalMinimumDurableThroughSequence = JournalMinimumDurableThroughSequence,
        PlanDigest = PlanDigest,
    };

    public ClosedHomeSaveContinuationProof Copy() => PluginJson.Deserialize<ClosedHomeSaveContinuationProof>(
        PluginJson.Serialize(this))!;
}

internal sealed class OwnedWorldReauthorizationAttempt
{
    public int Version { get; set; } = 1;
    public string State { get; set; } = "load_may_have_started_reconciliation_required";
    public OwnedWorldResumeTicket Ticket { get; set; } = null!;
    public string ActionId { get; set; } = string.Empty;
    public string ConfirmationDigest { get; set; } = string.Empty;
    public string ProvenanceFingerprint { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

internal sealed class OwnedWorldGameplayJournalCheckpoint
{
    public const int CurrentVersion = 1;

    public int Version { get; set; }

    public string JournalId { get; set; } = string.Empty;

    public string TrackingMode { get; set; } = string.Empty;

    public bool HistoricalCoverageComplete { get; set; }

    public long TrackingStartedAtGameTick { get; set; }

    public long MinimumDurableThroughSequence { get; set; }
}

internal sealed class OwnedWorldResumeConsumptionTombstone
{
    public VoyagerRecoveryAuthorization? RecoveryAuthorization { get; set; }
    public int Version { get; set; }

    public string ResumeTokenHash { get; set; } = string.Empty;

    public string GameVersion { get; set; } = string.Empty;

    public DateTimeOffset ConsumedAtUtc { get; set; }
}

internal sealed class RemoteResumeCredentialLease : IDisposable
{
    private readonly IDisposable[] _leases;
    public RemoteResumeCredentialLease(string fingerprint, string rawFingerprint, params IDisposable[] leases)
    { Fingerprint = fingerprint; RawFingerprint = rawFingerprint; _leases = leases; }
    public string Fingerprint { get; }
    public string RawFingerprint { get; }
    public bool IsDisposed { get; private set; }
    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        foreach (var lease in _leases) lease.Dispose();
    }
}

internal sealed class ConsumedRemoteResumeProof : IDisposable
{
    private readonly IDisposable[] _leases;
    public ConsumedRemoteResumeProof(string tokenHash, VoyagerRecoveryAuthorization authorization, string fingerprint,
        params IDisposable[] leases)
    { TokenHash = tokenHash; Authorization = authorization; Fingerprint = fingerprint; _leases = leases; }
    public string TokenHash { get; }
    public VoyagerRecoveryAuthorization Authorization { get; }
    public string Fingerprint { get; }
    public DateTimeOffset ConsumedAtUtc { get; internal set; }
    public ConsumedRemoteResumeProof? LegacyAncestor { get; private set; }
    internal void AttachLegacyAncestor(ConsumedRemoteResumeProof ancestor)
    {
        if (LegacyAncestor is not null || ancestor.LegacyAncestor is not null
            || ancestor.Authorization.PriorConsumedResumeTokenHash is not null)
            throw new InvalidOperationException("Only one fixed legacy ancestor may be attached.");
        LegacyAncestor = ancestor;
    }
    internal void AttachFixedV3Ancestor(ConsumedRemoteResumeProof ancestor)
    {
        if (LegacyAncestor is not null || ancestor.Authorization.PriorConsumedResumeTokenHash is null
            || ancestor.LegacyAncestor is not { } oldest || oldest.LegacyAncestor is not null
            || oldest.Authorization.PriorConsumedResumeTokenHash is not null)
            throw new InvalidOperationException("Only the fixed intermediate and unmarked oldest pair may be attached.");
        LegacyAncestor = ancestor;
    }
    public void Dispose() { foreach (var lease in _leases) lease.Dispose(); LegacyAncestor?.Dispose(); }
}
