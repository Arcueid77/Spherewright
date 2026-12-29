using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Celestial;
using Spherewright.Contracts.Diagnostics;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Journals;
using Spherewright.Contracts.Resources;
using Spherewright.Contracts.Sessions;
using Spherewright.Contracts.Testing;
using Spherewright.Mcp.BridgeClient;
using Spherewright.Mcp.Resources;

namespace Spherewright.Mcp.Tools;

[McpServerToolType]
public static partial class SpherewrightTools
{
    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly JsonSerializerOptions FactoryComponentJsonOptions = CreateFactoryComponentJsonOptions();

    private static JsonSerializerOptions CreateFactoryComponentJsonOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(static typeInfo =>
        {
            if (typeInfo.Type != typeof(NativeFactoryComponentObservationSnapshot))
                return;

            var landmarkProperty = typeInfo.Properties.FirstOrDefault(property =>
                string.Equals(property.Name, nameof(NativeFactoryComponentObservationSnapshot.LandmarkMarker),
                    StringComparison.OrdinalIgnoreCase));
            if (landmarkProperty is not null)
                landmarkProperty.ShouldSerialize = static (_, value) => value is not null;
        });

        return new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            TypeInfoResolver = resolver,
        };
    }

    [McpServerTool(
        Name = "spherewright_get_status",
        Title = "Get Spherewright status",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns the authenticated local Spherewright bridge, plugin, protocol, game-version, trial admission, and write-health status. If gameVersionStatus is blocked, show compatibilityNotice to the user. If trialPrompt is present, ask the user now in their language, then wait. Only explicit consent for this exact build permits spherewright_decide_game_version_trial. Read the advertised opening and core-operation Agent playbook before the first gameplay action, including after new-world creation. This tool never reads save contents or changes the game.")]
    public static async Task<CallToolResult> GetStatusAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken)
    {
        var result = await bridgeClient.GetBridgeStatusAsync(cancellationToken).ConfigureAwait(false);
        return StatusResult(result);
    }

    [McpServerTool(
        Name = "spherewright_decide_game_version_trial",
        Title = "Approve or revoke a trial of this exact DSP build",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Changes only the local version approval in BepInEx, immediately. Use approve only after asking trialPrompt in the user's language and receiving an explicit yes for that build. On refusal or silence do nothing. Use revoke only on explicit request. No write permission, format approval or save migration. Check returned status before gameplay.")]
    public static async Task<CallToolResult> DecideGameVersionTrialAsync(
        IBridgeClient bridgeClient,
        [Description("Exact four-part DSP gameVersion from the current status.")] string gameVersion,
        [Description("approve or revoke.")] string decision,
        [Description("Fresh single-use trialDecisionToken from the same status. Never show the token to the user.")] string trialDecisionToken,
        [Description("True only for the user's explicit decision in this conversation.")] bool userConfirmedInConversation,
        CancellationToken cancellationToken)
    {
        if (!userConfirmedInConversation)
            return StatusResult(BridgeCallResult<BridgeStatus>.Failed(BridgeError.Create(
                BridgeErrorCodes.UserConfirmationRequired, "Explicit confirmation is required.",
                false, "Ask the user and wait for an answer.")));

        var result = await bridgeClient.DecideGameVersionTrialAsync(new GameVersionTrialRequest
        {
            GameVersion = gameVersion,
            Decision = decision,
            TrialDecisionToken = trialDecisionToken,
            UserConfirmedInConversation = userConfirmedInConversation,
        }, cancellationToken).ConfigureAwait(false);
        return StatusResult(result, revoked: result.Success && decision == "revoke");
    }

    private static CallToolResult StatusResult(BridgeCallResult<BridgeStatus> result, bool revoked = false)
    {
        var question = result.Value?.TrialPrompt;
        var instruction = !result.Success ? result.Error?.Recovery
            : revoked ? "Trial revoked. Stop gameplay. Do not ask again unless the user wants to try this version."
            : question is null ? null
            : "Ask the user now in their language and wait for an explicit yes before calling spherewright_decide_game_version_trial with decision=approve. If declined, stop. " + question;
        var payload = new SpherewrightStatusToolResult
        {
            Success = result.Success,
            Status = result.Value,
            Error = result.Error,
            AgentPlaybookResourceUri = AgentPlaybookResources.OpeningMovementUri,
            RecommendedFirstStep = instruction ?? (result.Value?.GameVersionStatus == "blocked"
                ? result.Value.CompatibilityNotice ?? "Check the local Spherewright log before continuing."
                : "Read the opening and core-operation Agent playbook MCP resource before the first gameplay action."),
        };
        var text = result.Success
            ? instruction ?? result.Value?.CompatibilityNotice ?? "Spherewright bridge is connected."
            : $"{result.Error!.Code}: {result.Error.Message} Recovery: {result.Error.Recovery}";

        return new CallToolResult
        {
            IsError = !result.Success,
            StructuredContent = JsonSerializer.SerializeToElement(payload, JsonOptions),
            Content = new List<ContentBlock>
            {
                new TextContentBlock { Text = text },
            },
        };
    }

    [McpServerTool(
        Name = "spherewright_get_session_state",
        Title = "Get Spherewright session state",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns a privacy-gated game-session snapshot. For a supported owned world, performance contains the game's smoothed frame/update counters and configured FPS/vSync setting; unavailable values are null and do not prove wall-clock production or a frame-time bound. This read never changes game timing or settings. Before the first gameplay action in a session, read MCP resource spherewright://agent/playbooks/opening-movement-v1. At the main menu, gameLoaded=false is expected before protected resume. restartResumeAvailable advertises a stored ticket, not unexpired authority or final native menu readiness: fresh prepare_resume_owned_game checks both. For an expired healthy primary use only the documented reauthorize_expired_primary disclosure and subsequent confirmation flow, never edit expiry. Do not wait for a loaded world before calling prepare. Save, planet, and factory metadata are returned only for an owned world.")]
    public static async Task<CallToolResult> GetSessionStateAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken)
    {
        var result = await bridgeClient.GetSessionStateAsync(cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Spherewright session state is available.");
    }

    [McpServerTool(
        Name = "spherewright_get_player_state",
        Title = "Get player state in the owned ordinary world",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns stateHash plus workPlayerStateHash for ordinary build, handcraft and warehouse transfer. Returns a main-thread snapshot of position, movement, mecha energy, inventory, handcraft queue, construction drones, autoManageResearchItems and mechaResearchItemBuffer (research points, whole items and remainder points). constructionDrones.working counts all alive non-idle drones, not unfinished buildings; a successful build terminal must not be replayed because this count is still positive. Use bounded read-only readiness checks before the next operation. Compare research buffers with retained inventory and fresh progression when reconciling native research material returns; a backpack increase alone is not a new transfer or production event. It refuses unowned sessions.")]
    public static async Task<CallToolResult> GetPlayerStateAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Current local planet ID returned by spherewright_get_session_state.")] int planetId,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default,
        [Description("Set false for a smaller read without nativePhysics. Ordinary action digests are unchanged.")] bool includeNativePhysics = true,
        [Description("Optional read of up to 64 landed item piles within (0, 100] metres of the local player. Zero omits piles.")] float groundItemRadius = 0)
    {
        if (!(groundItemRadius >= 0 && groundItemRadius <= 100))
            return InvalidSurvey("groundItemRadius must be between 0 and 100 metres.");
        var result = await bridgeClient.GetPlayerStateAsync(
            sessionId,
            new LocalPlanetRequest { PlanetId = planetId, IncludeNativePhysics = includeNativePhysics, GroundItemRadius = groundItemRadius },
            cancellationToken).ConfigureAwait(false);
        if (result.Success && groundItemRadius > 0 && result.Value?.GroundItems?.Radius != groundItemRadius)
            return InvalidSurvey("The Plugin did not confirm the requested ground item survey.");
        return ToToolResult(result, "Player snapshot captured from the owned ordinary world.");
    }

    [McpServerTool(
        Name = "spherewright_get_progression_state",
        Title = "Get technology progression in the owned ordinary world",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns current technology, research queue, hash progress, requirements, prerequisites and unlock states. nativeTechnologyCatalog lists bounded native prototype IDs independently of save-state rows; require coverageComplete=true before claiming full prototype coverage. hasSaveState=false is unknown save progress, never unlocked or excluded by default; null/missing catalog is unavailable. completionItemRewards is bounded native completion metadata, not a delivery receipt: null/missing means unknown; an empty list means observed no rewards. Reconcile actual before/after inventory, capacity, unlockTick and action boundaries before attributing a gain. Never replay a completed action or count rewards as handcraft/production; read the Agent playbook for research inventory accounting.")]
    public static async Task<CallToolResult> GetProgressionStateAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Current local planet ID returned by spherewright_get_session_state.")] int planetId,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.GetProgressionStateAsync(
            sessionId,
            new LocalPlanetRequest { PlanetId = planetId },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Technology progression captured from the owned ordinary world.");
    }

    [McpServerTool(
        Name = "spherewright_get_gameplay_journal",
        Title = "Get the per-save first-event gameplay journal",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns the protected journal for the current owned save: first manual and production-line output per item are tracked independently, as are first technology and upgrade selections, with wall-clock and in-save game times. For attached_existing_save with historicalCoverageComplete=false, an absent first-event entry is not proof that the item was never made: historical seeds suppress later repeats without backfilling timestamps. Verify durableThroughSequence and persistence health; prove a craft from its terminal and materials, not an expected Journal increment. Never replay a completed craft because its first-event entry is absent.")]
    public static async Task<CallToolResult> GetGameplayJournalAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.GetGameplayJournalAsync(sessionId, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Per-save first-event gameplay journal captured.");
    }

    [McpServerTool(
        Name = "spherewright_get_local_star_system",
        Title = "Get planets in the current star system",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns the current star's planets, live distances, non-generating theme-based potential resources, and stable planet identity. It does not generate or inspect unvisited factories.")]
    public static async Task<CallToolResult> GetLocalStarSystemAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.GetLocalStarSystemAsync(
            sessionId,
            new LocalPlanetRequest { PlanetId = planetId },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Current-star planet catalog captured without generating unvisited factories.");
    }

    [McpServerTool(
        Name = "spherewright_get_recipe_catalog",
        Title = "Get runtime items, recipes, and first-red-matrix dependencies",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns current LDB item and recipe identities, unlock state, inputs and outputs, plus a deterministic runtime dependency graph rooted at the first red matrix. Native item/recipe coverage separately reports declared and captured counts, lookup identity verification and coverage issues; null is unknown and complete prototype coverage is not proof of production, use or non-Dark-Fog classification. Item fuelHeatValueJoules/fuelType and nullable acceptedAsMechaFuel use the same current native eligibility as normal refuel preparation: fuels are not limited to names containing fuel rod. Null is unknown. Item heat is not burn-rate, movement-range or automatic-supply proof; acquire a real stack and use fresh prepare_refuel/commit_refuel with the native exact transfer count.")]
    public static async Task<CallToolResult> GetRecipeCatalogAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Current local planet ID returned by spherewright_get_session_state.")] int planetId,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.GetRecipeCatalogAsync(
            sessionId,
            new LocalPlanetRequest { PlanetId = planetId },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Runtime recipe catalog and red-matrix dependency graph captured.");
    }

    [McpServerTool(
        Name = "spherewright_list_resource_nodes",
        Title = "List resource nodes in the owned ordinary world",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Lists an immutable bounded snapshot of local veins and hand-harvestable vegetation. Vegetation yield counts use the live plant and runtime prototype and describe each successful roll. The opaque cursor is bound to session, planet, filters, page size, and expiry.")]
    public static async Task<CallToolResult> ListResourceNodesAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Current local planet ID returned by spherewright_get_session_state.")] int planetId,
        [Description("Optional kind: vein or vegetation. Use vein-group for a separate read-only page of native veinGroups with unit directions. Groups support resourceType only.")] string kind = "",
        [Description("Optional runtime resource type such as Iron, Copper, Oil, Tree, or Stone.")] string resourceType = "",
        [Description("Optional yielded item ID; use zero for no item filter.")] int productItemId = 0,
        [Description("Page size from 1 through 100.")] int limit = 50,
        [Description("Opaque continuation cursor, or empty to create a new snapshot.")] string cursor = "",
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default,
        [Description("Local search centre X. Supply all three coordinates and radius together.")] float? centerX = null,
        float? centerY = null, float? centerZ = null,
        [Description("Planet-local straight-line radius in metres, greater than zero and at most 1000. Repeat the same area with a cursor.")] float? radius = null,
        [Description("Return short survey rows. Inspect an individual object for current action hashes.")] bool compact = false)
    {
        LocalSearchArea? area = null;
        if (centerX.HasValue || centerY.HasValue || centerZ.HasValue || radius.HasValue)
        {
            area = new LocalSearchArea { CenterX = centerX, CenterY = centerY, CenterZ = centerZ, Radius = radius };
            if (!area.IsValid()) return InvalidSurvey("Supply all three finite local coordinates and a radius in (0, 1000] metres.");
        }
        var result = await bridgeClient.ListResourceNodesAsync(
            sessionId,
            new ListResourceNodesRequest
            {
                Compact = compact,
                PlanetId = planetId,
                Area = area,
                Kind = string.IsNullOrWhiteSpace(kind) ? null : kind,
                ResourceType = string.IsNullOrWhiteSpace(resourceType) ? null : resourceType,
                ProductItemId = productItemId > 0 ? productItemId : null,
                Limit = limit,
                Cursor = string.IsNullOrWhiteSpace(cursor) ? null : cursor,
            },
            cancellationToken).ConfigureAwait(false);
        if (result.Success && result.Value is { } page)
        {
            if (string.Equals(kind?.Trim(), ResourceNodeKinds.VeinGroup, StringComparison.OrdinalIgnoreCase))
                return page.VeinGroups is null ? InvalidSurvey("The Plugin did not confirm a vein-group survey.")
                    : ToToolResult(result, "Native groups observed. Inspect individual veins for actions.");
            if (page.Area?.FilterKey() != area?.FilterKey())
                return InvalidSurvey("The Plugin did not confirm the requested survey filters. Use matching Plugin and MCP builds.");
            if (compact)
                return ToToolResult(BridgeCallResult<object>.Succeeded(new
                {
                    page.SessionId, page.PlanetId, page.CapturedAtGameTick, page.SnapshotId,
                    page.SnapshotExpiresAtUtc, page.NextCursor, page.Area, Compact = true,
                    Nodes = page.CompactNodes ?? page.Nodes.Select(CompactResourceNode.From).ToList()
                }), "Compact survey page. Inspect individual objects to obtain action hashes.");
        }
        return ToToolResult(result, "Resource-node page captured from one immutable owned-world snapshot.");
    }

    [McpServerTool(
        Name = "spherewright_inspect_resource_node",
        Title = "Inspect a live resource node",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Re-reads one live vein or vegetation object on Unity's main thread; it does not rely on a prior list snapshot.")]
    public static async Task<CallToolResult> InspectResourceNodeAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Current local planet ID returned by spherewright_get_session_state.")] int planetId,
        [Description("Resource kind returned by spherewright_list_resource_nodes.")] string kind,
        [Description("Node ID returned by spherewright_list_resource_nodes.")] int nodeId,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.InspectResourceNodeAsync(
            sessionId,
            new InspectResourceNodeRequest { PlanetId = planetId, Kind = kind, NodeId = nodeId },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Live resource node captured from the owned ordinary world.");
    }

    [McpServerTool(
        Name = "spherewright_list_factory_entities",
        Title = "List built entities and prebuilds",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Lists an immutable bounded snapshot of built factory entities and legal prebuilds, including component identity, position, recipe, buffers, connections, and power state where applicable. Use componentKind=station for detailed logistics-station state, and componentKind=lab for matrix production/research; assembler-only results do not include labs. Finish the same filtered snapshot's pages before claiming absence. Buffer units matter: power-generation-current-tick is joules_per_tick, never fuel inventory, even if an older Plugin labels it items; unitsPerItem=0 means no item conversion. For power-generator entities the current reader does not populate isWorking; isWorking=false is not authoritative evidence of a stopped generator. Optional tankFluidCount reports identity-verified total fluid items including zero; null/missing is unknown. Empty tank buffers alone are not zero; the scalar and positive tank-fluid buffer are the same stock, not additive. Belt cargo is not observed in buffers; an empty belt buffers list does not prove an empty belt. List snapshots omit beltCargo: use inspect_factory_entity for that bounded local observation. Trace actual directed/reciprocal endpoints and observed device buffers/Overseer rates instead.")]
    public static async Task<CallToolResult> ListFactoryEntitiesAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Current local planet ID returned by spherewright_get_session_state.")] int planetId,
        [Description("Optional object kind: entity or prebuild.")] string objectKind = "",
        [Description("Optional component kind such as miner, assembler, lab, inserter, belt, storage, station, or power-generator.")] string componentKind = "",
        [Description("Optional exact building item ID; use zero for no item filter.")] int itemId = 0,
        [Description("Page size from 1 through 100.")] int limit = 50,
        [Description("Opaque continuation cursor, or empty to create a new snapshot.")] string cursor = "",
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default,
        [Description("Local search centre X. Supply all three coordinates and radius together.")] float? centerX = null,
        float? centerY = null, float? centerZ = null,
        [Description("Planet-local straight-line radius in metres, greater than zero and at most 1000. Repeat the same area with a cursor.")] float? radius = null,
        [Description("Return short survey rows. Inspect an individual object for current action hashes.")] bool compact = false,
        [Description("Only built objects with a nonzero DSP warning sign or an uncovered power consumer.")] bool warningsOnly = false,
        [Description("Separate local view: production (pass itemId for selectedItemStock and selectedItemRateEstimate from connected devices, null means unknown, reference rates are estimates, nativeUiCache may be stale), belt-lines (up to 8 paths per page), or prebuild-count. Omit entity filters.")] string view = "",
        [Description("Wait for at most this many live prebuilds on the local planet. Implies prebuild-count.")] int? waitForPrebuildCountAtMost = null,
        [Description("Bounded extra wait for the prebuild threshold, 0 to 5000 ms.")] int waitMilliseconds = 0)
    {
        LocalSearchArea? area = null;
        if (centerX.HasValue || centerY.HasValue || centerZ.HasValue || radius.HasValue)
        {
            area = new LocalSearchArea { CenterX = centerX, CenterY = centerY, CenterZ = centerZ, Radius = radius };
            if (!area.IsValid()) return InvalidSurvey("Supply all three finite local coordinates and a radius in (0, 1000] metres.");
        }
        if (waitForPrebuildCountAtMost.HasValue && string.IsNullOrWhiteSpace(view)) view = FactoryViews.PrebuildCount;
        var request = new ListFactoryEntitiesRequest
        {
            View = string.IsNullOrWhiteSpace(view) ? null : view.Trim(),
            Compact = compact,
            PlanetId = planetId,
            Area = area,
            WarningsOnly = warningsOnly,
            ObjectKind = string.IsNullOrWhiteSpace(objectKind) ? null : objectKind,
            ComponentKind = string.IsNullOrWhiteSpace(componentKind) ? null : componentKind,
            ItemId = itemId > 0 ? itemId : null,
            Limit = limit,
            Cursor = string.IsNullOrWhiteSpace(cursor) ? null : cursor,
        };
        if ((request.View is not null && !FactoryViews.Valid(request))
            || waitMilliseconds is < 0 or > 5000 || waitForPrebuildCountAtMost < 0
            || (waitForPrebuildCountAtMost.HasValue && request.View != FactoryViews.PrebuildCount)
            || (waitMilliseconds > 0 && !waitForPrebuildCountAtMost.HasValue))
            return InvalidSurvey("Use a separate view without entity filters. Wait requires a nonnegative prebuild threshold and 0..5000 ms.");
        var result = await bridgeClient.ListFactoryEntitiesAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        bool ValidCount(ListFactoryEntitiesResult? r) => r is { View: FactoryViews.PrebuildCount, PrebuildCount: >= 0 }
            && r.SessionId == sessionId && r.PlanetId == planetId;
        if (waitMilliseconds > 0)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(waitMilliseconds);
            try
            {
                while (result.Success && ValidCount(result.Value) && result.Value!.PrebuildCount > waitForPrebuildCountAtMost)
                {
                    await Task.Delay(150, deadline.Token).ConfigureAwait(false);
                    result = await bridgeClient.ListFactoryEntitiesAsync(sessionId, request, deadline.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
            {
                // Preserve the last observation without asserting completion.
            }
        }
        if (result.Success && result.Value is { } page)
        {
            if (request.View != page.View || (page.View == FactoryViews.Production && page.Production is null)
                || (page.View == FactoryViews.BeltLines && page.BeltLines is null)
                || (page.View == FactoryViews.PrebuildCount && !ValidCount(page)))
                return InvalidSurvey("The Plugin did not confirm this factory view. Use matching builds.");
            if (page.View == FactoryViews.PrebuildCount)
                return ToToolResult(BridgeCallResult<object>.Succeeded(new
                {
                    page.SessionId, page.PlanetId, page.CapturedAtGameTick, page.PrebuildCount,
                    Threshold = waitForPrebuildCountAtMost,
                    ThresholdMet = waitForPrebuildCountAtMost.HasValue ? page.PrebuildCount <= waitForPrebuildCountAtMost : (bool?)null,
                }), "Latest local live prebuild count. Check thresholdMet before continuing.");
            if (page.View is not null)
                return ToToolResult(result, "Local survey only. UI caches can be stale. Belt cargo is sampled at each line's own tick.");
            if (page.Area?.FilterKey() != area?.FilterKey() || page.WarningsOnly != warningsOnly)
                return InvalidSurvey("The Plugin did not confirm the requested survey filters. Use matching Plugin and MCP builds.");
            if (compact)
                return ToToolResult(BridgeCallResult<object>.Succeeded(new
                {
                    page.SessionId, page.PlanetId, page.CapturedAtGameTick, page.SnapshotId,
                    page.SnapshotExpiresAtUtc, page.NextCursor, page.Area, page.WarningsOnly, Compact = true,
                    Entities = page.CompactEntities ?? page.Entities.Select(CompactFactoryEntity.From).ToList()
                }), "Compact survey page. Inspect individual objects to obtain action hashes.");
        }
        return ToToolResult(result, "Factory-object page captured from one immutable owned-world snapshot.");
    }

    [McpServerTool(
        Name = "spherewright_inspect_factory_entity",
        Title = "Inspect a live built entity or prebuild",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Re-reads one built entity (positive objectId) or prebuild (negative objectId) on Unity's main thread. planetId may name the current local planet or an already-created, identity-verified simulation-resident factory in the current owned star system, even when its display is unloaded. Without ownedRemoteLogisticsStation, other stars fail closed. The explicit ownedRemoteLogisticsStation=true exception selects only one already-known positive logistics-station entity in an exact existing owned resident factory, including another star; it rejects geometry/material cuts and grants no remote writes. Unavailable simulation pools and inconsistent factory identities remain unavailable. This read does not create or load factories. All normal-action prepare/commit paths remain restricted to the current local planet. Completed station entities include detailed logisticsStation state and independent live/configuration hashes. A power-generation-current-tick buffer is joules_per_tick, never fuel inventory; zero does not prove empty fuel. Optional detail-only fuelPowerState copies ordinary thermal/fusion fuel stock and residual loaded heat separately: bufferedFuelCount is items, loadedFuelEnergyJoules is energy, not extra fuel items. Buffered and loaded fuel IDs may differ. Null/unavailable is unknown; an observed zero buffer can still have loaded heat. Capacity and generation are J/t, not burn or sustained supply. Lists omit this metadata. Explicit material cuts include validated thermal/fusion fuelPowerState at the cut tick; buffered fuel items and residual loaded heat remain separate from generation in J/t. Action hashes remain unchanged. For power-generator entities the current reader does not populate isWorking; isWorking=false is not authoritative evidence of a stopped generator. Optional silo detail observes ordinary2312 stock/item1503, raw cycles, animation (never a launch receipt), bounded existing rockets/target nodes and resident-star silo coverage. Incomplete coverage leaves aggregate counts null. It creates no sphere/layer/node or rocket. Optional tankFluidCount reports identity-verified total fluid items including zero; null/missing is unknown. Empty tank buffers alone are not zero; the scalar and positive tank-fluid buffer are the same stock, not additive. Belt cargo is not observed in buffers: use the separate detail-only beltCargo object. state=observed reports unique stacks touching only this belt segment at one game tick; unavailable/null is unknown, never zero. The read is bounded to 512 segment cells, with explicit reasons for unobserved seams or invalid references. Adjacent observations can include the same stack: do not sum them, infer flow from a single sample, or use these counts as an upgrade-preservation proof. Optional beltCargo.rearPickup identifies only the aligned native pickup packet when this segment ends an open path. no_aligned_packet does not mean an empty belt; not_applicable/unavailable/null is no queue-head evidence. Aggregated items are not queue order. Compare fresh reciprocal station input and needs/capacity before inferring mixed-input blockage, never call a single snapshot proof of sustained deadlock or clear stock to manufacture throughput. Optional detail-only sorterEndpoints exposes at most16 native slot world positions/outward directions with occupancy, or4 belt virtual orientations. Virtual slot=-1 has unknown physical occupancy, not a free-slot promise. Plan from slot geometry, not building centers; an observed endpoint is not a placement approval. Missing/unavailable geometry is unknown. Lists omit this geometry; existing action/endpoint hashes do not bind either optional observation. Follow bounded directed/reciprocal connections to real consumers; an unfinished trace is not proof that no consumer exists.")]
    public static async Task<CallToolResult> InspectFactoryEntityAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Current local planet ID, or an already-created identity-verified owned resident factory in the current star. With ownedRemoteLogisticsStation=true only, an already-known exact owned station factory may be in another star; this grants no load/create or remote write scope.")] int planetId,
        [Description("Required nonzero positive built entity ID or negative prebuild ID in that exact factory. The Bridge field is objectId, not entityId; for any remote read, use an already-known native object ID. This read does not load or enumerate another factory, and a missing ID never proves absence.")] int objectId,
        [Description("Optional explicit material cut: at most256 unique positive built-object IDs in the requested factory. Omit for the ordinary single-object read. Captures selected item stock and each selected belt's ENTIRE native cargo path once at the same game tick, at most64 paths / 32768 total cells / 4096 path members. Station stock is logisticsStation.storageSlots.count, excluding orders. Ordinary thermal/fusion stock is fuelPowerState.bufferedFuelCount; loadedFuelEnergyJoules is separate residual heat. Do not add power-generation-current-tick buffers to item stock. No traversal or automatic selection. Require materialInventoryCut.state=observed; missing/unavailable is unknown, not zero. Inspect all returned path members: counts may include belts outside the selection; never prorate or sum again per belt. A stock cut is not production, flow, source allocation or sustained supply.")] int[]? materialInventoryObjectIds = null,
        [Description("Optional READ-ONLY local-planet geometry cut: at most256 explicitly selected built/prebuild IDs and64 terrain points. Returns actual native poses, world collision bounds, complete selected connections, terrain rays and ground/layer0..3 native snap positions at one tick, bound to a whole static factory/configuration/terrain hash. Optional nativeBeltSegments accepts at most16 explicit free-to-free native_grid or native_elevated_grid spans, each1.5..30m, at most64 complete points per span /1024 total. It requires expectedFactoryGeometryHash and previously observed exact snapped endpoints/layers. Returns the ordinary generator's complete points and maximum slope BEFORE occupancy or native build-condition checks; NativeConditionsChecked=false, executable=false, no token, action, prebuild or qualification. Use these points for offline batch screening, never a geodesic estimate as grid evidence. Missing geometry is unavailable, never clear space; non-box bounds are conservative enclosures. No automatic traversal, selection, route search or placement approval. Remote same-star geometry is unsupported. Require the matching geometryCut echo; mixed cohorts fail closed.")] FactoryGeometryReadRequest? geometry = null,
        [Description("Optional READ-ONLY exact owned simulation-resident logistics station, including another star. Requires an already-known positive station objectId and an existing identity-verified owned factory. No factory load/create, geometry or material cut, traversal, scan or remote write scope. Detail-only activeVessels copies at most32 Native active carriers with complete/truncated/unknown coverage. A compressed array index is not shipIndex; ownerGId/shipIndex/gene identify only finite-window dispatch observations. Direction is away from/back to owner; t is stage-local, not route progress or ETA. Carrier motion, one arrival, or cargo0 does not prove delivery or sustained cycles.")] bool ownedRemoteLogisticsStation = false,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        if (ownedRemoteLogisticsStation && (objectId <= 0 || geometry is not null || materialInventoryObjectIds?.Length > 0))
            return ToToolResult(BridgeCallResult<FactoryEntitySnapshot>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, "Owned remote station reads require one positive station entity without geometry/material selections.", false,
                "Use the already-known exact owned station identity; no traversal or remote selection is performed.")),
                "No owned remote station captured.");
        var geometryError = Spherewright.Bridge.Core.Factory.FactoryGeometryReadPolicy.ValidateRequest(geometry);
        if (geometryError is not null)
            return ToToolResult(BridgeCallResult<FactoryEntitySnapshot>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, geometryError, false,
                "Use bounded explicit local object IDs and finite terrain positions.")), "No geometry cut captured.");
        var result = await bridgeClient.InspectFactoryEntityAsync(
            sessionId,
            new InspectFactoryEntityRequest
            { PlanetId = planetId, ObjectId = objectId, MaterialInventoryObjectIds = materialInventoryObjectIds?.ToList() ?? new List<int>(), Geometry = geometry,
                OwnedRemoteLogisticsStation = ownedRemoteLogisticsStation },
            cancellationToken).ConfigureAwait(false);
        if (ownedRemoteLogisticsStation && result.Success && (result.Value?.PlanetId != planetId || result.Value.ObjectId != objectId
            || result.Value.ObjectKind != FactoryObjectKinds.Entity || result.Value.LogisticsStation?.ActiveVessels is null))
            result = BridgeCallResult<FactoryEntitySnapshot>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not confirm the exact read-only owned resident station observation.", false,
                "Use matching Plugin/MCP files; missing vessel coverage is unknown and grants no remote write scope."));
        if (geometry is not null && result.Success
            && !Spherewright.Bridge.Core.Factory.FactoryGeometryReadPolicy.ConfirmsReadOnlyEcho(geometry, result.Value?.GeometryCut, sessionId, planetId))
            result = BridgeCallResult<FactoryEntitySnapshot>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady, "The Plugin did not confirm the exact read-only geometry cut.", false,
                "Use matching Plugin/MCP files; missing or malformed geometry is unknown, never zero or clear space."));
        return ToToolResult(result, "Live factory object captured from the owned ordinary world.");
    }

    [McpServerTool(
        Name = "spherewright_inspect_factory_component",
        Title = "Inspect detail for one native factory component",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns bounded detail-only Native state for one already-created positive entity on the current local planet. It does not enumerate, load, create, or write a factory. This route is separate from spherewright_inspect_factory_entity so the existing entity-inspection response and hashes remain unchanged. This version supports exact item 2030 traffic monitors and item 2401 Native landmark markers; other component types return state=unsupported. Monitor and belt pool IDs are distinct from public factory object IDs: connected detail is returned only after validating monitor EntityData.monitorId, MonitorComponent.id/entityId/targetBeltId, CargoTraffic.GetBeltConnectedToMonitor, BeltComponent.id/entityId, and the target entity's beltId. A raw positive target with a broken or mismatched reference returns state=unavailable, never disconnected. Flow, speed, and total cargo bytes are raw Native values; no physical unit or sustained throughput is inferred. For item 2401, marker detail is observed only when EntityData.markerId resolves in the planet-local marker pool and the same record is registered in the galaxy marker pool with matching component ID, gid, entity, and astro ID. It returns Native position, icon, raw visibility/detail values, and power/offline state, but does not expose user-authored marker text or claim visibility/effect. A normal 2030 placement can select a nearby compatible belt through the Native add-on build callback, but the build request does not identify a target; use fresh detail to verify the actual association. This route only reads current state and never performs placement or connection.")]
    public static async Task<CallToolResult> InspectFactoryComponentAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Current local planet ID returned by spherewright_get_session_state. Remote factories are not accepted.")] int planetId,
        [Description("Exact positive objectId of one already-created entity in the current local factory; prebuild IDs are not accepted.")] int objectId,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.InspectFactoryComponentAsync(
            sessionId,
            new InspectFactoryComponentRequest { PlanetId = planetId, ObjectId = objectId },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Native factory component detail captured from one exact local entity.",
            FactoryComponentJsonOptions);
    }

    [McpServerTool(
        Name = "spherewright_get_power_summary",
        Title = "Get local planet power networks",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns all active local power networks with generation, capacity, demand, served energy, storage, and service ratios from the current runtime. Pure power-node entity network IDs can be null; use fresh consumer/generator membership and this summary. Native tower construction can merge networks: reconcile actual members/topology, never replay a successful build on a caller assertion. Positive generation is not sustained fuel consumption. Instantaneous full service does not prove headroom: compare full-base load plus all remaining planned demand with fresh capacity; do not wait for a favorable capacity spike. Follow the agent playbook's demand and measurement rules.")]
    public static async Task<CallToolResult> GetPowerSummaryAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Current local planet ID returned by spherewright_get_session_state.")] int planetId,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.GetPowerSummaryAsync(
            sessionId,
            new LocalPlanetRequest { PlanetId = planetId },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Power-network summary captured from the owned ordinary world.");
    }

    [McpServerTool(
        Name = "spherewright_get_overseer_production",
        Title = "Get multi-planet production windows",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns a cursor-bound page of all already-created owned factories for up to 64 exact item IDs. Actual rates come from DSP's save-persisted 600-game-tick automatic production and consumption window; this is not an interval ledger, so do not sum overlapping or gapped windows as full-interval conservation, and keep inventory intervals separate. A below-target conservative lower bound is inconclusive, not proof of insufficient actual inflow. Read the Agent playbook before declaring a supply failure. A stopped and fully powered non-extractor with known zero production and a full native output buffer may report output_blocked even when its cycle exceeds the ready window; other diagnoses retain the complete-cycle requirement. The output_buffer_capacity evidence is the next-batch admission threshold, not physical storage capacity: a two-output assembly can already block at 19. An absent finding is not proof of sustainable supply. Theoretical output capacity is independently recomputed from identity-bound current runtime components. Supported assemblers, matrix labs, and resource extractors report bounded findings for material shortage, full output buffers, insufficient power, and exhausted veins; material shortages recursively follow item-admitting physical cargo paths and can cross an exact demand/supply station route into a producer behind the supply station's input belt. Physically proven logistics routes use a protected per-save game-tick window: active or warming shipments do not become shortages, while a truly missing consumer input with a positive demand reservation, available source inventory, a nonempty fleet, and 600 continuous ticks without carrier/order/delivery progress produces only a suspected logistics stall. Refilled input resets the stagnant baseline.")]
    public static async Task<CallToolResult> GetOverseerProductionAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("One to 64 unique positive runtime item IDs. Resend the identical IDs with a cursor.")] int[] itemIds,
        [Description("Number of planets per page, from 1 to 16; zero uses the default of 8.")] int limit = 0,
        [Description("Opaque nextCursor from the preceding page, or empty for a fresh snapshot.")] string cursor = "",
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.GetOverseerProductionAsync(
            sessionId,
            new GetOverseerProductionRequest
            {
                ItemIds = (itemIds ?? Array.Empty<int>()).ToList(),
                Limit = limit,
                Cursor = string.IsNullOrWhiteSpace(cursor) ? null : cursor,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Save-persisted multi-planet production window captured from the owned ordinary world.");
    }

    [McpServerTool(
        Name = "spherewright_get_overseer_summary",
        Title = "Get multi-planet operations summary",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns one cursor-bound snapshot page containing per-planet power networks and logistics aggregates for every already-created owned factory, plus one global current-research summary. It does not create or load remote factories.")]
    public static async Task<CallToolResult> GetOverseerSummaryAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Number of planets per page, from 1 to 16; zero uses the default of 8.")] int limit = 0,
        [Description("Opaque nextCursor from the preceding page, or empty for a fresh snapshot.")] string cursor = "",
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.GetOverseerSummaryAsync(
            sessionId,
            new GetOverseerSummaryRequest
            {
                Limit = limit,
                Cursor = string.IsNullOrWhiteSpace(cursor) ? null : cursor,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Multi-planet power, logistics, and research summary captured from the owned ordinary world.");
    }

    [McpServerTool(
        Name = "spherewright_get_overseer_diagnostic_bundle",
        Title = "Get a same-tick Overseer diagnostic bundle",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns one cursor-bound, same-game-tick diagnostic bundle that joins bounded production rates and root-cause findings with per-planet power and logistics summaries plus global research. A stocked_logistics_boundary retains consumer shortage and aggregate source inventory without claiming dispatch failure or an upstream producer cause. The public allowlist schema excludes save identity, filesystem paths, auth credentials, and action plan credentials. It does not create or load remote factories.")]
    public static async Task<CallToolResult> GetOverseerDiagnosticBundleAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("One to 64 unique positive runtime item IDs. Resend the identical IDs with a cursor.")] int[] itemIds,
        [Description("Number of planets per page, from 1 to 16; zero uses the default of 8.")] int limit = 0,
        [Description("Opaque nextCursor from the preceding page, or empty for a fresh snapshot.")] string cursor = "",
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.GetOverseerDiagnosticBundleAsync(
            sessionId,
            new GetOverseerDiagnosticBundleRequest
            {
                ItemIds = (itemIds ?? Array.Empty<int>()).ToList(),
                Limit = limit,
                Cursor = string.IsNullOrWhiteSpace(cursor) ? null : cursor,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Same-tick multi-planet Overseer diagnostic bundle captured from the owned ordinary world.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_configure_building",
        Title = "Prepare a Native configuration or Dyson structure",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("The reverse-belt-path mode binds one exact empty independent2001 path connected to one piler, at most64 belts/4096 cells and cargo-free ordinary sorters. Require beltPathReversal. Native UIBeltWindow.OnReverseButtonClick preserves the existing belt entities and package stock while reversing direction. Other piler layers remain protected. Re-reads one exact built device for a production recipe, matrix-research mode, sorter filter, storage-capacity, station storage slot/output selector/charge setting without changing it. Storage-capacity selects one ordinary2101/2102 warehouse layer or the parent selected through its distributor and binds a fresh storageCapacityStateHash for set-bans or live filters, or a full stateHash for strict filter operations. Require nativeStorageConfiguration with the selected/target identities and protected stack. Supported storageOperation is set-bans (storageBannedGridCount is DISABLED final grids, 0 restores all), lock-occupied, filter-empty-or-matching (filterItemId), or clear-filters. Non-ban operations use storageBannedGridCount=-1. These native UI operations preserve all inventory and do not clear occupied grids or prove throughput; inspect plannedStorageConfiguration. Public buffers omit empty grids, so their offsets are NOT grid indices. filter0 does not prove an empty grid; lock-occupied does not reserve empty grids. Live delivery can occupy space between operations; storage_configuration_unchanged is not proof of a reservation. Read the agent playbook for bounded input guarding, normal transfer and capacity restoration; never repeatedly drain stock or relax filter-operation proofs. Sorter mode uses configurationStateHash including carried cargo: cargo-free sorters and ordinary2011/2012 unidirectional sorters in Inserting are supported. Existing cargo is preserved and still goes to the SAME destination; a new filter only governs future pickups and cannot clear a jam. Sorter configuration uses a request-bound expectedStateHash; neither the sorter-build echo plannedSorterFilterItemId nor nullable targetObjectId is required here. Keep the exact approved request, commit its fresh token once, poll the same action and verify the sorter/endpoints/inventory; missing build echoes never justify replay. Station modes bind their separate configuration hash and never clear, replace, or fill station inventory. An Output selector can be changed when the connected port has no pending cargo; cargo already on the belt remains and follows the existing route.")]
    public static async Task<CallToolResult> PrepareConfigureBuildingAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        int entityId,
        int recipeId,
        [Description("For enable-session-vsync or disable-session-vsync use the fresh owned get_session_state.performance.configurationStateHash. For mode=sorter-filter use the inspected root configurationStateHash, NOT stateHash, despite this parameter's name. For mode=storage-capacity with set-bans prefer the inspected storageCapacityStateHash. For filters use full stateHash for strict occupancy or storageCapacityStateHash for live contents with identical planned filters. For ray-receiver-photon or ray-receiver-electricity use the inspected rayReceiver.modeStateHash. For mode=dyson-structure use get_dyson_state.designStateHash from the exact selected layer. For mode=dyson-swarm-orbit use the complete get_dyson_state.swarmOrbits.stateHash. Follow the documented hash domain for each other mode.")]
        string expectedFactoryStateHash,
        [Description("splitter-priority, open-tank-input, close-tank-input, open-tank-output, close-tank-output (one valve with recipeId=0 and stack.stateHash), production, research, sorter-filter, storage-capacity, logistics-station-storage, logistics-station-belt, logistics-station-charge, logistics-station-delivery, ejector-orbit, ray-receiver-photon, ray-receiver-electricity, power-exchanger-charge, power-exchanger-idle, power-exchanger-discharge, dyson-structure, dyson-swarm-orbit, terrain-foundation, dyson-minimal-receiving-node, enable-mecha-construction-drones, disable-mecha-research-auto-supply, enable-mecha-research-auto-supply, enable-mecha-warper-auto-supply, enable-session-vsync, or disable-session-vsync. The session-vsync modes bind entityId=0, recipeId=0, all other mode parameters at defaults, and the fresh session performance configurationStateHash; require plannedSessionVSyncEnabled. They change only the running Native controller flag, leaving the saved preference, target FPS, and simulation timing untouched. Restore the original flag before loading another save; the override can last until restored or the game process restarts. The logistics-distributor-storage-supply/demand/off modes bind one reachable 2107, its fresh stack.stateHash and an exact filter. An empty Native default changes player mode to None. An unequipped default with an observed empty warehouse can replace its preselected filter when setting supply or demand. A stocked default can switch to storage supply with its existing matching filter when the observed host contains only that item, the courier fleet is empty, auto-replenishment is off and orders are clear. Off uses filterItemId=0. Require plannedDistributorStorageMode. Ray receiver modes require one inspected local2208, recipeId=0, rayReceiver.modeStateHash, an exactly empty product buffer, and all other mode arguments at defaults. Photon mode requires the native photon item unlock. Require plannedRayReceiverMode, then poll the same action and inspect rayReceiverModeReadback; this changes the setting only, not production. Power exchanger modes use one inspected local 2209, recipeId=0, powerExchanger.modeStateHash and all other mode arguments at defaults. Require plannedPowerExchangerMode and its terminal readback, then observe ordinary charging or discharging separately. The warper mode requires entityId=0, recipeId=0, expectedFactoryStateHash=the fresh player stateHash and all other arguments at defaults, an owned grounded idle player and closed journey. It enables the native checkbox without moving items or directly replenishing a partial chamber; nullable plannedMechaWarperAutoSupplyEnabled=true is required from the Plugin. The research supply modes require entityId=0, recipeId=0, expectedFactoryStateHash=the fresh player stateHash, an empty mecha research point buffer and all other arguments at defaults. They toggle the ordinary native backpack research supply setting in a closed-journey home session; factory labs keep researching. Disabling never clears partial research points. For the minimal receiving node use one empty local2312 silo, recipeId=0 and expectedFactoryStateHash=silo.minimalReceivingTarget.configurationStateHash; leave other arguments at defaults. It creates one equatorial planned node on an existing pristine Native layer, never delivered points or rockets. The enable-only mecha mode requires entityId=0, recipeId=0, expectedFactoryStateHash=the fresh player stateHash and all other arguments at defaults. It calls the normal native switch from OFF to ON and can schedule existing ordinary construction/repair; it does not create or instantly build anything. For ejector-orbit use recipeId=0, ejectorOrbitId and the detail ejector.configurationStateHash; leave the other mode parameters at defaults.")]
        string mode = BuildingConfigurationModes.Production,
        int techId = 0,
        int filterItemId = 0,
        int stationStorageIndex = -1,
        int stationBeltSlotIndex = -1,
        int stationBeltStorageIndex = -1,
        int stationItemId = 0,
        int stationMaximumCount = 0,
        string stationLocalLogic = LogisticsStorageLogics.None,
        string stationRemoteLogic = LogisticsStorageLogics.None,
        long stationMaximumChargePowerWatts = 0,
        [Description("Only logistics-station-delivery: Native UI minimum vessel load1..100 percent on one idle interstellar station; recipeId=0 and a fresh expectedStationConfigurationStateHash are required. Inventory, energy, fleet and unrelated configuration stay unchanged by this setting; dispatch and delivery need separate actual evidence.")]
        int stationVesselDeliveryMinimumPercent = -1,
        string expectedStationConfigurationStateHash = "",
        int stateHashVersion = 1,
        string storageOperation = "",
        int storageBannedGridCount = -1,
        [Description("Only mode=ejector-orbit: use an inspected fixed-mode2311 ejector, recipeId=0 and expectedFactoryStateHash=ejector.configurationStateHash. Select one enabled native orbit ID, or0 to stop fixed targeting. Leave all other mode parameters at defaults. The Plugin confirms plannedEjectorOrbit; configuration consumes no sails and is not launch proof. Native supply/power/line of sight still determine actual automatic firing.")]
        int ejectorOrbitId = -1,
        CancellationToken cancellationToken = default,
        [Description("Only mode=dyson-structure, entityId=0 and recipeId=0. Read get_dyson_state for the exact layer and use its designStateHash as expectedFactoryStateHash. Specify one node (layer-local position at the layer radius), frame (two existing node IDs, optional Euler curve), or shell (3..32 unique boundary node IDs in cycle order with existing frames). Native stress, spacing, intersections, closed-face geometry, prototypes and complete topology must pass. previewOnly=true returns exact Native rocket/sail requirements without a token. Require plannedDysonStructure with exact request/cost binding before committing once. Creation plans geometry with zero delivered progress. Launch and power require normal materials and separate observations.")]
        DysonStructureRequest? dysonStructure = null,
        [Description("Only mode=dyson-swarm-orbit, entityId=0 and recipeId=0. Read get_dyson_state.swarmOrbits and use its stateHash as expectedFactoryStateHash. Request one finite radius and inclination/longitude in degrees; Native clamps its radius and computes the exact rotation. previewOnly=true supplies no token. Check plannedDysonSwarmOrbit, then commit once and inspect its original readback. This creates one empty orbit, not sails or launches.")]
        DysonSwarmOrbitRequest? dysonSwarmOrbit = null,
        [Description("Only logistics-station-delivery: Native UI minimum drone load1..100 percent on one non-collector local or interstellar station. Supply this OR stationVesselDeliveryMinimumPercent, never both. Requires fresh expectedStationConfigurationStateHash and an exact plannedStationDroneDeliveryMinimumPercent echo; observed storage, fleet counts and player inventory are preserved immediately. In-flight cargo, dispatch and arrival need separate observation.")]
        int stationDroneDeliveryMinimumPercent = -1,
        [Description("Only terrain-foundation. Give one planet-local surface position, use entityId=0, recipeId=0 and a fresh player stateHash as expectedFactoryStateHash. Other mode arguments stay at defaults. The exact Native snapped tile, one foundation debit, expected soil-pile cost and terrain influence radius are returned in plannedTerrainFoundation. Poll the original commit for terrainFoundationReadback.")]
        Vector3Snapshot? terrainFoundationPosition = null,
        [Description("Only terrain-foundation. Opt in to burying exactly the listed unmined veins. Review plannedTerrainFoundation.affectedVeins and willBury before committing. Default false refuses veins. Every miner slot must be empty before and after placement. Readback also verifies the buried collider height.")]
        bool buryVeins = false,
        [Description("Only mode=splitter-priority. Give BOTH physical slots from the selected layer, 0..3 for an attached input or -1 to clear. Use stack.stateHash and recipeId=0.")]
        int? splitterInputSlot = null,
        [Description("Only mode=splitter-priority. Output slot 0..3 or -1 to clear. Set filterItemId to a product ID on the output priority or zero for no filter.")]
        int? splitterOutputSlot = null)
    {
        var request = new PrepareConfigureBuildingRequest
            {
                PlanetId = planetId,
                EntityId = entityId,
                RecipeId = recipeId,
                Mode = mode,
                TechId = techId,
                FilterItemId = filterItemId,
                StorageOperation = storageOperation,
                StorageBannedGridCount = storageBannedGridCount,
                EjectorOrbitId = ejectorOrbitId,
                StationStorageIndex = stationStorageIndex,
                StationBeltSlotIndex = stationBeltSlotIndex,
                StationBeltStorageIndex = stationBeltStorageIndex,
                StationItemId = stationItemId,
                StationMaximumCount = stationMaximumCount,
                StationLocalLogic = stationLocalLogic,
                StationRemoteLogic = stationRemoteLogic,
                StationMaximumChargePowerWatts = stationMaximumChargePowerWatts,
                StationVesselDeliveryMinimumPercent=stationVesselDeliveryMinimumPercent,
                StationDroneDeliveryMinimumPercent=stationDroneDeliveryMinimumPercent,
                ExpectedStationConfigurationStateHash = expectedStationConfigurationStateHash,
                ExpectedFactoryStateHash = expectedFactoryStateHash,
                StateHashVersion = stateHashVersion,
                DysonStructure = dysonStructure,
                DysonSwarmOrbit = dysonSwarmOrbit,
                SplitterInputSlot = splitterInputSlot,
                SplitterOutputSlot = splitterOutputSlot,
                BuryVeins = buryVeins,
                TerrainFoundationPosition = terrainFoundationPosition,
            };
        if (!SplitterPriorityPolicy.ValidRequest(request))
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, "Choose both physical splitter slots and an optional output filter.", false,
                "Inspect the splitter stack. Use -1 for no priority and 0 for no filter.")), string.Empty);
        if (TerrainFoundationPolicy.ValidateRequest(request) is { } terrainError)
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, terrainError, false, "Use only one local surface position and the fresh player state hash.")), string.Empty);
        var droneModeError = LogisticsStationDeliveryPolicy.ValidateDroneExclusivity(request);
        if (droneModeError is not null)
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, droneModeError, false,
                "Use one exact non-collector station and only one delivery percentage.")), string.Empty);
        var orbitRequestError = mode == BuildingConfigurationModes.DysonSwarmOrbit
            ? Spherewright.Bridge.Core.Celestial.DysonSwarmOrbitPolicy.ValidateRequest(request)
            : dysonSwarmOrbit is not null ? "Swarm orbit parameters require dyson-swarm-orbit mode." : null;
        if (orbitRequestError is not null)
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, orbitRequestError, false,
                "Use one finite swarm orbit request with the current complete swarm state hash.")), string.Empty);
        request.DysonSwarmOrbit = dysonSwarmOrbit?.Copy();
        var dysonRequestError = mode == BuildingConfigurationModes.DysonStructure
            ? Spherewright.Bridge.Core.Celestial.DysonStructurePolicy.ValidateRequest(request)
            : dysonStructure is not null ? "Dyson structure parameters require dyson-structure mode." : null;
        if (dysonRequestError is not null)
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, dysonRequestError, false,
                "Use one exact Dyson structure request with the fresh selected-layer design hash.")), string.Empty);
        request.DysonStructure = dysonStructure?.Copy();
        if (TankValvePolicy.IsMode(mode) && !TankValvePolicy.ValidRequest(request))
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, "Choose only one tank valve and its stack.stateHash.", false,
                "Use the built tank entity ID and recipeId=0.")), string.Empty);
        var result = await bridgeClient.PrepareConfigureBuildingAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        if (mode == BuildingConfigurationModes.SplitterPriority && result.Success && !SplitterPriorityPolicy.Matches(request, result.Value))
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady, "The Plugin did not bind the exact splitter priorities and filter.", false,
                "Use matching Plugin/MCP builds and a fresh inspection.")), string.Empty);
        if (mode == BuildingConfigurationModes.TerrainFoundation && result.Success
            && !TerrainFoundationPolicy.ConfirmsPreparedEcho(sessionId, request, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not confirm the exact Native foundation tile and its cost.", false,
                "Use a coherent Plugin and MCP build with a fresh player observation."));
        if (TankValvePolicy.IsMode(mode) && result.Success
            && (result.Value is not { Prepared: true, ActionKind: NormalActionKinds.ConfigureBuilding }
                || result.Value.TargetObjectId != entityId || result.Value.PlannedTankValveMode != mode
                || result.Value.PlannedTankStackHash != expectedFactoryStateHash))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the selected tank, stack and valve.", false,
                "Use matching Plugin/MCP builds and a fresh tank inspection."));
        if (mode == BuildingConfigurationModes.DysonSwarmOrbit && result.Success
            && !Spherewright.Bridge.Core.Celestial.DysonSwarmOrbitPolicy.ConfirmsPreparedEcho(sessionId, request, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact Native swarm orbit design and preview mode.", false,
                "Use coherent Plugin/MCP files and a fresh complete swarm observation."));
        if (mode == BuildingConfigurationModes.DysonStructure && result.Success
            && !Spherewright.Bridge.Core.Celestial.DysonStructurePolicy.ConfirmsPreparedEcho(sessionId, request, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact Native Dyson geometry, cost and preview mode.", false,
                "Use coherent Plugin/MCP files and fresh selected-layer observations."));
        if(mode==BuildingConfigurationModes.LogisticsStationDelivery && result.Success
            && !Spherewright.Bridge.Core.Factory.LogisticsStationDeliveryPolicy.ConfirmsEcho(request,result.Value))
            result=BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact Native delivery percentage; no token is exposed.",false,
                "Use a coherent Plugin/MCP and a fresh station inspection."));
        if(mode==BuildingConfigurationModes.MinimalDysonReceivingNode && result.Success
            && !Spherewright.Bridge.Core.Factory.MinimalDysonTargetPolicy.ConfirmsPreparedEcho(request,result.Value))
            result=BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not confirm one existing empty Native receiving layer and a zero-delivery node plan; no token is exposed.",
                false,"Install a matching cohort and fresh-inspect the silo target evidence."));
        if (mode == BuildingConfigurationModes.StorageCapacity && result.Success
            && !Spherewright.Bridge.Core.Factory.StorageConfigurationSelectionPolicy.ConfirmsEcho(request, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not confirm the storage UI operation and expected configuration; no token is exposed.",
                false, "Install a matching Plugin/MCP cohort, then fresh-read and prepare again."));
        if (mode == BuildingConfigurationModes.ReverseBeltPath && result.Success
            && !Spherewright.Bridge.Core.Factory.BeltPathReversalPolicy.ConfirmsEcho(request, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact empty piler-connected Native path reversal; no token is exposed.", false,
                "Use matching Plugin/MCP bytes and fresh whole-path observations."));
        if (SessionVSyncPolicy.Target(mode).HasValue && result.Success
            && !SessionVSyncPolicy.ConfirmsEcho(request, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact current-session vSync target; no token is exposed.", false,
                "Use a coherent Plugin/MCP cohort and a fresh supported owned-session performance snapshot."));
        if (mode == BuildingConfigurationModes.EnableMechaWarperAutoSupply && result.Success
            && !Spherewright.Bridge.Core.Factory.MechaWarperAutoSupplyPolicy.ConfirmsEcho(request, result.Value))
            result=BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact native mecha warper auto-supply enable switch; no token is exposed.", false,
                "Use a coherent cohort, a fresh grounded idle player inspection and a closed journey."));
        if (Spherewright.Bridge.Core.Factory.MechaResearchSupplyPolicy.IsMode(mode) && result.Success
            && !Spherewright.Bridge.Core.Factory.MechaResearchSupplyPolicy.ConfirmsEcho(request,result.Value))
            result=BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact native mecha research supply switch; no token is exposed.",false,
                "Use a coherent cohort and a fresh player inspection with an empty mecha research buffer."));
        if (mode == BuildingConfigurationModes.EnableMechaConstructionDrones && result.Success
            && !Spherewright.Bridge.Core.Factory.MechaConstructionDronePolicy.ConfirmsPreparedEcho(request, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady, "The Plugin did not confirm the native mecha drone enable plan; no token is exposed.",
                false, "Install a matching Plugin/MCP cohort, then fresh-read the player and prepare again."));
        if (mode == BuildingConfigurationModes.EjectorOrbit && result.Success
            && !Spherewright.Bridge.Core.Factory.EjectorOrbitConfigurationPolicy.ConfirmsPreparedEcho(request, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not confirm the exact native ejector orbit plan; no token is exposed.",
                false, "Install a matching Plugin/MCP cohort, then fresh-inspect and prepare again."));
        if (Spherewright.Bridge.Core.Factory.RayReceiverModePolicy.IsMode(mode) && result.Success
            && !Spherewright.Bridge.Core.Factory.RayReceiverModePolicy.ConfirmsPreparedEcho(request, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact native ray receiver mode and empty output; no token is exposed.", false,
                "Use matching Plugin/MCP bytes and a fresh receiver inspection."));
        if (PowerExchangerModePolicy.TargetState(mode).HasValue && result.Success
            && !PowerExchangerModePolicy.ConfirmsPreparedEcho(request, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact Native power exchanger and target mode.", false,
                "Use matching Plugin/MCP bytes and a fresh powerExchanger.modeStateHash."));
        if (DistributorStorageModePolicy.TargetMode(mode).HasValue && result.Success
            && !DistributorStorageModePolicy.ConfirmsPreparedEcho(request, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact Native distributor stack, filter and storage mode.", false,
                "Use matching Plugin/MCP bytes and a fresh distributor stack.stateHash."));
        return ToToolResult(result, "Device configuration plan prepared; device and station inventory state are unchanged.");
    }

    [McpServerTool(
        Name = "spherewright_commit_configure_building",
        Title = "Commit a device configuration",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Applies the prepared recipe, matrix-research mode, cargo-preserving sorter filter, single-warehouse storage-capacity operation, station storage slot, station output-belt selector, or maximum charge setting once through the current-version UI/business path. Warehouse operations prove every ordered grid's item/count/inc, filters/bans, identity, topology and player inventory; no items are moved or deleted by this operation. Successful storageConfigurationReadback retains the same-tick native boundary before normal delivery resumes. Later fresh inventory may differ after unbanning releases held cargo: reconcile delivery, do not require cross-tick equality or replay the action. Sorter cargo, destination, timing and topology remain unchanged by the filter assignment. Station inventory is never directly written. Poll the returned action to terminal and fresh-read delivery separately.")]
    public static async Task<CallToolResult> CommitConfigureBuildingAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitConfigureBuildingAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Device configuration completed with live readback.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_build",
        Title = "Prepare one normal owned-item building",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
[Description("Uses DSP's normal click/path/inserter validators for an unlocked building already in inventory. For ordinary2011/2012 sorters, set initialSorterFilterItemId to an unlocked item BEFORE connecting a mixed source: native construction installs the filter before the first pickup, with plannedSorterFilterItemId and final sign/filter readback. Zero means unfiltered; later configuration cannot undo contamination. Exact slots are tried first; one explicitly selected belt segment and an ordinary storage/assembler/lab may use native_single_belt_segment attachment, bounded to64 path intervals without retargeting neighboring belts. Two explicitly selected belt segments may use native_two_belt_segments, each bounded to64 intervals and the whole fallback to64 candidate placement checks, following native destination-then-source projection. This two-belt subset binds both segment geometries; it does not enumerate neighboring belts or rank UI cursor candidates. Inspect plannedInserterAttachment for both slots, positions and signed input/output offsets. Native facing/tilt, span, collision and materials remain mandatory; TooSkew is not permission to relax angles or move existing buildings. For exact-slot failures, nativeChecks counts actual DSP placement checks; read lastNativeRejection before the lastPreNativeRejection of a different slot pair. Neither a passing angle nor an unrelated TooSkew proves the overall placement result. On rejection read the attachment stage, candidateChecks and bestFacingDegrees: geometry_unavailable is not an angle verdict, and candidate checks do not imply native placement checks ran. Do not repeat an unchanged pair; move closer only for explicit OutOfReach. Bound endpoints use endpointStateHash; private segment geometry and offsets are rechecked before commit, while cargo flow alone is not geometry change. Full path checks use an inactive tool-owned stage1 command container, never the player's current anchor-only stage or a temporary edit to player commands. All NEW belt points, including both ends, require more than 0.25 m centre separation from existing built/prebuild belts and other new points; source-only non-removing cover reuse supports a same-grade flat built belt with a free output, one incoming belt at most, and a free destination. A narrow 2001 open-head destination cover also supports an explicit free source (native_grid) or a distinct free belt tail (native_grid or native_geodesic); both complete old paths must be empty. The target remains unfed; only the source may retain one stock-free, unpowered2301 Ti miner with zero Native power service and a sole reciprocal outlet to the path head. Read unpoweredSourceMinerObjectId and unpoweredSourceMinerStateHash; identity, Ti nodes, power, stock and every port are rebound before creation and at completion. Target input slots1/2/3 must all be free. At least two NEW belts are required; both covers stay in full native validation/creation and cost zero. Read destinationBindingMode=non_removing_belt_cover, reusedDestinationObjectId and destinationPreservationMode=empty_open_path_native_geometry_v1. Whole-path evidence is rebound before creation; completion proves exact joined membership, empty cargo, old edges and native rotations. Occupied-input merging, tier replacement, tilted/raised routes and closed paths still reject. Read plannedBeltPath: full_path_stage1, sourceBindingMode, reusedSourceObjectId and newObjectCount; itemBudget/plannedPath count only NEW objects, never either retained cover. Source-cover plans also require sourcePreservationMode=whole_path_native_rotation_v1: native path geometry must prove any completion-time belt rotation change. MCP withholds tokens when this echo is absent or inconsistent. Do not omit endpoint IDs to bypass occupancy or treat topology alone as permission for co-located belts. Belt NotEnoughItem / INVENTORY_INSUFFICIENT requires normal handcraft or transfer, not another site or Move: do not retry with unchanged inventory. After restocking, fresh-read and revalidate the complete path with the same explicit endpoint bindings; shortage does not prove placement or later collision checks. Prepare creates no prebuild and consumes nothing. Within an active remote_landed Voyager journey, the separate durable structured subset admits same-item NEW objects: up to12 belts2001, or1..8 of2301/2103/2104/2201/2202/2203/2205/2011 and factory cores2302/2303/2304/2305/2309/2101/2106/2211/2311/2312. Factory cores require exact Native component/consumer identity in addition to pose, topology, inventory debit and the same finite drone budget. A completed wireless power tower binds its Native power node; electrical connection and mecha charging are observed separately. This capability does not increase the caller approved material allowance with exact Native checks, original return reserves and the actual raised target-pose distances, including both sorter ends, with the proven standard or single-station drone envelope. It excludes elevated/cover paths and requires fresh bounded Native drone/scene/energy proof. Poll the original action within30seconds and retain its buildId/constructionControl; default resume preserves the original work window and pending objects must never be recreated. A known safely paused paid batch may explicitly request a distinct bounded admission with allowNewPaidConstructionWindow=true through prepare_blueprint_build; require matching plannedPaidConstructionReadmission, immutable archived old windows and fresh original-Journey reserves. Active or unknown actions never qualify.")]
    public static async Task<CallToolResult> PrepareBuildAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        int buildingItemId,
        [Description("Use the exact stateHash, or workPlayerStateHash to tolerate craft progress and drone scheduling for ordinary builds, handcrafts and player/warehouse transfers only.")]
        string expectedPlayerStateHash,
        float preferredDistance = 12f,
        float? preferredPositionX = null,
        float? preferredPositionY = null,
        float? preferredPositionZ = null,
        float? preferredYaw = null,
        int resourceNodeId = 0,
        string expectedResourceStateHash = "",
        int sourceObjectId = 0,
        string expectedSourceStateHash = "",
        [Description("Exact Native station belt port index from the latest detailed inspect_factory_entity response. A station route must bind this one free, unselected output port and an existing 2001 belt input slot 1; no alternate port is tried.")]
        int? sourcePortIndex = null,
        [Description("Copy NativePortStateHash for that exact free port from the same fresh station inspection. The hash binds station/entity identity, Native pose and direction/connection, selected storage index and station slot configuration; prepare and commit read it again.")]
        string? expectedSourcePortStateHash = null,
        int destinationObjectId = 0,
        string expectedDestinationStateHash = "",
        [Description("Exact Native destination port index when binding an existing belt. A station-output route requires an open 2001 belt input slot 1 and its fresh destination state hash. The new station output selector stays 0 through terminal readback; only after that may a separate normal logistics-station-belt configuration select an intended item.")]
        int? destinationPortIndex = null,
        float? pathEndX = null,
        float? pathEndY = null,
        float? pathEndZ = null,
        float pathLength = 6f,
        int stateHashVersion = 1,
        int initialSorterFilterItemId = 0,
        [Description("native_grid (default), native_geodesic, or native_elevated_grid. Elevated grid defaults to a separate2001 free-to-free subset: explicit start/end coordinates and beltStartAltitudeLevel/beltEndAltitudeLevel0..3, at least one raised; one native span1.5–30m, flat ends, slope<=0.5,4..64 NEW points. Its sole bound subset is one exact empty independent raised2001 tail: explicit source ID/hash/start position,3..63 NEW points plus the retained zero-cost non-removing source cover. No destination/resource binding or automatic bridge. Require exact routingMode/startAltitudeLevel/endAltitudeLevel/full_path_stage1/NEW-budget echoes. Native_geodesic supports one explicit free-ground2001/2002/2003 route1.5–30m after native snapping. Its sole bound subset is2001 with both source/destination IDs and endpoint hashes, no coordinate/resource arguments, and both complete old paths proven empty and independent. The destination remains unfed; the source may retain only a separately bound stock-free, unpowered2301 Ti miner. Require its unpoweredSourceMinerObjectId and unpoweredSourceMinerStateHash echoes when present, with zero Native power service and the same sole reciprocal head feed at completion. It retains two non-removing covers and at least two NEW belts; no occupied-input merging or raised geodesic. Require both cover/preservation echoes. Geodesic belts may rotate their four sorter directions: check source, bridge and consumer facing AND native span, not endpoint coordinates alone. For grid-aligned attachments prefer native_grid with straight end segments; fresh-read actual ports and prepare the critical sorter before constructing the remaining route. Never relax native checks or replay an unchanged rejected pair.")]
        string beltPathMode = BeltPathModes.NativeGrid,
        [Description("Only with native_elevated_grid: explicit native start layer 0..3. Default2001 free-to-free endpoints; at least one endpoint must be above layer0. An explicitly bound empty2001 source tail requires its exact start position/hash and a start layer1..3; destination stays free. A layer is 1.3333333m; native snapping and full placement checks decide feasibility. Require the Plugin's matching startAltitudeLevel echo before commit.")]
        int? beltStartAltitudeLevel = null,
        [Description("Only with native_elevated_grid: explicit native end layer 0..3. One native span no longer than30m, gentle slope and flat ends; no automatic bridge, guessed seam or destination reuse. The narrow raised source-tail cover must preserve the complete empty old path, old edges and native geometry. Require matching endAltitudeLevel and exact NEW budget; each subsequent seam still fresh-prepares after the previous real IDs exist.")]
        int? beltEndAltitudeLevel = null,
        [Description("Optional READ-ONLY qualification: one explicit free-to-free NEW2001 native_grid/native_elevated_grid span and at most two exact existing entity/hash/slot bindings. Source feeds its first belt; last belt feeds Destination. Specify ordinary2011/2012 sorter and positive runtime filter, explicit existing/planned belt quarter-turns0..3; an existing belt uses virtual slot-1. Planned quarter-turns select the NEW belt outward slot pose: Source role faces back toward the existing source; Destination role faces toward the existing destination. The adapter already applies the destination-end180-degree transform; do not apply it twice or copy a completed belt's path-derived quarter-turn into a spherical prebuild. Native path, angles, collision, whole NEW budget and technology are checked. Returns beltEndpointPreview with executable=false, no token/action/prebuild; it does NOT extend blueprint external matching or authorize construction. Native positive is not ongoing supply/power/whole-chain proof. Actual later construction still fresh-prepares each ordinary action. Mixed-cohort normal token responses are withheld.")]
        BeltEndpointPreviewRequest? beltEndpointPreview = null,
        [Description("Optional READ-ONLY complete NEW2001 route qualification. Supply a fresh factory geometry hash, both exact existing endpoint/hash/slot bindings, positive runtime filter, separate ordinary2011/2012 source/destination grades and1..12 explicit native_grid/native_elevated_grid spans. Use previously observed native snap positions, identical shared endpoints/layers, each1.5..30m, total<=240m and<=192 distinct NEW points. No automatic search, cover, resource binding or legacy position/path arguments. Native validates the entire path, then ALL NEW belts and both exact sorters together. Returns tokenless beltRoutePreview/executable=false with every point and both bindings, or honest pre-guard/native failure stages; no action, prebuild or construction capability. Full native positive is not continuous production or power proof. Actual construction requires separate fresh ordinary plans. Mixed-cohort normal tokens are withheld.")]
        BeltRoutePreviewRequest? beltRoutePreview = null,
        [Description("Optional positive built object in the selected native stack. Inspect its complete stack observation first. The current top, exact native model, whole stack hash, native height/compatibility and paid material are bound before one ordinary drone-built addition. Item2107 attaches one distributor to the attachment-free top storage through native13-to0 links. Other stack additions retain native15-to14 layer links.")]
        int? stackOnObjectId = null,
        string? expectedStackStateHash = null,
        [Description("Optional exact runtime model index from get_build_catalog.stacking. It must belong to the requested item. Native model compatibility, rotation and collision checks remain required.")]
        int? preferredModelIndex = null,
        CancellationToken cancellationToken = default,
        [Description("Read-only. 1..16 local {x,y,z} candidate positions for ordinary click buildings or miners. No plan or token.")] List<Vector3Snapshot>? candidatePositions = null)
    {
        var request = new PrepareBuildRequest
            {
                CandidatePositions = candidatePositions,
                PlanetId = planetId,
                BuildingItemId = buildingItemId,
                StackOnObjectId = stackOnObjectId,
                ExpectedStackStateHash = expectedStackStateHash,
                PreferredModelIndex = preferredModelIndex,
                InitialSorterFilterItemId = initialSorterFilterItemId,
                PreferredDistance = preferredDistance,
                PreferredPosition = CreateOptionalVector(preferredPositionX, preferredPositionY, preferredPositionZ),
                PreferredYaw = preferredYaw,
                ResourceNodeId = resourceNodeId > 0 || ((beltRoutePreview is not null || beltPathMode != BeltPathModes.NativeGrid) && resourceNodeId != 0) ? resourceNodeId : (int?)null,
                ExpectedResourceStateHash = string.IsNullOrWhiteSpace(expectedResourceStateHash) ? null : expectedResourceStateHash,
                SourceObjectId = sourceObjectId > 0 || ((beltRoutePreview is not null || beltPathMode != BeltPathModes.NativeGrid) && sourceObjectId != 0) ? sourceObjectId : (int?)null,
                ExpectedSourceStateHash = string.IsNullOrWhiteSpace(expectedSourceStateHash) ? null : expectedSourceStateHash,
                SourcePortIndex = sourcePortIndex,
                ExpectedSourcePortStateHash = string.IsNullOrWhiteSpace(expectedSourcePortStateHash) ? null : expectedSourcePortStateHash,
                DestinationObjectId = destinationObjectId > 0 || ((beltRoutePreview is not null || beltPathMode != BeltPathModes.NativeGrid) && destinationObjectId != 0) ? destinationObjectId : (int?)null,
                ExpectedDestinationStateHash = string.IsNullOrWhiteSpace(expectedDestinationStateHash) ? null : expectedDestinationStateHash,
                DestinationPortIndex = destinationPortIndex,
                PathEnd = CreateOptionalVector(pathEndX, pathEndY, pathEndZ),
                PathLength = pathLength,
                BeltPathMode = beltRoutePreview is not null && beltPathMode == BeltPathModes.NativeGrid ? BeltPathModes.NativeRoutePreview : beltPathMode,
                BeltStartAltitudeLevel = beltStartAltitudeLevel,
                BeltEndAltitudeLevel = beltEndAltitudeLevel,
                ExpectedPlayerStateHash = expectedPlayerStateHash,
                StateHashVersion = stateHashVersion,
                BeltEndpointPreview = beltEndpointPreview,
                BeltRoutePreview = beltRoutePreview,
            };
        var stationPortBindingError = Spherewright.Bridge.Core.Factory.NativeStationBeltPortPolicy.ValidateRequest(request);
        if (stationPortBindingError is not null)
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, stationPortBindingError, false,
                "Inspect the exact Native station port and bind its fresh index/hash; no coordinate or neighboring-port fallback is allowed.")),
                "Exact Native belt-port binding rejected.");
        if (candidatePositions is not null)
        {
            // A pre-preview Plugin must also reject this request before issuing a plan.
            request.PreferredDistance = 0;
            if (preferredDistance != 12 || !PlacementPreviewPolicy.Valid(request))
                return InvalidSurvey("Use 1..16 finite local points with only the building, optional model and yaw.");
            var observation = await bridgeClient.PrepareBuildAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
            if (observation.Success && !PlacementPreviewPolicy.Matches(request, observation.Value))
                return InvalidSurvey("Missing read-only placement echo. No plan is exposed.");
            return ToToolResult(observation, "Read-only native placement preview. Inspect the chosen site and prepare a separate exact build.");
        }
        var stackError = Spherewright.Bridge.Core.Factory.NativeStackingPolicy.ValidateRequest(request);
        if (stackError is not null)
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, stackError, false, "Inspect the complete native stack and select its runtime model.")),
                "Native stack preparation rejected.");
        var routePreviewError = Spherewright.Bridge.Core.Factory.BeltRoutePreviewPolicy.ValidateRequest(request);
        if (routePreviewError is not null)
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, routePreviewError, false,
                "Use one explicit bounded read-only route request with fresh layout/player/endpoint hashes.")),
                "No read-only complete-route qualification performed.");
        var previewError = Spherewright.Bridge.Core.Factory.BeltEndpointPreviewPolicy.ValidateRequest(request);
        if (previewError is not null)
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, previewError, false,
                "Use an explicit NEW2001 span and exact existing endpoint bindings; no covers or implicit matching.")),
                "No read-only endpoint qualification performed.");
        var routingError = beltRoutePreview is not null ? null : Spherewright.Bridge.Core.Factory.BeltPathRoutingPolicy.ValidateRequest(request,
            buildingItemId >= 2001 && buildingItemId <= 2003);
        if (routingError is not null)
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, routingError, false,
                beltPathMode == BeltPathModes.NativeElevatedGrid
                    ? Spherewright.Bridge.Core.Factory.BeltElevationPolicy.Recovery
                    : Spherewright.Bridge.Core.Factory.BeltPathRoutingPolicy.Recovery)), "No construction plan prepared.");
        var result = await bridgeClient.PrepareBuildAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        if (result.Success && (!Spherewright.Bridge.Core.Factory.NativeStackingPolicy.ConfirmsPlan(request, result.Value)
            || preferredModelIndex.HasValue && result.Value?.PlannedModelIndex != preferredModelIndex))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady, "The Plugin did not confirm the exact native stack/model binding.",
                false, "Use matching Plugin/MCP files and a fresh complete stack observation."));
        if (beltRoutePreview is not null)
        {
            if (result.Success && !Spherewright.Bridge.Core.Factory.BeltRoutePreviewPolicy.ConfirmsReadOnlyEcho(request, result.Value, sessionId))
                result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                    "The Plugin did not confirm the complete read-only route; no construction token is exposed.",
                    false, "Use matching Plugin/MCP files; never commit a substituted, partial or legacy route response."));
            return ToToolResult(result, "Read-only complete route qualification; no token/action/prebuild. Inspect all point and endpoint native results and failure stages.");
        }
        if (beltEndpointPreview is not null)
        {
            if (result.Success && !Spherewright.Bridge.Core.Factory.BeltEndpointPreviewPolicy.ConfirmsReadOnlyEcho(request, result.Value, sessionId))
                result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                    "The Plugin did not confirm the exact read-only endpoint qualification; no construction token is exposed.",
                    false, "Use matching Plugin/MCP files; never commit a substituted regular plan."));
            return ToToolResult(result, "Read-only route endpoint qualification; no token, action or construction. Check native flags and blockers.");
        }
        // Mixed-cohort installs must not silently turn a requested filter into a
        // legacy unfiltered plan. Do not expose that plan's commit capability.
        if (initialSorterFilterItemId > 0 && result.Success
            && result.Value?.PlannedSorterFilterItemId != initialSorterFilterItemId)
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The installed Plugin did not confirm the requested initial sorter filter; no construction token is exposed.",
                false, "Install matching Plugin/MCP files after a normal save and shutdown, then fresh-read and prepare again. Do not commit the unconfirmed plan."));
        if (buildingItemId >= 2001 && buildingItemId <= 2003 && result.Success && beltPathMode != BeltPathModes.NativeElevatedGrid
            && !Spherewright.Bridge.Core.Factory.BeltSourceReusePolicy.ConfirmsPlanEcho(result.Value, buildingItemId,
                Math.Max(0, sourceObjectId), Math.Max(0, destinationObjectId), sourcePortIndex,
                string.IsNullOrWhiteSpace(expectedSourcePortStateHash) ? null : expectedSourcePortStateHash,
                destinationPortIndex))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The installed Plugin did not confirm full native belt validation and the exact NEW-object budget; no construction token is exposed.",
                false, "Install matching Plugin/MCP files after a normal save and shutdown, then fresh-read and prepare again. Do not commit a legacy or unconfirmed belt plan."));
        if (buildingItemId >= 2001 && buildingItemId <= 2003 && result.Success && beltPathMode != BeltPathModes.NativeElevatedGrid
            && !Spherewright.Bridge.Core.Factory.BeltPathRoutingPolicy.ConfirmsPlanEcho(beltPathMode, result.Value?.PlannedBeltPath))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The installed Plugin did not confirm the requested belt routing mode; no construction token is exposed.",
                false, "Install matching Plugin/MCP files after a normal save and shutdown, then fresh-prepare. Never commit a silently substituted grid route."));
        if (beltPathMode == BeltPathModes.NativeElevatedGrid && result.Success
            && !Spherewright.Bridge.Core.Factory.BeltElevationPolicy.ConfirmsPreparedEcho(
                result.Value, buildingItemId, beltStartAltitudeLevel, beltEndAltitudeLevel, sourceObjectId))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The installed Plugin did not confirm the exact requested belt altitude levels; no construction token is exposed.",
                false, "Install matching Plugin/MCP files after a normal save and shutdown, then fresh-prepare. Never commit a silently substituted ground or different-height route."));
        return ToToolResult(result, "One owned-item construction plan prepared through DSP's build validator; no prebuild exists yet.");
    }

    [McpServerTool(
        Name = "spherewright_commit_build",
        Title = "Create and wait on one normal prebuild",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Consumes the prepared owned-item budget through the corresponding native click/path/inserter CreatePrebuilds and returns a pollable action. A prepared initial sorter filter is checked on the prebuild and completed entity. Spherewright never calls BuildFinally; normal construction drones must finish every step. Poll actionId to terminal before continuing. For the bounded Voyager structured subset, retain buildId/constructionControl and the one shared whole-batch debit. Dispatch disabled is not physical idle: require the exact real Native factory pass, a cleared prelaunch cache and actual owned-drone idle before safe terminal; unknown retains the original action and never replays creation.")]
    public static async Task<CallToolResult> CommitBuildAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitBuildAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Normal prebuild accepted; poll its actionId while construction drones work.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_dismantle",
        Title = "Prepare supported recovery or preview wind power impact",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Re-reads one exact completed resource miner, isolated2306 water pump with no linked objects, ordinary2011/2012 sorter, empty default2101 storage, or isolated empty2001 chain head and the settled local player; verifies endpoint identity, native build range, idle manual build UI and conservative package capacity. Storage requires all30 grids completely empty/default, no layers or add-on, and no outgoing/incoming entity/prebuild or cached references; native identity/content are bound and rechecked. Belt head requires a complete same-tick empty open independent path of at most16 basic2001 belts/512 cells, a simple reciprocal chain, no external entity/prebuild/cached references or add-ons; complete native geometry/cargo/topology are bound and rechecked. Middle/tail, cargo, joins and higher belt grades reject. Sorters require native recoverable cargo, bounded inbound-reference checks and reciprocity of every PRESENT edge. Missing sorter ends are allowed; mismatched present edges, advanced stacking, prebuild targets and native instant-dismantle are rejected. Wind2203 binds the complete bounded native power topology. The windTurbineDismantle preview reports generation capacity loss, projected network components, affected consumers and readiness conditions. Set previewOnly=true for a tokenless read-only assessment. Ordinary wind recovery verifies the exact refund, native node/generator removal, surviving world data and unrelated power networks. Rebuilding uses a separate fresh build request. Prepare removes nothing and returns no item; no automatic rebuild.")]
    public static async Task<CallToolResult> PrepareDismantleAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        int objectId,
        string expectedEndpointStateHash,
        string expectedPlayerStateHash,
        int stateHashVersion = 1,
        CancellationToken cancellationToken = default,
        [Description("For one2203 wind turbine, true returns a read-only power-impact and unmet-condition preview with an empty planToken. False prepares ordinary recovery with complete topology binding.")]
        bool previewOnly = false)
    {
        var result = await bridgeClient.PrepareDismantleAsync(
            sessionId,
            new PrepareDismantleRequest
            {
                PreviewOnly = previewOnly,
                PlanetId = planetId,
                ObjectId = objectId,
                ExpectedEndpointStateHash = expectedEndpointStateHash,
                ExpectedPlayerStateHash = expectedPlayerStateHash,
                StateHashVersion = stateHashVersion,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Normal supported-entity dismantle prepared with no side effect.");
    }

    [McpServerTool(
        Name = "spherewright_commit_dismantle",
        Title = "Recover one supported building including a wind turbine",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Calls DSP's normal PlayerAction_Build.DoDismantleObject once for the approved miner or isolated2306 water pump, ordinary2011/2012 sorter, isolated empty default2101 storage, or isolated empty2001 chain head. Poll actionId to terminal; proves exact disappearance and building/cargo recovery without unexplained inventory deltas. Sorter removal verifies cargo inc and surviving endpoints. Empty storage requires no layers/add-on/entity/prebuild/cached references, returns exactly one2101, preserves inventory inc and all surviving native entities/prebuilds/connections. Empty belt head returns exactly one2001, preserves inventory inc, the complete remaining empty chain and all unrelated entities/prebuilds/connections; only the removed head edge clears and touched belt rotations require exact native renderer/collider proof. It never writes connections directly and has no automatic rebuild. Wind2203 returns windTurbineDismantleReadback with exact recovery and power-connectivity evidence bound to the prepared topology. Missing outcome evidence quarantines writes; never repeat the dismantle under a new key.")]
    public static async Task<CallToolResult> CommitDismantleAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitDismantleAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Normal supported-entity dismantle accepted; poll actionId for terminal disappearance and recovery evidence.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_transfer",
        Title = "Prepare an exact player-storage transfer",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Use player-to-ground only when deliberately dropping one owned stack, with storageEntityId=0 and the full player stateHash in both hash fields. The final landing spot and recovery are not guaranteed. Use ground-to-player for one full landed pile (storageEntityId=pickupSelector and expectedStorageStateHash=pickupHash). For tank-to-player or player-to-tank use the tank entity and its full stateHash, 1..100 fluid units, even withdrawal unless emptying, one package grid for deposit. Check handTransfer and handTransferReadback. Use product-to-player for finished assembler or unstacked production lab products and player-to-lab-input for recipe inputs or required active research matrices in one unstacked lab. Both use storageEntityId, full player stateHash, itemId and count 1..100. For expectedStorageStateHash use the inspected productionSlotStateHash to allow only cycle progress between calls, or stateHash for exact progress. Check productionSlot before commit and productionSlotReadback afterwards. The belt-cargo-to-player subset returns all cargo on one complete independent path and its associated sorter-held cargo; an active remote journey uses the normal landed-session and return-reserve admission. The player-to-belt-cargo subset places exactly one owned zero-inc item through Native CargoTraffic.PutItemOnBelt on an empty bounded independent path. Require beltCargoInsertion and exact same-tick package/path conservation. It requires a stationary empty-hand player, idle forge, closed journey and at most4096 cells/64 belts within build range. Subsequent transport and consumption remain normal simulation. Re-reads the player and one exact storage, verifies source count, destination capacity, range, and bilateral conservation without moving any item. The explicit station-storage-to-player subset binds one local built2103/2104 station and one unique zero-inc physical slot with no pending selected-slot orders, count1..100, empty hand, build range and package capacity. Require stationCargoWithdrawal; unpowered stations are supported and orders never count as stock. Native TakeItem/AddItemStacked must prove same-tick count/inc conservation and preserve every unrelated slot, setting and package item. The separate production-reset-to-player direction uses storageEntityId for the exact idle assembler or unstacked lab, itemId=0/count=0, and fresh full player/device hashes. Review productionReset and all returned items/inc: Native TakeBackItems resets its recipe/function and returns every unconsumed whole item to proven dedicated package slots. Main/bonus work and fractional research points/inc are rejected; committed technology is unchanged. Remote active journeys cannot return research matrices. The player-to-assembler-input direction inserts 1..100 carried items into an exact current recipe input using Native PlanetFactory.InsertInto; require assemblerInput and same-tick package/input count and proliferator conservation. The player-to-distributor-couriers direction binds one attached local 2107, item 5003, its complete stack.stateHash and the exact Native zero-inc courier fill. Require distributorCourierSupply, then compare the same-tick idle courier increase and package debit. The separate player-to-generator-fuel direction accepts only a fully empty unlit thermal2204 or fusion2211 generator, exact zero-inc package fuel1..10, empty hand and fresh full generator stateHash. It binds Native fuelNeeds membership and PlanetFactory.InsertInto; require generatorColdStartFuel echo. It never removes hot fuel, refills a running generator, writes energy or advances simulation.")]
    public static async Task<CallToolResult> PrepareTransferAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string direction,
        int storageEntityId,
        int itemId,
        int count,
        [Description("Use the exact stateHash, or workPlayerStateHash to tolerate craft progress and drone scheduling for ordinary builds, handcrafts and player/warehouse transfers only.")]
        string expectedPlayerStateHash,
        [Description("Fresh target hash. For player-to-assembler-input, prefer the inspected configurationStateHash.")] string expectedStorageStateHash,
        int stateHashVersion = 1,
        CancellationToken cancellationToken = default)
    {
        if (direction is not (TransferDirections.PlayerToStorage or TransferDirections.StorageToPlayer
            or TransferDirections.PlayerToGeneratorFuel or TransferDirections.PlayerToAssemblerInput or TransferDirections.ProductionResetToPlayer
            or TransferDirections.PlayerToDistributorCouriers
            or TransferDirections.ProductToPlayer or TransferDirections.PlayerToLabInput
            or TransferDirections.GroundToPlayer or TransferDirections.PlayerToGround or TransferDirections.TankToPlayer or TransferDirections.PlayerToTank
            or TransferDirections.StationStorageToPlayer or TransferDirections.BeltCargoToPlayer or TransferDirections.PlayerToBeltCargo))
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.InvalidRequest,
                "Transfer direction must use an exact supported lower-case value.",false,"Use the documented transfer direction; do not normalize an unknown mode.")),"Unsupported transfer direction.");
        if (direction == TransferDirections.PlayerToGround && (storageEntityId != 0 || itemId is <= 0 or 1099
            || count is < 1 or > 100 || string.IsNullOrEmpty(expectedPlayerStateHash) || expectedStorageStateHash != expectedPlayerStateHash))
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, "Dropping requires an explicit item, count, zero selector and matching full player hashes.",
                false, "Use only for a deliberate drop on land.")), string.Empty);
        if(direction==TransferDirections.ProductionResetToPlayer && (itemId!=0 || count!=0))
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.InvalidRequest,
                "Production reset requires itemId=0/count=0 and its complete disclosed return plan.",false,"Fresh-inspect the exact idle device and package.")),"Invalid production reset.");
        var result = await bridgeClient.PrepareTransferAsync(
            sessionId,
            new PrepareTransferRequest
            {
                PlanetId = planetId,
                Direction = direction,
                StorageEntityId = storageEntityId,
                ItemId = itemId,
                Count = count,
                ExpectedPlayerStateHash = expectedPlayerStateHash,
                ExpectedStorageStateHash = expectedStorageStateHash,
                StateHashVersion = stateHashVersion,
            },
            cancellationToken).ConfigureAwait(false);
        if (direction==TransferDirections.StationStorageToPlayer && result.Success
            && !StationCargoWithdrawalPolicy.HasMatchingEcho(storageEntityId,itemId,count,result.Value))
            result=BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact physical station slot and Native withdrawal; no transfer token is exposed.",
                false,"Use matching Plugin/MCP bytes and fresh physical station/package evidence."));
        if (direction == TransferDirections.PlayerToGeneratorFuel && result.Success
            && !GeneratorColdStartFuelPolicy.HasMatchingEcho(storageEntityId, itemId, count, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact empty generator and Native fuel insertion; no transfer token is exposed.",
                false, "Use matching Plugin/MCP bytes and inspect the actual unlit generator and package fuel."));
        if (HandTransferPolicy.Supports(direction) && result.Success
            && !HandTransferPolicy.Matches(result.Value, direction, storageEntityId, itemId, count, expectedStorageStateHash))
            return InvalidSurvey("Missing exact tank or ground transfer echo. No token exposed.");
        if (ProductionSlotPolicy.IsDirection(direction) && result.Success
            && !ProductionSlotPolicy.Matches(result.Value, direction, storageEntityId, itemId, count))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact product or lab input slot.", false,
                "Use matching Plugin/MCP builds and inspect the exact machine and player again."));
        if (direction == TransferDirections.PlayerToAssemblerInput && result.Success
            && !AssemblerInputPolicy.HasMatchingEcho(storageEntityId, itemId, count, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact recipe input and Native insertion; no transfer token is exposed.",
                false, "Use matching Plugin/MCP bytes and inspect the current assembler and package."));
        if (direction == TransferDirections.PlayerToDistributorCouriers && result.Success
            && !DistributorCourierSupplyPolicy.HasMatchingEcho(storageEntityId, itemId, count, expectedStorageStateHash, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind the exact distributor, stack and Native courier fill; no transfer token is exposed.",
                false, "Use matching Plugin/MCP bytes and fresh distributor stack and package observations."));
        if (direction==TransferDirections.ProductionResetToPlayer && result.Success
            && (itemId!=0 || count!=0 || !ProductionResetPolicy.HasMatchingEcho(storageEntityId,result.Value)))
            result=BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not disclose the exact idle production reset and whole Native package returns; no token is exposed.",false,
                "Use matching Plugin/MCP bytes, itemId=0/count=0, an idle device with zero main/bonus progress and sufficient dedicated empty package slots."));
        if (direction == TransferDirections.BeltCargoToPlayer && result.Success
            && !NativeBeltPickupPolicy.HasMatchingEcho(storageEntityId, itemId, count, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind complete Native belt-cargo pickup; no transfer token is exposed.", false,
                "Use matching Plugin/MCP bytes and fresh complete path/package observations."));
        if (direction == TransferDirections.PlayerToBeltCargo && result.Success
            && !NativeBeltInsertionPolicy.HasMatchingEcho(storageEntityId, itemId, count, result.Value))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not bind single-item Native belt placement; no transfer token is exposed.", false,
                "Use matching Plugin/MCP bytes and one owned zero-inc item with an empty bounded independent path."));
        return ToToolResult(result, "Exact transfer plan prepared without moving any item; cold-generator fuel requires its separate Native insertion echo.");
    }

    [McpServerTool(
        Name = "spherewright_commit_transfer",
        Title = "Commit an exact player-storage transfer",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("For player-to-assembler-input, require assemblerInputReadback and exact same-tick package/input count and proliferator conservation. For player-to-belt-cargo, Native PutItemOnBelt places the single owned item and complete same-tick package/path conservation is verified. Its beforeTargetAmount/afterTargetAmount are complete path counts0/1 and itemDeltas contain the exact package debit. Inspect later Native transport separately. Moves the prepared exact count through StorageComponent's normal UI business operations and proves equal-and-opposite container deltas. For station-storage-to-player require stationCargoWithdrawalReadback and its exact Native count/inc conservation. Later ordinary mecha auto-supply can move received fuel into its chamber; inspect that later flow separately and never replay the accepted withdrawal. The separately disclosed production-reset-to-player subset calls Native TakeBackItems to return the complete planned idle-device contents and unconfigure its recipe/function. Its beforeTargetAmount/afterTargetAmount are whole returned device-item totals, with each exact positive package itemDelta captured at the same tick; later normal mecha auto-supply is separate. For the explicitly prepared player-to-generator-fuel cold-start subset, the package debit and Native PlanetFactory.InsertInto instead prove exact same-tick fuel conservation; all unrelated generator fields and loaded energy stay unchanged. Poll the action to terminal. For a successful transfer, beforeTargetAmount/afterTargetAmount are the storage counts and itemDeltas are the player's changes at completedAtGameTick. Check these same-tick deltas, then inspect later logistics separately: an active storage may already have received or sent items, so do not require cross-tick equality. A later stock difference or reporting error does not undo the terminal result; never replay an accepted transfer. Missing proof or an unexplained flow still requires reconciliation, not assumed conservation.")]
    public static async Task<CallToolResult> CommitTransferAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitTransferAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Normal item transfer completed with exact same-tick bilateral conservation readback.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_logistics_station_fleet_transfer",
        Title = "Prepare an exact logistics-station fleet transfer",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Re-reads the player package and one exact local station fleet, then verifies item type, idle/working counts, prefab capacity, range, empty player hand, proliferator safety, and exact destination capacity without moving a craft. Native station warpers1210 use the same bilateral transfer: logistics-vessel warp-drive technology, actual warper capacity, exact zero-inc package items and fresh warperCount are required. This does not grant a remote station write scope.")]
    public static async Task<CallToolResult> PrepareLogisticsStationFleetTransferAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        int stationEntityId,
        string direction,
        int itemId,
        int count,
        string expectedPlayerStateHash,
        string expectedStationFleetStateHash,
        int stateHashVersion = 1,
        CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.PrepareLogisticsStationFleetTransferAsync(
            sessionId,
            new PrepareLogisticsStationFleetTransferRequest
            {
                PlanetId = planetId,
                StationEntityId = stationEntityId,
                Direction = direction,
                ItemId = itemId,
                Count = count,
                ExpectedPlayerStateHash = expectedPlayerStateHash,
                ExpectedStationFleetStateHash = expectedStationFleetStateHash,
                StateHashVersion = stateHashVersion,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Exact player-station fleet transfer prepared; the player package and station remain unchanged.");
    }

    [McpServerTool(
        Name = "spherewright_commit_logistics_station_fleet_transfer",
        Title = "Commit an exact logistics-station fleet transfer",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Moves the prepared logistics drones, vessels or native station warpers1210 between the player package and one exact local station using the current UI counter semantics, then proves equal-and-opposite counts and preservation of working craft, storage, energy, and unrelated inventory. Warpers require native warp-drive technology, actual capacity and zero-inc items. Unknown outcomes retain the original action/key and never justify another transfer.")]
    public static async Task<CallToolResult> CommitLogisticsStationFleetTransferAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitLogisticsStationFleetTransferAsync(
            sessionId,
            request,
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Player-station fleet transfer completed with exact conservation readback.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_refuel",
        Title = "Prepare a normal mecha refuel transfer",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Re-reads player inventory and the mecha fuel chamber, then binds the exact native one-stack transfer count and destination grid without moving fuel.")]
    public static async Task<CallToolResult> PrepareRefuelAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        int itemId,
        int count,
        [Description("Use stateHash or workPlayerStateHash to tolerate concurrent craft progress. Inventory, position, task counts and fuel remain bound.")]
        string expectedPlayerStateHash,
        int stateHashVersion = 1,
        CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.PrepareRefuelAsync(
            sessionId,
            new PrepareRefuelRequest
            {
                PlanetId = planetId,
                ItemId = itemId,
                Count = count,
                ExpectedPlayerStateHash = expectedPlayerStateHash,
                StateHashVersion = stateHashVersion,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Native mecha-refuel plan prepared; inventory and fuel chamber are unchanged.");
    }

    [McpServerTool(
        Name = "spherewright_commit_refuel",
        Title = "Commit a normal mecha refuel transfer",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Uses Mecha.AutoReplenishFuel for the prepared stack and proves exact equal-and-opposite player/fuel-chamber item deltas; it never injects energy or items.")]
    public static async Task<CallToolResult> CommitRefuelAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitRefuelAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Mecha refuel completed through DSP's native transfer with conservation readback.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_save",
        Title = "Prepare a save of the owned world",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Binds the current revision and exact owned save identity without writing a save. preserveQuarantinedProgress is an explicit serialization-only opt-in for a previously admitted remote world paused by its retained idle guard: requires stable post-tail Native Pause and no pending action/load/Journal. It preserves quarantine, original outcomes, tickets and budgets; it does not grant Resume or recovery authority. continueAfterOpenedHome is a separate one-shot Home handoff: it accepts a completed exact LastExit open, or a completed saved-primary open carrying a durable accepted-loss marker that cross-binds the exact floor, original prepare/confirmation attempt, opened primary, unchanged same-Native LastExit and Journal. A markerless prior open_saved_primary ticket enters this marker path only if its original open has a persisted successful terminal at the exact ticket minimum and the original primary full/content fingerprints still match; it then requires a fresh same-primary open from the idle menu with exact loss-floor/tick disclosure. Missing terminal/source proof fails closed. A prior exact open_saved_last_exit ticket is not upgraded through this primary-loss marker branch; an initial non-open-only quarantine retains the existing accepted-loss policy. No acceptance is inferred from an observed floor. Both handoff paths require Native Home/tick/identity/Journal, the sole saved-open quarantine, no pending work or active/unknown Voyage budget, and return a digest that must be confirmed at commit. One ordinary Save plus complete primary readback and unchanged LastExit closes only that saved-open quarantine and issues a fresh current-tick credential; it adds no ticks or charge and does not rewrite or replay prior actions.")]
    public static async Task<CallToolResult> PrepareSaveAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        long expectedRevision,
        int stateHashVersion = 1,
        bool preserveQuarantinedProgress = false,
        bool continueAfterOpenedHome = false,
        CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.PrepareSaveAsync(
            sessionId,
            new PrepareSaveRequest
            {
                PlanetId = planetId,
                ExpectedRevision = expectedRevision,
                StateHashVersion = stateHashVersion,
                PreserveQuarantinedProgress = preserveQuarantinedProgress,
                ContinueAfterOpenedHome = continueAfterOpenedHome,
            },
            cancellationToken).ConfigureAwait(false);
        if (preserveQuarantinedProgress && result.Success && (result.Value?.PreservesQuarantine != true
            || !result.Value.PreservationGameTick.HasValue || result.Value.PreservationGameTick < 0))
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.StaleState, "The Plugin did not disclose the requested paused quarantine-preserving save.",
                false, "Keep the world paused and use a matching verified Plugin/MCP cohort.")), "Save preservation is unproved.");
        if (continueAfterOpenedHome && result.Success
            && (result.Value?.UserConfirmationRequired != true
                || string.IsNullOrWhiteSpace(result.Value.ConfirmationDigest)))
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.StaleState, "The Plugin did not disclose the requested one-shot opened-Home confirmation digest.",
                false, "Keep the exact source paused and use a matching verified Plugin/MCP cohort.")), "Opened-Home continuation is unproved.");
        return ToToolResult(result, "Owned-world save plan prepared; no save file was written.");
    }

    [McpServerTool(
        Name = "spherewright_commit_save",
        Title = "Save the owned world normally",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Calls DSP's normal save API only for the exact current Spherewright-owned save name and records the confirmed game tick; it never enumerates or opens another save. A one-shot opened-Home plan additionally requires userConfirmedInConversation=true and the exact confirmationDigest returned by its prepare; successful full-file readback is required before the saved-open quarantine can close.")]
    public static async Task<CallToolResult> CommitSaveAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        bool userConfirmedInConversation = false,
        string? confirmationDigest = null,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        request.UserConfirmedInConversation = userConfirmedInConversation;
        request.ConfirmationDigest = confirmationDigest ?? string.Empty;
        var result = await bridgeClient.CommitSaveAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "DSP confirmed a normal save of the exact active Spherewright-owned world.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_return_to_main_menu",
        Title = "Prepare a protected return to the main menu",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Binds a grounded order-free owned world with idle drones without saving or ending it. Commit performs one ordinary Save, verifies the complete current owned file, then uses DSP native EndGame and requires idle-menu readback in the same process. Native EndGame may also write LastExit. No process exit or Load. preserveQuarantinedProgress is an explicit serialization-only opt-in for a previously admitted remote world paused by its retained idle guard: requires stable post-tail Native Pause and no pending action/load/Journal. It preserves quarantine, original outcomes, tickets and budgets; it does not grant Resume or recovery authority.")]
    public static async Task<CallToolResult> PrepareReturnToMainMenuAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        long expectedRevision,
        int stateHashVersion = 1,
        bool preserveQuarantinedProgress = false,
        CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.PrepareReturnToMainMenuAsync(
            sessionId,
            new PrepareSaveRequest
            {
                PlanetId = planetId,
                ExpectedRevision = expectedRevision,
                StateHashVersion = stateHashVersion,
                PreserveQuarantinedProgress = preserveQuarantinedProgress,
            },
            cancellationToken).ConfigureAwait(false);
        if (preserveQuarantinedProgress && result.Success && (result.Value?.PreservesQuarantine != true
            || !result.Value.PreservationGameTick.HasValue || result.Value.PreservationGameTick < 0))
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.StaleState, "The Plugin did not disclose the requested paused quarantine-preserving save.",
                false, "Keep the world paused and use a matching verified Plugin/MCP cohort.")), "Save preservation is unproved.");
        return ToToolResult(result, "Main-menu return plan prepared; no save or menu transition occurred.");
    }

    [McpServerTool(
        Name = "spherewright_commit_return_to_main_menu",
        Title = "Save and return to the main menu normally",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Normally saves and fully verifies the bound owned world before DSP native EndGame. Poll the original action until mainMenuReturnReadback.mainMenuVerified and succeeded are true; acceptance alone is not completion. No process exit or automatic Load.")]
    public static async Task<CallToolResult> CommitReturnToMainMenuAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitReturnToMainMenuAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Main-menu return commit processed; poll its original action for complete-save and actual menu readback.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_quarantine_reconciliation",
        Title = "Prove the exact quarantined action outcome",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Re-reads the exact writeQuarantineActionId. For an outcome-unknown build, proves retained item cost, built entities, components and directed topology. For an upgrade, exact original same-frame dispatch, component, cargo, topology and inventory evidence is required to prove completed or action_failed. For a retained same-session paused Voyager idle owner, freshly proves strict idle, the unchanged journey and remaining time, energy and warper reserves. Prepare never resumes or changes the world. Read completionCondition for the exact transition; missing bindings, unresolved actions and expired budgets remain blocked.")]
    public static async Task<CallToolResult> PrepareQuarantineReconciliationAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string actionId,
        long expectedRevision,
        int stateHashVersion = 1,
        CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.PrepareQuarantineReconciliationAsync(
            sessionId,
            new PrepareQuarantineReconciliationRequest
            {
                PlanetId = planetId,
                ActionId = actionId,
                ExpectedRevision = expectedRevision,
                StateHashVersion = stateHashVersion,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Exact quarantine reconciliation proof prepared; quarantine remains active until its matching commit.");
    }

    [McpServerTool(
        Name = "spherewright_commit_quarantine_reconciliation",
        Title = "Commit an exact quarantine reconciliation",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Revalidates the exact prepared quarantine proof. A proved unknown build or upgrade updates only its original receipt and quarantine without replaying the write. A proved same-session Voyager idle pause is resumed in place and its exact write quarantine cleared, without Load, Save, action replay, outcome rewriting or budget renewal. Changed facts or another blocker refuse the transition; this is not an administrative clear.")]
    public static async Task<CallToolResult> CommitQuarantineReconciliationAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitQuarantineReconciliationAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "The exact prepared quarantine transition completed; inspect the current session before a new operation.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_move",
        Title = "Prepare normal surface movement",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Re-reads the owned-world player state and prepares a short-lived normal ground-movement order. Additive surfacePreview samples at most64m of the requested shortest surface arc using at most65 samples and at most130 native downward rays. shoreRisk=detected warns of a possible water/shore crossing; partial/unavailable/null is not dry-ground proof. not_detected is not route clearance or guaranteed Walk: small intervening features, obstacles and the actual controller path remain unchecked. Read the agent playbook before movement: a fully observed short crossing distinguishes water in transit from an explicitly above-water terminal suffix; an aggregate warning alone does not identify the landing. This advisory evidence does not change existing hash/commit admission and never chooses or executes another target. For ordinary walking, revise risky/unknown proposals from fresh evidence before commit; after terminal arrival always fresh-read Walk, low speed and energy. Explicit allowPassiveDrift (default false) binds the latest external player inspection for an idle Drift only: speed at most0.15m/s, at most0.05m total drift within2 seconds, unchanged original non-position PlayerAction fields and exact capacity, no forge/construction/player order. Inspect moveStateBinding and its shortened expiry; do not issue another player read between prepare and commit. This does not relax terrain or post-arrival Walk proof. It never moves or teleports the player during prepare.")]
    public static async Task<CallToolResult> PrepareMoveAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        float targetX,
        float targetY,
        float targetZ,
        [Description("For ordinary Move prefer get_player_state.ordinaryMoveStateHash. Passive drift, walking preview and Native navigation retain the original player hash requirements.")]
        string expectedPlayerStateHash,
        float arrivalTolerance = 1.5f,
        int stateHashVersion = 1,
        bool allowPassiveDrift = false,
        CancellationToken cancellationToken = default,
        [Description("Read-only bounded walking preview for an idle grounded player, with goal within16m. Returns native physics-pool geometry, observed compound body dimensions, bounded candidate waypoints and per-segment clearance. MCP planning stays outside Unity. Candidate and final surface samples bind one geometry hash. No token or player order is returned. Partial/unknown geometry or surface coverage remains partial; actual motion still requires separate fresh ordinary moves.")]
        bool previewWalkingRoute = false,
        [Description("Opt-in Native same-planet navigation through PlayerNavigation.Navigate. Requires an owned local grounded player or released low-speed Drift/Fly bound to a fresh two-second inspection, unlocked thruster, no active journey, no existing navigation/order, arrivalTolerance3..5 and distance above the current Native fly threshold through the sail threshold (at most500m). The Plugin preserves current thresholds and proves complete energy funding. Require nativeSurfaceNavigation evidence before committing once. Completion proves Native Fly, surface-projected arrival and release of the original navigation task (hasTask, navigating and useFly all false). Read finalSurfaceDistanceMetres, movementState and nativeDescentRequested. Normal descent and water drift may continue through a fresh movement action. Optional nativeNavigationMaximumGameTicks accepts only 1800 or 3600 when useNativeNavigation=true. Omitted means 3600. 1800 reserves 900 ticks for landing and allows at most 900 ticks of navigation work, while still requiring energy for the full 1800-tick window. No automatic fallback.")]
        bool useNativeNavigation = false,
        [Description("Only after explicit user consent to cancel this unowned local navigation. Copy cancelChallenge and exact target from get_player_state.")] string? cancelNavigationChallenge = null,
        [Description("True only if the user explicitly agreed in this conversation to stop that exact route. Never infer approval.")] bool userConfirmedInConversation = false,
        [Description("Optional Native navigation total game-tick cap. Only 1800 or 3600 is accepted, and only with useNativeNavigation=true. Omitted retains 3600. The 1800 option reserves 900 ticks for landing and requires full 1800-tick energy funding.")]
        long? nativeNavigationMaximumGameTicks = null)
    {
        var request = new PrepareMoveRequest
        {
            CancelNavigationChallenge = cancelNavigationChallenge, UserConfirmedInConversation = userConfirmedInConversation,
            PlanetId = planetId, Target = new Vector3Snapshot { X = targetX, Y = targetY, Z = targetZ },
            ArrivalTolerance = arrivalTolerance, ExpectedPlayerStateHash = expectedPlayerStateHash,
            StateHashVersion = stateHashVersion, AllowPassiveDrift = allowPassiveDrift,
            PreviewWalkingRoute = previewWalkingRoute,
            UseNativeNavigation = useNativeNavigation,
            NativeNavigationMaximumGameTicks = nativeNavigationMaximumGameTicks,
        };
        if (cancelNavigationChallenge is not null || userConfirmedInConversation)
        {
            // Zero tolerance is outside the legacy movement range. A mismatched Plugin
            // cannot create an ordinary move plan from a cancellation request.
            request.ArrivalTolerance = 0;
            if (arrivalTolerance != 1.5f || !NavigationCancellationPolicy.Valid(request))
                return InvalidSurvey("Cancellation requires explicit consent, the inspected target, player hash and cancelChallenge alone.");
            var resultCancel = await bridgeClient.PrepareMoveAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
            if (resultCancel.Success && !NavigationCancellationPolicy.Matches(request, resultCancel.Value))
                return InvalidSurvey("The Plugin did not echo the exact cancellation challenge. No movement token is exposed.");
            return ToToolResult(resultCancel, "Only cancellation of this exact navigation was prepared. No descent.");
        }
        var navigationError = NativeSurfaceNavigationPolicy.ValidateRequest(request);
        if (navigationError is not null)
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, navigationError, false,
                "Use exclusive Native navigation arguments with arrivalTolerance3..5.")), "Native navigation rejected.");
        var error = Spherewright.Bridge.Core.Safety.WalkingRoutePlanner.ValidateRequest(request);
        if (error is not null)
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, error, false, "Use a bounded stationary walking observation.")), "Walking preview rejected.");
        if (useNativeNavigation)
        {
            var navigation = await bridgeClient.PrepareMoveAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
            if (navigation.Success && !NativeSurfaceNavigationPolicy.ConfirmsEcho(sessionId, request, navigation.Value))
                navigation = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                    "The Plugin did not confirm the exact funded Native planetary navigation plan.", false,
                    "Use coherent Plugin/MCP files and fresh player/threshold evidence."));
            return ToToolResult(navigation, "Native planetary navigation prepared. Verify surface arrival and release of the original task.");
        }
        if (previewWalkingRoute)
        {
            var preview = await ObserveWalkingRouteAsync(bridgeClient, sessionId, request, cancellationToken).ConfigureAwait(false);
            return ToToolResult(preview, "Read-only walking-route observation. Inspect geometry and terrain coverage; use fresh ordinary moves for execution.");
        }
        var result = await bridgeClient.PrepareMoveAsync(
            sessionId,
            new PrepareMoveRequest
            {
                PlanetId = planetId,
                Target = new Vector3Snapshot { X = targetX, Y = targetY, Z = targetZ },
                ArrivalTolerance = arrivalTolerance,
                ExpectedPlayerStateHash = expectedPlayerStateHash,
                StateHashVersion = stateHashVersion,
                AllowPassiveDrift = allowPassiveDrift,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Normal surface-movement plan prepared; no player order was issued.");
    }

    [McpServerTool(
        Name = "spherewright_commit_move",
        Title = "Commit prepared normal surface movement",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Starts the prepared movement through DSP's Player.Order path and returns a pollable action. Poll its actionId to terminal. On position_stalled or route_stalled, follow the opening-movement playbook and never retry the same target. Inspect nearby objects including belts and sorters/inserters; center distance alone is not walking clearance. It never writes player position.")]
    public static async Task<CallToolResult> CommitMoveAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitMoveAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Normal movement order accepted; poll its actionId for game-tick completion.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_interplanetary_flight",
        Title = "Prepare a normal same-star planet flight",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Binds a destination in the current star, Drive Engine level2, funded core/fuel and fresh snapshots. The default is a solid-to-solid flight using local planet/star hashes. useGasAtmosphere explicitly selects one solid-to-gas or gas-to-solid leg in that star. Require plannedGasAtmosphereFlight arrival or departure. Gas arrival holds native Fly with a funded return reserve. planetId0 is exclusively an exact paused saved-space original-home return. A resident home-planet Sail source requires savedHomeReturnPredecessorActionId and a known-terminal-failed attestation; it creates a new conserved safety continuation without replay or original-result changes. For either saved-source role: use spaceTransit.originalHomePlanetId and returnHomeStateHash from fresh player read, explicit finite stoppedSpaceReturnMaximumGameTicks and stoppedSpaceReturnMaximumWallSeconds, and require plannedStoppedSpaceHomeReturn=true. Preserves the failed original flight, cumulative spent, original return/energy/warper floors; no checkpoint load or warp entry. Strict native landing and a covering normal save precede healthy handoff. Prepare never launches or changes movement.")]
    public static async Task<CallToolResult> PrepareInterplanetaryFlightAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        int destinationPlanetId,
        string expectedPlayerStateHash,
        string expectedStarSystemStateHash,
        [Description("From 0.8 through 1 for ordinary and outbound flight. With explicit gas-atmosphere departure, from 0.5 through 1 plus at least 120 MJ of core and the separate total flight-energy budget.")] double minimumCoreEnergyRatio = 0.95d,
        int stateHashVersion = 1,
        CancellationToken cancellationToken = default,
        [Description("For a saved Sail source only: explicit finite cap within the conserved original remaining return reserve; 0 rejects this special role.")] long stoppedSpaceReturnMaximumGameTicks = 0,
        [Description("For a saved Sail source only: fresh finite wall allowance, above0 and at most21600 seconds. Does not change the original Journey deadline.")] double stoppedSpaceReturnMaximumWallSeconds = 0,
        [Description("Only a new exact saved-source home-return continuation: original known-failed return action ID. Its protected entry and all elapsed ticks bind the remaining scope; never replays that action.")] string? savedHomeReturnPredecessorActionId = null,
        [Description("Immediate caller attestation of the identified original terminal failure. Does not change or prove the old outcome; unknown/pending may not be attested.")] bool priorHomeReturnKnownTerminalFailed = false,
        [Description("Opt in to live same-star flight with exactly one gas endpoint and one solid endpoint. Arrival reserves energy for the return. Departure requires native local Fly.")] bool useGasAtmosphere = false)
    {
        var result = await bridgeClient.PrepareInterplanetaryFlightAsync(
            sessionId,
            new PrepareInterplanetaryFlightRequest
            {
                PlanetId = planetId,
                DestinationPlanetId = destinationPlanetId,
                ExpectedPlayerStateHash = expectedPlayerStateHash,
                ExpectedStarSystemStateHash = expectedStarSystemStateHash,
                MinimumCoreEnergyRatio = minimumCoreEnergyRatio,
                StateHashVersion = stateHashVersion,
                UseGasAtmosphere = useGasAtmosphere,
                StoppedSpaceReturnMaximumGameTicks=stoppedSpaceReturnMaximumGameTicks,
                StoppedSpaceReturnMaximumWallSeconds=stoppedSpaceReturnMaximumWallSeconds,
                SavedHomeReturnPredecessorActionId=savedHomeReturnPredecessorActionId,
                PriorHomeReturnKnownTerminalFailed=priorHomeReturnKnownTerminalFailed,
            },
            cancellationToken).ConfigureAwait(false);
        if((planetId==0 || savedHomeReturnPredecessorActionId is not null) && result.Success
            && (result.Value?.PlannedStoppedSpaceHomeReturn!=true
                || result.Value.PlannedSavedHomeReturnPredecessorActionId!=savedHomeReturnPredecessorActionId))
            result=BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not confirm exact paused-source original-home-only return; no token is exposed.",false,
                "Keep generic automation stopped and use matching source bytes."));
        if (useGasAtmosphere && result.Success
            && result.Value?.PlannedGasAtmosphereFlight is not (InterplanetaryGasFlightModes.Arrival or InterplanetaryGasFlightModes.Departure))
            result = BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not confirm the explicit gas-atmosphere flight plan.", false,
                "Use matching Plugin and MCP source bytes before preparing again."));
        return ToToolResult(result, "Same-star flight plan prepared; no movement or simulation was started.");
    }

    [McpServerTool(
        Name = "spherewright_commit_interplanetary_flight",
        Title = "Launch and land a prepared same-star flight",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Uses DSP's native flight/sail transition and sail-energy functions to launch, steer, brake, and arrive at the bound planet. Poll to terminal: a transient Walk tick does not complete landing or cancel an unfinished exact shore order. A solid arrival requires 600 consecutive grounded low-speed ticks. A gas arrival requires 600 consecutive stable Fly ticks near native hover altitude with the planned return-energy reserve. For ordinary flights, terminal recovery_required requires its matching protected recovery flow. Saved-source home returns instead preserve the current complete LastExit and use a new explicitly bound continuation; never load an older checkpoint or replay a failed action. First paid-control evidence is not terminal arrival. It never teleports, grants fuel, or enables sandbox fast travel.")]
    public static async Task<CallToolResult> CommitInterplanetaryFlightAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitInterplanetaryFlightAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Normal same-star flight accepted; poll its actionId through landing.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_harvest",
        Title = "Prepare normal manual harvesting",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Binds an inspected vein or vegetation node and the current player state. The prepared approach uses the Native resource and player body radii and is returned in plannedPosition. Yield and movement still require the original terminal and Native readback.")]
    public static async Task<CallToolResult> PrepareHarvestAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string resourceKind,
        [Description("Resource node ID returned by spherewright_list_resource_nodes or spherewright_inspect_resource_node; factory object IDs are a separate namespace and are invalid here.")] int nodeId,
        int requestedYieldCount,
        string expectedResourceStateHash,
        [Description("Use stateHash or workPlayerStateHash to tolerate concurrent craft progress. Inventory, position, task counts and fuel remain bound.")]
        string expectedPlayerStateHash,
        int stateHashVersion = 1,
        CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.PrepareHarvestAsync(
            sessionId,
            new PrepareHarvestRequest
            {
                PlanetId = planetId,
                ResourceKind = resourceKind,
                NodeId = nodeId,
                RequestedYieldCount = requestedYieldCount,
                ExpectedResourceStateHash = expectedResourceStateHash,
                ExpectedPlayerStateHash = expectedPlayerStateHash,
                StateHashVersion = stateHashVersion,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Normal manual-harvest plan prepared; resource and inventory are unchanged.");
    }

    [McpServerTool(
        Name = "spherewright_commit_harvest",
        Title = "Commit prepared normal manual harvesting",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Starts DSP's normal player mining order. Walking, mining time, energy use, node depletion, and item delivery remain game-driven.")]
    public static async Task<CallToolResult> CommitHarvestAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitHarvestAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Normal manual-harvest order accepted; poll its actionId for conservation readback.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_handcraft",
        Title = "Prepare a normal replicator task",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Validates an unlocked handcraft recipe against the live player inventory through MechaForge's test path and returns a no-side-effect plan.")]
    public static async Task<CallToolResult> PrepareHandcraftAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        int recipeId,
        int count,
        [Description("Use the exact stateHash, or workPlayerStateHash to tolerate craft progress and drone scheduling for ordinary builds, handcrafts and player/warehouse transfers only.")]
        string expectedPlayerStateHash,
        int stateHashVersion = 1,
        CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.PrepareHandcraftAsync(
            sessionId,
            new PrepareHandcraftRequest
            {
                PlanetId = planetId,
                RecipeId = recipeId,
                Count = count,
                ExpectedPlayerStateHash = expectedPlayerStateHash,
                StateHashVersion = stateHashVersion,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Normal replicator plan prepared; no material or queue state changed.");
    }

    [McpServerTool(
        Name = "spherewright_commit_handcraft",
        Title = "Commit a prepared normal replicator task",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Queues the prepared recipe through MechaForge.AddTask so normal ingredients, energy, time, and output delivery apply.")]
    public static async Task<CallToolResult> CommitHandcraftAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitHandcraftAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Normal replicator task accepted; poll its actionId for product readback.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_select_research",
        Title = "Prepare normal technology selection",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Validates a runtime technology, prerequisites, level, and queue without mutation. Default enqueues normally and advertises researchQueueReadbackVersion=1 for its immediate queue/progress/material preservation receipt; missing/zero is legacy or unproved. itemBudget research-consumption is this level's native total requirement, not an enqueue debit or remaining cost; int.MaxValue may be a capped projection. Explicit prioritizeQueued=true moves an already queued non-head technology to the front. Optional researchPaused=true pauses the existing queue through Native PauseTechQueue; false resumes through ResumeTechQueue. Pause control binds techId to the existing head, preserves the complete queue, progress, inventory and research buffers, and requires matching plannedResearchPaused plus version1 readback. Priority and pause control are mutually exclusive. A paused queue retains its matrix buffers. Fresh selection hash required; duplicate-level or invalid queues reject. In a landed remote journey, an active prospective queue must be verified factory-only recipe or Native Dyson-latitude research with no completion awards or mecha inputs/buffer; a paused queue may retain buffered points and reward metadata while paused. Return reserves remain required. Other remote research remains unsupported. No research progress or unlocks are granted.")]
    public static async Task<CallToolResult> PrepareSelectResearchAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        int techId,
        string expectedSelectionStateHash,
        int stateHashVersion = 1,
        bool prioritizeQueued = false,
        CancellationToken cancellationToken = default,
        bool? researchPaused = null,
        [Description("Remove one unique pending non-head technology with no queued dependants. Exclusive with pause and priority.")] bool removeQueued = false)
    {
        if (removeQueued && (prioritizeQueued || researchPaused.HasValue))
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, "Removal is exclusive with pause and priority.", false,
                "Request a single queue operation.")), string.Empty);
        var result = await bridgeClient.PrepareSelectResearchAsync(
            sessionId,
            new PrepareSelectResearchRequest
            {
                PlanetId = planetId,
                TechId = techId,
                ExpectedSelectionStateHash = expectedSelectionStateHash,
                PrioritizeQueued = prioritizeQueued,
                RemoveQueued = removeQueued,
                ResearchPaused = researchPaused,
                StateHashVersion = stateHashVersion,
            },
            cancellationToken).ConfigureAwait(false);
        if (removeQueued && result.Success && (result.Value?.PlannedRemovedTechId != techId
            || result.Value.ResearchQueueReadbackVersion != 1 || result.Value.PlannedResearchPaused.HasValue))
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady, "The Plugin did not bind the requested technology removal.", false,
                "Use matching Plugin and MCP builds.")), string.Empty);
        if (researchPaused.HasValue && result.Success
            && (result.Value is null || result.Value.PlannedResearchPaused != researchPaused
                || result.Value.ResearchQueueReadbackVersion != 1))
            return ToToolResult(BridgeCallResult<PreparedNormalAction>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "Native research pause and material-preservation proof is unavailable for this cohort.",
                false,
                "Use a coherent Plugin/MCP cohort with the requested pause direction and version1 readback.")),
                "Native research pause proof unavailable.");
        return ToToolResult(result, "Normal technology-selection plan prepared; research state is unchanged.");
    }

    [McpServerTool(
        Name = "spherewright_commit_select_research",
        Title = "Commit prepared normal technology selection",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Applies the exact prepared native enqueue or explicit queued-tech priority change. Priority uses native SortTechQueue, preserves all other order, verifies research progress and inventory immediately, and returns researchQueueReadback. Poll to terminal then fresh progression. No hashes, matrices or unlock flags are added.")]
    public static async Task<CallToolResult> CommitSelectResearchAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var request = CreateCommitRequest(sessionId, planetId, planToken, idempotencyKey);
        var result = await bridgeClient.CommitSelectResearchAsync(sessionId, request, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Normal technology queue accepted the selection.");
    }

    [McpServerTool(
        Name = "spherewright_get_action_result",
        Title = "Get a retained Spherewright action result",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns the current or terminal state of an action accepted by this Plugin process. It does not repeat the action. Retain terminal results promptly: ordinary normal-action receipts may expire after their configured completion-retention window; active, uncertain/recovery and checkpoint-bound flight evidence is retained, with new normal commits refused at capacity. Missing old evidence never proves non-execution or authorizes replay. Transfer beforeTargetAmount/afterTargetAmount and itemDeltas describe the synchronous completedAtGameTick boundary, not a later warehouse inventory after normal logistics. A host reporting error does not authorize replaying an accepted action.")]
    public static async Task<CallToolResult> GetActionResultAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Action ID returned by a Spherewright commit.")] string actionId,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default,
        [Description("Optional extra wait for this exact action to become terminal, 0 to 5000 ms. Returns the latest observation at timeout.")] int waitMilliseconds = 0)
    {
        if (waitMilliseconds is < 0 or > 5000)
            return ToToolResult(BridgeCallResult<ActionResultSnapshot>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, "waitMilliseconds must be in [0, 5000].", false,
                "Use zero for an immediate observation.")), string.Empty);

        var request = new GetActionResultRequest { ActionId = actionId };
        var result = await bridgeClient.GetActionResultAsync(request, cancellationToken).ConfigureAwait(false);
        if (waitMilliseconds > 0 && result.Value is { Terminal: false })
        {
            // Poll retained receipts on the MCP side only. Never block Unity or issue a second commit.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(waitMilliseconds);
            try
            {
                while (result.Value is { Terminal: false })
                {
                    await Task.Delay(150, deadline.Token).ConfigureAwait(false);
                    result = await bridgeClient.GetActionResultAsync(request, deadline.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
            {
                // Return the last successful read, including its original nonterminal state.
            }
        }
        return ToToolResult(result, "Retained action state captured without repeating the action.");
    }

    [McpServerTool(
        Name = "spherewright_list_assemblers",
        Title = "List assemblers in the owned ordinary world",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Lists a bounded page of assembler snapshots from the active Spherewright-owned ordinary world. It refuses unowned game sessions. This is not a list of every production device: matrix recipes use labs, not assemblers. Use spherewright_list_factory_entities with componentKind=lab for matrix production/research. Choose component families from the runtime recipe catalog; no match in one family or partial page does not prove no producer/consumer exists.")]
    public static async Task<CallToolResult> ListAssemblersAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Maximum assemblers to return, from 1 through 100.")] int limit = 50,
        [Description("Opaque continuation cursor from a previous result, or an empty string to start.")] string cursor = "",
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.ListAssemblersAsync(
            sessionId,
            new ListAssemblersRequest { Limit = limit, Cursor = string.IsNullOrEmpty(cursor) ? null : cursor },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Assembler page captured from the owned ordinary world.");
    }

    [McpServerTool(
        Name = "spherewright_inspect_assembler",
        Title = "Inspect an assembler in the owned ordinary world",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns one validated assembler snapshot from the active Spherewright-owned ordinary world. It refuses stale entities and unowned game sessions.")]
    public static async Task<CallToolResult> InspectAssemblerAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Current assembler entity ID returned by spherewright_list_assemblers.")] int entityId,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.InspectAssemblerAsync(
            sessionId,
            new InspectAssemblerRequest { EntityId = entityId },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Assembler snapshot captured from the owned ordinary world.");
    }

    [McpServerTool(
        Name = "spherewright_get_build_catalog",
        Title = "Get the current unlocked ordinary build catalog",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns building and recipe candidates with native unlock/availability flags from the owned world's runtime prototypes. Optional fuelPowerProfile reports ordinary thermal/fusion base generation and full-load fuel energy in joules per tick plus the native fuel type mask. Null/missing is unknown, not zero. These catalog ratings are not live generation, inventory or sustainable supply and do not grant Foundry planned-generation credit. It refuses unowned sessions and never changes game state.")]
    public static async Task<CallToolResult> GetBuildCatalogAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Current session ID returned by spherewright_get_session_state.")] string sessionId,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.GetBuildCatalogAsync(sessionId, cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Live build catalog with native availability flags captured from the owned ordinary world.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_new_game",
        Title = "Prepare a standard peaceful new game",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Creates a short-lived, single-use plan for a fresh peaceful 1x world with sandbox mode disabled. This prepare step does not start a game or write a save.")]
    public static async Task<CallToolResult> PrepareTestWorldAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Galaxy seed from 0 through 99999999.")] int galaxySeed = 13572468,
        [Description("Galaxy star count from 20 through 80.")] int starCount = 32,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.PrepareTestWorldAsync(
            new PrepareTestWorldRequest { GalaxySeed = galaxySeed, StarCount = starCount },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Standard peaceful new-world plan prepared; no game state changed.");
    }

    [McpServerTool(
        Name = "spherewright_commit_new_game",
        Title = "Create the prepared standard peaceful world",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Consumes one unexpired plan to start a fresh peaceful 1x non-sandbox world through DSP's official new-game flow. Requires writes enabled and a UUID idempotency key. After creation, read MCP resource spherewright://agent/playbooks/opening-movement-v1 before the first gameplay action.")]
    public static async Task<CallToolResult> CommitTestWorldAsync(
        [Description("Injected authenticated bridge client.")] IBridgeClient bridgeClient,
        [Description("Single-use plan token returned by spherewright_prepare_new_game.")] string planToken,
        [Description("UUID reused for retries of this exact commit.")] string idempotencyKey,
        [Description("Cancellation token supplied by the MCP host.")] CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.CommitTestWorldAsync(
            new CommitTestWorldRequest { PlanToken = planToken, IdempotencyKey = idempotencyKey },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "Standard peaceful Spherewright world creation accepted.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_save_import",
        Title = "Prepare confirmation-gated import of the loaded save",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Creates a no-game-side-effect plan bound to the exact currently loaded unowned session and revision. After this tool succeeds, stop and explicitly ask the user the returned confirmationPrompt—even if import was requested earlier. Do not call spherewright_commit_save_import until a subsequent user message clearly confirms. The original save remains unchanged; journal history starts at import.")]
    public static async Task<CallToolResult> PrepareUserSaveImportAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.PrepareUserSaveImportAsync(
            sessionId,
            new PrepareUserSaveImportRequest
            {
                ExpectedRevision = expectedRevision,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "A single-use owned-copy import plan was prepared with no game or save side effect. Ask the user the returned confirmationPrompt now; do not commit before their subsequent explicit confirmation.");
    }

    [McpServerTool(
        Name = "spherewright_commit_save_import",
        Title = "Clone and adopt the user-confirmed loaded save",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Consumes one prepared import plan only after a subsequent explicit user confirmation in the current conversation. Set all three confirmation fields true only when that later user message clearly authorizes this exact prepared import. Uses DSP's normal save API to create and verify a new internally named owned copy; it never names, enumerates, loads, overwrites, renames, or deletes the original save.")]
    public static async Task<CallToolResult> CommitUserSaveImportAsync(
        IBridgeClient bridgeClient,
        string sessionId,
        string planToken,
        string idempotencyKey,
        [Description("True only after a subsequent user message explicitly confirms this exact prepared import in the current conversation.")] bool userConfirmedInConversation,
        [Description("Acknowledge that the original save will not be overwritten, renamed, or deleted.")] bool acknowledgeOriginalSaveRemainsUnchanged,
        [Description("Acknowledge that the journal starts at import and does not reconstruct earlier first-time events.")] bool acknowledgeJournalStartsAtImport,
        CancellationToken cancellationToken = default)
    {
        var result = await bridgeClient.CommitUserSaveImportAsync(
            sessionId,
            new CommitUserSaveImportRequest
            {
                PlanToken = planToken,
                IdempotencyKey = idempotencyKey,
                UserConfirmedInConversation = userConfirmedInConversation,
                AcknowledgeOriginalSaveRemainsUnchanged = acknowledgeOriginalSaveRemainsUnchanged,
                AcknowledgeJournalStartsAtImport = acknowledgeJournalStartsAtImport,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "The explicitly confirmed current-world import reached a terminal result; the original save was not addressed or modified.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_resume_owned_game",
        Title = "Prepare one-time resume of the exact owned world",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("For explicit open_saved_last_exit only, an already consumed token may identify current saved data through paired protected consumption records, unchanged Journal and complete current source coverage. Native derives a separate open-only identity; the consumed action, old outcome and task authority are never renewed. Explicit open_saved_last_exit opens only the fixed complete LastExit at equal minimum/expectedRecoveryGameTick, covering all known progress and current primary, with opensExactLastExitOnly=true. It pauses at Native LoadComplete and grants no healthy automation or rollback. A separately explicit continueCompletedHomeSave=true can bind the completed successful Home return to the exact latest LastExit and allow one ordinary Home Save after Native and Journal adoption; it grants no ticks and never replays the return. Ordinary opening defaults to open_saved_primary: verify the saved world independently of old automation expiry, load paused, and keep old tasks stopped. No automatic save, charging or task renewal. For an initial outbound already observed terminally failed at the selected remote world, authorize_failed_landing_last_exit requires the exact accounted LastExit boundary, known-failure attestation, unchanged original tick budget and a new bounded Native safety admission; it never rewrites the old failure. Explicit authorize_remote_primary_recovery instead requires a NEW separately owner-authorized finite window for the current remote normal save, exact digest confirmation and unchanged original Journey reserves/outcomes. An existing return-only task can instead use resume_return_only_task with the exact current fixed LastExit, recover_and_return_only scope, unchanged remaining ticks and no charging; a proposed new finite wall window needs separate owner authority. Prepare from an idle main menu: gameLoaded=false is expected, not a load failure. Use the current restartResumeAvailable/restartResumeToken; prepare checks native preload/menu/no-loader readiness, protected ticket and durable Journal. Do not wait for gameLoaded=true before prepare. The explicit legacy default healthy restart mode selects the exact ticket-bound primary; real quarantine selects a qualifying fixed LastExit. Only after explicit user conversation confirmation may verified_newer_lastexit bind a newer fixed LastExit to an exact approved tick and known progress floor. It verifies embedded full identity, current version, peaceful mode and bounded full-file evidence; commit rechecks and adoption must cover the candidate tick. No automatic fallback, arbitrary names, autosave selection, enumeration, ticket consumption or load during prepare.")]
    public static async Task<CallToolResult> PrepareOwnedWorldResumeAsync(
        IBridgeClient bridgeClient,
        string resumeToken,
        CancellationToken cancellationToken = default,
        [Description("open_saved_last_exit requires equal exact minimum/expectedRecoveryGameTick, complete current LastExit coverage and digest confirmation; it never accepts unstored progress loss or grants execution. open_saved_primary is the ordinary-opening default: expired automation does not prevent opening the saved world, and old tasks remain stopped. authorize_remote_primary_recovery is a separate NEW finite automation authorization for the exact current remote primary or ticket-bound fixed LastExit, with full Native admission and conserved original tick/energy/warper budgets. It accepts no prior-action outcome attestation. resume_return_only_task continues only an existing granted return-only task from its exact current fixed LastExit and protected progress boundary. It requires expectedRecoveryGameTick and recover_and_return_only scope; it grants no ticks, resources or charging and accepts no prior-outcome claims. An optional new absolute wall deadline, at most3600 seconds, requires applicable explicit owner authority and digest confirmation; a matching standing grant needs no repeated conversation approval; omission retains the original effective window. Full Native control admission, normal Save and a fresh healthy credential still precede success. resume_home_primary_after_discard loads the latest same-world Home primary after the owner explicitly discards live progress. It requires the exact primary tick, observed floor, a stopped quarantined owner, no active travel and confirmation of the disclosed digest. Explicit legacy execution/recovery modes: default, verified_newer_lastexit, reauthorize_expired_primary, reauthorize_expired_autosave0, reauthorize_fixed_autosave0, reauthorize_preapproved_expired_autosave0, reauthorize_version_changed_primary, reauthorize_failed_remote_last_exit, or continue_completed_remote_last_exit. The completed mode requires an immediate known-completed attestation and current context, inherits the same window/origin without new budget and prohibits charging. The failed-remote mode requires the independently captured current context, active quarantine credential, immediate known-terminal-failed attestation and finite proposal; it is never a default fallback or an old commitment opening. The expired-primary mode previews the exact expired primary and original Journal, discloses sourceGameVersion/targetGameVersion and requires subsequent conversation confirmation. Fixed AutoSave0 modes require a known floor and exact authorized candidate tick; prepare never accepts confirmation. Expired AutoSave0 uses expired healthy provenance and evidence version3; active fixed AutoSave0 uses an active healthy credential and evidence version6. It alone may retain a bounded continuous append-only Journal tail, binds the complete Journal hash at prepare and commit, requires the AutoSave0 candidate and protected primary to prove the same Native world identity, echoes exactNativeWorldIdentityVerified=true, and reports requiredProgressFloorGameTick. The opt-in preapproved-expired mode uses expired healthy provenance and evidence version5. All three require the same supported or locally trial-approved source/runtime/candidate version and recognized save layout, exact identity and original durable Journal; no migration or fallback. The preapproved-expired mode accepts only an existing explicit conversation grant matching this exact candidate and known floor; generic continuation is not authority. For active fixed AutoSave0 an existing explicit conversation grant matching the disclosed candidate suffices at commit without asking again; generic continue is not authority for another candidate. Expired-primary supports only exact researched directional pairs: 0.10.34.28529 to 0.10.35.29057 or 0.10.35.29088, 0.10.35.29088 to 0.10.35.29104, 0.10.35.29104 to 0.10.35.29131, 0.10.35.29131 to 0.10.35.29145, 0.10.35.29145 to 0.10.35.29151, and proven direct 0.10.35.29088 to 0.10.35.29151. The final two pairs are expired-primary only. Direct adoption preserves the Journal prefix and records one real transition. "
            + "The additional trial path is limited to expired primaries from " + OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion
            + " to " + OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion
            + " and requires exact-build trial approval and separate confirmation after prepare. Only this trial pair can add a sixth transition. Active-primary evidence5/6 stays unchanged. "
            + "Version-changed-primary uses unchanged active healthy provenance only for 29104 to29131 with evidence5 or 29131 to29145 with evidence6, the exact recorded primary tick and original Journal; subsequent explicit confirmation of its pair-specific prepared disclosure is required. Default resume still requires equal versions. Unknown pairs and downgrades reject. Never renew/edit ticket expiry.")] string recoveryMode = OwnedWorldResumeModes.OpenSavedPrimary,
        [Description("Caller attests to actual explicit user confirmation in the conversation; never infer it.")] bool userConfirmedInConversation = false,
        [Description("Known latest progress; required for verified recovery or exact explicitly approved primary progress loss.")] long? minimumRecoveryGameTick = null,
        [Description("Exact explicitly authorized candidate tick; required for resume_return_only_task, verified_newer_lastexit, fixed AutoSave0 modes and explicit primary progress loss. No slot selection.")] long? expectedRecoveryGameTick = null,
        [Description("Optional one-shot absolute UTC cap for a quarantined remote default continuation, or required for reauthorize_failed_remote_last_exit or authorize_remote_primary_recovery. Requires a fresh disclosed proposal, applicable explicit conversation authority and its exact confirmationDigest; matching existing authority does not require asking again. Never changes the original journey deadline or tick budget. For resume_return_only_task, omission retains the existing effective window; a new at-most3600-second window needs applicable explicit owner authority; a matching standing grant needs no repeated conversation approval.")] DateTimeOffset? recoveryDeadlineUtc = null,
        [Description("resume_return_only_task requires recover_and_return_only, including when its deadline is omitted. Other recovery-window modes require continue_original_finite_task; otherwise empty.")] string recoveryScope = "",
        [Description("Optional natural-charge tick cap, 1..18000, inside the original remaining game ticks and five-minute adoption limit. Must be0 for resume_return_only_task.")] long maximumChargeGameTicks = 0,
        [Description("Optional natural-charge wall cap, greater than0 and at most300 seconds; never extends the original five-minute adoption lease. Must be0 for resume_return_only_task.")] double maximumChargeWallSeconds = 0d,
        [Description("Optional already-consumed credential for exactly one prior failed remote resume; requires priorSourceFingerprint and priorActionKnownTerminalFailed together. Never replays that action or selects a file.")] string priorConsumedResumeToken = "",
        [Description("Exact sha256 source-fingerprint witness for the prior consumed authorization. The Plugin opens its original commitment against current route, checkpoint, Journal and primary; no path or JSON input.")] string priorSourceFingerprint = "",
        [Description("Explicit caller attestation, supported by the original action receipt, that the exact prior resume terminally failed with no unknown outcome. Consumption is not a Native durable terminal certificate. Unknown or unobserved outcomes must not be asserted as failed.")] bool? priorActionKnownTerminalFailed = null,
        [Description("Optional additional exact legacy source fingerprint for one explicitly formatted V2 predecessor. Requires all three prior-failure fields; binds exactly four fixed consumed-record replicas and two commitment openings. No arbitrary ancestry, path or JSON input.")] string priorLegacySourceFingerprint = "",
        [Description("Optional exact middle source fingerprint for one fixed V3 predecessor. Requires the newest priorSourceFingerprint, oldest priorLegacySourceFingerprint, consumed token and explicit known-terminal-failure attestation. Exactly six fixed replicas and three openings; no fourth generation or arbitrary ancestry.")] string priorIntermediateSourceFingerprint = "",
        [Description("Required only for recoveryMode=reauthorize_failed_remote_last_exit: independently captured exact current remote-context sha256 fingerprint, not a path or JSON. Requires the immediate consumed token and known-terminal-failed caller attestation, with no legacy source witnesses. Active quarantined fixed LastExit only, exact zero-progress landed+1 edge, complete Journal/current primary/original checkpoint binding and charge caps no greater than prior authorization. Fresh disclosure and applicable explicit authority are required; this is new current-context authorization, never an opened old commitment or durable Native terminal certificate.")] string expectedRemoteRecoveryContextFingerprint = "",
        [Description("Optional default-only legacy local-Move outcome_unknown carrier, at most64KiB immutable UTF-8 JSON; no path. Kind/failure/source revision are caller-attested protected public captures, not authenticated Native outcome proof. Exact documented eight-field schema, current quarantined ticket/full LastExit/primary/successful checkpoint/Journal binding and fresh strict adoption remain required. Cannot combine with prior-failure witnesses or another recovery mode.")] string legacyLocalMoveUnknownEvidenceJson = "",
        [Description("Lowercase64hex SHA256 of the exact UTF-8 legacyLocalMoveUnknownEvidenceJson, required together. A matching hash binds bytes, not their truth. MCP withholds a plan unless the Plugin echoes this exact hash and explicit caller-attestation disclosure; commit retains the original unknown result.")] string expectedLegacyLocalMoveUnknownEvidenceHash = "",
        [Description("Only for continue_completed_remote_last_exit: explicit caller attestation backed by the retained original Native receipt that the immediately prior resume terminally completed. It is never inferred from consumption or substituted for failed/unknown. This mode inherits the identical existing absolute window and original origin; it accepts no new deadline/caps and prohibits new charging.")] bool? priorActionKnownTerminalCompleted = null,
        [Description("Only with open_saved_primary, resume_home_primary_after_discard or authorize_remote_primary_recovery: the owner explicitly accepts losing the unstored progress between minimumRecoveryGameTick (the known or observed floor) and expectedRecoveryGameTick (the exact complete primary). No arbitrary older save or automatic fallback is available. For open_saved_primary, days of absence or an expired automation credential/Journey never expire saved-world access; the exact world loads paused, old automation remains stopped and no automatic Save/charging occurs. Without this flag, the current primary must cover known progress, or the fixed LastExit must exactly equal the current credential minimum tick while the primary is older. Another progress boundary and arbitrary save selection remain forbidden.")] bool acceptUnstoredProgressLoss = false,
        [Description("Only authorize_remote_primary_recovery: separately owner-approved game ticks above the immutable original journey cap, 0..5184000. This amount is not stacked with a prior proposal. Original spent time, return ticks, energy and warpers remain charged/reserved. The prepared original/effective caps and this exact amount must match the conversation grant and confirmationDigest before commit.")] long additionalVoyagerGameTicks = 0,
        [Description("Optional NEW bounded native surface recovery target. Supply all three coordinates only with explicit authorize_remote_primary_recovery and a separately confirmed finite budget; requires exact fresh disclosure and grounded idle before general work. Never replay an unknown target.")] float? surfaceRecoveryTargetX = null,
        [Description("Y coordinate of the same explicit new surface recovery target.")] float? surfaceRecoveryTargetY = null,
        [Description("Z coordinate of the same explicit new surface recovery target.")] float? surfaceRecoveryTargetZ = null,
        [Description("For a successful-outbound saved surface source, provide the exact caller-observed saved game tick to bind and recheck. This does not authenticate an earlier live capture or permit progress loss.")] long? surfaceRecoveryExpectedSourceGameTick = null,
        [Description("Explicitly recover the fixed LastExit when this managed world was normally saved under another name. Requires its exact content hash, matching native world-creation identity, saved tick, original Journey and Journal. This never chooses an arbitrary save or changes the old action outcome.")] bool restoreRenamedLastExitIdentity = false,
        [Description("Exact independently observed complete-file SHA-256 of the fixed LastExit as sha256: plus lowercase hex, required only with restoreRenamedLastExitIdentity.")] string expectedRenamedLastExitContentHash = "",
        [Description("Only with recoveryMode=open_saved_last_exit: explicitly continue the exact already completed successful return by opening the exact latest LastExit once, then allow only the documented one Home Save. Requires equal exact minimumRecoveryGameTick and expectedRecoveryGameTick, a matching fresh evidence echo and digest confirmation. Grants no game ticks or other operations; never replays a historical action.")] bool continueCompletedHomeSave = false,
        [Description("Only with recoveryMode=open_saved_last_exit and mutually exclusive with continueCompletedHomeSave: open the exact latest LastExit only to finish one ordinary Save for a Journey whose Home Save is already durably closed. Requires equal exact minimumRecoveryGameTick and expectedRecoveryGameTick plus the exact closed-Journey, prior-open, Save, checkpoint, ticket and Journal echo. It grants no ticks or other operations and never replays a historical action.")] bool continueClosedHomeSave = false)
    {
        var request = new PrepareOwnedWorldResumeRequest
        {
            ResumeToken = resumeToken, RecoveryMode = recoveryMode,
            UserConfirmedInConversation = userConfirmedInConversation,
            AcceptUnstoredProgressLoss = acceptUnstoredProgressLoss,
            MinimumRecoveryGameTick = minimumRecoveryGameTick, ExpectedRecoveryGameTick = expectedRecoveryGameTick,
            RecoveryDeadlineUtc = recoveryDeadlineUtc, RecoveryScope = recoveryScope,
            MaximumChargeGameTicks = maximumChargeGameTicks, MaximumChargeWallSeconds = maximumChargeWallSeconds,
            AdditionalVoyagerGameTicks = additionalVoyagerGameTicks,
            SurfaceRecoveryTarget = surfaceRecoveryTargetX.HasValue || surfaceRecoveryTargetY.HasValue || surfaceRecoveryTargetZ.HasValue
                ? new Vector3Snapshot { X = surfaceRecoveryTargetX ?? float.NaN, Y = surfaceRecoveryTargetY ?? float.NaN, Z = surfaceRecoveryTargetZ ?? float.NaN } : null,
            SurfaceRecoveryExpectedSourceGameTick = surfaceRecoveryExpectedSourceGameTick,
            RestoreRenamedLastExitIdentity = restoreRenamedLastExitIdentity,
            ExpectedRenamedLastExitContentHash = expectedRenamedLastExitContentHash,
            ContinueCompletedHomeSave = continueCompletedHomeSave,
            ContinueClosedHomeSave = continueClosedHomeSave,
            PriorConsumedResumeToken = priorConsumedResumeToken, PriorSourceFingerprint = priorSourceFingerprint,
            PriorActionKnownTerminalFailed = priorActionKnownTerminalFailed,
            PriorActionKnownTerminalCompleted = priorActionKnownTerminalCompleted,
            PriorLegacySourceFingerprint = priorLegacySourceFingerprint,
            PriorIntermediateSourceFingerprint = priorIntermediateSourceFingerprint,
            ExpectedRemoteRecoveryContextFingerprint = expectedRemoteRecoveryContextFingerprint,
            LegacyLocalMoveUnknownEvidenceJson = legacyLocalMoveUnknownEvidenceJson,
            ExpectedLegacyLocalMoveUnknownEvidenceHash = expectedLegacyLocalMoveUnknownEvidenceHash,
        };
        var invalid = OwnedWorldRecoveryPolicy.ValidateRequest(request);
        if (invalid is not null)
        {
            var error = BridgeError.Create(BridgeErrorCodes.InvalidRequest, invalid, false,
                "Do not load a different save or infer conversation confirmation.");
            if (recoveryMode == OwnedWorldResumeModes.AuthorizeRemotePrimaryRecovery)
                error.NativeFirstFailure = VoyagerRemotePrimaryRecoveryPolicy.RequestFailure(request, DateTimeOffset.UtcNow);
            return ToToolResult(BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(error), invalid);
        }
        var result = await bridgeClient.PrepareOwnedWorldResumeAsync(
            request,
            cancellationToken).ConfigureAwait(false);
        if (result.Success && !VoyagerSurfaceRecoveryPolicy.HasMatchingEcho(request, result.Value))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact optional surface recovery target and unchanged finite caps; no token is exposed.",
                false, "Use a coherent Plugin/MCP source and preserve the original unknown action."));
        if (recoveryMode == OwnedWorldResumeModes.OpenSavedPrimary && result.Success
            && (result.Value is null || !OwnedSavedWorldOpenPolicy.HasMatchingEcho(result.Value)
                || result.Value.DiscardedUnstoredProgressGameTicks != (acceptUnstoredProgressLoss
                    ? minimumRecoveryGameTick - expectedRecoveryGameTick : 0)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo saved-world-only opening, stopped automation and exact progress loss; no token is exposed.",
                false, "Use matching Plugin/MCP bytes; opening world data must not renew old task authority."));
        if (recoveryMode == OwnedWorldResumeModes.ResumeHomePrimaryAfterDiscard && result.Success
            && (result.Value is null || !OwnedHomePrimaryDiscardPolicy.HasMatchingEcho(request, result.Value)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact Home primary and explicitly discarded live interval; no token is exposed.",
                false, "Use matching Plugin/MCP bytes and rely only on the owner's exact discard grant."));
        if(recoveryMode==OwnedWorldResumeModes.OpenSavedLastExit && result.Success
            && (result.Value is null || !OwnedLastExitOpenPolicy.ConfirmsEcho(result.Value)))
            result=BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo exact current LastExit-only paused opening and zero rollback; no token is exposed.",
                false,"Use matching bytes; paused data access grants no simulation or flight authority."));
        if (continueCompletedHomeSave && result.Success
            && (result.Value is not { } completedHomeSave
                || recoveryMode != OwnedWorldResumeModes.OpenSavedLastExit
                || !completedHomeSave.CompletedHomeSaveContinuationUsed
                || string.IsNullOrWhiteSpace(completedHomeSave.CompletedHomeSaveJourneyId)
                || string.IsNullOrWhiteSpace(completedHomeSave.CompletedHomeSaveReturnActionId)
                || string.IsNullOrWhiteSpace(completedHomeSave.CompletedHomeSaveOriginalFailedActionId)
                || string.IsNullOrWhiteSpace(completedHomeSave.CompletedHomeSaveNativeContinuationActionId)
                || string.IsNullOrWhiteSpace(completedHomeSave.CompletedHomeSaveCheckpointId)
                || string.Equals(completedHomeSave.CompletedHomeSaveOriginalFailedActionId,
                    completedHomeSave.CompletedHomeSaveNativeContinuationActionId, StringComparison.Ordinal)
                || string.Equals(completedHomeSave.CompletedHomeSaveOriginalFailedActionId,
                    completedHomeSave.CompletedHomeSaveReturnActionId, StringComparison.Ordinal)
                || string.Equals(completedHomeSave.CompletedHomeSaveNativeContinuationActionId,
                    completedHomeSave.CompletedHomeSaveReturnActionId, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(completedHomeSave.CompletedHomeSaveSourceFileFingerprint)
                || string.IsNullOrWhiteSpace(completedHomeSave.CompletedHomeSaveSourceContentFingerprint)
                || completedHomeSave.CompletedHomeSaveCheckpointGameTick is not > 0
                || completedHomeSave.CompletedHomeSaveSuccessfulFlightGameTick is not > 0
                || completedHomeSave.CompletedHomeSaveLastLandedGameTick is not > 0
                || completedHomeSave.CompletedHomeSaveNativeHealthVerifiedGameTick is not > 0
                || completedHomeSave.CompletedHomeSaveLastAttemptStartedGameTick is not > 0
                || completedHomeSave.CompletedHomeSaveNativeHealthVerifiedGameTick
                    > completedHomeSave.CompletedHomeSaveLastAttemptStartedGameTick
                || completedHomeSave.CompletedHomeSaveLastAttemptStartedGameTick
                    > completedHomeSave.CompletedHomeSaveSuccessfulFlightGameTick
                || completedHomeSave.CompletedHomeSaveSuccessfulFlightGameTick
                    != completedHomeSave.CompletedHomeSaveLastLandedGameTick
                || completedHomeSave.CandidateGameTick != expectedRecoveryGameTick
                || completedHomeSave.MinimumGameTick != minimumRecoveryGameTick
                || !completedHomeSave.NewChargingProhibited
                || !completedHomeSave.UserConfirmationRequired
                || string.IsNullOrWhiteSpace(completedHomeSave.ConfirmationDigest)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact completed Home return and Save-only evidence with the current LastExit; no plan token is exposed.",
                false, "Use matching Plugin/MCP bytes. Preserve the original successful return and do not replay it."));
        if (continueClosedHomeSave && result.Success
            && (result.Value is not { } closedHomeSave
                || recoveryMode != OwnedWorldResumeModes.OpenSavedLastExit
                || continueCompletedHomeSave
                || minimumRecoveryGameTick is not > 0
                || expectedRecoveryGameTick != minimumRecoveryGameTick
                || !closedHomeSave.ClosedHomeSaveContinuationUsed
                || !closedHomeSave.CompletedHomeSaveContinuationUsed
                || string.IsNullOrWhiteSpace(closedHomeSave.ClosedHomeSaveJourneyId)
                || closedHomeSave.ClosedHomeSaveJourneyId != closedHomeSave.CompletedHomeSaveJourneyId
                || string.IsNullOrWhiteSpace(closedHomeSave.ClosedHomeSaveCompletedSaveActionId)
                || string.IsNullOrWhiteSpace(closedHomeSave.ClosedHomeSaveCompletedSaveFingerprint)
                || string.IsNullOrWhiteSpace(closedHomeSave.ClosedHomeSavePriorOpenActionId)
                || string.IsNullOrWhiteSpace(closedHomeSave.ClosedHomeSaveCheckpointId)
                || closedHomeSave.ClosedHomeSaveCheckpointId != closedHomeSave.CompletedHomeSaveCheckpointId
                || closedHomeSave.ClosedHomeSaveCheckpointGameTick != closedHomeSave.CompletedHomeSaveCheckpointGameTick
                || string.IsNullOrWhiteSpace(closedHomeSave.ClosedHomeSaveJournalId)
                || string.IsNullOrWhiteSpace(closedHomeSave.ClosedHomeSaveSourceFileFingerprint)
                || string.IsNullOrWhiteSpace(closedHomeSave.ClosedHomeSaveSourceContentFingerprint)
                || string.IsNullOrWhiteSpace(closedHomeSave.ClosedHomeSaveCurrentPrimaryFileFingerprint)
                || closedHomeSave.ClosedHomeSaveCompletedSaveGameTick is not > 0
                || closedHomeSave.ClosedHomeSaveCheckpointGameTick is not > 0
                || closedHomeSave.ClosedHomeSaveLastLandedGameTick is not > 0
                || closedHomeSave.ClosedHomeSaveOriginalTicketMinimumGameTick is not >= 0
                || closedHomeSave.ClosedHomeSaveJournalMinimumDurableThroughSequence is not >= 0
                || closedHomeSave.ClosedHomeSaveCurrentPrimaryGameTick is not > 0
                || closedHomeSave.ClosedHomeSaveCheckpointGameTick > closedHomeSave.ClosedHomeSaveLastLandedGameTick
                || closedHomeSave.ClosedHomeSaveLastLandedGameTick != closedHomeSave.CompletedHomeSaveLastLandedGameTick
                || closedHomeSave.ClosedHomeSaveCompletedSaveGameTick < closedHomeSave.ClosedHomeSaveLastLandedGameTick
                || closedHomeSave.ClosedHomeSaveCompletedSaveGameTick > closedHomeSave.ClosedHomeSaveOriginalTicketMinimumGameTick
                || closedHomeSave.ClosedHomeSaveOriginalTicketMinimumGameTick > closedHomeSave.ClosedHomeSaveCurrentPrimaryGameTick
                || closedHomeSave.ClosedHomeSaveCurrentPrimaryGameTick > closedHomeSave.CandidateGameTick
                || closedHomeSave.CandidateGameTick != expectedRecoveryGameTick
                || closedHomeSave.MinimumGameTick != minimumRecoveryGameTick
                || closedHomeSave.ClosedHomeSaveOriginalTicketMinimumGameTick > closedHomeSave.CandidateGameTick
                || closedHomeSave.CandidateGameTick < closedHomeSave.ClosedHomeSaveCompletedSaveGameTick
                || string.Equals(closedHomeSave.ClosedHomeSaveCompletedSaveActionId,
                    closedHomeSave.ClosedHomeSavePriorOpenActionId, StringComparison.Ordinal)
                || string.Equals(closedHomeSave.ClosedHomeSaveCompletedSaveActionId,
                    closedHomeSave.CompletedHomeSaveReturnActionId, StringComparison.Ordinal)
                || string.Equals(closedHomeSave.ClosedHomeSaveCompletedSaveActionId,
                    closedHomeSave.CompletedHomeSaveOriginalFailedActionId, StringComparison.Ordinal)
                || string.Equals(closedHomeSave.ClosedHomeSaveCompletedSaveActionId,
                    closedHomeSave.CompletedHomeSaveNativeContinuationActionId, StringComparison.Ordinal)
                || !closedHomeSave.OpensExactLastExitOnly
                || !closedHomeSave.OpensSavedWorldOnly
                || !closedHomeSave.PreviousAutomationRemainsStopped
                || !closedHomeSave.NewChargingProhibited
                || !closedHomeSave.UserConfirmationRequired
                || closedHomeSave.CommitAllowedNow
                || closedHomeSave.AdditionalVoyagerGameTicks != 0
                || closedHomeSave.MaximumChargeGameTicks != 0
                || closedHomeSave.MaximumChargeWallSeconds != 0
                || string.IsNullOrWhiteSpace(closedHomeSave.ConfirmationDigest)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact closed Home Save, fixed LastExit, Journey, checkpoint, ticket and Journal evidence; no plan token is exposed.",
                false, "Use matching Plugin/MCP bytes. Preserve the completed Save and do not replay any historical action."));
        if (recoveryMode == OwnedWorldResumeModes.AuthorizeRemotePrimaryRecovery && result.Success
            && (result.Value is null || !VoyagerRemotePrimaryRecoveryPolicy.HasMatchingEcho(request, result.Value)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact newly authorized remote-primary recovery, finite window and approved progress loss; no token is exposed.",
                false, "Use matching Plugin/MCP bytes and confirm this fresh disclosure. Ordinary file access does not grant automatic execution."));
        if (recoveryMode == OwnedWorldResumeModes.AuthorizeFailedLandingLastExit && result.Success
            && !VoyagerFailedLandingRecoveryPolicy.HasMatchingEcho(request, result.Value))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact failed-landing saved boundary and unchanged original budget; no token is exposed.",
                false, "Use matching Plugin/MCP bytes. The old outbound failure is retained; a new Native admission must still be proved."));
        if (recoveryMode == OwnedWorldResumeModes.ResumeReturnOnlyTask && result.Success
            && VoyagerReturnOnlyContinuationPolicy.EchoFailure(request, result.Value, DateTimeOffset.UtcNow) is { } returnEchoFailure)
        {
            var error = BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact existing return-only task and its no-charge window; no plan token is exposed.",
                false, "Keep the original task and inspect the same-call predicate. Applicable standing owner authority does not need another conversation approval.");
            error.NativeFirstFailure = returnEchoFailure;
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(error);
        }
        if (VoyagerLegacyLocalMoveUnknownPolicy.HasEvidence(request) && result.Success
            && (result.Value is null || !VoyagerLegacyLocalMoveUnknownPolicy.HasMatchingEcho(request, result.Value)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo this exact legacy local-Move-unknown carrier and its caller-attestation trust boundary; no plan token is exposed.", false,
                "Use matching Plugin/MCP bytes. A raw hash is not Native authentication, and the original Move remains unknown."));
        if (recoveryMode == OwnedWorldResumeModes.ContinueCompletedRemoteLastExit && result.Success
            && (result.Value is null || !VoyagerCompletedRemoteContinuationPolicy.HasMatchingEcho(request, result.Value)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not disclose the exact completed predecessor, unchanged inherited window and prohibition on new charging; no token is exposed.",
                false, "Keep the original completed result and use matching verified Plugin/MCP bytes. Never supply new budget to this mode."));
        if (recoveryMode == OwnedWorldResumeModes.ReauthorizeFailedRemoteLastExit && result.Success
            && (result.Value is null || !VoyagerFailedRemoteReauthorizationPolicy.HasMatchingEcho(request, result.Value)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact fresh failed-remote-LastExit mode and owner context; no plan token is exposed.", false,
                "Use matching Plugin/MCP bytes. Prior consumption is not a Native terminal certificate or an opened legacy commitment."));
        if (recoveryMode != OwnedWorldResumeModes.ReauthorizeFailedRemoteLastExit
            && recoveryMode != OwnedWorldResumeModes.AuthorizeFailedLandingLastExit
            && recoveryMode != OwnedWorldResumeModes.ContinueCompletedRemoteLastExit
            && OwnedWorldRecoveryPolicy.HasPriorFailedResumeWitness(request) && result.Success
            && (result.Value is not { } prior || !prior.Prepared || prior.RecoveryMode != OwnedWorldResumeModes.Default
                || !prior.PriorFailedResumeProvenanceUsed || !prior.PriorActionTerminalFailureAttested
                || prior.CommitAllowedNow || !prior.UserConfirmationRequired || !prior.ExactEmbeddedIdentityVerified
                || prior.RecoveryEvidenceVersion < 1 || string.IsNullOrEmpty(prior.ConfirmationDigest)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact prior failed-resume provenance and caller attestation; no plan token is exposed.", false,
                "Use matching Plugin/MCP bytes. A consumed record alone does not prove a terminal outcome."));
        if (!string.IsNullOrEmpty(priorLegacySourceFingerprint) && result.Success
            && result.Value?.PriorFailedResumeV2ProvenanceUsed != true)
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact fixed V2 predecessor proof; no plan token is exposed.", false,
                "Use matching Plugin/MCP bytes. Do not commit a plan that ignored the extra witness."));
        if (!string.IsNullOrEmpty(priorIntermediateSourceFingerprint) && result.Success
            && result.Value?.PriorFailedResumeV3ProvenanceUsed != true)
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact fixed V3 predecessor proof; no plan token is exposed.", false,
                "Use matching Plugin/MCP bytes. Do not commit a plan that ignored the intermediate witness."));
        if (recoveryDeadlineUtc.HasValue && recoveryMode != OwnedWorldResumeModes.ResumeReturnOnlyTask
            && result.Success && (result.Value is not { } window
            || window.EffectiveRecoveryDeadlineUtc != recoveryDeadlineUtc || !window.OriginalJourneyDeadlineUtc.HasValue
            || window.RecoveryScope != recoveryScope || window.MaximumChargeGameTicks != maximumChargeGameTicks
            || window.MaximumChargeWallSeconds != maximumChargeWallSeconds || !window.NativeChargeFeasibilityRequiresFreshCapture
            || !window.Prepared || window.RecoveryMode != recoveryMode
            || (recoveryMode != OwnedWorldResumeModes.Default && recoveryMode != OwnedWorldResumeModes.ReauthorizeFailedRemoteLastExit
                && recoveryMode != OwnedWorldResumeModes.AuthorizeRemotePrimaryRecovery
                && recoveryMode != OwnedWorldResumeModes.AuthorizeFailedLandingLastExit)
            || window.CommitAllowedNow
            || string.IsNullOrEmpty(window.ConfirmationDigest) || !window.UserConfirmationRequired
            || !window.ExactEmbeddedIdentityVerified || window.RecoveryEvidenceVersion < 1))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact one-shot remote recovery window; no plan token is exposed.", false,
                "Install matching Plugin/MCP bytes and prepare again. Do not commit a default plan that ignored these fields."));
        if (recoveryMode == OwnedWorldResumeModes.VerifiedNewerLastExit && result.Success
            && (result.Value is null || !OwnedWorldRecoveryPolicy.HasMatchingEcho(request, result.Value)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not confirm the exact verified recovery mode, identity and candidate tick; no token is exposed.",
                false, "Install a matching Plugin/MCP cohort and prepare again; never commit an old Plugin's default-primary plan."));
        if (recoveryMode == OwnedWorldResumeModes.ReauthorizeExpiredPrimary && result.Success
            && (result.Value is null || !OwnedWorldReauthorizationPolicy.HasMatchingEcho(result.Value)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact expired-primary disclosure and confirmation binding; no token is exposed.",
                false, "Use a matching cohort. Do not commit another mode or fabricate confirmation."));
        if (recoveryMode == OwnedWorldResumeModes.ReauthorizeVersionChangedPrimary && result.Success
            && (result.Value is null || !OwnedWorldPrimaryMigrationPolicy.HasMatchingEcho(result.Value)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact active-primary migration, version5 disclosure and confirmation binding; no token is exposed.",
                false, "Use a matching cohort and confirm the prepared disclosure before commit."));
        if (OwnedWorldAutosaveRecoveryPolicy.IsFixedAutosaveMode(recoveryMode) && result.Success
            && (result.Value is null || !OwnedWorldAutosaveRecoveryPolicy.HasMatchingEcho(request, result.Value)))
            result = BridgeCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact fixed-AutoSave0 mode/versioned disclosure, identity, candidate tick and same-version binding; no token is exposed.",
                false, "Use a matching cohort. Do not commit another mode or fabricate confirmation."));
        return ToToolResult(result, "One-time exact owned-world resume plan prepared; no save was loaded or enumerated.");
    }

    [McpServerTool(
        Name = "spherewright_commit_resume_owned_game",
        Title = "Resume the exact normally closed owned world",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("The default MCP preparation selects saved-world-only opening: commit opens the exact owned primary paused without resuming old automation or resaving. The explicit legacy default healthy planned restart mode loads only the exact ticket-bound primary through DSPGame.StartGame. Real quarantine may load a qualifying fixed LastExit. Verified-newer LastExit rechecks its authorized tick, identity and full-file evidence under a read-only lease; drift rejects without fallback. Fixed AutoSave0 uses evidence version3 with expired provenance or version6 with an active healthy credential. Active fixed AutoSave0 alone may retain a bounded continuous append-only Journal tail; it binds the complete Journal hash at prepare and commit, requires the candidate and protected primary to prove the same Native world identity, echoes exactNativeWorldIdentityVerified=true, and returns requiredProgressFloorGameTick. Both require explicit conversation authority, the exact prepared digest, newer tick, identity, peaceful state, original durable Journal and the same supported or locally trial-approved source/runtime/candidate version and recognized save layout. An existing explicit grant matching the active-mode candidate needs no repeated question. The separate preapproved-expired AutoSave0 mode uses evidence version5 and accepts only an existing explicit grant matching its exact candidate and progress floor; the original expired mode still requires its subsequent reply. Consumption is durable before loading; ticket expiry is never edited. Autosave modes never migrate or fall back. Version-changed-primary uses evidence5 for active healthy29104 to29131 or evidence6 for active healthy29131 to29145 exact-primary provenance. Both require subsequent explicit confirmation and the exact pair-specific digest before durable consumption/native loading and the corresponding third or fourth Journal transition. All paths revalidate native menu readiness; adoption must prove owned identity, planet and Journal continuity before primary resave. Sandbox/resource multiplier are evidence, not gates. Poll the unique action to terminal, then fresh-read owned/saved/healthy state, save tick and durable Journal; reconcile successful unsaved work, never replay it. Never replay an accepted resume or choose another save to satisfy a mistaken readiness wait.")]
    public static async Task<CallToolResult> CommitOwnedWorldResumeAsync(
        IBridgeClient bridgeClient,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default,
        [Description("Only for protected reauthorization modes. The original expired and version-changed-primary modes require subsequent explicit confirmation of the prepared disclosure. Active fixed AutoSave0 accepts an existing explicit conversation grant only if it matches this exact disclosed candidate; the separate preapproved-expired AutoSave0 mode accepts an existing explicit grant only for its exact disclosed candidate and known floor. Never infer authority from generic development/continue requests.")] bool userConfirmedInConversation = false,
        [Description("Echo this exact plan's confirmationDigest under the required explicit conversation authority. This is an Agent protocol echo, not a code the user must type. Empty for non-reauthorization modes.")] string confirmationDigest = "")
    {
        var result = await bridgeClient.CommitOwnedWorldResumeAsync(
            new CommitOwnedWorldResumeRequest
            {
                PlanToken = planToken,
                IdempotencyKey = idempotencyKey,
                UserConfirmedInConversation = userConfirmedInConversation,
                ConfirmationDigest = confirmationDigest,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "DSP accepted the exact protected owned-world resume; poll actionId for provenance validation and high-entropy resave.");
    }

    [McpServerTool(
        Name = "spherewright_prepare_reload_flight_checkpoint",
        Title = "Prepare the exact reusable pre-flight checkpoint",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Validates only the protected checkpoint bound to the supplied high-entropy token; never accepts save names or loads during prepare. Optional returnOnlyTask is a separately owner-approved interrupted-return recovery. continueOriginalReturn is a one-time, exact fixed-LastExit continuation with an explicitly confirmed finite UTC deadline of at most one hour, zero added game ticks, unchanged original reserves, and a fresh Native501 idle/energy handoff; it requires all five expected journey/action/checkpoint lineage fields.")]
    public static async Task<CallToolResult> PrepareFlightCheckpointReloadAsync(
        IBridgeClient bridgeClient,
        string reloadToken,
        CancellationToken cancellationToken = default,
        VoyagerReturnOnlyRecoveryRequest? returnOnlyTask = null,
        bool continueOriginalReturn = false,
        DateTimeOffset? returnContinuationDeadlineUtc = null,
        string expectedJourneyId = "",
        string expectedFlightActionId = "",
        string expectedCheckpointId = "",
        long? expectedCheckpointGameTick = null,
        string expectedCheckpointFileFingerprint = "")
    {
        if (returnOnlyTask is not null && VoyagerReturnOnlyRecoveryPolicy.RequestFailure(returnOnlyTask, DateTimeOffset.UtcNow) is { } invalid)
        {
            var error = BridgeError.Create(invalid.Code, "The new return-only recovery request is invalid: " + invalid.FirstFailedPredicate,
                false, "Use the exact owner-approved checkpoint and finite task. No load was dispatched.");
            error.NativeFirstFailure = invalid;
            return ToToolResult(BridgeCallResult<PreparedFlightCheckpointReloadPlan>.Failed(error), error.Message);
        }
        var result = await bridgeClient.PrepareFlightCheckpointReloadAsync(
            new PrepareFlightCheckpointReloadRequest
            {
                ReloadToken = reloadToken,
                ReturnOnlyTask = returnOnlyTask,
                ContinueOriginalReturn = continueOriginalReturn,
                ReturnContinuationDeadlineUtc = returnContinuationDeadlineUtc,
                ExpectedJourneyId = expectedJourneyId,
                ExpectedFlightActionId = expectedFlightActionId,
                ExpectedCheckpointId = expectedCheckpointId,
                ExpectedCheckpointGameTick = expectedCheckpointGameTick,
                ExpectedCheckpointFileFingerprint = expectedCheckpointFileFingerprint,
            },
            cancellationToken).ConfigureAwait(false);
        if (returnOnlyTask is not null && result.Success && (result.Value is null
            || !VoyagerReturnOnlyRecoveryPolicy.HasMatchingEcho(returnOnlyTask, result.Value)))
            result = BridgeCallResult<PreparedFlightCheckpointReloadPlan>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the exact separate return-only task; no plan token is exposed.", false,
                "Use matching qualified Plugin/MCP bytes and preserve the original checkpoint."));
        if (continueOriginalReturn && result.Success && (result.Value is null
            || !result.Value.ContinueOriginalReturn
            || result.Value.ReturnContinuationDeadlineUtc != returnContinuationDeadlineUtc
            || result.Value.CheckpointId != expectedCheckpointId
            || result.Value.SavedGameTick != expectedCheckpointGameTick
            || result.Value.CheckpointFileFingerprint != expectedCheckpointFileFingerprint
            || result.Value.JourneyId != expectedJourneyId
            || result.Value.OriginalFlightActionId != expectedFlightActionId
            || result.Value.LoadSourceKind != "fixed_last_exit"
            || !result.Value.LoadSourceGameTick.HasValue
            || string.IsNullOrWhiteSpace(result.Value.LoadSourceFileFingerprint)
            || string.IsNullOrWhiteSpace(result.Value.LoadSourceContentFingerprint)
            || string.IsNullOrWhiteSpace(result.Value.JournalId)
            || !result.Value.JournalMinimumDurableThroughSequence.HasValue
            || result.Value.OriginalVoyagerDeadlineUtc is null
            || result.Value.OriginalSpentGameTicks is null
            || result.Value.OriginalMaximumGameTicks is null
            || result.Value.OriginalReturnReserveGameTicks is null
            || result.Value.AdditionalGameTicks != 0
            || string.IsNullOrWhiteSpace(result.Value.ConfirmationDigest)))
            result = BridgeCallResult<PreparedFlightCheckpointReloadPlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.BridgeNotReady,
                "The Plugin did not echo the complete exact LastExit, checkpoint, journey, Journal, accounting and deadline plan.", false,
                "Keep the files untouched and use matching Plugin/MCP bytes. No plan token is exposed."));
        return ToToolResult(result, "Exact reusable pre-flight checkpoint reload prepared; no save was loaded.");
    }

    [McpServerTool(
        Name = "spherewright_commit_reload_flight_checkpoint",
        Title = "Reload the exact reusable pre-flight checkpoint",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Interrupts only its bound flight attempt, then loads the internally named checkpoint through DSPGame.StartGame. In continueOriginalReturn mode, prepare and commit must bind one exact fixed LastExit, its file and content fingerprints, the recovered checkpoint/Journey/Journal and the exact confirmationDigest. No game ticks or reserve are added; only the original home return and normal Save follow a fresh Native501 idle/energy handoff.")]
    public static async Task<CallToolResult> CommitFlightCheckpointReloadAsync(
        IBridgeClient bridgeClient,
        string planToken,
        string idempotencyKey,
        CancellationToken cancellationToken = default,
        bool userConfirmedInConversation = false,
        string confirmationDigest = "")
    {
        var result = await bridgeClient.CommitFlightCheckpointReloadAsync(
            new CommitFlightCheckpointReloadRequest
            {
                PlanToken = planToken,
                IdempotencyKey = idempotencyKey,
                UserConfirmedInConversation = userConfirmedInConversation,
                ConfirmationDigest = confirmationDigest,
            },
            cancellationToken).ConfigureAwait(false);
        return ToToolResult(result, "DSP accepted the exact reusable pre-flight checkpoint; poll actionId until provenance validation completes.");
    }

    private static CommitNormalActionRequest CreateCommitRequest(
        string sessionId,
        int planetId,
        string planToken,
        string idempotencyKey)
    {
        return new CommitNormalActionRequest
        {
            SessionId = sessionId,
            PlanetId = planetId,
            PlanToken = planToken,
            IdempotencyKey = idempotencyKey,
        };
    }

    private static Vector3Snapshot? CreateOptionalVector(float? x, float? y, float? z)
    {
        if (!x.HasValue && !y.HasValue && !z.HasValue)
        {
            return null;
        }

        if (!x.HasValue || !y.HasValue || !z.HasValue)
        {
            throw new ArgumentException("All three vector coordinates must be supplied together.");
        }

        return new Vector3Snapshot { X = x.Value, Y = y.Value, Z = z.Value };
    }

    private static CallToolResult InvalidSurvey(string message) =>
        ToToolResult(BridgeCallResult<object>.Failed(BridgeError.Create(BridgeErrorCodes.InvalidRequest,
            message, false, "Check survey parameters and client compatibility.")), string.Empty);

    private static CallToolResult ToToolResult<T>(BridgeCallResult<T> result, string successText,
        JsonSerializerOptions? jsonOptions = null)
    {
        var payload = new SpherewrightToolResult<T>
        {
            Success = result.Success,
            Result = result.Value,
            Error = result.Error,
        };
        var text = result.Success
            ? successText
            : $"{result.Error!.Code}: {result.Error.Message} Recovery: {result.Error.Recovery}";

        return new CallToolResult
        {
            IsError = !result.Success,
            StructuredContent = JsonSerializer.SerializeToElement(payload, jsonOptions ?? JsonOptions),
            Content = new List<ContentBlock>
            {
                new TextContentBlock { Text = text },
            },
        };
    }
}
