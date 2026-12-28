using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Game;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

// Production coordinator, ticket stores, Journal and file leases. The linked
// native methods only operate on temporary synthetic byte streams.
public sealed partial class OwnedWorldAutosaveCoordinatorIntegrationTests
{
    [Theory]
    [InlineData(32001)]
    [InlineData(32002)]
    public void TrialAutosaveStillRequiresExactCredentialDisclosureAndLeases(int build)
    {
        using var f = new Fixture(ActiveMode, trialBuild: build);
        var request = f.Request();
        var plan = f.Prepare();
        Assert.Equal($"0.10.35.{build}", plan.TrialGameVersion);
        Assert.True(OwnedWorldAutosaveRecoveryPolicy.HasMatchingEcho(request, plan));
        Assert.Contains("unverified trial", plan.ConfirmationPrompt);
        Assert.False(plan.CommitAllowedNow);
        plan.TrialGameVersion = null;
        Assert.False(OwnedWorldAutosaveRecoveryPolicy.HasMatchingEcho(request, plan));
        plan.TrialGameVersion = "0.10.35.39999";
        Assert.False(OwnedWorldAutosaveRecoveryPolicy.HasMatchingEcho(request, plan));
        var wrong = f.Confirmed(plan);
        wrong.ConfirmationDigest = "not-the-prepared-digest";
        Assert.False(f.Coordinator.CommitOnMainThread(wrong).Success);
        Assert.True(f.HasActiveProvenance());
        Assert.Equal(0, DSPGame.LoadCalls);
        var result = f.Coordinator.CommitOnMainThread(f.Confirmed(f.Prepare()));
        Assert.True(result.Success, result.Error?.Message);
        Assert.Equal(GameSave.AutoSave0, DSPGame.LoadedName);
        Assert.NotNull(f.Sessions.SourceLease);
        Assert.NotNull(f.Sessions.PrimaryLease);
        Assert.NotNull(f.Sessions.JournalLease);
        Assert.False(f.HasActiveProvenance());
    }

    [Theory]
    [InlineData(OwnedWorldResumeModes.OpenSavedPrimary)]
    [InlineData(OwnedWorldResumeModes.Default)]
    [InlineData(ActiveMode)]
    public void TrialUnknownHeaderAtPrepareOrCommitNeverLoadsOrConsumes(string mode)
    {
        using var f = new Fixture(mode, trialBuild: 32001);
        var request = mode == ActiveMode ? f.Request() : new PrepareOwnedWorldResumeRequest
        { ResumeToken = f.Token, RecoveryMode = mode };
        var prepared = f.Coordinator.PrepareOnMainThread(request);
        Assert.True(prepared.Success, prepared.Error?.Message);
        var commit = f.Confirmed(prepared.Value!);
        if (mode == OwnedWorldResumeModes.Default)
        {
            commit.UserConfirmedInConversation = false;
            commit.ConfirmationDigest = string.Empty;
        }
        var primary = File.ReadAllBytes(f.PrimaryPath);
        var ticket = File.ReadAllBytes(f.TicketReplicaPath(false));
        var journal = File.ReadAllBytes(f.JournalPath);
        var path = mode == ActiveMode ? f.CandidatePath : f.PrimaryPath;
        var bytes = File.ReadAllBytes(path);
        BitConverter.GetBytes(99).CopyTo(bytes, 14);
        File.WriteAllBytes(path, bytes);
        var failed = f.Coordinator.CommitOnMainThread(commit);
        Assert.False(failed.Success);
        Assert.Contains("header 99", failed.Error!.Message);
        var refused = f.Coordinator.PrepareOnMainThread(request);
        Assert.False(refused.Success);
        Assert.Contains("header 99", refused.Error!.Message);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        if (mode == ActiveMode) Assert.Equal(primary, File.ReadAllBytes(f.PrimaryPath));
        Assert.Equal(ticket, File.ReadAllBytes(f.TicketReplicaPath(false)));
        Assert.Equal(journal, File.ReadAllBytes(f.JournalPath));
        Assert.Equal(0, DSPGame.LoadCalls);
    }

    [Theory]
    [InlineData(OwnedWorldResumeModes.OpenSavedPrimary)]
    [InlineData(OwnedWorldResumeModes.Default)]
    public void TrialReopenBindsEveryByteBeforeDispatch(string mode)
    {
        using var f = new Fixture(mode, trialBuild: 32002);
        var request = new PrepareOwnedWorldResumeRequest { ResumeToken = f.Token, RecoveryMode = mode };
        CommitOwnedWorldResumeRequest Prepare()
        {
            var plan = f.Coordinator.PrepareOnMainThread(request);
            Assert.True(plan.Success, plan.Error?.Message);
            return mode == OwnedWorldResumeModes.Default
                ? new() { PlanToken = plan.Value!.PlanToken, IdempotencyKey = Guid.NewGuid().ToString() }
                : f.Confirmed(plan.Value!);
        }

        var commit = Prepare();
        var bytes = File.ReadAllBytes(f.PrimaryPath);
        var stamp = File.GetLastWriteTimeUtc(f.PrimaryPath);
        bytes[^1]++;
        File.WriteAllBytes(f.PrimaryPath, bytes);
        File.SetLastWriteTimeUtc(f.PrimaryPath, stamp);
        Assert.False(f.Coordinator.CommitOnMainThread(commit).Success);
        Assert.Equal(0, DSPGame.LoadCalls);
        var accepted = f.Coordinator.CommitOnMainThread(Prepare());
        Assert.True(accepted.Success, accepted.Error?.Message);
        Assert.Equal(Identity, DSPGame.LoadedName);
        Assert.Equal(1, DSPGame.LoadCalls);
        Assert.Throws<IOException>(() => File.OpenWrite(f.PrimaryPath).Dispose());
        Assert.Equal(bytes, File.ReadAllBytes(f.PrimaryPath));
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("existing-format")]
    [InlineData("output-format")]
    [InlineData("wrong-build")]
    [InlineData("different-world")]
    [InlineData("native-failure")]
    [InlineData("newer-primary")]
    [InlineData("new-only")]
    public void TrialSaveNeverGivesNativeTheExistingPathOrReplacesUnprovedBytes(string scenario)
    {
        using var f = new Fixture(ActiveMode, trialBuild: 32001);
        var admission = f.Store.Admission;
        var oldName = GameMain.gameName;
        var oldTick = GameMain.gameTick;
        var oldSave = GameSave.FlightStartSave;
        var calls = GameSave.FlightStartSaveCalls;
        var writes = 0;
        try
        {
            GameMain.gameName = Identity;
            GameMain.gameTick = CandidateTick;
            WriteTrialWorld(f.PrimaryPath, scenario == "newer-primary" ? CandidateTick + 1 : SavedTick,
                32001, scenario == "existing-format" ? 99 : 7, 123);
            var original = File.ReadAllBytes(f.PrimaryPath);
            GameSave.FlightStartSave = name =>
            {
                writes++;
                Assert.NotEqual(Identity, name);
                Assert.False(File.Exists(GameSave.SavePath(name)));
                Assert.Throws<IOException>(() => File.OpenWrite(f.PrimaryPath).Dispose());
                if (scenario == "native-failure") return false;
                WriteTrialWorld(GameSave.SavePath(name), CandidateTick, scenario == "wrong-build" ? 32002 : 32001,
                    scenario == "output-format" ? 99 : 7, scenario == "different-world" ? 124 : 123);
                return true;
            };

            bool Save() => TrialSave.Save(admission, Identity, Identity, scenario != "new-only", out _);
            if (scenario == "valid")
            {
                Assert.True(Save());
                Assert.Equal(original, File.ReadAllBytes(Assert.Single(Directory.GetFiles(GameSave.Root, "*.bak"))));
                using var file = OwnedSaveRecoveryLease.Open(f.PrimaryPath, Identity, admission);
                Assert.Equal(CandidateTick, file.Prefix.GameTick);
            }
            else
            {
                if (scenario == "native-failure") Assert.False(Save());
                else
                {
                    var error = Record.Exception(() => Save());
                    Assert.NotNull(error);
                    Assert.True(error is IOException or InvalidDataException, error.ToString());
                    if (scenario.Contains("format")) Assert.Contains("header 99", TrialSave.FailureReason(error));
                }
                Assert.Equal(original, File.ReadAllBytes(f.PrimaryPath));
                Assert.Empty(Directory.GetFiles(GameSave.Root, "*.bak"));
            }
            Assert.Empty(Directory.GetFiles(GameSave.Root, "Spherewright-Trial-*.dsv"));
            if (scenario == "output-format") Assert.Single(Directory.GetFiles(GameSave.Root, "*.unverified"));
            Assert.Equal(scenario is "existing-format" or "newer-primary" or "new-only" ? 0 : 1, writes);
        }
        finally
        {
            GameMain.gameName = oldName;
            GameMain.gameTick = oldTick;
            GameSave.FlightStartSave = oldSave;
            GameSave.FlightStartSaveCalls = calls;
        }
    }

    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    public void TrialFirstSaveCreatesOnlyANewVerifiedFile(int header)
    {
        using var f = new Fixture(ActiveMode, trialBuild: 32001);
        const string copy = "synthetic-new-owned-copy";
        var original = File.ReadAllBytes(f.PrimaryPath);
        var before = (GameMain.gameName, GameMain.gameTick, GameSave.FlightStartSave, GameSave.FlightStartSaveCalls);
        try
        {
            GameMain.gameName = Identity;
            GameMain.gameTick = CandidateTick;
            GameSave.FlightStartSave = name =>
            {
                WriteTrialWorld(GameSave.SavePath(name), CandidateTick, 32001, header, 123);
                return true;
            };
            Assert.True(TrialSave.Save(f.Store.Admission, copy, Identity, false, out var native));
            Assert.True(native);
            using var lease = OwnedSaveRecoveryLease.Open(GameSave.SavePath(copy), Identity, f.Store.Admission);
            Assert.Equal(CandidateTick, lease.Prefix.GameTick);
            Assert.Equal(original, File.ReadAllBytes(f.PrimaryPath));
            Assert.Empty(Directory.GetFiles(GameSave.Root, "*.bak"));
        }
        finally
        {
            (GameMain.gameName, GameMain.gameTick, GameSave.FlightStartSave, GameSave.FlightStartSaveCalls) = before;
        }
    }

    [Theory]
    [InlineData(7, 123, true, true)]
    [InlineData(7, 124, false, false)]
    [InlineData(99, 123, true, false)]
    public void TrialMenuReturnPreservesOnlyVerifiedSameWorldLastExit(int header, int seed, bool allowed, bool preserved)
    {
        using var f = new Fixture(ActiveMode, trialBuild: 32001);
        var path = GameSave.SavePath(GameSave.LastExit);
        var oldTick = GameMain.gameTick;
        try
        {
            GameMain.gameTick = CandidateTick;
            WriteTrialWorld(f.PrimaryPath, CandidateTick, 32001, 7, 123);
            WriteTrialWorld(path, SavedTick, 32001, header, seed);
            var bytes = File.ReadAllBytes(path);
            Assert.Equal(allowed, TrialSave.CheckLastExit(f.Store.Admission, Identity, preserve: false) is null);
            Assert.Empty(Directory.GetFiles(GameSave.Root, "*.bak"));
            Assert.Equal(allowed, TrialSave.CheckLastExit(f.Store.Admission, Identity, preserve: true) is null);
            Assert.Equal(bytes, File.ReadAllBytes(path));
            if (preserved) Assert.Equal(bytes, File.ReadAllBytes(Assert.Single(Directory.GetFiles(GameSave.Root, "*.bak"))));
            else Assert.Empty(Directory.GetFiles(GameSave.Root, "*.bak"));
        }
        finally { GameMain.gameTick = oldTick; }
    }

    [Theory]
    [InlineData("foreign-identity")]
    [InlineData("legacy-version")]
    [InlineData("malformed")]
    [InlineData("oversized")]
    public void TrialMenuReturnIgnoresUnrelatedOrUnverifiableLastExit(string scenario)
    {
        using var f = new Fixture(ActiveMode, trialBuild: 32001);
        var path = GameSave.SavePath(GameSave.LastExit);
        var oldTick = GameMain.gameTick;
        try
        {
            GameMain.gameTick = CandidateTick;
            WriteTrialWorld(f.PrimaryPath, CandidateTick, 32001, 7, 123);
            if (scenario == "foreign-identity")
            {
                using var foreign = OwnedSavePrefixReaderTests.Fixture(identity: "someone-elses-save",
                    versionPatch: 35, versionBuild: 32001, patch: 23, gameDescVersion: 10);
                File.WriteAllBytes(path, foreign.ToArray());
            }
            else if (scenario == "legacy-version")
            {
                using var legacy = OwnedSavePrefixReaderTests.Fixture(identity: Identity,
                    versionPatch: 33, versionBuild: 26943, patch: 22, gameDescVersion: 9);
                File.WriteAllBytes(path, legacy.ToArray());
            }
            else if (scenario == "malformed")
            {
                File.WriteAllBytes(path, "not-a-native-save"u8.ToArray());
            }
            else
            {
                WriteTrialWorld(path, SavedTick, 32001, 7, 123);
                using var file = new FileStream(path, FileMode.Open, FileAccess.Write);
                file.SetLength(OwnedSaveRecoveryLease.MaximumFileBytes + 1);
                file.Position = 6;
                file.Write(BitConverter.GetBytes(file.Length));
            }
            var expectedBytes = scenario == "oversized" ? null : File.ReadAllBytes(path);
            Assert.Null(TrialSave.CheckLastExit(f.Store.Admission, Identity, preserve: false));
            Assert.Null(TrialSave.CheckLastExit(f.Store.Admission, Identity, preserve: true));
            Assert.Empty(Directory.GetFiles(GameSave.Root, "*.bak"));
            if (expectedBytes is null)
                Assert.Equal(OwnedSaveRecoveryLease.MaximumFileBytes + 1, new FileInfo(path).Length);
            else Assert.Equal(expectedBytes, File.ReadAllBytes(path));
        }
        finally { GameMain.gameTick = oldTick; }
    }

    [Fact]
    public void TrialExpiredPrimaryMigrationRetainsOriginalBindingAcrossReplaceSecondSaveAndMenuReturn()
    {
        using var f = new Fixture(PrimaryExpiredMode, trialMigration: true);
        var admission = f.Store.Admission;
        var oldName = GameMain.gameName;
        var oldTick = GameMain.gameTick;
        var oldSave = GameSave.FlightStartSave;
        var oldCalls = GameSave.FlightStartSaveCalls;
        WriteTrialWorld(f.PrimaryPath, SavedTick, 29151, 7, 123);
        var sourceBytes = File.ReadAllBytes(f.PrimaryPath);
        var sourceWriteTime = File.GetLastWriteTimeUtc(f.PrimaryPath);
        var nativeCalls = 0;
        try
        {
            TrialSaveMigrationBinding binding;
            using (var source = OwnedSaveRecoveryLease.Open(f.PrimaryPath, Identity, admission,
                allowTrialMigrationSource: true))
            {
                binding = new TrialSaveMigrationBinding(source.Prefix.GameVersion,
                    OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion, source.Fingerprint,
                    source.Prefix.GameTick, Identity, "synthetic-migration-session");

                var stagedProbePath = GameSave.SavePath("synthetic-trial-migration-probe");
                WriteTrialWorld(stagedProbePath, CandidateTick, 29659, 8, 123);
                using (var stagedProbe = OwnedSaveRecoveryLease.Open(stagedProbePath, Identity, admission))
                {
                    Assert.Equal(OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion, stagedProbe.Prefix.GameVersion);
                    Assert.Equal(CandidateTick, stagedProbe.Prefix.GameTick);
                    Assert.True(stagedProbe.Prefix.Peaceful);
                    Assert.True(source.Prefix.Peaceful);
                    Assert.True(source.Prefix.MatchesExpectedIdentity);
                    Assert.True(stagedProbe.Prefix.MatchesExpectedIdentity);
                    Assert.Equal(
                        Convert.ToHexString(sourceBytes.AsSpan((int)source.Prefix.PrefixEnd, 44)),
                        Convert.ToHexString(File.ReadAllBytes(stagedProbePath).AsSpan((int)stagedProbe.Prefix.PrefixEnd, 44)));
                    Assert.True(stagedProbe.HasSameNativeWorldIdentityForTrialMigration(source));
                }
                File.Delete(stagedProbePath);
            }

            GameMain.gameName = Identity;
            GameMain.gameTick = CandidateTick;
            GameSave.FlightStartSave = name =>
            {
                nativeCalls++;
                WriteTrialWorld(GameSave.SavePath(name), CandidateTick, 29659, 8, 123);
                return true;
            };
            Assert.True(TrialSave.Save(admission, Identity, Identity, replaceOwnedPrimary: true,
                out var firstNativeSave, binding));
            Assert.True(firstNativeSave);
            Assert.Equal(1, nativeCalls);
            Assert.True(binding.PrimaryReplaced);
            var originalBackup = Assert.IsType<string>(binding.OriginalSourceBackupPath);
            Assert.Equal(sourceBytes, File.ReadAllBytes(originalBackup));
            Assert.Equal(sourceWriteTime, File.GetLastWriteTimeUtc(originalBackup));
            using (var reopenedSource = OwnedSaveRecoveryLease.Open(originalBackup, Identity, admission,
                allowTrialMigrationSource: true))
            {
                Assert.True(binding.MatchesSource(reopenedSource, Identity));
                Assert.Equal(binding.SourceFingerprint, reopenedSource.Fingerprint);
            }
            using (var migrated = OwnedSaveRecoveryLease.Open(f.PrimaryPath, Identity, admission))
            {
                Assert.Equal(OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion, migrated.Prefix.GameVersion);
                Assert.Equal(CandidateTick, migrated.Prefix.GameTick);
                using var original = OwnedSaveRecoveryLease.Open(originalBackup, Identity, admission,
                    allowTrialMigrationSource: true);
                Assert.True(migrated.HasSameNativeWorldIdentityForTrialMigration(original));
            }

            // Once promoted, the current primary uses its ordinary strict same-version save path.
            GameMain.gameTick = CandidateTick + 1;
            GameSave.FlightStartSave = name =>
            {
                nativeCalls++;
                WriteTrialWorld(GameSave.SavePath(name), CandidateTick + 1, 29659, 8, 123);
                return true;
            };
            Assert.True(TrialSave.Save(admission, Identity, Identity, replaceOwnedPrimary: true, out _));
            Assert.Equal(2, nativeCalls);

            // An old-version LastExit without exact binding is unrelated and ignored;
            // it is preserved only while the exact adopted source is retained and bound.
            var lastExitPath = GameSave.SavePath(GameSave.LastExit);
            WriteTrialWorld(lastExitPath, SavedTick, 29151, 7, 123);
            var lastExitBytes = File.ReadAllBytes(lastExitPath);
            var lastExitBackupPattern = Path.GetFileName(lastExitPath) + ".trial-*.bak";
            Assert.Null(TrialSave.CheckLastExit(admission, Identity, preserve: true, migrationBinding: null));
            Assert.Equal(lastExitBytes, File.ReadAllBytes(lastExitPath));
            Assert.Empty(Directory.GetFiles(GameSave.Root, lastExitBackupPattern));
            Assert.Null(TrialSave.CheckLastExit(admission, Identity, preserve: true, migrationBinding: binding));
            Assert.Equal(lastExitBytes, File.ReadAllBytes(lastExitPath));
            Assert.Equal(lastExitBytes, File.ReadAllBytes(Assert.Single(
                Directory.GetFiles(GameSave.Root, lastExitBackupPattern))));
        }
        finally
        {
            GameMain.gameName = oldName;
            GameMain.gameTick = oldTick;
            GameSave.FlightStartSave = oldSave;
            GameSave.FlightStartSaveCalls = oldCalls;
        }
    }

    [Theory]
    [InlineData("unbound")]
    [InlineData("changed-source")]
    [InlineData("newer-source")]
    public void TrialExpiredPrimaryMigrationRefusesUnboundChangedOrNewerSource(string scenario)
    {
        using var f = new Fixture(PrimaryExpiredMode, trialMigration: true);
        var admission = f.Store.Admission;
        var oldName = GameMain.gameName;
        var oldTick = GameMain.gameTick;
        var oldSave = GameSave.FlightStartSave;
        var oldCalls = GameSave.FlightStartSaveCalls;
        var nativeCalls = 0;
        try
        {
            GameMain.gameName = Identity;
            GameMain.gameTick = CandidateTick;
            var sourceTick = scenario == "newer-source" ? CandidateTick + 1 : SavedTick;
            WriteTrialWorld(f.PrimaryPath, sourceTick, 29151, 7, 123);
            TrialSaveMigrationBinding? binding = null;
            if (scenario != "unbound")
            {
                using var source = OwnedSaveRecoveryLease.Open(f.PrimaryPath, Identity, admission,
                    allowTrialMigrationSource: true);
                binding = new TrialSaveMigrationBinding(source.Prefix.GameVersion,
                    OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion, source.Fingerprint,
                    source.Prefix.GameTick, Identity, "synthetic-migration-session");
            }

            if (scenario == "changed-source")
                WriteTrialWorld(f.PrimaryPath, SavedTick, 29151, 7, 124);
            var original = File.ReadAllBytes(f.PrimaryPath);
            GameSave.FlightStartSave = name =>
            {
                nativeCalls++;
                WriteTrialWorld(GameSave.SavePath(name), CandidateTick, 29659, 8, 123);
                return true;
            };

            var error = Record.Exception(() => TrialSave.Save(admission, Identity, Identity,
                replaceOwnedPrimary: true, out _, binding));
            Assert.NotNull(error);
            Assert.True(error is IOException or InvalidDataException, error.ToString());
            Assert.Equal(0, nativeCalls);
            Assert.Equal(original, File.ReadAllBytes(f.PrimaryPath));
            Assert.Empty(Directory.GetFiles(GameSave.Root, "*.bak"));
            Assert.Empty(Directory.GetFiles(GameSave.Root, "Spherewright-Trial-*.dsv"));
        }
        finally
        {
            GameMain.gameName = oldName;
            GameMain.gameTick = oldTick;
            GameSave.FlightStartSave = oldSave;
            GameSave.FlightStartSaveCalls = oldCalls;
        }
    }

    private static void WriteTrialWorld(string path, long tick, int build, int header, int seed)
    {
        using var bytes = OwnedSavePrefixReaderTests.Fixture(identity: Identity, versionPatch: 35,
            versionBuild: build, patch: 23, gameDescVersion: header == 8 ? 11 : 10, header: header);
        bytes.Position = bytes.Length - 4;
        using var writer = new BinaryWriter(bytes);
        writer.Write(DateTime.UnixEpoch.Ticks);
        foreach (var value in new[] { 0, 10, 35, 1, 20200403, seed, 64, 0, 1 }) writer.Write(value);
        bytes.Position = header == 8 ? 37 : 36;
        writer.Write(tick);
        bytes.Position = 6;
        writer.Write(bytes.Length);
        File.WriteAllBytes(path, bytes.ToArray());
    }
}
