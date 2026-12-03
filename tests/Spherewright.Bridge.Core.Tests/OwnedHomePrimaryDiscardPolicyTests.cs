using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Sessions;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class OwnedHomePrimaryDiscardPolicyTests
{
    [Fact]
    public void ExactPrimaryCanDiscardObservedLiveTicksButNotANewerStoredSave()
    {
        var request = Request();
        var primary = ReadSave(12345);
        var olderExit = ReadSave(12344);
        var newerExit = ReadSave(12346);
        Assert.Null(OwnedWorldRecoveryPolicy.ValidateRequest(request));
        Assert.Null(OwnedHomePrimaryDiscardPolicy.ValidateCandidate(request, 12800, primary.GameVersion,
            primary.GameVersion, primary, olderExit));
        Assert.NotNull(OwnedHomePrimaryDiscardPolicy.ValidateCandidate(request, 12800, primary.GameVersion,
            primary.GameVersion, primary, newerExit));
        Assert.NotNull(OwnedHomePrimaryDiscardPolicy.ValidateCandidate(request, 13001, primary.GameVersion,
            primary.GameVersion, primary, olderExit));
        Assert.NotNull(OwnedHomePrimaryDiscardPolicy.ValidateCandidate(request, 12800, "other",
            primary.GameVersion, primary, olderExit));
    }

    [Fact]
    public void OmittedConsentAndOpeningOnlyEchoBothFailClosed()
    {
        var request = Request();
        request.AcceptUnstoredProgressLoss = false;
        Assert.NotNull(OwnedWorldRecoveryPolicy.ValidateRequest(request));
        request.AcceptUnstoredProgressLoss = true;
        request.MaximumChargeGameTicks = 1;
        Assert.NotNull(OwnedWorldRecoveryPolicy.ValidateRequest(request));
        request.MaximumChargeGameTicks = 0;
        var plan = new PreparedOwnedWorldResumePlan
        {
            Prepared = true, RecoveryMode = request.RecoveryMode, RecoveryEvidenceVersion = 1,
            ExactEmbeddedIdentityVerified = true, UserConfirmationRequired = true, NewChargingProhibited = true,
            CandidateGameTick = 12345, MinimumGameTick = 12345, DiscardedUnstoredProgressGameTicks = 655,
            ConfirmationDigest = "synthetic-disclosure",
        };
        Assert.True(OwnedHomePrimaryDiscardPolicy.HasMatchingEcho(request, plan));
        plan.OpensSavedWorldOnly = true;
        Assert.False(OwnedHomePrimaryDiscardPolicy.HasMatchingEcho(request, plan));
    }

    private static PrepareOwnedWorldResumeRequest Request() => new()
    {
        RecoveryMode = OwnedWorldResumeModes.ResumeHomePrimaryAfterDiscard,
        AcceptUnstoredProgressLoss = true,
        MinimumRecoveryGameTick = 13000,
        ExpectedRecoveryGameTick = 12345,
    };

    private static OwnedSavePrefixEvidence ReadSave(long tick)
    {
        const string identity = "synthetic-exact-owned-home";
        using var bytes = OwnedSavePrefixReaderTests.Fixture(identity: identity);
        using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            bytes.Position = 36; // First tick field of the Native save header.
            writer.Write(tick);
        }
        bytes.Position = 0;
        return OwnedSavePrefixReader.Read(bytes, identity);
    }
}
