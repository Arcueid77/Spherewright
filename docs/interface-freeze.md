# Comparing release interfaces

[English](interface-freeze.md) · [简体中文](interface-freeze.zh-CN.md)

`scripts/compare-public-interface.ps1` compares two explicitly supplied MCP metadata captures and their corresponding `Spherewright.Contracts.dll` files. It is intended for the last qualified 0.7.x build and the proposed 1.0.0 build after both exist; running it on development builds does not establish release acceptance.

Each metadata capture must contain the complete results of `initialize`, `tools/list`, `resources/list` and `resources/read`, keyed by those method names. Capture every advertised resource's content. Incomplete pagination, duplicate identities, missing schemas, unexpected server versions and changed input hashes fail closed. Independently retain the evidence tying each capture and DLL to its actual qualified package; the comparison does not prove that provenance by itself.

Provide the exact SHA-256 of each input, the expected server versions and the full lowercase source commits. The comparator verifies each DLL's product-version/source stamp. It compares the entire initialization response, tool metadata and input schemas, resource metadata and content, response-envelope metadata, and exported Contracts types, nullability, constructors, methods, events, generic constraints, custom attributes, constants and default shapes. The comparator checks `initialize.serverInfo.version` against the supplied version and requires `SpherewrightProduct.CurrentVersion` to match its product-version core. It normalizes those two verified version values for comparison. The product constant’s field shape and every other protocol, handshake and error-code value remain part of the comparison. A changed captured tool, resource, contract or handshake field is reported as a difference.

```powershell
pwsh -File scripts/compare-public-interface.ps1 `
  -BaselineMetadataPath <baseline-metadata.json> -BaselineMetadataSha256 <sha256> `
  -BaselineContractsPath <baseline-contracts.dll> -BaselineContractsSha256 <sha256> `
  -ExpectedBaselineServerVersion <server-version> -ExpectedBaselineSourceSha <40-character-sha> `
  -CandidateMetadataPath <candidate-metadata.json> -CandidateMetadataSha256 <sha256> `
  -CandidateContractsPath <candidate-contracts.dll> -CandidateContractsSha256 <sha256> `
  -ExpectedCandidateServerVersion <server-version> -ExpectedCandidateSourceSha <40-character-sha> `
  -OutputPath <new-report.json>
```

The report is created once and the command exits nonzero on a difference or invalid input. The comparator loads the supplied assemblies and invokes public parameterless constructors and property getters to inspect defaults; use trusted release artifacts. A zero diff covers the supplied metadata and Contracts surface, not behavioral equivalence, protocol migration, installation, or a live-game result. Those require their own exact-version tests and evidence.
