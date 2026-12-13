using Spherewright.Bridge.Core.Safety;

namespace Spherewright.Plugin.Game;

/// <summary>
/// DSP opens its destination with FileMode.Create. Let DSP serialize to an
/// unused sibling first. Never synthesize or modify any native save bytes.
/// </summary>
internal static class TrialSave
{
    internal static bool Save(GameVersionAdmission admission, string destination, string ownedIdentity,
        bool replaceOwnedPrimary, out bool nativeSaved)
    {
        nativeSaved = false;
        if (!admission.IsTrial || GameMain.gameName != ownedIdentity
            || (replaceOwnedPrimary && destination != ownedIdentity))
            throw new TrialSaveException("The trial and owned save identity could not be confirmed.");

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

        try
        {
            // Hold the previous file read-only across the native save and check the
            // complete staged file before releasing either handle for promotion.
            using (var previous = exists ? OwnedSaveRecoveryLease.Open(path, ownedIdentity, admission) : null)
            {
                if (previous is not null && (!previous.Prefix.Peaceful || previous.Prefix.GameTick > tick))
                    throw new TrialSaveException("The existing primary is newer or its peaceful state is unproved.");
                nativeSaved = GameSave.SaveCurrentGame(temporaryName);
                if (!nativeSaved) return false;

                using var staged = OwnedSaveRecoveryLease.Open(temporary, ownedIdentity, admission);
                if (staged.Prefix.GameTick != tick || !staged.Prefix.Peaceful
                    || GameMain.gameTick != tick || GameMain.gameName != ownedIdentity
                    || !(previous is null ? staged.HasNativeWorldIdentity() : staged.HasSameNativeWorldIdentity(previous)))
                    throw new TrialSaveException("The staged trial save did not prove the same world, peace and exact tick.");
                GameSave.ReadHeader(temporaryName, false, out var header);
                if (header is null || header.gameTick != tick)
                    throw new TrialSaveException("The native header did not confirm the staged trial save tick.");
            }

            // No overwrite fallback. File.Move refuses a concurrent creation, and
            // File.Replace keeps the original under a unique non-loadable name.
            if (exists) File.Replace(temporary, path, BackupPath(path));
            else File.Move(temporary, path);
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
    internal static string? CheckLastExit(GameVersionAdmission admission, string? identity, bool preserve)
    {
        if (!admission.IsTrial) return null;
        if (GameMain.errored || string.IsNullOrWhiteSpace(identity))
            return "Trial menu return requires a healthy game and an owned identity.";
        try
        {
            var path = GameSave.SavePath(GameSave.LastExit);
            if (!Exists(path)) return null;
            using var last = OwnedSaveRecoveryLease.Open(path, identity!, admission);
            using var primary = OwnedSaveRecoveryLease.Open(GameSave.SavePath(identity!), identity!, admission);
            if (!last.Prefix.Peaceful || last.Prefix.GameTick > GameMain.gameTick
                || !primary.Prefix.Peaceful || !last.HasSameNativeWorldIdentity(primary))
                return "Trial menu return cannot prove a safe same-world LastExit write.";
            if (preserve) File.Copy(path, BackupPath(path));
            return null;
        }
        catch (Exception error)
        {
            return "Trial menu return cannot preserve LastExit. " + FailureReason(error);
        }
    }

    private static string BackupPath(string path) => path + ".trial-" + Guid.NewGuid().ToString("N") + ".bak";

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
