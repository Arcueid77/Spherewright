# Changelog

[English](CHANGELOG.md) · [简体中文](CHANGELOG.zh-CN.md)

## 0.6.3 — Maintenance

- Update the MCP server bundled in both packages to `System.Text.Json` 10.0.16 for CVE-2026-128145 and CVE-2026-136570.
- Allow one-way migration of an expired owned primary from 29151 to 29659 with separate trial and migration confirmations. Verify the first backup and preserve proven completed blueprint and flight records.
- Add an optional 1800-tick local navigation limit while retaining the 3600-tick default. Strengthen navigation release and vein burial checks.
- Index input sorters by destination to avoid repeated scans during factory diagnostics. [Release notes](docs/release-notes/v0.6.3.md)

## 0.6.2 — Maintenance

- Approve or revoke an unverified DSP trial for one exact version through the Agent. Keep separate save directories and use new worlds or copies.
- Added clearer action failures, navigation checks, larger owned saves, live warehouse filters, pump removal, production and fluid transfers, ground pickup and queued research removal.
- Added splitter priorities, opt-in single-tile vein burial, compact factory queries, production windows, site previews and bounded construction waits. [Release notes](docs/release-notes/v0.6.2.md)

## 0.6.1 — Maintenance

- Fixed upgrade diagnostics, native assembler timing, and upgrade quarantine reconciliation.
- Added transient file-sharing retries to blueprint persistence.
- Allowed warehouse capacity changes during deliveries and ordinary Move or eligible Upgrade during handcraft. [Release notes](docs/release-notes/v0.6.1.md)

## 0.6.0 — Ascension development

- Start the main-menu readback wait after the normal save and native exit call, allowing slow menu transitions and accepting an actually verified menu on a delayed poll.
- Corrected empty-belt dismantling to detect every retained quaternion component change before exact Native renderer/collider verification.
- Added opt-in funded Native same-planet navigation through the existing move action, with current threshold binding, Fly/arrival/grounded-stop readback and owned-task failure isolation.
- Funded recipe-only mecha research during planetary navigation while preserving buffered matrix points, complete queued-effect checks and specific preparation blockers.
- Made planetary-navigation numeric bindings portable between classic game and current MCP runtimes, with a cross-runtime prepared-DTO serialization regression.
- Completed Native navigation on surface-projected arrival and task release across Walk/Drift/Fly, with movement/ground observations and continued water-to-land movement.
- Retained normal Native descent after task release, with its own readback while arrival completes immediately.
- Bound low-speed floating navigation, warehouse transfers and handcraft to recent server inspections with fixed motion/age limits and exact inventory checks.

- Added tokenless local-star Dyson node/frame/shell observations with bounded coverage, source-bound design hashes and delivered/ordered structure/cell progress.
- Added ray-receiver detail and current-star receiver coverage with Native recent electrical generation, capacity, photon buffers and catalyst accounting.
- Preserved nullable totals for incomplete identities, topology or scan coverage.
- Added bounded read-only multi-object design/cost previews and individually prepared Native node/frame/shell creation, with exact geometry, technology, allocation and original-action readbacks.

## 0.5.0 — 2026-11-10

- Bounded interstellar exploration, route budgets, ordinary flight/stop, warper supply, remote construction and station logistics.
- Native first-sail/carrier-rocket inspection and configuration, with source-scoped local manufacture, launch, arrival and save/recovery evidence.
- Native stack construction, model/host compatibility, complete per-layer observations and warehouse/distributor selection.
- Exact small/large warehouse-layer filters and bans, Native empty piler-path reversal and conserved single-item belt placement.
- Walking-stall diagnostics and tokenless bounded short-route previews.
- Durable original-action reconciliation, owned-primary continuity and preserved Native/material/energy/return gates.

[Release notes](docs/release-notes/v0.5.0.md)

## 0.4.0 — 2026-10-17

- Bounded Overseer diagnosis; Foundry recipe/material/site/base-power planning and native construction.
- Finite blueprint progress, cancellation and fresh continuation; Governor pre-execution declarations and measured game-tick observations.
- Matching MCP/Plugin surface, embedded and packaged playbook, durable Journal-bound owned-primary recovery and disclosed exact-version migration.
- Frozen production acceptance and final same-source package/install/recovery checks passed within their recorded local scopes.
- Compatibility for `0.10.35.29151` includes the exact expired-primary `29145→29151` direction, fifth durable Journal transition and completed-history retention.

Published on [GitHub](https://github.com/Arcueid77/Spherewright/releases/tag/v0.4.0) from `b7c0002dbe2e8f5608c5ca140b0c6326a1818021`. The earlier frozen production-acceptance source `2a7a98d1932c404e3a7abc2c11233d9c0b8780d9` retains separate evidence. See [release notes](docs/release-notes/v0.4.0.md) and [validation](docs/validation/v0.4.0.md). Thunderstore website-upload verification is tracked separately.

## Earlier published releases

- [v0.3.3](https://github.com/Arcueid77/Spherewright/releases/tag/v0.3.3): peaceful sandbox/resource-multiplier compatibility; [historical notes](packaging/thunderstore/changelog/0.3.3.md).
- [v0.3.2](https://github.com/Arcueid77/Spherewright/releases/tag/v0.3.2): new-world naming, opening playbook and structured movement failures; [historical notes](packaging/thunderstore/changelog/0.3.2.md).
- [v0.3.1](https://github.com/Arcueid77/Spherewright/releases/tag/v0.3.1) and [v0.3.0](https://github.com/Arcueid77/Spherewright/releases/tag/v0.3.0) retain original release notes and support scopes.

Existing release tags, packages and historical evidence remain their original artifacts.
