# Spherewright

[English](README.md) · [简体中文](README.zh-CN.md) · [Website](https://arcueid77.github.io/Spherewright/?lang=en)

Spherewright connects an external Agent to **Dyson Sphere Program** through a matching MCP server and BepInEx Plugin. Structured observation, deterministic planning helpers and bounded native actions preserve ordinary materials, research, power, construction drones and game time. The product embeds no LLM or autonomous expansion loop.

Plugin, MCP, Contracts and Bridge.Core form one version-coupled monorepo. [Spherewright-Lab](https://github.com/Arcueid77/Spherewright-Lab) owns scenarios, operational handoffs and detailed evidence; product builds, tests and packages do not depend on Lab.

## Current status

| Item | Current state |
| --- | --- |
| Latest formal release | [`v0.6.3`](https://github.com/Arcueid77/Spherewright/releases/tag/v0.6.3), published 2026-12-27 from `7afea57ad8fdb066d773bd0884750ccf7a9fd4c6` for DSP `0.10.35.29151` and BepInEx `5.4.17.0` |
| 0.6 Ascension | In one peaceful 1× save, an Agent completed a shell through normal production and launches. All 150 structure points and 224 cells survived a cold reload, and the same receiver produced power during the sampled daylight intervals. [Live acceptance](https://github.com/Arcueid77/Spherewright-Lab/blob/47580368d44f0d033072be5911bc366009c7c000/scenarios/v0.6-ascension/acceptance-2026-11-20.md) |
| 0.6 Ascension development | Bounded Dyson topology/progress and actual ray-receiver power observation are implemented in source. See [Native research](docs/research/game-api-dyson-state.md) |
| Voyager baseline | All three original clauses are accepted within their recorded source scopes; the same-source review pair is retained in Lab |
| First-sail/carrier-rocket extension | Bounded live acceptance recorded 2026-11-06: local off-world manufacture, four sails launched into the swarm, one carrier rocket arrival with one added Native structure point, auxiliary delivery and normal save/cold continuation |
| First-sail/rocket implementation source | `d3b7ac897bb44d62c8a7ed54c51a55ff2b8de7b0`; exact-source CI, Native builds, coherent installation and package payload checks passed within the recorded scope |
| Stacking implementation source | `19cd5eb505ffd30f4832f3bfbf0ced9ddad4a889`, with9 models/19 directed pairs, warehouse-layer filters and real piler aggregation. Both implementation layouts passed cold continuation with47 members and the complete backpack preserved |
| 0.5 publication | GitHub tag and six release assets are published and downloaded-byte-verified. The release source adds eight Markdown files to the live-accepted implementation. Thunderstore publicly lists0.5.0 on2026-11-11 |

Choose the v0.6.3 manual or Thunderstore ZIP from [GitHub Releases](https://github.com/Arcueid77/Spherewright/releases) and check its SHA-256. Update the Plugin and MCP together to get the bundled `System.Text.Json` 10.0.16 security fix. [Installation and upgrades](docs/release-installation.md) · [Release notes](docs/release-notes/v0.6.3.md) · [Thunderstore](https://thunderstore.io/c/dyson-sphere-program/p/Arcueid_77/Spherewright/)

For a newer DSP build, [approve a trial in chat](docs/release-installation.md#try-an-unverified-dsp-update) for that exact version only. Use separate game and save directories with a new world or copies.

[Product status](docs/project-status.md) · [Roadmap](ROADMAP.md) · [Ascension live record](https://github.com/Arcueid77/Spherewright-Lab/blob/47580368d44f0d033072be5911bc366009c7c000/scenarios/v0.6-ascension/acceptance-2026-11-20.md)

## Capabilities and boundaries

- **Overseer:** bounded production, power, logistics and research observations, upstream tracing and diagnosis. Recommendations grant no write authority.
- **Foundry:** recipe, material, machine, power, site and dependency plans with explicit external supplies. Preview and execution remain separate.
- **Finite native actions:** construction, configuration, supported upgrades, procurement and bounded blueprints, with per-object progress, cancellation and fresh continuation.
- **Governor:** pre-execution production declarations and game-tick measurements. Inventory, rated capacity and short samples do not prove sustained production.
- **Save continuity:** ticket-bound exact-owned-primary resume with durable Journal continuity and separately confirmed disclosed migration. No arbitrary save picker or editor.
- **Voyager and launch expansion:** native-visible exploration, finite flight/recovery, local manufacture/work and logistics primitives. The accepted baseline and first-sail/carrier-rocket review retain their recorded scopes and do not establish universal coverage.

Every write requires fresh native prepare, plan-bound commit, original-action/idempotency reconciliation and relevant readback. Unknown outcomes are quarantined. Item/technology injection, instant construction, teleportation and direct game-buffer writes are excluded. Dark Fog/combat, multiplayer/Nebula, broad third-party Mod compatibility and another-computer use remain unvalidated.

## Install and learn

1. Install the matching Plugin and MCP, register the executable, then confirm the connection with the read-only `spherewright_get_status` call. The [installation guide](docs/release-installation.md) includes a Codex CLI example.
2. Keep [interrupted-installation recovery](docs/installation-recovery.md) available before replacing an existing installation.
3. Follow the [Agent playbook](docs/agent-playbook.md); it is also embedded in MCP and included in packages.
4. Check the [protocol](docs/protocol.md), [safety model](docs/safety-model.md) and [architecture](docs/architecture.md) when integrating or reviewing behavior.

Release evidence is separated by source and purpose. [0.6 release notes](docs/release-notes/v0.6.0.md), [0.5.1 Wind Recovery](https://github.com/Arcueid77/Spherewright/blob/v0.5.1/docs/release-notes/v0.5.1.md), [0.5 release notes](docs/release-notes/v0.5.0.md), [0.4 release notes](docs/release-notes/v0.4.0.md), [0.4 validation](docs/validation/v0.4.0.md), [29151 compatibility evidence](docs/validation/native-29151-preflight.md) and the [fixed source-specific runtime report](https://github.com/Arcueid77/Spherewright-Lab/blob/74a4ec3d91608467911460eaf0d317800e60309b/operations/formal-release-2026-10-17.md). The complete documentation index is in [docs/README.md](docs/README.md).

## Develop

```powershell
dotnet restore Spherewright.Core.slnf --locked-mode
dotnet build Spherewright.Core.slnf -c Release --no-restore
dotnet test Spherewright.Core.slnf -c Release --no-build
pwsh -File scripts/verify-documentation.ps1
```

Full Plugin builds require legally installed DSP/BepInEx references; see [environment setup](docs/research/environment.md). Package scripts record this repository's own source SHA and clean state; they do not fetch or execute Lab.

Start scenario work from Lab and treat its fixed product submodule as read-only. Implement reusable changes in an independent product clone/worktree, test and commit them, and obtain successful exact-SHA CI before Lab updates its gitlink/lock. Read [contribution policy](CONTRIBUTING.md), [contributor rules](AGENTS.md) and [Lab setup](docs/sample-validation.md).

Licensed under [MIT](LICENSE), with a [Chinese explanatory translation](LICENSE.zh-CN.md).
