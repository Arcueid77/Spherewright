using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Game;
using Spherewright.Plugin.Hosting;
using Xunit;

namespace Spherewright.Plugin.Game
{
    // No Unity process or installed game is required by the linked detection code.
    internal static class GameConfig
    {
        internal static (int Major, int Minor, int Release, int Build) gameVersion { get; set; }
        internal static int build { get; set; }
    }
}

namespace Spherewright.Bridge.Core.Tests
{
    public sealed class GameVersionAdmissionTests
    {
        private const string A = "0.10.35.32001";
        private const string B = "0.11.0.7";

        [Fact]
        public void EachBuildRequiresItsOwnLocalApprovalAndClearingRestoresTheBlock()
        {
            var detector = new GameVersionSnapshotProvider();
            Assert.Equal("unknown", detector.Capture(0, 10, 35, 0, 0));
            Assert.Equal(A, detector.Capture(0, 10, 35, 32001, 0));
            Assert.Equal("unknown", detector.Capture(0, 10, 35, 32001, 32002));
            Assert.Equal(B, detector.Capture(0, 11, 0, 0, 7));

            var provider = new BridgeStatusSnapshotProvider("test", "plugin", GameVersionAdmission.Evaluate(A, null), false);
            foreach (var (version, setting, allow) in new[]
            {
                (A, "", false), (A, A, true), (B, A, false), (B, B, true), (B, "", false), (A, B, false),
            })
            {
                var decision = GameVersionAdmission.Evaluate(version, setting);
                provider.SetVersionOnMainThread(decision);
                var status = provider.Capture();
                Assert.Equal(allow, decision.Allowed);
                Assert.Equal(allow, decision.IsTrial);
                Assert.False(decision.IsSupported);
                Assert.False(OwnedWorldVersionCompatibilityPolicy.IsResearchedTarget(version));
                Assert.False(OwnedWorldVersionCompatibilityPolicy.IsSupportedMigration(A, B));
                Assert.False(OwnedWorldVersionCompatibilityPolicy.AllowsReauthorization(
                    OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion, version));
                Assert.Equal(version, status.GameVersion);
                Assert.Equal(allow ? "trial" : "blocked", status.GameVersionStatus);
                Assert.False(status.WritesConfigured);
                Assert.Contains(version, status.CompatibilityNotice);
                Assert.Contains("damage saves", status.CompatibilityNotice);
                Assert.Contains("ApprovedTrialGameVersion", status.CompatibilityNotice);
                if (allow) Assert.Null(provider.GameplayBlocker());
                else
                {
                    Assert.Equal(BridgeErrorCodes.UnsupportedGameVersion, provider.GameplayBlocker()!.Code);
                    Assert.Contains("= " + version, status.CompatibilityNotice);
                }
            }
        }

        [Theory]
        [InlineData(A, B)]
        [InlineData(B, A)]
        public void ConversationRequiresAnExplicitFreshSameBuildDecisionAndAllowsRevocation(string version, string next)
        {
            var host = new BridgeStatusSnapshotProvider("one", "plugin", GameVersionAdmission.Evaluate(version, null), false);
            var status = host.Capture();
            Assert.Equal("blocked", status.GameVersionStatus);
            Assert.Contains(version, status.TrialPrompt);
            Assert.Contains("damage saves", status.TrialPrompt);
            Assert.Equal(status.TrialDecisionToken, host.Capture().TrialDecisionToken);
            var request = new GameVersionTrialRequest
            {
                GameVersion = version,
                TrialDecisionToken = status.TrialDecisionToken!,
                Decision = "approve"
            };
            var now = DateTimeOffset.UtcNow;
            Assert.Equal(BridgeErrorCodes.UserConfirmationRequired, host.ConsumeDecision(request, version, now)!.Code);
            request.UserConfirmedInConversation = true;
            var other = new BridgeStatusSnapshotProvider("two", "plugin", GameVersionAdmission.Evaluate(version, null), false);
            other.Capture();
            Assert.NotNull(other.ConsumeDecision(request, version, now));
            Assert.NotNull(host.ConsumeDecision(request, next, now));
            Assert.NotNull(host.ConsumeDecision(request, version, status.TrialDecisionExpiresAtUtc!.Value));
            request.GameVersion = next;
            Assert.NotNull(host.ConsumeDecision(request, version, now));
            request.GameVersion = version;
            request.Decision = "revoke";
            Assert.NotNull(host.ConsumeDecision(request, version, now));
            Assert.NotNull(host.GameplayBlocker());
            request.Decision = "approve";
            Assert.Null(host.ConsumeDecision(request, version, now));
            Assert.NotNull(host.ConsumeDecision(request, version, now));
            host.SetVersionOnMainThread(GameVersionAdmission.Evaluate(version, request.GameVersion));
            Assert.Null(host.GameplayBlocker());
            var approved = host.Capture();
            Assert.Equal("trial", approved.GameVersionStatus);
            Assert.Null(approved.TrialPrompt);
            Assert.False(approved.WritesConfigured);
            Assert.NotEqual(status.TrialDecisionToken, approved.TrialDecisionToken);
            Assert.False(GameVersionAdmission.Evaluate(next, request.GameVersion).Allowed);
            request.Decision = "revoke";
            request.TrialDecisionToken = approved.TrialDecisionToken!;
            Assert.Null(host.ConsumeDecision(request, version, now));
            host.SetVersionOnMainThread(GameVersionAdmission.Evaluate(version, string.Empty));
            Assert.NotNull(host.GameplayBlocker());
            Assert.NotNull(host.Capture().TrialPrompt);
            Assert.NotNull(host.ConsumeDecision(request, version, now));
        }

        [Theory]
        [InlineData("unknown")]
        [InlineData("0.10.0.1")]
        [InlineData(OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion)]
        public void IneligibleBuildsDoNotOfferConversationDecisions(string version)
        {
            var host = new BridgeStatusSnapshotProvider("one", "plugin", GameVersionAdmission.Evaluate(version, null), false);
            Assert.Null(host.Capture().TrialPrompt);
            Assert.Null(host.Capture().TrialDecisionToken);
        }

        [Theory]
        [InlineData("unknown")]
        [InlineData("")]
        [InlineData("*")]
        [InlineData("true")]
        [InlineData("0.10.35")]
        [InlineData("0.10.35.32001 ")]
        [InlineData("0.10.35.032001")]
        [InlineData("0.10.35.32001.0")]
        [InlineData("0.10.35.32001,0.11.0.7")]
        [InlineData("0.10.35.29001")]
        [InlineData("0.9.99.99999")]
        [InlineData("1.0.0.0")]
        public void WildcardsMalformedVersionsAndDowngradesCannotGrantAccess(string value)
        {
            Assert.False(GameVersionAdmission.Evaluate(value, value).Allowed);
            Assert.False(GameVersionAdmission.Evaluate(A, value).Allowed);
        }

        [Theory]
        [InlineData(OwnedWorldVersionCompatibilityPolicy.SourceVersion)]
        [InlineData(OwnedWorldVersionCompatibilityPolicy.TargetVersion)]
        [InlineData(OwnedWorldVersionCompatibilityPolicy.TargetPatchVersion)]
        [InlineData(OwnedWorldVersionCompatibilityPolicy.CurrentPatchVersion)]
        [InlineData(OwnedWorldVersionCompatibilityPolicy.LatestPatchVersion)]
        [InlineData(OwnedWorldVersionCompatibilityPolicy.NextPatchVersion)]
        [InlineData(OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion)]
        public void ExistingVersionsIgnoreTrialSettings(string version)
        {
            foreach (var setting in new[] { "", version, B, "*" })
            {
                var admission = GameVersionAdmission.Evaluate(version, setting);
                Assert.True(admission.Allowed);
                Assert.True(admission.IsSupported);
                Assert.False(admission.IsTrial);
                Assert.Null(admission.Notice);
            }
        }

        [Fact]
        public void DependencyFailureDisablesGameplayDespiteAnExactApproval()
        {
            NativeCompatibility.CheckTrialDependencies();
            var error = Assert.Throws<MissingMethodException>(() =>
                NativeCompatibility.RequireMethod(typeof(GameSave), "SaveCurrentGame", true, typeof(bool), typeof(int)));
            Assert.True(NativeCompatibility.IsLinkageFailure(error));
            var admission = GameVersionAdmission.Evaluate(A, A);
            var status = new BridgeStatusSnapshotProvider("instance", "plugin", admission, true);
            status.BlockOnMainThread(admission, NativeCompatibility.DescribeFailure(error));
            Assert.Equal(BridgeErrorCodes.BridgeNotReady, status.GameplayBlocker()!.Code);
            Assert.Contains("SaveCurrentGame", status.Capture().CompatibilityNotice);
            Assert.Equal("blocked", status.Capture().GameVersionStatus);
        }

        [Fact]
        public void EnvironmentFlagMustBeCanonicalAndCannotSubstituteForPeace()
        {
            using var bytes = OwnedSavePrefixReaderTests.Fixture(versionPatch: 35, versionBuild: 32001,
                patch: 23, gameDescVersion: 11, header: 8, environment: 2);
            var trial = GameVersionAdmission.Evaluate(A, A);
            Assert.Throws<InvalidDataException>(() => OwnedSavePrefixReader.Read(bytes, "trial", trial));
            bytes.Position = 19;
            bytes.WriteByte(0);
            bytes.WriteByte(1);
            bytes.Position = 0;
            Assert.False(OwnedSavePrefixReader.Read(bytes, "trial", trial).Peaceful);
        }

        [Fact]
        public void TrialApprovalAnd29151SourceReadRemainSeparateExactGates()
        {
            const string target = OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion;
            Assert.False(OwnedWorldVersionCompatibilityPolicy.IsResearchedTarget(target));
            Assert.True(GameVersionAdmission.IsTrialCandidate(target));
            Assert.False(GameVersionAdmission.Evaluate(target, null).Allowed);
            var trial = GameVersionAdmission.Evaluate(target, target);
            Assert.True(trial.IsTrial);
            Assert.True(trial.Allowed);
            var status = new BridgeStatusSnapshotProvider("test", "plugin",
                GameVersionAdmission.Evaluate(target, null), false).Capture();
            Assert.Contains(target, status.TrialPrompt);
            Assert.Contains("new or copied saves", status.TrialPrompt);

            using var source = OwnedSavePrefixReaderTests.Fixture(identity: "synthetic-owned-primary",
                versionPatch: 35, versionBuild: 29151, patch: 23, gameDescVersion: 10, header: 7);
            Assert.Throws<InvalidDataException>(() => OwnedSavePrefixReader.Read(source,
                "synthetic-owned-primary", trial));
            source.Position = 0;
            var sourcePrefix = OwnedSavePrefixReader.Read(source, "synthetic-owned-primary", trial,
                allowTrialMigrationSource: true);
            Assert.Equal(OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion, sourcePrefix.GameVersion);
            Assert.True(sourcePrefix.MatchesExpectedIdentity);

            using var skippedSource = OwnedSavePrefixReaderTests.Fixture(identity: "synthetic-owned-primary",
                versionPatch: 35, versionBuild: 29145, patch: 23, gameDescVersion: 10, header: 7);
            Assert.Throws<InvalidDataException>(() => OwnedSavePrefixReader.Read(skippedSource,
                "synthetic-owned-primary", trial, allowTrialMigrationSource: true));

            using var mixedSource = OwnedSavePrefixReaderTests.Fixture(identity: "synthetic-owned-primary",
                versionPatch: 35, versionBuild: 29151, patch: 23, gameDescVersion: 11, header: 8);
            Assert.Throws<InvalidDataException>(() => OwnedSavePrefixReader.Read(mixedSource,
                "synthetic-owned-primary", trial, allowTrialMigrationSource: true));

            using var wrongTargetLayout = OwnedSavePrefixReaderTests.Fixture(identity: "synthetic-owned-primary",
                versionPatch: 35, versionBuild: 29659, patch: 23, gameDescVersion: 10, header: 7);
            Assert.Throws<InvalidDataException>(() => OwnedSavePrefixReader.Read(wrongTargetLayout,
                "synthetic-owned-primary", trial));

            using var targetSave = OwnedSavePrefixReaderTests.Fixture(identity: "synthetic-owned-primary",
                versionPatch: 35, versionBuild: 29659, patch: 23, gameDescVersion: 11, header: 8);
            var targetPrefix = OwnedSavePrefixReader.Read(targetSave, "synthetic-owned-primary", trial);
            Assert.Equal(target, targetPrefix.GameVersion);
            Assert.True(targetPrefix.MatchesExpectedIdentity);
        }

        [Theory]
        [InlineData(32001, 7, 13, 23, 10, true)]
        [InlineData(32002, 7, 13, 23, 10, true)]
        [InlineData(32001, 8, 13, 23, 11, true)]
        [InlineData(32002, 8, 13, 23, 11, true)]
        [InlineData(32001, 8, 13, 23, 10, false)]
        [InlineData(32002, 8, 13, 23, 12, false)]
        [InlineData(32002, 8, 13, 24, 11, false)]
        [InlineData(32002, 99, 13, 23, 10, false)]
        [InlineData(32001, 7, 14, 23, 10, false)]
        [InlineData(32002, 7, 13, 24, 10, false)]
        [InlineData(32001, 7, 13, 23, 11, false)]
        [InlineData(32002, 7, 13, 22, 9, false)]
        public void AnExactTrialDoesNotSelectAnUnknownLayout(int build, int header, int data, int patch, int desc, bool valid)
        {
            var version = $"0.10.35.{build}";
            var trial = GameVersionAdmission.Evaluate(version, version);
            using var bytes = OwnedSavePrefixReaderTests.Fixture(identity: "trial", versionPatch: 35, versionBuild: build,
                dataVersion: data, patch: patch, gameDescVersion: desc, header: header);
            if (valid)
            {
                var prefix = OwnedSavePrefixReader.Read(bytes, "trial", trial);
                Assert.Equal(version, prefix.GameVersion);
                Assert.True(prefix.MatchesExpectedIdentity);
            }
            else
            {
                var error = Assert.Throws<InvalidDataException>(() => OwnedSavePrefixReader.Read(bytes, "trial", trial));
                Assert.Contains("Unsupported DSP", OwnedSavePrefixReader.FailureReason(error));
            }
            bytes.Position = 0;
            Assert.Throws<InvalidDataException>(() => OwnedSavePrefixReader.Read(bytes, "trial"));
            bytes.Position = 0;
            Assert.Throws<InvalidDataException>(() =>
                OwnedSavePrefixReader.Read(bytes, "trial", GameVersionAdmission.Evaluate(B, B)));
        }
    }
}
