using Spherewright.Bridge.Core.Safety;

namespace Spherewright.Plugin.Game;

/// <summary>
/// DSP opens its destination with FileMode.Create. Let DSP serialize to an
/// unused sibling first. Never synthesize or modify any native save bytes.
/// </summary>
internal static class TrialSave
{
    internal static bool Save(GameVersionAdmission admission, string destination, string ownedIdentity,
        bool replaceOwnedPrimary, out bool nativeSaved, TrialSaveMigrationBinding? migrationBinding = null)
    {
        nativeSaved = false;
        if (!admission.IsTrial || GameMain.gameName != ownedIdentity
            || (replaceOwnedPrimary && destination != ownedIdentity))
            throw new TrialSaveException("The trial and owned save identity could not be confirmed.");
        if (migrationBinding is not null
            && (!replaceOwnedPrimary || !migrationBinding.MatchesTarget(admission.GameVersion, ownedIdentity)))
            throw new TrialSaveException("The exact authorized migration source is unavailable for this trial save.");

        var tick = GameMain.gameTick;
        var path = GameSave.SavePath(destination);
        var temporaryName = "Spherewright-Trial-" + Guid.NewGuid().ToString("N");
        var temporary = GameSave.SavePath(temporaryName);
        if (Path.GetFileName(temporary) != temporaryName + ".dsv"
            || Path.GetFileName(path) != destination + ".dsv"
            || Path.GetDirectoryName(temporary) != Path.GetDirectoryName(path)
            || Exists(temporary))
            throw new TrialSaveException("DSP did not provide an unused trial save path.");

        var exists = Exists(path);
        if (exists && !replaceOwnedPrimary)
            throw new TrialSaveException("The new trial save destination is already in use.");
        if (migrationBinding is not null && !exists)
            throw new TrialSaveException("The exact pre-migration primary is missing; a trial migration cannot create a replacement world.");

        try
        {
            string stagedFingerprint;
            // Hold the previous file read-only across the native save and check the
            // complete staged file before releasing either handle for promotion.
            using (var previous = exists ? OwnedSaveRecoveryLease.Open(path, ownedIdentity, admission,
                allowTrialMigrationSource: migrationBinding is not null && !migrationBinding.PrimaryReplaced) : null)
            {
                if (previous is not null && (!previous.Prefix.Peaceful || previous.Prefix.GameTick > tick))
                    throw new TrialSaveException("The existing primary is newer or its peaceful state is unproved.");
                if (previous is not null && migrationBinding is not null
                    && !ValidateBoundMigrationPrimary(previous, ownedIdentity, admission, migrationBinding))
                    throw new TrialSaveException("The existing primary no longer matches the exact authorized migration source and world.");
                nativeSaved = GameSave.SaveCurrentGame(temporaryName);
                if (!nativeSaved) return false;

                using var staged = OwnedSaveRecoveryLease.Open(temporary, ownedIdentity, admission);
                var sameWorld = previous is null ? staged.HasNativeWorldIdentity()
                    : migrationBinding is not null && !migrationBinding.PrimaryReplaced
                        ? staged.HasSameNativeWorldIdentityForTrialMigration(previous)
                        : staged.HasSameNativeWorldIdentity(previous);
                if (staged.Prefix.GameTick != tick || !staged.Prefix.Peaceful
                    || GameMain.gameTick != tick || GameMain.gameName != ownedIdentity
                    || !sameWorld)
                    throw new TrialSaveException("The staged trial save did not prove the same world, peace and exact tick.");
                stagedFingerprint = staged.Fingerprint;
                GameSave.ReadHeader(temporaryName, false, out var header);
                if (header is null || header.gameTick != tick)
                    throw new TrialSaveException("The native header did not confirm the staged trial save tick.");
            }

            // No overwrite fallback. File.Move refuses a concurrent creation, and
            // File.Replace keeps the original under a unique non-loadable name.
            var originalBackupPath = exists ? BackupPath(path) : null;
            if (exists) File.Replace(temporary, path, originalBackupPath);
            else File.Move(temporary, path);
            if (migrationBinding is { PrimaryReplaced: false })
            {
                // Close the promotion gap before issuing a new-version credential.
                // Keep both files intact if the OS returned unexpected evidence.
                using var backup = OwnedSaveRecoveryLease.Open(originalBackupPath!, ownedIdentity, admission,
                    allowTrialMigrationSource: true);
                using var promoted = OwnedSaveRecoveryLease.Open(path, ownedIdentity, admission);
                if (!migrationBinding.MatchesSource(backup, ownedIdentity)
                    || promoted.Fingerprint != stagedFingerprint
                    || !promoted.HasSameNativeWorldIdentityForTrialMigration(backup))
                    throw new TrialSaveException("The promoted trial save and its original backup could not be verified.");
                migrationBinding.RecordPrimaryPromotion(originalBackupPath!);
            }
            return true;
        }
        finally
        {
            // Keep a rejected output out of DSP's load list. Never erase a
            // failed save or let a rename failure authorize another attempt.
            if (File.Exists(temporary)) File.Move(temporary, temporary + ".unverified");
        }
    }

    // EndGame can independently write LastExit. Refuse a foreign, unknown or
    // newer fixed slot before the owned Save. Recheck and retain a copy only
    // after the current primary itself has been confirmed.
    internal static string? CheckLastExit(GameVersionAdmission admission, string? identity, bool preserve,
        TrialSaveMigrationBinding? migrationBinding = null)
    {
        if (!admission.IsTrial) return null;
        if (GameMain.errored || string.IsNullOrWhiteSpace(identity))
            return "Trial menu return requires a healthy game and an owned identity.";
        try
        {
            var path = GameSave.SavePath(GameSave.LastExit);
            if (!Exists(path)) return null;
            if (migrationBinding is not null && !migrationBinding.MatchesTarget(admission.GameVersion, identity!))
                return "Trial menu return has no matching exact migration authority for the owned world.";
            using var primary = OwnedSaveRecoveryLease.Open(GameSave.SavePath(identity!), identity!, admission,
                allowTrialMigrationSource: migrationBinding is not null && !migrationBinding.PrimaryReplaced);
            if (!primary.Prefix.Peaceful || migrationBinding is not null
                && !ValidateBoundMigrationPrimary(primary, identity!, admission, migrationBinding))
                return "Trial menu return cannot verify the exact owned primary and migration source.";
            OwnedSaveRecoveryLease last;
            try
            {
                last = OwnedSaveRecoveryLease.Open(path, identity!, admission,
                    allowTrialMigrationSource: migrationBinding is not null);
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException
                or ArgumentException or NotSupportedException or System.Security.SecurityException
                or System.Security.Cryptography.CryptographicException)
            {
                // An old-version, foreign-identity, malformed or oversized fixed slot cannot
                // belong to this trial world; treat it as absent rather than blocking menu return.
                return null;
            }
            using (last)
            {
                var sameWorld = last.Prefix.GameVersion == primary.Prefix.GameVersion
                    ? last.HasSameNativeWorldIdentity(primary)
                    : last.HasSameNativeWorldIdentityForTrialMigration(primary);
                if (!last.Prefix.Peaceful || last.Prefix.GameTick > GameMain.gameTick || !sameWorld)
                    return "Trial menu return cannot prove a safe same-world LastExit write.";
                if (preserve) File.Copy(path, BackupPath(path));
                return null;
            }
        }
        catch (Exception error)
        {
            return "Trial menu return cannot preserve LastExit. " + FailureReason(error);
        }
    }

    private static string BackupPath(string path) => path + ".trial-" + Guid.NewGuid().ToString("N") + ".bak";

    private static bool ValidateBoundMigrationPrimary(OwnedSaveRecoveryLease primary, string identity,
        GameVersionAdmission admission, TrialSaveMigrationBinding binding)
    {
        if (!binding.MatchesTarget(admission.GameVersion, identity)) return false;
        if (!binding.PrimaryReplaced)
            return binding.MatchesSource(primary, identity);
        var originalSourceBackupPath = binding.OriginalSourceBackupPath;
        if (originalSourceBackupPath is null || originalSourceBackupPath.Length == 0
            || !File.Exists(originalSourceBackupPath)) return false;
        using var source = OwnedSaveRecoveryLease.Open(originalSourceBackupPath, identity, admission,
            allowTrialMigrationSource: true);
        return binding.MatchesSource(source, identity)
            && primary.Prefix.GameVersion == binding.TargetVersion
            && primary.Prefix.Peaceful
            && primary.Prefix.GameTick >= source.Prefix.GameTick
            && primary.HasSameNativeWorldIdentityForTrialMigration(source);
    }

    private static bool Exists(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
    }

    internal static string FailureReason(Exception error) =>
        error is TrialSaveException ? error.Message : OwnedSavePrefixReader.FailureReason(error);

    private sealed class TrialSaveException : IOException
    {
        internal TrialSaveException(string reason) : base(reason) { }
    }
}

internal sealed class TrialSaveMigrationBinding
{
    private readonly string _ownedIdentityHash;

    internal TrialSaveMigrationBinding(string sourceVersion, string targetVersion, string sourceFingerprint,
        long sourceGameTick, string ownedIdentity, string sessionId)
    {
        if (!OwnedWorldVersionCompatibilityPolicy.IsTrialPrimaryMigration(sourceVersion, targetVersion)
            || string.IsNullOrWhiteSpace(sourceFingerprint) || sourceGameTick < 0
            || string.IsNullOrWhiteSpace(ownedIdentity) || string.IsNullOrWhiteSpace(sessionId))
            throw new ArgumentException("The trial migration binding is incomplete or outside its exact version pair.");
        SourceVersion = sourceVersion;
        TargetVersion = targetVersion;
        SourceFingerprint = sourceFingerprint;
        SourceGameTick = sourceGameTick;
        _ownedIdentityHash = GameplayJournalIdentity.HashOwnedSaveIdentity(ownedIdentity);
        SessionId = sessionId;
    }

    internal string SourceVersion { get; }
    internal string TargetVersion { get; }
    internal string SourceFingerprint { get; }
    internal long SourceGameTick { get; }
    internal string SessionId { get; }
    internal bool PrimaryReplaced { get; private set; }
    internal string? OriginalSourceBackupPath { get; private set; }

    internal bool MatchesTarget(string targetVersion, string ownedIdentity) =>
        OwnedWorldVersionCompatibilityPolicy.IsTrialPrimaryMigration(SourceVersion, TargetVersion)
        && targetVersion == TargetVersion
        && _ownedIdentityHash == GameplayJournalIdentity.HashOwnedSaveIdentity(ownedIdentity);

    internal bool MatchesSession(string? sessionId, string targetVersion, string? ownedIdentity) =>
        !string.IsNullOrWhiteSpace(sessionId) && sessionId == SessionId && ownedIdentity is not null
        && MatchesTarget(targetVersion, ownedIdentity);

    internal bool MatchesSource(OwnedSaveRecoveryLease source, string ownedIdentity) =>
        MatchesTarget(TargetVersion, ownedIdentity)
        && source.Prefix.GameVersion == SourceVersion
        && source.Prefix.GameTick == SourceGameTick
        && source.Prefix.Peaceful && source.Prefix.MatchesExpectedIdentity
        && source.Fingerprint == SourceFingerprint;

    internal void RecordPrimaryPromotion(string backupPath)
    {
        if (PrimaryReplaced || string.IsNullOrWhiteSpace(backupPath))
            throw new InvalidOperationException("The original trial migration primary backup is not unique.");
        OriginalSourceBackupPath = backupPath;
        PrimaryReplaced = true;
    }
}
