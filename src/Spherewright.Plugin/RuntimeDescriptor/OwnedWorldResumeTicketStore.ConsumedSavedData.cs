using System.Diagnostics;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Plugin.Game;
using Spherewright.Plugin.Transport;

namespace Spherewright.Plugin.RuntimeDescriptor;

internal sealed partial class OwnedWorldResumeTicketStore
{
    // A saved-world-open ticket is data-only. A fresh, explicitly confirmed
    // LastExit open may use it to authorize one normal Home Save only after the
    // complete prior open chain is recovered from paired attempt/tombstone
    // records. None of the historical tokens are revived.
    internal bool TryGetClosedHomeSaveReauthorizationLineage(OwnedWorldResumeTicket openedTicket,
        out OwnedWorldResumeTicket? originalTicket, out string ancestryFingerprint, out string rejection)
    {
        originalTicket = null;
        ancestryFingerprint = string.Empty;
        rejection = "closed_home_save_open_lineage_unproved";
        try
        {
            if (openedTicket is null || openedTicket.SavedWorldOpenOnly != true
                || openedTicket.CompletedHomeSaveContinuation is not null
                || openedTicket.ClosedHomeSaveContinuation is not null
                || string.IsNullOrWhiteSpace(openedTicket.QuarantineActionId)
                || !Guid.TryParse(openedTicket.QuarantineActionId, out _)
                || openedTicket.ExpiresAtUtc <= DateTimeOffset.UtcNow
                || !TryGetSavedWorldOpenProvenance(openedTicket.ResumeToken, out var current,
                    out var currentFingerprint, out _)
                || current is null
                || !string.Equals(PluginJson.Serialize(current), PluginJson.Serialize(openedTicket), StringComparison.Ordinal))
                return false;

            var currentTicket = openedTicket;
            var proofParts = new List<string> { "closed-home-save-open-lineage-v1", currentFingerprint };
            for (var depth = 0; depth < 12; depth++)
            {
                if (currentTicket.SavedWorldOpenOnly != true
                    || currentTicket.CompletedHomeSaveContinuation is not null
                    || string.IsNullOrWhiteSpace(currentTicket.QuarantineActionId)
                    || !Guid.TryParse(currentTicket.QuarantineActionId, out _))
                    return false;

                if (!TryFindConsumedAttemptByAction(currentTicket.QuarantineActionId,
                        out var attempt, out var consumed, out var attemptHash, out var pairFingerprint)
                    || attempt?.Ticket is not { } parent
                    || attempt.ActionId != currentTicket.QuarantineActionId
                    || attemptHash != HashToken(parent.ResumeToken)
                    || consumed is null || consumed.ResumeTokenHash != attemptHash
                    || consumed.GameVersion != _gameVersion || attempt.Ticket.Version != TicketVersion
                    || attempt.Ticket.GameVersion != _gameVersion
                    || attempt.State != "load_may_have_started_reconciliation_required"
                    || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(attempt.ConfirmationDigest)
                    || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(attempt.ProvenanceFingerprint)
                    || attempt.RecordedAtUtc == default || consumed.ConsumedAtUtc < attempt.RecordedAtUtc
                    || consumed.ConsumedAtUtc > DateTimeOffset.UtcNow
                    || currentTicket.IssuedAtUtc < attempt.RecordedAtUtc
                    || currentTicket.IssuedAtUtc < consumed.ConsumedAtUtc
                    || consumed.RecoveryAuthorization is not null
                    || !Guid.TryParse(attempt.ActionId, out _)
                    || currentTicket.OwnedSaveName != parent.OwnedSaveName
                    || currentTicket.GameVersion != parent.GameVersion
                    || currentTicket.ExpectedPlanetId != parent.ExpectedPlanetId
                    || currentTicket.SourceSessionId == parent.SourceSessionId
                    || currentTicket.MinimumGameTick < parent.MinimumGameTick
                    || currentTicket.ObservedProgressGameTickFloor.HasValue
                        && (currentTicket.SavedWorldOpenOnly != true
                            || currentTicket.ObservedProgressGameTickFloor < currentTicket.MinimumGameTick)
                    || !SameGameplayJournal(currentTicket.GameplayJournalCheckpoint, parent.GameplayJournalCheckpoint))
                    return false;

                proofParts.Add(pairFingerprint);
                proofParts.Add(PluginJson.Serialize(parent));
                if (parent.SavedWorldOpenOnly != true)
                {
                    if (parent.ObservedProgressGameTickFloor.HasValue
                        || !string.IsNullOrWhiteSpace(parent.QuarantineActionId)
                        || parent.CompletedHomeSaveContinuation is not null
                        || string.IsNullOrWhiteSpace(parent.SourceSessionId)
                        || parent.ExpectedPlanetId <= 0
                        || parent.GameplayJournalCheckpoint is not { Version: OwnedWorldGameplayJournalCheckpoint.CurrentVersion }
                        || !TryValidateGameplayJournalContinuity(parent, true, out var originalJournalHash, out _))
                        return false;
                    proofParts.Add(originalJournalHash);
                    originalTicket = parent;
                    ancestryFingerprint = CanonicalStateHash.Combine("closed-home-save-lineage-v1", proofParts.ToArray());
                    rejection = string.Empty;
                    return true;
                }

                if (parent.QuarantineActionId is { Length: > 0 })
                {
                    currentTicket = parent;
                    continue;
                }

                // The only no-action saved-only parent is the file-identity
                // child made from a previously consumed normal ticket. Prove
                // that derivation and the original normal ticket as a pair.
                if (!TryFindSavedDataParent(parent, out var normalParent, out var derivationFingerprint)
                    || normalParent is null || normalParent.SavedWorldOpenOnly == true
                    || normalParent.ObservedProgressGameTickFloor.HasValue
                    || !string.IsNullOrWhiteSpace(normalParent.QuarantineActionId)
                    || normalParent.CompletedHomeSaveContinuation is not null
                    || normalParent.OwnedSaveName != parent.OwnedSaveName
                    || normalParent.GameVersion != parent.GameVersion
                    || normalParent.ExpectedPlanetId != parent.ExpectedPlanetId
                    || !SameGameplayJournal(normalParent.GameplayJournalCheckpoint, parent.GameplayJournalCheckpoint)
                    || !TryValidateGameplayJournalContinuity(normalParent, true, out var normalJournalHash, out _))
                    return false;
                proofParts.Add(derivationFingerprint);
                proofParts.Add(PluginJson.Serialize(normalParent));
                proofParts.Add(normalJournalHash);
                originalTicket = normalParent;
                ancestryFingerprint = CanonicalStateHash.Combine("closed-home-save-lineage-v1", proofParts.ToArray());
                rejection = string.Empty;
                return true;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or System.Security.SecurityException or Newtonsoft.Json.JsonException)
        {
            rejection = "closed_home_save_open_lineage_unavailable:" + error.GetType().Name;
        }
        originalTicket = null;
        ancestryFingerprint = string.Empty;
        return false;
    }

    private bool TryFindConsumedAttemptByAction(string actionId,
        out OwnedWorldReauthorizationAttempt? matchedAttempt,
        out OwnedWorldResumeConsumptionTombstone? matchedConsumed,
        out string matchedHash, out string pairFingerprint)
    {
        matchedAttempt = null; matchedConsumed = null; matchedHash = string.Empty; pairFingerprint = string.Empty;
        if (!Guid.TryParse(actionId, out _)) return false;
        var handoff = Path.GetDirectoryName(_handoffTicketPath)!;
        var paths = Directory.EnumerateFiles(_runtimeDirectory, "owned-world-reauthorization-attempt-*.json")
            .Concat(Directory.EnumerateFiles(handoff, "owned-world-reauthorization-attempt-*.json"))
            .Take(513).ToArray();
        if (paths.Length > 512) return false;
        var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            const string prefix = "owned-world-reauthorization-attempt-";
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                continue;
            var hash = name.Substring(prefix.Length, name.Length - prefix.Length - ".json".Length);
            if (hash.Length != 64 || hash.Any(character => !Uri.IsHexDigit(character))) continue;
            if (!seenHashes.Add(hash)) continue;
            var runtimeAttempt = GetReauthorizationAttemptPath(_runtimeDirectory, hash);
            var handoffAttempt = GetReauthorizationAttemptPath(handoff, hash);
            var attempt = ReadExactFileAccessPair<OwnedWorldReauthorizationAttempt>(runtimeAttempt, handoffAttempt);
            if (attempt is null || attempt.ActionId != actionId) continue;
            var consumed = ReadExactFileAccessPair<OwnedWorldResumeConsumptionTombstone>(
                GetTombstonePath(_runtimeDirectory, hash), GetTombstonePath(handoff, hash));
            if (consumed is null || attempt.Ticket is null
                || !string.Equals(HashToken(attempt.Ticket.ResumeToken), hash, StringComparison.OrdinalIgnoreCase))
                continue;
            if (matchedAttempt is not null) return false;
            matchedAttempt = attempt;
            matchedConsumed = consumed;
            matchedHash = hash.ToLowerInvariant();
            pairFingerprint = CanonicalStateHash.Combine("closed-home-save-consumed-attempt-v1",
                PluginJson.Serialize(attempt), PluginJson.Serialize(consumed), matchedHash);
        }
        return matchedAttempt is not null && matchedConsumed is not null;
    }

    private bool TryFindSavedDataParent(OwnedWorldResumeTicket child,
        out OwnedWorldResumeTicket? normalParent, out string derivationFingerprint)
    {
        normalParent = null; derivationFingerprint = string.Empty;
        var handoff = Path.GetDirectoryName(_handoffTicketPath)!;
        var paths = Directory.EnumerateFiles(_runtimeDirectory, "owned-world-resume-saved-data-*.json")
            .Concat(Directory.EnumerateFiles(handoff, "owned-world-resume-saved-data-*.json"))
            .Take(513).ToArray();
        if (paths.Length > 512) return false;
        SavedFileAccessDerivation? found = null;
        string? parentHash = null;
        var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            const string prefix = "owned-world-resume-saved-data-";
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                continue;
            var hash = name.Substring(prefix.Length, name.Length - prefix.Length - ".json".Length);
            if (hash.Length != 64 || hash.Any(character => !Uri.IsHexDigit(character))) continue;
            if (!seenHashes.Add(hash)) continue;
            var derivation = ReadExactFileAccessPair<SavedFileAccessDerivation>(
                Path.Combine(_runtimeDirectory, name), Path.Combine(handoff, name));
            if (derivation is null || derivation.FileAccessTokenHash != HashToken(child.ResumeToken)) continue;
            if (found is not null || derivation.ParentConsumedTokenHash != hash) return false;
            found = derivation; parentHash = hash.ToLowerInvariant();
        }
        if (found is null || parentHash is null) return false;
        var attempt = ReadExactFileAccessPair<OwnedWorldReauthorizationAttempt>(
            GetReauthorizationAttemptPath(_runtimeDirectory, parentHash), GetReauthorizationAttemptPath(handoff, parentHash));
        var consumed = ReadExactFileAccessPair<OwnedWorldResumeConsumptionTombstone>(
            GetTombstonePath(_runtimeDirectory, parentHash), GetTombstonePath(handoff, parentHash));
        if (attempt?.Ticket is not { } parent || consumed is null
            || attempt.Version != 1 || consumed.Version != 1 || attempt.State != "load_may_have_started_reconciliation_required"
            || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(attempt.ConfirmationDigest)
            || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(attempt.ProvenanceFingerprint)
            || attempt.RecordedAtUtc == default || consumed.ConsumedAtUtc < attempt.RecordedAtUtc
            || consumed.ConsumedAtUtc > DateTimeOffset.UtcNow || consumed.GameVersion != _gameVersion
            || consumed.ResumeTokenHash != found.ParentConsumedTokenHash
            || !string.Equals(HashToken(parent.ResumeToken), found.ParentConsumedTokenHash, StringComparison.OrdinalIgnoreCase)
            || parent.SavedWorldOpenOnly == true || parent.ObservedProgressGameTickFloor.HasValue
            || !MatchesConsumedDataDerivedTicket(parent, child, child.MinimumGameTick,
                child.ObservedProgressGameTickFloor ?? child.MinimumGameTick)) return false;
        normalParent = parent;
        derivationFingerprint = CanonicalStateHash.Combine("closed-home-save-saved-data-parent-v1",
            PluginJson.Serialize(found), PluginJson.Serialize(attempt), PluginJson.Serialize(consumed));
        return true;
    }

    private static bool SameGameplayJournal(OwnedWorldGameplayJournalCheckpoint? first,
        OwnedWorldGameplayJournalCheckpoint? second) => first is { Version: OwnedWorldGameplayJournalCheckpoint.CurrentVersion }
        && second is { Version: OwnedWorldGameplayJournalCheckpoint.CurrentVersion }
        && string.Equals(PluginJson.Serialize(first), PluginJson.Serialize(second), StringComparison.Ordinal);

    // New data-only identity generation. A consumed execution token is never
    // revived and no inference about its original terminal outcome is made.
    internal bool TryGetConsumedCurrentSavedData(string token,long exactTick,out OwnedWorldResumeTicket? ticket,
        out string fingerprint,out string rejection)
        => TryGetConsumedCurrentSavedData(token,exactTick,out ticket,out fingerprint,out _,out rejection);

    internal bool TryGetConsumedCurrentSavedData(string token,long exactTick,out OwnedWorldResumeTicket? ticket,
        out string fingerprint,out string ancestryFingerprint,out string rejection)
    {
        ticket=null;fingerprint=string.Empty;ancestryFingerprint=string.Empty;rejection="consumed_saved_data_identity_unproved";
        try
        {
            if(string.IsNullOrWhiteSpace(token) || token.Length>256 || exactTick<0)return false;
            var hash=HashToken(token);var handoff=Path.GetDirectoryName(_handoffTicketPath)!;
            var attempt=ReadExactFileAccessPair<OwnedWorldReauthorizationAttempt>(
                GetReauthorizationAttemptPath(_runtimeDirectory,hash),GetReauthorizationAttemptPath(handoff,hash));
            var consumed=ReadExactFileAccessPair<OwnedWorldResumeConsumptionTombstone>(
                GetTombstonePath(_runtimeDirectory,hash),GetTombstonePath(handoff,hash));
            if(attempt?.Ticket is not {} previous || consumed is null || attempt.Version!=1 || consumed.Version!=1
                || attempt.State!="load_may_have_started_reconciliation_required" || consumed.ResumeTokenHash!=hash
                || !FixedTimeEquals(previous.ResumeToken,token) || previous.Version!=TicketVersion
                || previous.GameVersion!=_gameVersion || consumed.GameVersion!=_gameVersion
                || !Guid.TryParse(attempt.ActionId,out _) || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(attempt.ConfirmationDigest)
                || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(attempt.ProvenanceFingerprint)
                || attempt.RecordedAtUtc==default || consumed.ConsumedAtUtc<attempt.RecordedAtUtc
                || consumed.ConsumedAtUtc>DateTimeOffset.UtcNow || previous.MinimumGameTick<0
                || previous.ObservedProgressGameTickFloor.HasValue && (previous.SavedWorldOpenOnly!=true
                    || previous.ObservedProgressGameTickFloor<previous.MinimumGameTick)
                || previous.ExpectedPlanetId<=0 || previous.SourceProcessId<=0 || string.IsNullOrEmpty(previous.SourceSessionId)
                || string.IsNullOrEmpty(previous.SourceBridgeInstanceId) || previous.GameplayJournalCheckpoint is null
                || string.IsNullOrWhiteSpace(previous.OwnedSaveName) || previous.OwnedSaveName is "." or ".."
                || Path.GetFileName(previous.OwnedSaveName)!=previous.OwnedSaveName
                || previous.OwnedSaveName.IndexOfAny(Path.GetInvalidFileNameChars())>=0
                || !TryValidateGameplayJournalContinuity(previous,true,out var journalHash,out rejection))return false;
            if(previous.SourceProcessId!=Process.GetCurrentProcess().Id)
            {
                try {using var p=Process.GetProcessById(previous.SourceProcessId);
                    if(!p.HasExited && p.ProcessName.Equals("DSPGAME",StringComparison.OrdinalIgnoreCase))return false;}
                catch(ArgumentException) { }
            }
            using var source=OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit),previous.OwnedSaveName, Admission);
            using var primary=OwnedSaveRecoveryLease.Open(GameSave.SavePath(previous.OwnedSaveName),previous.OwnedSaveName, Admission);
            var floor=Math.Max(previous.MinimumGameTick,previous.ObservedProgressGameTickFloor??previous.MinimumGameTick);
            if(!source.Prefix.MatchesExpectedIdentity || !primary.Prefix.MatchesExpectedIdentity
                || !source.Prefix.Peaceful || !primary.Prefix.Peaceful || source.Prefix.GameVersion!=_gameVersion
                || primary.Prefix.GameVersion!=_gameVersion || source.Prefix.GameTick!=exactTick
                || exactTick<floor || primary.Prefix.GameTick>exactTick)return false;
            var name="owned-world-resume-saved-data-"+hash+".json";
            var paths=new[]{Path.Combine(_runtimeDirectory,name),Path.Combine(handoff,name)};
            var derived=ReadExactFileAccessPair<SavedFileAccessDerivation>(paths[0],paths[1]);
            if(derived is not null)
            {
                var current=ReadExactFileAccessPair<OwnedWorldResumeTicket>(_ticketPath,_handoffTicketPath);
                if(derived.ParentConsumedTokenHash!=hash || derived.SourceFingerprint!=source.Fingerprint
                    || derived.PrimaryFingerprint!=primary.Fingerprint || derived.JournalHash!=journalHash
                    || current?.SavedWorldOpenOnly!=true || current.OwnedSaveName!=previous.OwnedSaveName
                    || current.MinimumGameTick!=exactTick || current.ObservedProgressGameTickFloor!=Math.Max(exactTick,floor)
                    || HashToken(current.ResumeToken)!=derived.FileAccessTokenHash
                    || !MatchesConsumedDataDerivedTicket(previous,current,exactTick,Math.Max(exactTick,floor)))return false;
                if(!TryGetSavedWorldOpenProvenance(current.ResumeToken,out ticket,out fingerprint,out rejection))return false;
                ancestryFingerprint=ConsumedSavedDataAncestryFingerprint(attempt,consumed,derived,
                    source,primary,journalHash,exactTick);
                return true;
            }
            if(paths.Any(File.Exists) || File.Exists(_ticketPath) || File.Exists(_handoffTicketPath))return false;
            var now=DateTimeOffset.UtcNow;
            var fresh=PluginJson.Deserialize<OwnedWorldResumeTicket>(PluginJson.Serialize(previous))!;
            fresh.ResumeToken=CreateToken();fresh.SavedWorldOpenOnly=true;fresh.MinimumGameTick=exactTick;
            fresh.ObservedProgressGameTickFloor=Math.Max(exactTick,floor);fresh.IssuedAtUtc=now;fresh.ExpiresAtUtc=now.AddHours(24);
            derived=new SavedFileAccessDerivation {ParentConsumedTokenHash=hash,FileAccessTokenHash=HashToken(fresh.ResumeToken),
                SourceFingerprint=source.Fingerprint,PrimaryFingerprint=primary.Fingerprint,JournalHash=journalHash,RecordedAtUtc=now};
            if(!TryPersistAtPath(paths[0],_runtimeDirectory,derived,"saved data identity derivation")
                || !TryPersistAtPath(paths[1],handoff,derived,"handoff saved data identity derivation"))return false;
            Persist(fresh);_currentTicket=fresh;_currentTicketPath=null;
            if(!TryGetSavedWorldOpenProvenance(fresh.ResumeToken,out ticket,out fingerprint,out rejection))return false;
            ancestryFingerprint=ConsumedSavedDataAncestryFingerprint(attempt,consumed,derived,
                source,primary,journalHash,exactTick);
            return true;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or Newtonsoft.Json.JsonException)
        {rejection="consumed_current_saved_data_unavailable:"+e.GetType().Name;return false;}
    }

    private static bool MatchesConsumedDataDerivedTicket(OwnedWorldResumeTicket previous,
        OwnedWorldResumeTicket current,long exactTick,long expectedProgressFloor)
    {
        if(current.SavedWorldOpenOnly!=true || current.MinimumGameTick!=exactTick
            || current.ObservedProgressGameTickFloor!=expectedProgressFloor
            || string.IsNullOrWhiteSpace(current.ResumeToken))return false;
        var normalized=PluginJson.Deserialize<OwnedWorldResumeTicket>(PluginJson.Serialize(current));
        if(normalized is null)return false;
        normalized.ResumeToken=previous.ResumeToken;
        normalized.SavedWorldOpenOnly=previous.SavedWorldOpenOnly;
        normalized.MinimumGameTick=previous.MinimumGameTick;
        normalized.ObservedProgressGameTickFloor=previous.ObservedProgressGameTickFloor;
        normalized.IssuedAtUtc=previous.IssuedAtUtc;
        normalized.ExpiresAtUtc=previous.ExpiresAtUtc;
        return string.Equals(PluginJson.Serialize(normalized),PluginJson.Serialize(previous),StringComparison.Ordinal);
    }

    private static string ConsumedSavedDataAncestryFingerprint(
        OwnedWorldReauthorizationAttempt attempt,OwnedWorldResumeConsumptionTombstone consumed,
        SavedFileAccessDerivation derivation,OwnedSaveRecoveryLease source,OwnedSaveRecoveryLease primary,
        string journalHash,long exactTick) => CanonicalStateHash.Combine("consumed-current-saved-data-v1",
            PluginJson.Serialize(attempt),PluginJson.Serialize(consumed),
            PluginJson.Serialize(derivation),source.Fingerprint,source.ContentFingerprint,
            primary.Fingerprint,journalHash,exactTick);
}
