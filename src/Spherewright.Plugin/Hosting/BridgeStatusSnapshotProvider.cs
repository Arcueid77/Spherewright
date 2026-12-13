using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Protocol;
using Spherewright.Contracts.Sessions;

namespace Spherewright.Plugin.Hosting;

internal sealed class BridgeStatusSnapshotProvider
{
    private readonly object _gate = new object();
    private readonly string _bridgeInstanceId;
    private readonly string _pluginVersion;
    private readonly bool _writesConfigured;
    private GameVersionAdmission _admission;
    private string? _failure;
    private bool _gameLoaded;
    private string? _decisionToken;
    private DateTimeOffset _expiresAt;

    private bool CanDecide => _admission.IsTrial || (_failure is null && !_admission.Allowed
        && GameVersionAdmission.IsTrialCandidate(_admission.GameVersion));

    // A status read offers a decision, never consent. The request must match
    // the same Plugin instance, native build and direction at dispatch time.
    public BridgeError? ConsumeDecision(GameVersionTrialRequest request, string detected, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!request.UserConfirmedInConversation)
                return BridgeError.Create(BridgeErrorCodes.UserConfirmationRequired,
                    "An explicit answer from the user is required.", false,
                    "Show the detected version and risks, ask the user and wait for their answer.");
            if (!CanDecide || _decisionToken is null || now >= _expiresAt
                || request.TrialDecisionToken != _decisionToken || detected != _admission.GameVersion
                || request.GameVersion != detected || request.Decision != (_admission.IsTrial ? "revoke" : "approve"))
                return BridgeError.Create(BridgeErrorCodes.InvalidRequest,
                    "Trial decision expired or mismatched the current build, instance or approval state.", false,
                    "Read spherewright_get_status, disclose the current build and obtain fresh confirmation.");
            _decisionToken = null;
            return null;
        }
    }

    public BridgeStatusSnapshotProvider(string bridgeInstanceId, string pluginVersion,
        GameVersionAdmission admission, bool writesConfigured)
    {
        _bridgeInstanceId = bridgeInstanceId;
        _pluginVersion = pluginVersion;
        _admission = admission;
        _writesConfigured = writesConfigured;
    }

    public void SetVersionOnMainThread(GameVersionAdmission admission)
    {
        lock (_gate)
        {
            _admission = admission;
            _decisionToken = null;
            _gameLoaded = false;
        }
    }

    public void BlockOnMainThread(GameVersionAdmission admission, string reason)
    {
        lock (_gate)
        {
            _admission = admission;
            _failure = reason;
            _decisionToken = null;
            _gameLoaded = false;
        }
    }

    public BridgeError? GameplayBlocker()
    {
        lock (_gate)
        {
            if (_failure is not null)
                return BridgeError.Create(BridgeErrorCodes.BridgeNotReady, _failure, false,
                    "Inspect the local Plugin log and restart with compatible dependencies. Do not replay pending actions.");
            if (!_admission.Allowed)
                return BridgeError.Create(BridgeErrorCodes.UnsupportedGameVersion, _admission.Notice!, false,
                    "Read spherewright_get_status. If trialPrompt is present, ask it now and wait for the user's answer.");
            return null;
        }
    }

    public void UpdateGameLoadedOnMainThread(bool gameLoaded)
    {
        lock (_gate) _gameLoaded = gameLoaded;
    }

    public BridgeStatus Capture()
    {
        lock (_gate)
        {
            var blocked = !_admission.Allowed || _failure is not null;
            if (CanDecide && (_decisionToken is null || DateTimeOffset.UtcNow >= _expiresAt))
            {
                _decisionToken = Guid.NewGuid().ToString("N");
                _expiresAt = DateTimeOffset.UtcNow.AddMinutes(10);
            }
            return new BridgeStatus
            {
                BridgeConnected = true,
                BridgeInstanceId = _bridgeInstanceId,
                PluginVersion = _pluginVersion,
                ProtocolVersion = ProtocolConstants.CurrentVersion,
                GameVersion = _admission.GameVersion,
                GameVersionStatus = blocked ? "blocked" : _admission.IsTrial ? "trial" : "supported",
                CompatibilityNotice = _failure is null ? _admission.Notice : (_failure + " " + _admission.Notice).TrimEnd(),
                TrialPrompt = CanDecide && !_admission.IsTrial
                    ? $"DSP {_admission.GameVersion} is unverified and may crash or damage saves. Use a separate profile and only new or copied saves. Try this exact build now and continue playing? You can revoke later. Write and recovery checks still apply."
                    : null,
                TrialDecisionToken = _decisionToken,
                TrialDecisionExpiresAtUtc = _decisionToken is null ? null : _expiresAt,
                GameLoaded = _gameLoaded,
                WritesConfigured = _writesConfigured,
                WriteHealth = blocked ? WriteHealthStates.Quarantined : WriteHealthStates.Healthy,
            };
        }
    }
}
