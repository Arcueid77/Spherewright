[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$taskRoot = Join-Path ([IO.Path]::GetTempPath()) ('spherewright-interface-test-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($taskRoot) | Out-Null
$repo = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$dotnet = Join-Path $repo '.local/dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet -PathType Leaf)) { $dotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$compare = Join-Path $PSScriptRoot 'compare-public-interface.ps1'
function Require($Value, [string]$Reason) { if (-not $Value) { throw $Reason } }
function Hash([string]$Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }
function Write-Json([string]$Path, $Value) {
    [IO.File]::WriteAllText($Path, ($Value | ConvertTo-Json -Depth 50), [Text.UTF8Encoding]::new($false))
}
function New-Contract([string]$Name, [int]$Default, [string]$Version, [string]$SourceSha, [string]$JsonName = 'count',
    [string]$ProductVersion = $Version, [string]$ErrorCode = 'BAD') {
    $directory = Join-Path $taskRoot $Name
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $project = Join-Path $directory 'fixture.csproj'
    [IO.File]::WriteAllText($project, "<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><TargetFramework>net8.0</TargetFramework><AssemblyName>Spherewright.Contracts</AssemblyName><Version>$Version</Version><InformationalVersion>$Version+$SourceSha</InformationalVersion><IncludeSourceRevisionInInformationalVersion>false</IncludeSourceRevisionInInformationalVersion></PropertyGroup></Project>")
    [IO.File]::WriteAllText((Join-Path $directory 'Payload.cs'),
        "using System.Text.Json.Serialization; namespace Example { public sealed class Payload { [JsonPropertyName(`"$JsonName`")] public int Count { get; set; } = $Default; } public static class Errors { public const string Bad = `"$ErrorCode`"; } } namespace Spherewright.Contracts.Versioning { public static class SpherewrightProduct { public const string CurrentVersion = `"$ProductVersion`"; } }")
    & $dotnet build $project -c Release --nologo --verbosity quiet | Out-Null
    Require ($LASTEXITCODE -eq 0) 'Synthetic contract fixture did not build.'
    return (Join-Path $directory 'bin/Release/net8.0/Spherewright.Contracts.dll')
}
function Metadata([string]$Version) {
    return [ordered]@{
        initialize = [ordered]@{ protocolVersion = '2025-06-18'; capabilities = @{tools=@{listChanged=$true}}
            serverInfo = @{name='Spherewright.Mcp';version=$Version} }
        'tools/list' = @{tools=@(@{name='sample';title='Sample';inputSchema=@{type='object';properties=@{count=@{type='integer'}}}})}
        'resources/list' = @{resources=@(@{uri='spherewright://sample';name='sample';mimeType='text/plain'})}
        'resources/read' = @{contents=@(@{uri='spherewright://sample';mimeType='text/plain';text='stable guidance'})}
    }
}
function Invoke-FixtureComparison([string]$Name, [string]$LeftMeta, [string]$LeftDll, [string]$RightMeta, [string]$RightDll,
                 [string]$LeftVersion='0.7.9.0', [string]$RightVersion='1.0.0.0', [string]$RightHash='', [string]$RightSource=('b' * 40)) {
    $output = Join-Path $taskRoot ($Name + '.json')
    if (-not $RightHash) { $RightHash = Hash $RightDll }
    $arguments = @('-NoProfile','-NonInteractive','-File',$compare,
        '-BaselineMetadataPath',$LeftMeta,'-BaselineMetadataSha256',(Hash $LeftMeta),
        '-BaselineContractsPath',$LeftDll,'-BaselineContractsSha256',(Hash $LeftDll),
        '-ExpectedBaselineServerVersion',$LeftVersion,'-ExpectedBaselineSourceSha',('a' * 40),
        '-CandidateMetadataPath',$RightMeta,'-CandidateMetadataSha256',(Hash $RightMeta),
        '-CandidateContractsPath',$RightDll,'-CandidateContractsSha256',$RightHash,
        '-ExpectedCandidateServerVersion',$RightVersion,'-ExpectedCandidateSourceSha',$RightSource,'-OutputPath',$output)
    $null = & pwsh @arguments 2>&1
    $code = $LASTEXITCODE
    $report = if (Test-Path -LiteralPath $output) { Get-Content -LiteralPath $output -Raw | ConvertFrom-Json } else { $null }
    return @{code=$code;report=$report;output=$output}
}

$contractA = New-Contract 'a' 1 '0.7.9' ('a' * 40)
$contractB = New-Contract 'b' 1 '1.0.0' ('b' * 40)
$contractC = New-Contract 'c' 2 '1.0.0' ('b' * 40)
$contractD = New-Contract 'd' 1 '1.0.0' ('b' * 40) 'renamed'
$wrongProductVersion = New-Contract 'wrong-product-version' 1 '1.0.0' ('b' * 40) -ProductVersion '0.7.9'
$changedErrorConstant = New-Contract 'changed-error-constant' 1 '1.0.0' ('b' * 40) -ErrorCode 'CHANGED'
# Reuse the SDK-built fixtures so that Windows PE resources and managed metadata are both present.
. (Join-Path $PSScriptRoot 'SpherewrightPackageSurface.ps1')
Assert-SpherewrightReleaseVersions -Paths $contractA -Version '0.7.9' -Commit ('a' * 40)
$renamedAssembly = Join-Path $taskRoot 'renamed.dll'
[IO.File]::Copy($contractA, $renamedAssembly)
foreach ($case in @(
    @{ Path=$contractA; Version='0.7.9'; Commit=('b' * 40); Reason='source mismatch' }
    @{ Path=$contractA; Version='1.0.0'; Commit=('a' * 40); Reason='source mismatch' }
    @{ Path=$renamedAssembly; Version='0.7.9'; Commit=('a' * 40); Reason='Assembly identity mismatch' }
)) {
    try {
        Assert-SpherewrightReleaseVersions -Paths $case.Path -Version $case.Version -Commit $case.Commit
        throw 'The release identity check accepted inconsistent metadata.'
    } catch {
        if (!$_.Exception.Message.Contains($case.Reason)) { throw }
    }
}

$left = Join-Path $taskRoot 'baseline.json'; $right = Join-Path $taskRoot 'candidate.json'
Write-Json $left (Metadata '0.7.9.0'); Write-Json $right (Metadata '1.0.0.0')
$same = Invoke-FixtureComparison 'same' $left $contractA $right $contractB
Require ($same.code -eq 0 -and $same.report.passed -and $same.report.differences.Count -eq 0) 'Expected version-only comparison to pass.'
$bad = Invoke-FixtureComparison 'mismatched-product-constant' $left $contractA $right $wrongProductVersion
Require ($bad.code -ne 0 -and $null -eq $bad.report) 'A wrong product version constant was accepted.'
$changed = Invoke-FixtureComparison 'error-constant-changed' $left $contractA $right $changedErrorConstant
Require ($changed.code -ne 0 -and @($changed.report.differences | Where-Object {
    $_.kind -ceq 'contract-type-changed' -and $_.name -ceq 'Example.Errors' }).Count -eq 1) 'A changed error constant was not detected.'
$changed = Invoke-FixtureComparison 'default-changed' $left $contractA $right $contractC
Require ($changed.code -ne 0 -and -not $changed.report.passed -and
    @($changed.report.differences | Where-Object { $_.kind -ceq 'contract-type-changed' -and $_.name -ceq 'Example.Payload' }).Count -eq 1) 'A changed DTO default was not detected.'
$changed = Invoke-FixtureComparison 'serialization-attribute-changed' $left $contractA $right $contractD
Require ($changed.code -ne 0 -and @($changed.report.differences | Where-Object { $_.kind -ceq 'contract-type-changed' -and $_.name -ceq 'Example.Payload' }).Count -eq 1) 'A changed serialization attribute was not detected.'
$value = Metadata '1.0.0.0'; $value['tools/list'].tools[0].inputSchema.properties.count.type = 'string'; Write-Json $right $value
$changed = Invoke-FixtureComparison 'schema-changed' $left $contractA $right $contractB
Require ($changed.code -ne 0 -and @($changed.report.differences | Where-Object { $_.kind -ceq 'tool-changed' -and $_.name -ceq 'sample' }).Count -eq 1) 'A changed MCP input schema was not detected.'
$value = Metadata '1.0.0.0'; $value['resources/read'].contents[0].text = 'changed guidance'; Write-Json $right $value
$changed = Invoke-FixtureComparison 'resource-changed' $left $contractA $right $contractB
Require ($changed.code -ne 0 -and @($changed.report.differences | Where-Object { $_.kind -ceq 'resource-content-changed' }).Count -eq 1) 'Changed resource content was not detected.'
$value = Metadata '1.0.0.0'; $value['tools/list']['_meta'] = @{version='changed'}; Write-Json $right $value
$changed = Invoke-FixtureComparison 'envelope-changed' $left $contractA $right $contractB
Require ($changed.code -ne 0 -and @($changed.report.differences | Where-Object { $_.kind -ceq 'mcp-envelope-changed' }).Count -eq 1) 'Changed MCP response metadata was not detected.'
Write-Json $right (Metadata '1.0.0.0')
$bad = Invoke-FixtureComparison 'wrong-hash' $left $contractA $right $contractB -RightHash ('0' * 64)
Require ($bad.code -ne 0 -and $null -eq $bad.report) 'A mismatched artifact hash was accepted.'
$bad = Invoke-FixtureComparison 'wrong-version' $left $contractA $right $contractB -RightVersion '1.0.1.0'
Require ($bad.code -ne 0 -and $null -eq $bad.report) 'An unexpected version handshake was accepted.'
$bad = Invoke-FixtureComparison 'wrong-source' $left $contractA $right $contractB -RightSource ('c' * 40)
Require ($bad.code -ne 0 -and $null -eq $bad.report) 'An unexpected source stamp was accepted.'
$value = Metadata '1.0.0.0'; $value['tools/list'].nextCursor = 'incomplete'; Write-Json $right $value
$bad = Invoke-FixtureComparison 'incomplete' $left $contractA $right $contractB
Require ($bad.code -ne 0 -and $null -eq $bad.report) 'An incomplete metadata page was accepted.'
# The final fixture is expected to fail; GitHub's pwsh wrapper propagates the
# last native-process exit code even after all assertions above succeed.
$global:LASTEXITCODE = 0
Write-Output 'Public interface comparison regressions passed; no game process or release artifact was used.'
