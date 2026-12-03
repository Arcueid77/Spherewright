using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Sessions;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private GameCallResult<PreparedNormalAction> PrepareSessionVSyncOnMainThread(
        string? sessionId, PrepareConfigureBuildingRequest request, SessionState session)
    {
        var fresh = _sessions.CaptureOnMainThread();
        if (SessionVSyncPolicy.Validate(request, fresh) is { } reason) return StalePlan(reason);
        var hash = fresh.Performance!.ConfigurationStateHash!;
        var payload = NormalActionPlanPayload.Configure(sessionId!, request.PlanetId, hash, hash,
            0, 0, request.Mode, 0, 0, string.Empty, -1, -1, -1, 0, 0, 0,
            LogisticsStorageLogics.None, LogisticsStorageLogics.None, 0);
        if (RevalidateSessionVSyncOnMainThread(payload) is { } error)
            return GameCallResult<PreparedNormalAction>.Failed(error);
        var result = AddPreparedPlan(payload, session, 1,
            "Changes only the current native FPSController vSync flag. Saved game options and simulation timing are not written; native frame processing applies the flag on a later frame.");
        if (result.Success && result.Value is not null)
            result.Value.PlannedSessionVSyncEnabled = SessionVSyncPolicy.Target(request.Mode);
        return result;
    }

    private BridgeError? RevalidateSessionVSyncOnMainThread(NormalActionPlanPayload plan)
    {
        var request = new PrepareConfigureBuildingRequest
        {
            PlanetId = plan.PlanetId, EntityId = 0, RecipeId = 0, Mode = plan.ConfigureMode,
            ExpectedFactoryStateHash = plan.FactoryStateHash,
        };
        var fresh = _sessions.CaptureOnMainThread();
        if (SessionVSyncPolicy.Validate(request, fresh) is { } reason) return Stale(reason);
        return fresh.Performance!.ConfigurationStateHash == plan.ExpectedStateHash
            ? null : Stale("The bound session render setting changed after preparation.");
    }

    private void ExecuteSessionVSyncOnMainThread(ActionRecord action)
    {
        if (RevalidateSessionVSyncOnMainThread(action.Plan) is { } error)
            throw new InvalidOperationException(error.Message);
        var target = SessionVSyncPolicy.Target(action.Plan.ConfigureMode)
            ?? throw new InvalidOperationException("The exact session vSync target is unavailable.");
        var before = FPSController.vSync;
        var savedPreference = DSPGame.globalOption.vSync;
        var targetFps = FPSController.targetFPS;
        // DSP29151 GameOption.Apply assigns this same native flag. This scoped
        // session override deliberately does not mutate or save GameOption.
        FPSController.vSync = target;
        if (FPSController.vSync != target || DSPGame.globalOption.vSync != savedPreference
            || FPSController.targetFPS != targetFps)
            throw new InvalidOperationException("The session vSync boundary did not preserve its saved preference or FPS target.");
        action.BeforeTargetAmount = before ? 1 : 0;
        action.AfterTargetAmount = target ? 1 : 0;
        action.AfterStateHash = SessionVSyncPolicy.Fingerprint(_sessions.CurrentNativeGameVersion,
            action.SessionId, action.PlanetId, target, savedPreference, targetFps);
        Complete(action, "The native session vSync flag changed once; the saved preference and configured FPS target were preserved. Frame and update rates require later observation.");
    }
}
