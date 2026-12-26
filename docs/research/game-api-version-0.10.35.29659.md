# DSP 0.10.35.29151 → 0.10.35.29659 expired-primary migration research

[English](game-api-version-0.10.35.29659.md) · [简体中文](game-api-version-0.10.35.29659.zh-CN.md)

## Scope and gate separation

This 2026-12-18 offline research supports one exact direction for an expired owned primary: `0.10.35.29151→0.10.35.29659`. It does not make 29659 a generally supported runtime. The exact-build Native trial prompt and the later, digest-bound expired-primary reauthorization confirmation are separate decisions. Trial admission selects neither a source nor a migration, and it never supplies reauthorization consent. Active-primary version migration, default cross-version resume, every other trial pair and downgrade remain refused.

The evidence below is metadata inspection of the exact source and target `Assembly-CSharp.dll` references, plus product tests. It called no Native game method and read or wrote no game save. Offline evidence cannot establish that an actual world loads, that Native rewrites the target header as expected, or that the first ordinary save and menu exit succeed. Those remain live checks for the isolated, owner-approved trial.

## Exact references and format branches

| Reference | `Assembly-CSharp.dll` size | SHA-256 |
| --- | ---: | --- |
| DSP `0.10.35.29151` | 8,034,304 bytes | `EF314425DADE51F529F184F07BE136CD3C2660A6A81515603C7226FBE7AB1D8C` |
| DSP `0.10.35.29659` | 8,199,680 bytes | `35475698C4F8212FB67E2345F1C4427C3E6953BE0AB3D049CD5AF61FCA6DF67C` |

The target is the exact locally installed 29659 assembly verified for this trial; do not infer another patch build from its version family. Mono.Cecil metadata and IL inspection found these relevant branches:

| Data | 29151 source | 29659 target behavior |
| --- | --- | --- |
| Save header | Header 7 | Reads old header 7 and, for current header 8, reads the additional environment-damage Boolean after the peace flags. |
| `GameData` | Version 13, patch 23 | Same version and patch; the inspected `Import`/`Export` method bodies match. |
| `GameDesc` | Version 10 | Version 11; the importer retains the v10 path and adds the v11 environment-damage fields after the shared fields. |
| `GameHistoryData` | Version 20 | Version 21 reader consumes the added `DoodadSaveData` only when the stored version is at least 21, so v20 takes the old branch. |
| `GamePrefsData` | Version 21 | Version 22 reader gates the added fields on version 22 and supplies defaults for older data. |

This establishes specific backward-reader branches, not compatibility with arbitrary or damaged saves. Header admission is deliberately limited to the exact old source tuple and the exact new target tuple in product code.

## Cross-version identity and native creation version

The v10 and v11 `GameDesc` layouts share the first 44 bytes after their descriptor-version field:

| Byte range | Field |
| --- | --- |
| 0–7 | `creationTime.Ticks` |
| 8–11 | `creationVersion.Major` |
| 12–15 | `creationVersion.Minor` |
| 16–19 | `creationVersion.Release` |
| 20–23 | `creationVersion.Build` |
| 24–27 | `galaxyAlgo` |
| 28–31 | `galaxySeed` |
| 32–35 | `starCount` |
| 36–39 | `starNameLCID` |
| 40–43 | `playerProto` |

Both references' `GameDesc.Import` and `Export` preserve the creation-version fields. The only inspected writer that sets a new creation version is `SetForNewGame`, reached by the new-game UI path; no load/continuation path in the compared references rewrites it. Product migration code therefore permits comparison of the shared native identity bytes only for this exact source/target pair, while retaining the original created-version value. The generic same-version identity comparator is unchanged. A synthetic regression corrects the fixture's creation-version value and verifies the cross-version comparison; an actual 29659 Native save/reload has not yet confirmed this behavior.

## Expired-primary adoption and persistence

The source must be the exact expired, unconsumed, owned primary bound to its full file fingerprint, recorded tick and embedded identity. Prepare remains read-only and discloses the exact pair and digest. Only a subsequent explicit confirmation for that fresh digest can commit. Source and Journal leases, ticket replica agreement, original action reconciliation, single-flight commit and load/adoption checks remain in force. Native trial approval is checked independently and can be revoked before commit; revocation or changed evidence blocks loading.

The source Journal in the bounded migration case already has five actual durable transitions. Before ticket consumption, product code validates the matching source/runtime versions, sequence and continuous checkpoint, the exact proposed sixth transition, and the serialized Journal against its existing 16 MiB limit. Only successful Native adoption appends transition six; no missing link or action is synthesized. The origin, all entries and prior transitions remain intact. Normal resave and new target-version credentials follow only after the sixth transition is durable.

The 29659 save reader accepts only the exact source layout for this trial. The first post-adoption primary replacement also requires a session-bound proof of that exact source. It keeps the original under a unique `.trial-*.bak`, reopens and rechecks that backup, and binds the original file evidence through the replacement. Later saves use strict same-version checks. Returning to the menu may compare an old LastExit only under that same session binding, retaining newer-tick and same-world checks. This special path does not broaden the ordinary identity comparator or authorize other files.

## Verification and remaining live checks

Offline verification includes exact native-reference inspection, source/target header and import branches, six-transition and size-bound tests, refusal tests for wrong direction and unbound sources, and a Windows synthetic-file regression through replacement, backup reopen/fingerprint, a second same-version save and menu/LastExit handling. The regression uses non-game files; it does not establish Native save semantics. Record local build and test results against the exact source commit. Check CI separately when the commit is published.

Still required in the isolated live trial: obtain the exact 29659 Native prompt and separate reauthorization confirmation, prepare against the protected source and its matching Journal, load once, observe actual adoption and the durable sixth transition, verify the first ordinary save and menu return, then prove same-version cold recovery. A menu-only handshake is not a save/load result. No other game version or save is covered.
