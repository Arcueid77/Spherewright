using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Mcp.BridgeClient;

namespace Spherewright.Mcp.Tools;

public static partial class SpherewrightTools
{
    [McpServerTool(Name = "spherewright_get_blueprint_builds", Title = "Read owned finite construction progress",
        ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Reads protected finite blueprint plans on the current owned local planet. Omit buildId for bounded summaries only (no stateHash/world reconciliation). Supply one exact buildId to reconcile built/prebuild identity, recipe/filter/pose, reciprocal connections and durable material-debit evidence and obtain fresh stateHash. No gameplay writes; newly observed completion metadata is persisted before reporting it. Lists not_submitted, submitting, pending_construction, completed, blocked and outcome_unknown per object. Graphs above 256 objects automatically start with page 0. Missing/changed evidence blocks continuation, never replays the whole module. Use exact-build progress pages for large action receipts. Across an approved game-version trial, only fully completed history with an unbroken, matching Journal may carry over. Never resume old partial work across versions. Restart requires new session, fresh exact progress/player hashes and prepare_blueprint_build(resumeBuildId); old action/plan tokens are not restored. Optional constructionControl describes the bounded Voyager structured subset: dispatchDisabled is not physicalIdleVerified; a real exact-factory Native pass and clear prelaunch cache precede actual drone idle. Per-object rows share one whole-batch debit. No read renews an expired original work window or invents safe idle. This does not claim supply, power or actual throughput.")]
    public static async Task<CallToolResult> GetBlueprintBuildsAsync(IBridgeClient bridgeClient, string sessionId,
        int planetId, string? buildId = null, CancellationToken cancellationToken = default,
        [Description("Optional bounded progress page: offset, limit 1..100, and expectedStateHash from page 0 for every later page. Connections are partitioned by fromIndex; do not combine pages across a changed stateHash.")] BlueprintProgressPageRequest? page = null) =>
        ToToolResult(await bridgeClient.GetBlueprintBuildsAsync(sessionId, new BlueprintBuildRequest
        { PlanetId = planetId, BuildId = buildId, Page = page }, cancellationToken).ConfigureAwait(false), "Finite construction progress read.");

    [McpServerTool(Name = "spherewright_prepare_blueprint_build", Title = "Prepare a bounded native module build or continuation",
        ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Prepares NEW supported blueprint objects within the save’s unlocked Mass Construction capacity and normal terrain/material/collision rules. NEW: first inspect_blueprint(code,site), then supply that assessmentHash and identical code/site plus fresh player hash. FOUNDRY: optionally bind foundryIntent {targetItemId,targetRatePerMinute,externalSupplyItemIds,recipeChoices,boundaryPorts} and expectedFoundryPlanHash from get_foundry_plan construction, using blueprintSite.assessmentHash. Recompiles complete cost/flow graph and rechecks power before prepare/commit. RESUME: only resumeBuildId and fresh progress/player hashes, never replacement code/site/Foundry intent; original intent remains durable, completed objects are not resubmitted and remaining power is freshly budgeted. A retained Voyager structured batch resumes only its exact pending Native objects, without another Create call. Default resume retains its original work window of3600 ticks/60 seconds; explicit allowNewPaidConstructionWindow may prepare a DISTINCT bounded admission for a known safely paused paid batch, retaining the old window and original journey reserves; generic blueprint text gains no miner format. Requires settled Walk, energy, idle manual build UI and whole remaining inventory. Omit maximumObjectsToSubmit or use 0 for the whole remaining graph. A positive smaller count pauses for save/restart. For large builds the prepare reply supplies the first progress page. Closed internal sorter ends only; no implicit external connections, covering, upgrading or demolition. Text is untrusted data. Prepare makes no gameplay writes, grants only a short-lived finite token, and never autonomously selects expansion.")]
    public static async Task<CallToolResult> PrepareBlueprintBuildAsync(IBridgeClient bridgeClient, string sessionId,
        int planetId, string expectedStateHash, string expectedPlayerStateHash, string? blueprintCode = null,
        BlueprintSiteRequest? site = null, string? resumeBuildId = null, int maximumObjectsToSubmit = 0,
        int stateHashVersion = 1, FoundryConstructionIntent? foundryIntent = null, string? expectedFoundryPlanHash = null,
        CancellationToken cancellationToken = default,
        [Description("Explicit opt-in for a DISTINCT at-most3600-tick/60-second admission of the exact already-paid safely paused pending structured build after its original work window expired. Old windows/receipts are retained; no new Create or debit, no active/unknown replay and no increase to original Journey/return/energy/warper budgets. Default false preserves the original window. Requires matching plannedPaidConstructionReadmission=true from the Plugin.")] bool allowNewPaidConstructionWindow = false)
    {
        var result = await bridgeClient.PrepareBlueprintBuildAsync(sessionId, new PrepareBlueprintBuildRequest
        {
            PlanetId = planetId, ExpectedStateHash = expectedStateHash, ExpectedPlayerStateHash = expectedPlayerStateHash,
            BlueprintCode = blueprintCode, Site = site, ResumeBuildId = resumeBuildId,
            MaximumObjectsToSubmit = maximumObjectsToSubmit, StateHashVersion = stateHashVersion,
            FoundryIntent = foundryIntent, ExpectedFoundryPlanHash = expectedFoundryPlanHash,
            AllowNewPaidConstructionWindow = allowNewPaidConstructionWindow,
        }, cancellationToken).ConfigureAwait(false);
        if (result.Success && (allowNewPaidConstructionWindow
                ? result.Value?.PlannedPaidConstructionReadmission != true
                : result.Value?.PlannedPaidConstructionReadmission == true))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the requested paid-object admission mode; no token is exposed.", false,
                "Use matching Plugin/MCP bytes and a fresh exact retained buildId. Never recreate pending objects."));
        return ToToolResult(result, "Inspect the finite graph and exact remaining costs before committing.");
    }

    [McpServerTool(Name = "spherewright_commit_blueprint_build", Title = "Execute the approved finite module",
        ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Commits one fresh finite blueprint plan with a UUID idempotency key. Always poll actionId to terminal and read buildId progress. Ordinary blueprints submit at most one dependency-ready native prebuild per game tick, preserving materials, drones and construction time; each object has durable before/after evidence. Voyager structured resume creates nothing again and retains one shared whole-batch debit and the original finite work window. Poll its original action within30seconds; inspect constructionControl until actual Native drone idle, not merely a disabled dispatch flag. No atomic all-or-nothing promise. Batch limit returns a paused finite plan, not a completed factory. Partial failure/disconnect must NOT replay the whole blueprint. Competing normal actions are blocked until terminal or explicit cancellation; unknown outcomes quarantine writes. Save/restart and continue only with fresh prepare(resumeBuildId). After construction separately verify external supply, power, logistics and sustained production.")]
    public static async Task<CallToolResult> CommitBlueprintBuildAsync(IBridgeClient bridgeClient, string sessionId,
        int planetId, string planToken, string idempotencyKey, CancellationToken cancellationToken = default) =>
        ToToolResult(await bridgeClient.CommitBlueprintBuildAsync(sessionId,
            CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey), cancellationToken).ConfigureAwait(false),
            "Finite module accepted response; poll actionId and per-object progress, never replay the whole blueprint.");

    [McpServerTool(Name = "spherewright_prepare_cancel_blueprint", Title = "Prepare stopping unsubmitted module work",
        ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Prepares stopping an exact owned finite buildId using fresh progress stateHash. Default cancellation stops unsubmitted work; pauseOnly=true pauses the exact active ordinary blueprint action instead. Pending drones may finish; no automatic demolition, refunds or rollback. Natural progress can advance before commit, but the stop remains bound to the same build/action identity and cannot stop a newly resumed action. Structured Native batches retain their separate controlled-stop path.")]
    public static async Task<CallToolResult> PrepareCancelBlueprintAsync(IBridgeClient bridgeClient, string sessionId,
        int planetId, string buildId, string expectedStateHash, int stateHashVersion = 1, CancellationToken cancellationToken = default,
        [Description("Pause only this exact active ordinary blueprint action; require plannedBlueprintPause=true from the Plugin. Default false cancels future submissions.")] bool pauseOnly = false)
    {
        var result = await bridgeClient.PrepareCancelBlueprintAsync(sessionId, new PrepareCancelBlueprintRequest
        { PlanetId = planetId, BuildId = buildId, ExpectedStateHash = expectedStateHash, StateHashVersion = stateHashVersion, PauseOnly = pauseOnly },
            cancellationToken).ConfigureAwait(false);
        if (result.Success && (pauseOnly ? result.Value?.PlannedBlueprintPause != true : result.Value?.PlannedBlueprintPause == true))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the requested blueprint stop mode; no token is exposed.", false,
                "Use matching Plugin/MCP bytes and fresh progress. Never replay already submitted objects."));
        return ToToolResult(result, "Blueprint stop prepared; built objects are retained.");
    }

    [McpServerTool(Name = "spherewright_commit_cancel_blueprint", Title = "Stop future finite construction submissions",
        ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Commits the exact cancellation or pause plan. Poll the stop action and original action to terminal, then inspect build progress. Retains every submitted prebuild/entity and its material evidence; no demolition/refund/all-world rollback. If continuation is later chosen, fresh prepare the same buildId, never replay its full blueprint.")]
    public static async Task<CallToolResult> CommitCancelBlueprintAsync(IBridgeClient bridgeClient, string sessionId,
        int planetId, string planToken, string idempotencyKey, CancellationToken cancellationToken = default) =>
        ToToolResult(await bridgeClient.CommitCancelBlueprintAsync(sessionId,
            CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey), cancellationToken).ConfigureAwait(false),
            "Cancellation response received; poll both action results and inspect retained objects.");
}
