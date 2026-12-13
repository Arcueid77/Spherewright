namespace Spherewright.Contracts.Sessions;

public sealed class GameVersionTrialRequest
{
    public string GameVersion { get; set; } = string.Empty;
    public string Decision { get; set; } = string.Empty;
    public string TrialDecisionToken { get; set; } = string.Empty;
    public bool UserConfirmedInConversation { get; set; }
}
