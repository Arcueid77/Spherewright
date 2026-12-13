namespace Spherewright.Bridge.Core.Safety;

/// <summary>One process, one detected version. This is never migration or format evidence.</summary>
public sealed class GameVersionAdmission
{
    private const string Config = "BepInEx/config/dev.spherewright.bridge.cfg [Safety]";
    private const string Risk = "Unverified DSP builds can crash or damage saves. Use an isolated profile and copies only.";
    private static readonly Version Latest = new Version(OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion);

    private GameVersionAdmission(string gameVersion, bool supported, bool trial, string? notice)
    {
        GameVersion = gameVersion;
        IsSupported = supported;
        IsTrial = trial;
        Notice = notice;
    }

    public string GameVersion { get; }
    public bool IsSupported { get; }
    public bool IsTrial { get; }
    public bool Allowed => IsSupported || IsTrial;
    public string? Notice { get; }

    // Version.TryParse also accepts signs, leading zeroes and whitespace.
    // Require the canonical four-part string emitted by DSP, including the build.
    private static bool IsCanonical(string version, out Version parsed) =>
        Version.TryParse(version, out parsed) && parsed.Revision > 0 && parsed.ToString() == version;

    public static bool IsTrialCandidate(string version) => IsCanonical(version, out var parsed) && parsed > Latest;

    public static GameVersionAdmission Evaluate(string detected, string? approved)
    {
        if (detected == OwnedWorldVersionCompatibilityPolicy.SourceVersion
            || OwnedWorldVersionCompatibilityPolicy.IsResearchedTarget(detected))
            return new GameVersionAdmission(detected, true, false, null);

        if (!IsCanonical(detected, out var version))
            return new GameVersionAdmission("unknown", false, false,
                "DSP blocked. A complete native version and build could not be detected. During startup wait for DSP initialization and query status again. If still unknown, check the game installation.");
        if (version <= Latest)
            return new GameVersionAdmission(detected, false, false,
                $"DSP {detected} blocked. Older unverified builds cannot be approved for a trial. Use a supported build.");

        if (string.Equals(detected, approved, StringComparison.Ordinal))
            return new GameVersionAdmission(detected, false, true,
                $"DSP {detected} trial approved, compatibility unverified. {Risk} Ask the Agent to revoke this trial, or clear ApprovedTrialGameVersion in {Config} and restart DSP.");
        return new GameVersionAdmission(detected, false, false,
            $"DSP {detected} blocked. {Risk} Ask the user whether to try only this version in chat. Alternatively, set ApprovedTrialGameVersion = {detected} in {Config} and restart DSP.");
    }
}
