using Spherewright.Bridge.Core.Safety;

namespace Spherewright.Plugin.Game;

internal sealed class OpenedHomeSaveContinuationBinding
{
    internal static OpenedHomeSaveContinuationBinding Create(string openActionId, string sessionId, int homePlanetId,
        long sourceGameTick, long expectedExistingPrimaryGameTick, string expectedExistingPrimaryFileFingerprint,
        long? unchangedLastExitGameTick, string unchangedLastExitFileFingerprint,
        string acceptedPrimaryLossProofFingerprint, string evidenceFingerprint)
    {
        if (!Guid.TryParse(openActionId, out _) || !Guid.TryParse(sessionId, out _) || homePlanetId <= 0
            || sourceGameTick < 0 || expectedExistingPrimaryGameTick < 0
            || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(expectedExistingPrimaryFileFingerprint)
            || unchangedLastExitGameTick.HasValue != !string.IsNullOrEmpty(unchangedLastExitFileFingerprint)
            || unchangedLastExitGameTick is < 0
            || !string.IsNullOrEmpty(unchangedLastExitFileFingerprint)
                && !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(unchangedLastExitFileFingerprint)
            || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(evidenceFingerprint)
            || !string.IsNullOrEmpty(acceptedPrimaryLossProofFingerprint)
                && (!OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(acceptedPrimaryLossProofFingerprint)
                    || !unchangedLastExitGameTick.HasValue
                    || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(unchangedLastExitFileFingerprint)))
            throw new InvalidOperationException("opened_home_save_continuation_binding_fields_invalid");

        return new OpenedHomeSaveContinuationBinding
        {
            OpenActionId = openActionId,
            SessionId = sessionId,
            HomePlanetId = homePlanetId,
            SourceGameTick = sourceGameTick,
            ExpectedExistingPrimaryGameTick = expectedExistingPrimaryGameTick,
            ExpectedExistingPrimaryFileFingerprint = expectedExistingPrimaryFileFingerprint,
            UnchangedLastExitGameTick = unchangedLastExitGameTick,
            UnchangedLastExitFileFingerprint = unchangedLastExitFileFingerprint,
            AcceptedPrimaryLossProofFingerprint = acceptedPrimaryLossProofFingerprint,
            Fingerprint = CanonicalStateHash.Combine("opened-home-save-write-target-binding-v1", evidenceFingerprint,
                openActionId, sessionId, homePlanetId, sourceGameTick,
                expectedExistingPrimaryGameTick, expectedExistingPrimaryFileFingerprint,
                unchangedLastExitGameTick, unchangedLastExitFileFingerprint,
                acceptedPrimaryLossProofFingerprint),
        };
    }

    public string OpenActionId { get; set; } = string.Empty;
    public string SessionId { get; set; } = string.Empty;
    public int HomePlanetId { get; set; }
    public long SourceGameTick { get; set; }
    public long ExpectedExistingPrimaryGameTick { get; set; }
    public string ExpectedExistingPrimaryFileFingerprint { get; set; } = string.Empty;
    public long? UnchangedLastExitGameTick { get; set; }
    public string UnchangedLastExitFileFingerprint { get; set; } = string.Empty;
    public string AcceptedPrimaryLossProofFingerprint { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;

    internal bool IsStructurallyValid => Guid.TryParse(OpenActionId, out _) && Guid.TryParse(SessionId, out _)
        && HomePlanetId > 0 && SourceGameTick >= 0 && ExpectedExistingPrimaryGameTick >= 0
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(ExpectedExistingPrimaryFileFingerprint)
        && UnchangedLastExitGameTick.HasValue == !string.IsNullOrEmpty(UnchangedLastExitFileFingerprint)
        && UnchangedLastExitGameTick is not < 0
        && (string.IsNullOrEmpty(UnchangedLastExitFileFingerprint)
            || OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(UnchangedLastExitFileFingerprint))
        && (string.IsNullOrEmpty(AcceptedPrimaryLossProofFingerprint)
            || OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(AcceptedPrimaryLossProofFingerprint)
                && UnchangedLastExitGameTick.HasValue)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(Fingerprint);

    internal bool MatchesExpectedExistingPrimary(long gameTick, string fileFingerprint) =>
        gameTick == ExpectedExistingPrimaryGameTick
        && string.Equals(fileFingerprint, ExpectedExistingPrimaryFileFingerprint, StringComparison.Ordinal);

    internal bool MatchesUnchangedLastExit(long gameTick, string fileFingerprint) =>
        UnchangedLastExitGameTick == gameTick
        && string.Equals(fileFingerprint, UnchangedLastExitFileFingerprint, StringComparison.Ordinal);
}
