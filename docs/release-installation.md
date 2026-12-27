# Installing Spherewright

[English](release-installation.md) · [简体中文](release-installation.zh-CN.md)

## Choose a version and layout

v0.6.3 targets Windows x64, DSP `0.10.35.29151` and BepInEx `5.4.17.0`. Choose the manual or Thunderstore ZIP from [Releases](https://github.com/Arcueid77/Spherewright/releases) and verify the matching SHA-256. See the [release notes](release-notes/v0.6.3.md).

Choose a version from the [official Releases](https://github.com/Arcueid77/Spherewright/releases) or a reviewed local archive. The package manifest identifies that build's version, source commit and payload hashes; use the matching checksum record. Historical production-acceptance source `2a7a98d1932c404e3a7abc2c11233d9c0b8780d9` and its original ZIP hashes are recorded in [validation](validation/v0.4.0.md). The separate 2026-10-17 package-callability source is `e018b7f45c70f5fe029418cad987af794b5cb9bf`; those historical packages retain their own source identity.

Frozen production acceptance used Windows x64, DSP `0.10.35.29145`, BepInEx `5.4.17.0` and one peaceful owned non-sandbox 1× local world. The cited e018 installation, callability and continuity checks used the same local environment on DSP `0.10.35.29151`. Runtime compatibility permits supported peaceful sandbox/resource-multiplier settings without adding sandbox actions, but broader 0.4 live coverage has not been established. v0.3.3 results retain their historical build scope.

Both cited e018 layouts were actually installed through the official transaction path and independently passed all 64 MCP calls, including successful data/preparation and expected native safety refusals; matrix accepted/unknown counts were zero. The owner-confirmed original-primary migration, normal saving and subsequent same-version recovery preserved durable Journal and completed history. See the [fixed runtime report and package hashes](https://github.com/Arcueid77/Spherewright-Lab/blob/00f4359eef704bc7cd5c148438c05e0d3121bda6/operations/package-callability-2026-10-17.md) and [native validation](validation/native-29151-preflight.md). Evidence applies only to its cited source, packages and source/session scope; no new production long window is claimed. Any future expired 29145 primary still requires the exact prepared `29145→29151` disclosure and subsequent confirmation; active-primary evidence 5/6 keeps its previous scope.

A separate final pair dated 2026-10-17 identifies source `b7c0002dbe2e8f5608c5ca140b0c6326a1818021` without replacing those historical package identities. Both its manual and standard Thunderstore layouts completed normal cold installation, `29151→29151` default owned-primary recovery and an independent complete 64-tool matrix each (23 data / six prepare / 35 expected native guards, zero accepted/unknown matrix actions). They retained durable Journal and completed history without repeating the original-world migration. Final source-specific installation, recovery and matrix result audits passed independently. See the [fixed source-specific report](https://github.com/Arcueid77/Spherewright-Lab/blob/74a4ec3d91608467911460eaf0d317800e60309b/operations/formal-release-2026-10-17.md). Later factual documentation SHAs do not change or rebuild these packages.

**Downloads (2026-10-17):** [GitHub v0.4.0](https://github.com/Arcueid77/Spherewright/releases/tag/v0.4.0) is published with the manual ZIP, Thunderstore-layout ZIP, checksums and generation manifest. Annotated tag `v0.4.0` identifies source `b7c0002dbe2e8f5608c5ca140b0c6326a1818021`. The [Thunderstore listing](https://thunderstore.io/c/dyson-sphere-program/p/Arcueid_77/Spherewright/) still has `0.3.3`; its `0.4.0` upload is pending. Use the GitHub manual package to install 0.4.0.

Two layouts provide the same gameplay/MCP capabilities:

| Layout | Plugin | MCP |
| --- | --- | --- |
| `Spherewright-<version>-win-x64.zip` | manual installation into `BepInEx/plugins/Spherewright` | self-contained executable under `%LOCALAPPDATA%/Spherewright/mcp/<version>` by default |
| `Spherewright-<version>-thunderstore.zip` | standard Thunderstore layout, identifier `Arcueid_77-Spherewright` | single-file executable alongside the Plugin |

End users need no source checkout or .NET SDK. Keep Plugin, MCP and shared assemblies from one build. Exit DSP and stop the connected MCP process before installation; never overwrite loaded DLLs.

## Upgrading from 0.6.2

Both packages ship a self-contained MCP server with `System.Text.Json` 10.0.16. Updating the system .NET runtime alone leaves the old copy in place.

1. Save normally and exit DSP. Stop the old MCP server. Back up the saves, BepInEx configuration and protected runtime directory including the journal. Keep credentials out of the package.
2. For manual installs, extract all of `Spherewright-0.6.3-win-x64.zip`, run its `install.ps1` against the same game directory and point the Agent to the returned MCP executable. With a mod manager, update both components in the same profile and avoid duplicate Plugin copies.
3. Start DSP. Check that BepInEx loads Spherewright 0.6.3, MCP initializes as `0.6.3.0` and `spherewright_get_status` reports the expected connection and game build. Existing configuration, saves and MCP calls need no conversion. Upgrading Spherewright never migrates a game save automatically.

## Manual package

Install BepInEx 5 separately. Extract the complete package and keep it until verification succeeds. In the extracted directory:

```powershell
./install.ps1
```

The installer verifies `manifest.json`, discovers DSP through `-DspDir`, `SPHEREWRIGHT_DSP_DIR` or Steam, and reports the exact Plugin directory and MCP executable in JSON. With multiple/nonstandard installations, supply the intended directory explicitly:

```powershell
$dspDir = Read-Host 'Exact DSP installation directory'
./install.ps1 -DspDir $dspDir
```

Reinstalling the same MCP version requires `-Force`; this does not bypass integrity, process, target-tree or pending-recovery checks. The installer does not start DSP, enable writes, install BepInEx or modify a save.

Register the returned `Spherewright.Mcp.exe` as a local stdio MCP server in your Agent host. Never pass a runtime descriptor, authentication token or save identity on its command line. Read the packaged `AGENT-PLAYBOOK.md` or MCP resource `spherewright://agent/playbooks/opening-movement-v1`. New packages from the maintained source also include Chinese companion guides; the frozen candidates retain their original contents.

## Thunderstore layout

Use the standard Thunderstore layout with the Plugin and matching single-file MCP together. The cited local standard-layout checks do not certify a separate Mod Manager/r2modman profile; verify the selected profile's actual components and MCP path.

Install the selected version and its declared `xiaoye97-BepInEx-5.4.17` dependency through your manager. In that selected profile, locate:

```text
BepInEx/plugins/Arcueid_77-Spherewright/Spherewright.Mcp.exe
```

Register it as local stdio MCP. Updating through the manager must keep Plugin and MCP together. Another profile/computer requires its own verification.

## Try an unverified DSP update

This feature requires a build with the `ApprovedTrialGameVersion` setting. Use matching Plugin and MCP builds. A newer game may crash, lose progress or change save formats. **Use separate game and save directories with only fresh worlds or copies.** A mod-manager profile alone may still share DSP's saves, autosaves and LastExit.

1. Start the isolated DSP instance and connect the Agent. For an unverified newer build the Agent reads `spherewright_get_status`, shows the exact version and risks, and asks whether to try just that build. Declining or staying silent keeps gameplay blocked.
2. Reply explicitly, for example “Yes, try the version you just showed me.” The Agent calls `spherewright_decide_game_version_trial`. Once it returns `gameVersionStatus=trial`, continue without restarting. A different build requires new consent.
3. Tell the Agent “Revoke this trial” at any time. Revocation immediately blocks further gameplay requests without saving or unloading the world.
4. The active profile stores the approval in `BepInEx/config/dev.spherewright.bridge.cfg` under `[Safety] ApprovedTrialGameVersion`. For manual editing, close DSP, enter the exact version shown by status or clear the value to revoke, then restart DSP. There is no wildcard. Supported versions run normally. Unknown and unverified older builds stay blocked.

Compatibility remains unverified. `AllowWrites` and `AllowUserSaveImport` keep their existing values.

Trial approval grants no general migration. The only researched trial migration is the exact expired-primary `0.10.35.29151→0.10.35.29659` path; it needs a separate fresh `reauthorize_expired_primary` prepare and a later explicit confirmation for its disclosed digest. Do not infer this confirmation from the Native trial prompt. An incompatible dependency or unrecognized save layout can still prevent operation. A trial Save uses a fresh native file. Replacing a verified owned primary or returning to the menu with a verified LastExit retains the previous file as a unique `.trial-*.bak` sibling. Rejected staged files may remain as `.unverified`. Keep enough space for these copies. DSP's own automatic saves and manual exits remain under game control. See the [exact-pair research](research/game-api-version-0.10.35.29659.md).

## Begin a session

Spherewright starts observation-only. Enable `Safety.AllowWrites=true` only for intended structured actions, then restart DSP normally to load the setting.

**New world:** leave DSP at the idle main menu and ask the Agent to prepare the normal new-game flow. It creates a peaceful, non-sandbox, 1× `Spherewright_New_*` world. Read the playbook before moving; poll accepted actions to their original terminal result and use only bounded fresh recovery. Legacy `Spherewright_M0_*` names do not independently establish ownership.

**Import a player-loaded save:** additionally opt into `Safety.AllowUserSaveImport=true`, restart DSP and manually load the intended supported peaceful save. Prepare import first; review its no-side-effect disclosure and explicitly confirm in a later conversation message. Only then may commit create and Header-verify an independent `Spherewright_Imported_*` copy through the normal save API. The original is unchanged. Its earlier history is not reconstructed; the owned copy's Journal starts at import. Manual play in the copy requires fresh observations and new prepares for later Agent writes.

**Resume an owned primary:** leave DSP at the idle menu and use only its exact protected ticket, embedded identity and durable Journal. Same-version resume is the default. A disclosed version migration or expired recovery requires its own later explicit confirmation. A filename prefix grants no ownership. Reauthorization durably consumes its ticket before native loading; normal Journal-bound default resume consumes it after native adoption and confirmed Journal continuity. Failed/interrupted accepted operations require investigation and original-action reconciliation, never a new-key replay.

Back up the protected Journal together with ticket replicas. Missing, truncated, recreated or mismatched Journal continuity refuses resume or keeps resumed operations restricted; it does not silently create a replacement timeline. Consult the playbook for the exact native gates.

## Verify and recover

- A modified/incomplete package or an active `DSPGAME` process is refused.
- If installation leaves `needs_recovery` or a pending marker, preserve both operation directories, records and backups. Use the read-only preview and evidence-bound explicit restoration in [installation recovery](installation-recovery.md); do not delete the marker or move evidence to bypass refusal.
- Installation transaction-crash recovery, another computer, broad third-party Mods, Dark Fog/combat and multiplayer/Nebula are not validated. A startup guard cannot stop an older Plugin already loaded in memory.
- Report exact Spherewright/DSP/BepInEx versions, the structured error and sanitized evidence. Never publish Saves, save names, tokens, runtime descriptors or private paths.

See [release notes](release-notes/v0.4.0.md), [validation](validation/v0.4.0.md) and [Lab evidence](sample-validation.md). Historical installation/recovery records remain evidence for their stated builds, not commands to replay.
