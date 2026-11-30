# Spherewright 0.3–1.0 Roadmap

[English](ROADMAP.md) | [简体中文](ROADMAP.zh-CN.md)

This roadmap defines the approved capability sequence, acceptance gates and release rules from the historical Post-M0 baseline to `1.0.0`. It does not grant gameplay or publication authority. Product contribution rules are in [AGENTS.md](AGENTS.md); scenario execution begins in Spherewright-Lab under its current scope.

## Current baseline and status

The release baseline was reviewed on 2026-11-22. This roadmap defines the version scopes and acceptance criteria. Use [product status](docs/project-status.md) for the release and its tested build, and the [Lab handoff](https://github.com/Arcueid77/Spherewright-Lab/blob/main/operations/active-handoff.md) for the current installation and live evidence.

| Item | Current baseline | Remaining work / boundary |
| --- | --- | --- |
| Latest formal release | [0.6.0 Ascension](https://github.com/Arcueid77/Spherewright/releases/tag/v0.6.0), source `78274df5e93ca912a2d4b6670f7eb707d3562e94`, DSP `0.10.35.29151` and BepInEx `5.4.17.0` | Manual ZIP on GitHub and version 0.6.0 on [Thunderstore](https://thunderstore.io/c/dyson-sphere-program/p/Arcueid_77/Spherewright/) |
| Voyager baseline | All three original clauses are accepted within their recorded source scopes; the same-source review pair is retained in Lab | Preserve accepted evidence; do not replay the original gates to manufacture progress |
| First-sail/carrier-rocket extension | Bounded live acceptance recorded 2026-11-06 on selected runtime/review source `d3b7ac897bb44d62c8a7ed54c51a55ff2b8de7b0` | General Dyson structural design and sustained launch networks remain in 0.6; each later source requires separate qualification |
| Ascension live result | A completed design with 150 structure points and 224 cells survived cold recovery. The same receiver produced power in the measured daylight intervals. | Live build `e221b263`. [Sampling conditions and remaining coverage](https://github.com/Arcueid77/Spherewright-Lab/blob/47580368d44f0d033072be5911bc366009c7c000/scenarios/v0.6-ascension/acceptance-2026-11-20.md) |
| Voyager releases | [0.5.0 Voyager](https://github.com/Arcueid77/Spherewright/releases/tag/v0.5.0) and [0.5.1 Wind Recovery](https://github.com/Arcueid77/Spherewright/releases/tag/v0.5.1) are published. | The 0.5.1 tag documents the single-turbine power preview and recovery. |

The older 0.4 production-acceptance source `2a7a98d1932c404e3a7abc2c11233d9c0b8780d9` on DSP `0.10.35.29145` and its frozen archives remain historical evidence, not the Voyager baseline. See [0.4 validation](docs/validation/v0.4.0.md) for its evidence and limits. Preserve published tags, packages, hashes, locks and acceptance; do not repeat accepted 0.4 construction, doubled throughput or long windows.

## Version anchors

- `0.1`: M0 First Red Matrix; safe Bridge, basic MCP primitives and the first automated energy-matrix line.
- `0.2`: historical Post-M0 expansion; structure-matrix automation, same-system checkpoint flight, recovery tickets, Journal and write-proof hardening. These capability anchors do not invent unpublished tags or Releases.
- `v0.3.0` is the first formal release under this roadmap. Every subsequent `0.x.0` must deliver an independently installable and accepted capability slice.
- `0.x.y` is for fixes, compatibility, diagnostics, documentation and release corrections, without a new major gameplay action domain. Owner-approved `v0.3.1` is the narrow authorized-import backport; `v0.3.2` fixes naming and packaging; `v0.3.3` removes sandbox/resource-multiplier runtime gates without enabling sandbox actions.

The owner's 2026-09-05 decision combined all former Foundry `0.5` and Governor `0.6` scope and gates into `0.4.0` with Overseer, preparing for interstellar expansion. Voyager, Ascension and Release Candidate moved forward; published `0.3.x` and the `1.0.0` promotion point did not change.

| Version | Approved scope | Original position |
| --- | --- | --- |
| `0.4.0` | Overseer, Foundry & Governor: diagnostics, construction, balancing, expansion and departure preparation | Former `0.4` + `0.5` + `0.6` |
| `0.5.0` | Voyager: actual interstellar travel and logistics | Former `0.7` |
| `0.6.0` | Ascension: Dyson design, launch and power | Former `0.8` |
| `0.7.0` | Release Candidate with public-surface freeze, release engineering, completion of the existing Dyson sphere layer in a mature save, [autonomous placement and construction of player factory blueprints](#autonomous-placement-and-construction-of-player-factory-blueprints), and acceptance of [the full technology tree and actual use of every product outside the Dark Fog scope](#technology-tree-and-product-use) | Former `0.9` |
| `1.0.0` | Promote the same artifacts as the final qualifying `0.7.x` | Unchanged |

This is the current numbering. Old version numbers and pending statements remain historical in the [immutable previous roadmap](https://github.com/Arcueid77/Spherewright/blob/2a7a98d1932c404e3a7abc2c11233d9c0b8780d9/ROADMAP.md) and [Lab roadmap archive](https://github.com/Arcueid77/Spherewright-Lab/blob/14478a03c64c550e644c559405c8496b647552e7/archive/roadmap-history/ROADMAP-HISTORY-2026-09-24.md). They are not additional releases, current blockers or replay instructions.

## Development and release rules

- The approved development model uses reviewable, reversible, single-purpose commits on `main`, without long-lived release branches. Temporary independent worktrees/review branches follow current contributor rules. Pushes, merges and publication require their applicable authorization; old operational permissions are not standing release authority.
- Before a new `0.x.0` gameplay phase begins, update the current Lab phase rules in a separate reviewed change, naming permitted write families and retained prohibitions. This roadmap alone never authorizes those actions. The [imported historical rules](https://github.com/Arcueid77/Spherewright-Lab/blob/14478a03c64c550e644c559405c8496b647552e7/operations/agent-rules-imported.md) preserve provenance, not current execution scope.
- New DSP fields, methods and call paths require the exact supported `Assembly-CSharp.dll` as evidence. Record signatures, hashes, reasons and readback invariants in [research](docs/research/game-api-m0.md).
- All gameplay writes retain Unity-main-thread access, `inspect → prepare → commit → readback`, short plans, identity/session binding, idempotency, conservation and outcome-unknown quarantine.
- Every complete release supplies self-contained artifacts requiring neither source nor the .NET SDK. From `0.3`, the minimum is a versioned ZIP, manifest and installation instructions/script; checksums, changelog, upgrades and rollback continue to mature.
- Acceptance includes automated tests, native evidence on the supported DSP version, ordinary save/recovery, experience-ledger review and updated user documentation.
- After all gates pass and the final commit is pushed to `main`, present the candidate commit, tests/native evidence, artifact hashes and release notes to the owner. Only explicit approval permits an annotated `v0.x.0` tag and matching GitHub Release. Never release a dirty/unpushed tree or reuse another version's publication permission.
- Release records include the commit, DSP/BepInEx support, protocol/tool changes, install/upgrade steps, limits, tests and sanitized native evidence. Thunderstore and other registries require separate explicit authorization.

## Constraints throughout this roadmap

The `0.3–1.0` sequence excludes built-in LLMs, autonomous goal planners/long-running loops, Computer Use, screenshot recognition, input macros, external-memory control, item/energy/technology/buffer injection, teleportation, instant construction, save editing, game-speed changes, combat/Dark Fog, multiplayer/Nebula, non-Windows support promises and broad third-party Mod compatibility promises.

Arbitrary user saves are never enumerated, selected or actively loaded. The narrow import boundary is a world the player already loaded manually: effect-free prepare, subsequent explicit conversation consent, then normal saving to a new internally named owned copy. Unbounded construction and native-rule bypass remain excluded; bounded, individually verifiable blueprint reuse is allowed from `0.4`.

The external Agent chooses goals and actions. Spherewright supplies structured observations, deterministic helpers, safe primitives and verifiable outcomes.

## 0.3.0 — Logistics Towers

Status: **released**, 2026-09-03, tag/Release `v0.3.0`, commit `a52ff44`.

### Goal and scope

Use normal technology, items, power and transport to supply remote titanium and silicon to the home structure-matrix chain, ending manual interplanetary hauling and temporary stone-to-silicon dependence.

- Research the native `PlanetTransport`, station and carrier paths; observe slots, caps, local/remote supply and demand, inventories, drones/vessels, charging, transport and errors.
- Configure legitimate slots, modes, limits and transport/power parameters through separate two-phase actions.
- Load existing items and fleets only through supported normal transfers, belts and sorters, without direct station-cargo/buffer writes.
- Limit stellar stations to planets of the same star system; observing warper fields does not enable interstellar warp routes.
- Complete the prepared particle-container, logistics-drone and planetary-station milestones, then a two-planet transport loop.
- Supply the first self-contained versioned ZIP, manifest and installation path.

### Acceptance gates

- Normally constructed, powered stellar stations on two planets; vessels actually carry titanium and silicon from currently observed corresponding veins.
- Sustained structure-matrix production without manual hauling; safely retire the temporary silicon line or retain it as backup.
- Prepare/commit, idempotency, paired inventory/configuration readback and conservation for every station write.
- Configuration and transport survive normal save, close and recovery.
- Core/Contracts/MCP tests, full solution build and supported-DSP native regression pass; the release package starts and completes an MCP handshake in a clean supported environment.

## 0.3.1 — Authorized Save Import

Status: **released**, first published 2026-09-04 and promoted from prerelease on 2026-09-05; tag `v0.3.1`, commit `33a733f`.

This owner-approved narrow patch backports import from immutable `v0.3.0` without unfinished Overseer work. Historical package/test details remain in the immutable roadmap; later local `v0.3.3` import evidence does not become an independent other-computer `v0.3.1` claim.

### Scope and gates

- The player loads the world manually. Prepare exposes no world content or gameplay side effects, binds the restricted process/session/revision/exact `GameData`, and discloses preservation of the original, a new owned copy and Journal coverage starting at import.
- A later explicit user message permits commit with `userConfirmedInConversation=true` and both boundary acknowledgements. This is the caller's declaration, not a shortcut code or claimed access to chat history.
- The short one-use plan saves normally to a server-generated high-entropy name; no input save name/path, enumeration, original load/overwrite/rename/delete is accepted.
- World/revision changes, expiry or a save attempt invalidate reuse. Ownership requires save success and exact header/tick readback; uncertain results remain restricted and fail closed.
- All owned-world write, recovery, quarantine and privacy rules remain. Do not fabricate pre-import first events.
- Automated coverage includes confirmation, boundaries, single use/expiry, session/object binding, idempotency, failed adoption and privacy. Native validation proves the original header unchanged, the copy save/recovery and restriction when returning to the original.

## 0.3.2 — New World Naming and Opening Recovery

Status: **released**, first published 2026-09-04 and promoted on 2026-09-05; tag `v0.3.2`, commit `da11e44`.

This fix separates Agent-created and imported-copy names, preserves exact legacy `Spherewright_M0_*` recovery, and packages bounded movement recovery around the landing base/local obstacles. The authorized GitHub and Thunderstore artifacts share one tag. Two isolated package black-box new-world trials completed automated electromagnetic matrices and normal saves; their [comparison](https://github.com/Arcueid77/Spherewright-Lab/blob/14478a03c64c550e644c559405c8496b647552e7/scenarios/v0.3.2-black-box/comparison.md) retains Agent paths, timing and API-equivalent cost.

## 0.3.3 — Gameplay Mode Compatibility

Status: **released**, 2026-09-05, tag/Release `v0.3.3`.

New worlds remain peaceful/non-sandbox/1×. Existing or imported peaceful worlds report sandbox/resource settings, which no longer gate ordinary actions, import, planned-restart resume or flight-checkpoint recovery. Sandbox tools and injection remain absent. Local release-Plugin trials covered a new non-sandbox/1× world and imported non-sandbox/100× and sandbox/1× worlds, using normal gathering, crafting, research rewards, drone construction and saving while preserving both external originals. This is local compatibility evidence, not independent other-computer validation.

## 0.4.0 — Overseer, Foundry & Governor

Status: **released on GitHub**, 2026-10-17, annotated tag `v0.4.0`, source `b7c0002dbe2e8f5608c5ca140b0c6326a1818021`, DSP `0.10.35.29151`; Thunderstore website upload verification remains separate. [Product status](docs/project-status.md) and the [validation summary](docs/validation/v0.4.0.md) distinguish final package/install evidence from frozen earlier production acceptance. Earlier dated pending/deployment notes retain their historical scope. Do not repeat accepted construction or convert a narrow positive into universal coverage.

### Goal

Create a sustainable, diagnosable, expandable and recoverable industrial base in the departure system. Overseer identifies problems; Foundry compiles item/rate intent into inspectable finite construction; Governor balances and expands existing lines, power and sources. All three form one release. Complete key technology/mecha upgrades, warper/fuel replenishment, transport and expedition supplies. Actual interstellar travel, warp routes and cross-star dispatch stay in `0.5.0`.

### Overseer scope and gates

- Observe multi-planet production, power, logistics and research; define measured/theoretical rates, utilization and game-time windows.
- Distinguish input shortage, blocked output, insufficient power, logistics blockage and exhausted veins; trace supported physical upstream equipment and edges.
- Produce diagnostic bundles with existing privacy rules, excluding credentials, plan tokens, private paths and raw save identity. Protect persistent window state using per-save/Journal patterns.
- Retain the explicit player-loaded import/onboarding boundary with `v0.3.1` safety semantics.
- Under controlled conditions distinguish material, power and logistics faults; use diagnostics to repair at least one, then clear all three. Restore stable nonzero production and finish with healthy normal saving.
- Preserve window semantics across save/recovery without counting offline time, pause or observation gaps as throughput. The stationary-carrier 600-tick live positive remains an explicit coverage limit, not an excuse to synthesize game state.

### Foundry scope and gates

- Parameterized line plans, candidate sites, native terrain/collision/power/logistics checks and complete material budgets, using runtime recipes/dependency graphs and actual machine speeds. Name external supply and coproduct sinks explicitly.
- An immutable finite action graph reuses existing safety and researched native blueprint/construction paths. Bounded batch prepare/commit and per-frame work are permitted; the model need not choose every belt.
- Accept explicit user blueprint codes or explicitly selected current-owned buildings; support generation/export, bound input/decompression/object counts, and parse recipes, links, I/O and costs. Reject unsupported content; metadata is data. No arbitrary-file scan.
- Check full materials, technology, native placement and external connections at the chosen pose. Aggregate/per-object outcomes distinguish unsubmitted, pending, completed, blocked and unknown, binding blueprint hash, identity, site, budget and idempotency.
- Partial success never replays the whole graph. Cancel stops unexecuted work. Protected owned-bound progress survives restart; fresh inspection/prepare and actual-entity receipt reconciliation replace old tokens.
- Plan generation, external selection and execution remain distinct. Replan on site changes. Belt/sorter lines can use existing primitives; delivery-based plans additionally require independent distributor add-on/configuration and conserved-courier primitives, rather than making these a prerequisite for every Foundry plan.
- Generate a complete equipment/power/logistics/cost plan for at least one three-stage chain, then build with normal materials and drones. Save/restart mid-plan and continue without duplicate entities, charges or unexplained topology.
- Demonstrate a running-module copy with native costs, settings, links and sustained output. Cover illegal/unsupported inputs, shortage, occupancy, stale plans, idempotency, partial success, cancel and deduplicated restart continuation. Preview/offline evidence alone cannot pass these gates.
- Regress Overseer, owned save/import/resume, Journal and prior actions before release. Retain the original separation between implementation and independent long-lived-world construction/continuation validation.

### Governor scope and gates

- Analyze steady state and bottlenecks with the shared runtime recipe graph; calculate machine counts, transport, power and theoretical/measured rates. Propose expansion, power, logistics and source replacement.
- Prioritize native same-family in-place upgrades of production equipment, belts and sorters, one entity per prepare/commit and only when that family is implemented and proven. Never assign `protoId`; verify debit/refund, recipe/filter, cargo and reciprocal links without assuming ID stability. The accepted executable subset is ordinary manufacturing assemblers and basic `2011 → 2012` sorters; belt/advanced-sorter upgrade research does not enable those families.
- Compare upgrade, new-build and module-copy costs/benefits. Separate target demand, actual production/consumption, allocatable supply, stock delta and deficit; equal shortage-limited production/consumption is not balance.
- Foundry plans new ground; Governor replans existing production using the same sizing helpers. External Agents select proposals and execute through finite Foundry/primitives, without an autonomous expansion loop.
- Declare baseline, target, tolerance and steady-state window before action. Raise a chosen line to twice its fresh stable nonzero measured baseline and sustain it within the declared tolerance for at least ten game minutes.
- Throughout that window require no grid instability, logistics deadlock, unexplained resource change or write quarantine. Changed conditions must yield an explainable new proposal.
- Native-upgrade at least one existing device, preserve materials/cargo/connections and prove save/recovery. Recheck upstream, power and logistics after copying; doubling modules is not doubling throughput. Theoretical capacity cannot replace measurement or justify loosening tolerance afterward.

### Departure preparation and whole-version gates

Use genuine expedition demand for three-stage construction and expansion. One line may supply several proofs, but costs, actual rate, mid-plan recovery and departure readiness each need evidence.

- Complete native research/mecha/logistics prerequisites from the current runtime catalog, without assumed recipes or direct unlocks.
- Sustain automatic warper and chosen conventional-fuel replenishment; normally produce stations, vessels, remote mining, power and transport materials. Handcrafting may bootstrap or fill gaps, never replace the sustained key-consumable lines.
- The external Agent selects a preparation kit and target quantities/rates. Record source, stock, measured replenishment, power/transport margin and deficit; close each against fresh readback and predeclared game-time windows.
- Pass Overseer, Foundry, Governor and kit gates together, normally save the same owned world, and prove recovery, Journal continuity and healthy writes. Build complete same-source packages for owner review; earlier diagnostic packages or material drafts do not substitute.
- Preparation covers the departure system only, without unseen-system resource disclosure. Actual round trips, target-system extraction and interstellar routes belong to `0.5.0`.

The accepted candidate retains separate mid-plan three-stage and whole-kit recovery proofs plus a final contiguous 36060-game-tick joint-supply window. Those retained proofs satisfy the accepted local candidate within their recorded scope; they do not establish all Mods, machines, worlds or computers.

## 0.5.0 — Voyager

Status: **accepted baseline and bounded first-sail/carrier-rocket extension**. The original phase started on 2026-10-19 and moved intact from former `0.7.0`; all three original clauses are closed within their recorded source scopes. The owner's 2026-11-01/02 directions brought the first solar sail, first carrier rocket and minimum native receiving structure into 0.5. The [0.5.0 release](https://github.com/Arcueid77/Spherewright/releases/tag/v0.5.0) followed on 2026-11-10.

### Goal and implementation contract

Complete interstellar travel/logistics and the approved launch extension under normal exploration, manufacturing, energy and warper rules. Reuse same-system flight, checkpoint, station, Foundry and Governor capabilities. All native, safety, privacy and explicit-confirmation gates remain.

- Observe only native-visible information; unknown remains unknown. Research the exact installed legal native assembly's signatures, units and call conditions before adding an adapter.
- Keep route, energy, item, wall-clock and game-tick budgets finite, including outbound/return reserves and landing/withdrawal conditions. Preserve original-action reconciliation, exact checkpoints and newer-primary rollback rejection.
- For logistics, use real mined material and vessels, with predeclared quantities/rates and multiple complete transport cycles, actual home consumption and continued transport after normal save/recovery.
- For the first sail, prove ordinary local manufacture, exact ejector/swarm observation, fixed-orbit configuration and attributed native launch/arrival with material conservation.
- For the first carrier rocket, prove ordinary local manufacture, silo power/supply, real launch/arrival and the minimum valid native structural receiving target, with auxiliary delivery and normal save/cold continuation.
- General Dyson node/frame/shell design and sustained launch networks remain in 0.6. No large home-chain rebuild, whole-galaxy development, arbitrary automatic layout or optimal multi-system scheduling is added.

### Acceptance gates and evidence status

| Gate | Required outcome | Accepted evidence boundary |
| --- | --- | --- |
| 1 — Safe round trip | Normally travel to another star and return safely with a resource legitimately proven missing from the departure system | **Accepted** on `463fc888b1e4cf4a90e08cb1022d2b8896447700`; preserve the original source/session evidence and do not replay it for new credit |
| 2 — Sustained logistics | Establish at least one sustained interstellar logistics route | **Accepted in the retained Voyager baseline review**: real remote mining, three delivery cycles, home consumption and save/recovery continuation; baseline archives remain immutable in Lab |
| 3 — Recoverable failure | Cause one recoverable flight failure and recover only its exact checkpoint without rolling back newer primary progress | **Accepted** on `216f4075e983d78fa4d4f5d222bdd279813e1d86`; preserve exact flight/checkpoint identity, reserves/Journal and newer-primary rejection |

The accepted 2026-11-06 extension review records ordinary off-world local manufacture, four sails launched and converted into the swarm, one carrier rocket actually arriving with one added Native structure point, auxiliary interstellar delivery, and normal save/cold continuation. Selected runtime and both review archives bind `d3b7ac897bb44d62c8a7ed54c51a55ff2b8de7b0`. Exact-source CI, Native builds, coherent installation, bilingual/embedded-guide checks and all 233 package payload-byte matches passed within that record. It does not claim a separate full cold-install/recovery matrix for each distribution layout. See the [fixed Lab expansion review](https://github.com/Arcueid77/Spherewright-Lab/blob/b78ff30448bf98383a86020b327de2df36da3763/releases/v0.5.0/expansion-review-delivery-2026-11-06.md).

### Continuing development and release rules

1. Preserve the accepted baseline and extension evidence; do not repeat accepted flights, logistics or launches merely to create new activity.
2. Qualify every later development source independently through complete relevant builds/regressions, green exact-pushed-SHA CI, fixed Lab adoption and necessary source-specific installation/runtime checks. Tool counts and offline tests do not create live credit.
3. Keep candidate source, selected runtime and later evidence-only SHAs distinct. A documentation or status commit does not replace either review archive.
4. The publication record identifies the source and checksums for the shipped [0.5.0 release](https://github.com/Arcueid77/Spherewright/releases/tag/v0.5.0). Any future release follows its own review and authorization.

Detailed scenario evidence and the active snapshot belong in [Spherewright-Lab Voyager](https://github.com/Arcueid77/Spherewright-Lab/tree/main/scenarios/v0.5-voyager); general capabilities, protocol, playbook and user guides stay here.

## 0.6.0 — Ascension

The narrow first-sail slice was brought forward into 0.5 by the owner's 2026-11-01 direction. Reuse its qualified evidence when available; 0.6 retains sustained rocket networks and general Dyson node/frame/shell design, sustained receiver power and the remaining gates below.

Status is **published** as `v0.6.0` on 2026-11-21. Lab records shell completion, sampled daylight receiver output and cold recovery in the tested save. [Release](https://github.com/Arcueid77/Spherewright/releases/tag/v0.6.0) · [Live acceptance](https://github.com/Arcueid77/Spherewright-Lab/blob/47580368d44f0d033072be5911bc366009c7c000/scenarios/v0.6-ascension/acceptance-2026-11-20.md)

### Goal and scope

Build a Dyson system with sustainable launches and power through normal industry and structured design. Observe/configure late technology, solar sails, rockets, ejectors, silos and ray receivers; inspect swarm/orbits/nodes/frames/shells. New native-proven orbit/node/frame design writes require prepare/commit, idempotency, readback and safety-matrix validation. Deterministic legality/cost/progress helpers support external design decisions and long-window launch, shortage, power and progress observation.

### Acceptance gates

- Normally manufacture and launch the first sail and rocket; prove real node/frame/shell progress by readback.
- Sustain nonzero ray-receiver power under normal conditions.
- Preserve design, launch state and progress across save, restart and long operation.

## 0.7.0 — Release Candidate

**Planned.** Release engineering carries forward from the former `0.9.0` scope. The 2026-11-29 revision added the technology-tree and product-use goals and split gameplay validation between a fresh save and a mature save. The 2026-11-30 construction goal is to finish the existing layer so that it encloses the entire star.

### Goal and scope

Freeze the public surface for `1.0.0` and verify reproducible distribution, upgrades and rollback. Qualify the final candidate on a fresh start and by extending the existing layer in a mature save into a complete shell around the star, then measuring its power delivery. This phase uses the existing gameplay action domains. Freeze MCP/protocol/errors/compatibility, version handshake, deprecation and migration rules, and fail-closed unsupported-DSP handling. Supply Thunderstore-compatible layout and GitHub installation/upgrade/uninstall/rollback artifacts; atomically deploy the same-batch Plugin/Core/Contracts set, addressing partial replacement and `TypeLoadException`. Retain self-contained MCP, manifest, checksums, changelog, diagnostics, clear user/developer dependencies, normal/abnormal exit, offline recovery, performance and endurance regressions.

### Acceptance gates

- Start a **fresh owned world** with the exact final artifacts intended for `1.0.0`. Produce the first Electromagnetic Matrix (blue matrix), then save and reload normally to verify that the early progress persists.
- Use the same artifacts to cold-load a **mature owned world** with an existing Dyson sphere as the second independent save. Record the existing layer's radius, nodes, frames, shell panels and delivered structure and cell points. Extend the built panels across the rest of that same layer. Research the node latitudes needed for construction. Use the remaining structure and cell points to size carrier-rocket and solar-sail production and launches until the whole layer is built.
- **Full-layer completion** requires both geometric coverage and delivered construction. Verify from the layer's nodes, frames and panel boundaries that one continuous, closed shell encloses the star in every direction, including both polar regions. Each node and frame must reach its native structure-point requirement and each panel its cell-point requirement. If one observation cannot cover the whole layer, reconcile observations against the same topology and count each object once when totaling the results for the whole layer.
- Save normally and cold-load the world to verify the complete shell geometry and delivered counts. Record the receiving conditions and measure sustained nonzero ray-receiver output over a sampling interval. Keep sanitized results for each save. Earlier milestones can cite the evidence from the builds that ran them.
- Use the second world to verify installation, upgrade, save and recovery. Cover repeated normal exits, one abnormal exit, recovery after a long time offline and multi-day operation in one evidence record.
- Automatically prove no MCP/protocol/error-code diff between the final `0.7.x` and `1.0.0`.
- No known P0/P1 remains in the public defect list; state this in release notes. README, AGENTS, CHANGELOG, LICENSE, installation and metadata agree.
- End users need neither source nor SDK; installation, upgrade, uninstall and failure rollback are reproducible.

### Autonomous placement and construction of player factory blueprints

The player can supply just the native factory blueprint code or identify a text file containing it. The external agent reads the whole blueprint and chooses candidate positions and orientations on the current planet. It considers material inputs, product outputs and the power grid, then checks terrain, occupancy, construction reach, research and inventory through the game. For an unsupported building, setting or connection, identify the affected object and explain the limitation.

- The save's unlocked Mass Construction technology governs the size of the blueprint that can be built. Reading, site assessment, power and production-line planning, and construction progress tracking must all handle the 150-object acceptance case. Retain format validation and bounds on compressed and decompressed input.
- Use the entire requested blueprint as the default construction batch. A single request can cover 150 objects, and the same batch proceeds from object 32 to object 33 once object 32 is verified. Check objects in dependency order, consume the normal materials, dispatch construction drones and verify each completed object. The player may request a smaller batch, pause, or cancel future work. After an interruption, reconcile the original build record with the site, retain completed objects and resolve any uncertain outcomes before continuing.
- Test the final candidate in the mature owned save with a **150-object factory blueprint** containing production machines, belts and sorters. Record the frame cost of site selection. Save partway through construction, cold-load the world and use the original build record to resume the remaining objects. Verify **150/150** completed objects, their connections, and material consumption for each object, with each built exactly once. Connect external power, supply and output, and observe the first products reach the output.

### Technology tree and product use

Verify both goals on the same owned save against the supported DSP version's native technology, upgrade and item catalogs. The existing mature save can serve both goals. Exclude only Dark Fog content, including exclusive drops, research and products that require them, and technology, upgrades or equipment used solely to fight the Dark Fog. Shared materials and equipment with an ordinary source and a peaceful use count.

- Complete **every technology and upgrade** on both tabs, including “Universe Matrix” and “Mission Completed!” Reach the maximum level of every finite upgrade. For each infinite upgrade, enter its repeatable tier and complete at least one level there through normal research. Verify the completed levels in the saved research state.
- **Use every product at least once.** Cover raw materials, intermediates, by-products, consumables and finished goods, including each model or tier of equipment and buildings. Record an observed use for each item, such as a recipe consuming an intermediate, a lab consuming a matrix, a conveyor moving cargo or a power plant burning fuel to generate electricity.

Spherewright-Lab tracks each native technology or item ID with its completed level or actual use and supporting evidence. Earlier evidence from the same save counts. Record the reason for each Dark Fog exclusion. Promotion to `1.0.0` requires evidence for every in-scope entry.

## 1.0.0 promotion rule

Promote only the same artifacts that pass every `0.7` gate. During promotion, fix only release blockers. Other compatibility fixes belong in `1.0.x`; new capabilities require a subsequent roadmap.
