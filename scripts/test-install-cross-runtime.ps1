Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'SpherewrightInstallRecovery.ps1')
. (Join-Path $PSScriptRoot 'SpherewrightInstallTestSupport.ps1')

# This test uses only freshly created temporary fixtures and never opens a
# game installation. The installer's normal DSPGAME guard remains active.
function New-CrossRuntimeFixture {
    param([Parameter(Mandatory)][string]$Root)
    $fixture = New-TestInstallTransactionFixture -Root $Root
    Write-TestInstallTransactionFile -Path (Join-Path $fixture.pair.mcpPayload 'runtime-old.dll') -Content 'old runtime bytes'
    $fixture.pair.mcpExpected = Get-TestInstallTransactionExpectedFiles -Root $fixture.pair.mcpPayload
    $initial = Invoke-TestInstallTransaction -Fixture $fixture -Pair $fixture.pair
    Assert-TestInstallTransaction -Condition ($initial.status -ceq 'committed') -Message 'The prior synthetic installation did not commit.'
    return [pscustomobject]@{fixture=$fixture; initial=$initial}
}

function New-CrossRuntimeStage {
    param([Parameter(Mandatory)][object]$Fixture)
    $pair = New-TestInstallTransactionStagePair -Fixture $Fixture -Label 'next-runtime'
    Write-TestInstallTransactionFile -Path (Join-Path $pair.mcpPayload 'runtime-new.dll') -Content 'new runtime bytes'
    $pair.mcpExpected = Get-TestInstallTransactionExpectedFiles -Root $pair.mcpPayload
    return $pair
}

function Assert-CrossRuntimeRejectedUnchanged {
    param([Parameter(Mandatory)][object]$Fixture, [Parameter(Mandatory)][object]$Pair)
    $beforePlugin = Get-TestInstallTransactionTree -Root $Fixture.pluginDestination
    $beforeMcp = Get-TestInstallTransactionTree -Root $Fixture.mcpDestination
    $rejected = $false
    try { Invoke-TestInstallTransaction -Fixture $Fixture -Pair $Pair | Out-Null }
    catch { $rejected = $true }
    Assert-TestInstallTransaction -Condition $rejected -Message 'Unsafe prior payload was accepted.'
    Assert-TestInstallTransaction -Condition ((Get-TestInstallTransactionTree -Root $Fixture.pluginDestination) -ceq $beforePlugin) -Message 'Rejected transaction changed the Plugin.'
    Assert-TestInstallTransaction -Condition ((Get-TestInstallTransactionTree -Root $Fixture.mcpDestination) -ceq $beforeMcp) -Message 'Rejected transaction changed the MCP payload.'
    Assert-TestInstallTransaction -Condition (-not (Test-Path -LiteralPath (Get-SpherewrightInstallPendingMarkerPath $Fixture.pluginStageParent))) -Message 'Rejected transaction created a startup marker.'
}

$temporaryBase = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\','/')
$testRoot = [IO.Path]::GetFullPath((Join-Path $temporaryBase ('swcr-' + [guid]::NewGuid().ToString('N'))))
if ((Split-Path -Leaf $testRoot) -notmatch '^swcr-[0-9a-f]{32}$' -or
    -not [string]::Equals((Split-Path -Parent $testRoot).TrimEnd('\','/'), $temporaryBase, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Unsafe cross-runtime test root.'
}
[void][IO.Directory]::CreateDirectory($testRoot)
$passed = 0
try {
    $case = New-CrossRuntimeFixture (Join-Path $testRoot 'success')
    $pair = New-CrossRuntimeStage $case.fixture
    $result = Invoke-TestInstallTransaction -Fixture $case.fixture -Pair $pair
    $null = Assert-SpherewrightInstallSnapshotComplete -Root $case.fixture.mcpDestination -ExpectedFiles $pair.mcpExpected
    Assert-TestInstallTransaction -Condition ($result.status -ceq 'committed' -and -not (Test-Path -LiteralPath (Join-Path $case.fixture.mcpDestination 'runtime-old.dll'))) -Message 'Cross-runtime install did not replace the prior cohort.'
    Assert-TestInstallTransaction -Condition (Test-Path -LiteralPath (Join-Path $result.mcpArchive 'transaction/prior-live/runtime-old.dll')) -Message 'Cross-runtime install did not preserve the old runtime in its archive.'
    $passed++

    $case = New-CrossRuntimeFixture (Join-Path $testRoot 'rollback')
    $pair = New-CrossRuntimeStage $case.fixture
    $oldPlugin = Get-TestInstallTransactionTree $case.fixture.pluginDestination
    $oldMcp = Get-TestInstallTransactionTree $case.fixture.mcpDestination
    $threw = $false
    try { Invoke-TestInstallTransaction -Fixture $case.fixture -Pair $pair -BeforeMutation { param($step) if ($step -ceq 'copy-plugin-main-last') { throw 'synthetic promotion fault' } } | Out-Null }
    catch { $threw = $_.Exception.Message -match 'both old payloads were restored' }
    Assert-TestInstallTransaction -Condition $threw -Message 'Cross-runtime promotion fault did not verify rollback.'
    Assert-TestInstallTransaction -Condition ((Get-TestInstallTransactionTree $case.fixture.pluginDestination) -ceq $oldPlugin -and (Get-TestInstallTransactionTree $case.fixture.mcpDestination) -ceq $oldMcp) -Message 'Cross-runtime rollback changed original payloads.'
    $passed++

    $case = New-CrossRuntimeFixture (Join-Path $testRoot 'unknown')
    $pair = New-CrossRuntimeStage $case.fixture
    Write-TestInstallTransactionFile -Path (Join-Path $case.fixture.mcpDestination 'personal.txt') -Content 'user data'
    Assert-CrossRuntimeRejectedUnchanged $case.fixture $pair
    $passed++

    $case = New-CrossRuntimeFixture (Join-Path $testRoot 'tampered')
    $pair = New-CrossRuntimeStage $case.fixture
    Write-TestInstallTransactionFile -Path (Join-Path $case.fixture.mcpDestination 'runtime-old.dll') -Content 'modified outside the installation'
    Assert-CrossRuntimeRejectedUnchanged $case.fixture $pair
    $passed++

    $case = New-CrossRuntimeFixture (Join-Path $testRoot 'unpaired')
    $pair = New-CrossRuntimeStage $case.fixture
    $mirror = Join-Path $case.initial.mcpArchive 'transaction/progress.json'
    $record = Get-Content -LiteralPath $mirror -Raw | ConvertFrom-Json
    $record.phase = 'different-but-terminal'
    [IO.File]::WriteAllText($mirror, ($record | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
    Assert-CrossRuntimeRejectedUnchanged $case.fixture $pair
    $passed++

    $case = New-CrossRuntimeFixture (Join-Path $testRoot 'recovery')
    $pair = New-CrossRuntimeStage $case.fixture
    $oldPlugin = Get-TestInstallTransactionTree $case.fixture.pluginDestination
    $oldMcp = Get-TestInstallTransactionTree $case.fixture.mcpDestination
    $failed = $false
    try {
        Invoke-TestInstallTransaction -Fixture $case.fixture -Pair $pair -BeforeMutation {
            param($step)
            if ($step -in @('copy-plugin-main-last','rollback-move-mcp-new-directory')) { throw 'synthetic interrupted rollback' }
        } | Out-Null
    } catch { $failed = $true }
    Assert-TestInstallTransaction -Condition $failed -Message 'Expected interrupted cross-runtime rollback.'
    $preview = Get-SpherewrightInstallRecoveryPreview -PluginDestination $case.fixture.pluginDestination -McpDestination $case.fixture.mcpDestination -OperationId $pair.operationId
    Assert-TestInstallTransaction -Condition ($preview.restoreAllowed -and -not $preview.writesPerformed) -Message 'Cross-runtime recovery preview failed.'
    $restored = Invoke-SpherewrightInstallRecovery -PluginDestination $case.fixture.pluginDestination -McpDestination $case.fixture.mcpDestination -OperationId $pair.operationId -ExpectedEvidenceHash $preview.evidenceHash
    Assert-TestInstallTransaction -Condition ($restored.restoredOriginal -and (Get-TestInstallTransactionTree $case.fixture.pluginDestination) -ceq $oldPlugin -and (Get-TestInstallTransactionTree $case.fixture.mcpDestination) -ceq $oldMcp) -Message 'Explicit recovery did not restore the old cross-runtime payload.'
    $passed++

    # Records written before the optional original inventory existed must
    # still be inspectable and restorable using the former single map.
    $fixture = New-TestInstallTransactionFixture -Root (Join-Path $testRoot 'legacy')
    $null = Invoke-TestInstallTransaction -Fixture $fixture -Pair $fixture.pair
    $oldPlugin = Get-TestInstallTransactionTree $fixture.pluginDestination
    $oldMcp = Get-TestInstallTransactionTree $fixture.mcpDestination
    $pair = New-TestInstallTransactionStagePair -Fixture $fixture -Label 'legacy-next'
    $failed = $false
    try {
        Invoke-TestInstallTransaction -Fixture $fixture -Pair $pair -BeforeMutation {
            param($step)
            if ($step -in @('copy-plugin-main-last','rollback-move-mcp-new-directory')) { throw 'synthetic legacy interruption' }
        } | Out-Null
    } catch { $failed = $true }
    Assert-TestInstallTransaction -Condition $failed -Message 'Expected interrupted legacy rollback.'
    foreach ($payload in @($pair.pluginPayload,$pair.mcpPayload)) {
        $path = Join-Path (Split-Path -Parent $payload) 'transaction/progress.json'
        $record = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
        $record.PSObject.Properties.Remove('mcpOriginalExpectedFiles')
        [IO.File]::WriteAllText($path, ($record | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
    }
    $preview = Get-SpherewrightInstallRecoveryPreview -PluginDestination $fixture.pluginDestination -McpDestination $fixture.mcpDestination -OperationId $pair.operationId
    $restored = Invoke-SpherewrightInstallRecovery -PluginDestination $fixture.pluginDestination -McpDestination $fixture.mcpDestination -OperationId $pair.operationId -ExpectedEvidenceHash $preview.evidenceHash
    Assert-TestInstallTransaction -Condition ($restored.restoredOriginal -and (Get-TestInstallTransactionTree $fixture.pluginDestination) -ceq $oldPlugin -and (Get-TestInstallTransactionTree $fixture.mcpDestination) -ceq $oldMcp) -Message 'Explicit recovery did not restore a legacy single-map record.'
    $passed++

    [pscustomobject]@{passed=$passed; scope='synthetic isolated fixture'} | ConvertTo-Json -Compress
} finally {
    if (Test-Path -LiteralPath $testRoot) {
        $resolved = (Resolve-Path -LiteralPath $testRoot).Path
        if (-not [string]::Equals($resolved, $testRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Cross-runtime cleanup target changed.' }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
