[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BaselineMetadataPath,
    [Parameter(Mandatory)][string]$BaselineMetadataSha256,
    [Parameter(Mandatory)][string]$BaselineContractsPath,
    [Parameter(Mandatory)][string]$BaselineContractsSha256,
    [Parameter(Mandatory)][string]$ExpectedBaselineServerVersion,
    [Parameter(Mandatory)][string]$ExpectedBaselineSourceSha,
    [Parameter(Mandatory)][string]$CandidateMetadataPath,
    [Parameter(Mandatory)][string]$CandidateMetadataSha256,
    [Parameter(Mandatory)][string]$CandidateContractsPath,
    [Parameter(Mandatory)][string]$CandidateContractsSha256,
    [Parameter(Mandatory)][string]$ExpectedCandidateServerVersion,
    [Parameter(Mandatory)][string]$ExpectedCandidateSourceSha,
    [Parameter(Mandatory)][string]$OutputPath
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-ExactFile([string]$Path, [string]$Expected) {
    if ($Expected -notmatch '^[0-9A-Fa-f]{64}$' -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw 'An explicit existing file and its SHA-256 are required.'
    }
    $actual = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
    if ($actual -cne $Expected.ToUpperInvariant()) { throw 'An interface evidence file changed.' }
    return [IO.Path]::GetFullPath($Path)
}

function Get-ProductVersionCore([string]$ServerVersion) {
    $version = $null
    if (-not [version]::TryParse($ServerVersion, [ref]$version) -or $version.Build -lt 0) {
        throw 'The expected MCP server version is invalid.'
    }
    return "$($version.Major).$($version.Minor).$($version.Build)"
}

function Assert-SourceStamp([string]$Path, [string]$ServerVersion, [string]$SourceSha) {
    if ($SourceSha -notmatch '^[0-9a-f]{40}$') { throw 'An exact lowercase source SHA is required.' }
    $expected = "$(Get-ProductVersionCore $ServerVersion)+$SourceSha"
    if ([Diagnostics.FileVersionInfo]::GetVersionInfo($Path).ProductVersion -cne $expected) {
        throw 'Contracts assembly source/version stamp differs from the declared artifact.'
    }
}

function Normalize-JsonValue($Value) {
    if ($null -eq $Value) { return $null }
    if ($Value -is [System.Collections.IDictionary]) {
        $keys = [string[]]@($Value.Keys); [Array]::Sort($keys, [StringComparer]::Ordinal)
        $result = [ordered]@{}
        foreach ($key in $keys) { $result[$key] = Normalize-JsonValue $Value[$key] }
        return ,$result
    }
    if ($Value -is [System.Collections.IList]) {
        $result = [Collections.Generic.List[object]]::new()
        foreach ($item in $Value) { $result.Add((Normalize-JsonValue $item)) }
        return ,$result.ToArray()
    }
    return $Value
}

function Canonical-Json($Value) {
    return (ConvertTo-Json -InputObject (Normalize-JsonValue $Value) -Depth 100 -Compress)
}

function Get-NamedObjects($Items, [string]$Key, [string]$Kind) {
    if ($Items -isnot [System.Collections.IList] -or $Items.Count -lt 1) { throw "Missing $Kind list." }
    $result = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach ($item in $Items) {
        if ($item -isnot [System.Collections.IDictionary] -or -not $item.Contains($Key) -or
            $item[$Key] -isnot [string] -or [string]::IsNullOrWhiteSpace($item[$Key])) {
            throw "Invalid $Kind identity."
        }
        if (-not $result.TryAdd([string]$item[$Key], $item)) { throw "Duplicate $Kind identity." }
    }
    return ,$result
}

function Get-TypeName([type]$Type) {
    if ($null -eq $Type) { return $null }
    if ($Type.IsGenericParameter) {
        $prefix = if ($null -ne $Type.DeclaringMethod) { '!!' } else { '!' }
        return $prefix + $Type.GenericParameterPosition
    }
    if ($Type.IsArray) { return (Get-TypeName $Type.GetElementType()) + '[' + (',' * ($Type.GetArrayRank() - 1)) + ']' }
    if ($Type.IsByRef) { return (Get-TypeName $Type.GetElementType()) + '&' }
    if ($Type.IsGenericType) {
        $parts = @($Type.GetGenericArguments() | ForEach-Object { Get-TypeName $_ })
        return $Type.GetGenericTypeDefinition().FullName + '<' + ($parts -join ',') + '>'
    }
    return $Type.FullName
}

function Get-Nullability($Info) {
    if ($null -eq $Info) { return $null }
    return [ordered]@{ read = [string]$Info.ReadState; write = [string]$Info.WriteState
        element = Get-Nullability $Info.ElementType
        generic = @($Info.GenericTypeArguments | ForEach-Object { Get-Nullability $_ }) }
}

function Get-AttributeArgument($Argument) {
    $value = $Argument.Value
    if ($null -eq $value) { $normalized = $null }
    elseif ($value -is [type]) { $normalized = Get-TypeName $value }
    elseif ($value -is [System.Collections.IList]) {
        $normalized = @($value | ForEach-Object { Get-AttributeArgument $_ })
    } else { $normalized = [Convert]::ToString($value, [Globalization.CultureInfo]::InvariantCulture) }
    return [ordered]@{ type = Get-TypeName $Argument.ArgumentType; value = $normalized }
}

function Get-Attributes($Member) {
    return @($Member.GetCustomAttributesData() | ForEach-Object {
        [ordered]@{ type = Get-TypeName $_.AttributeType
            constructorArguments = @($_.ConstructorArguments | ForEach-Object { Get-AttributeArgument $_ })
            namedArguments = @($_.NamedArguments | ForEach-Object {
                [ordered]@{ name = $_.MemberName; field = $_.IsField; value = Get-AttributeArgument $_.TypedValue }
            } | Sort-Object name -CaseSensitive) }
    } | Sort-Object { Canonical-Json $_ } -CaseSensitive)
}

function Get-GenericParameters($Arguments) {
    return @($Arguments | Where-Object { $_.IsGenericParameter } | ForEach-Object {
        [ordered]@{ name = $_.Name; position = $_.GenericParameterPosition
            attributes = [int]$_.GenericParameterAttributes
            constraints = @($_.GetGenericParameterConstraints() | ForEach-Object { Get-TypeName $_ } | Sort-Object -CaseSensitive)
            customAttributes = @(Get-Attributes $_) }
    })
}

function Get-Parameter($Parameter, $Nullability) {
    return [ordered]@{ name = $Parameter.Name; type = Get-TypeName $Parameter.ParameterType
        optional = $Parameter.IsOptional; in = $Parameter.IsIn; out = $Parameter.IsOut
        default = if ($Parameter.HasDefaultValue) { [string]$Parameter.DefaultValue } else { $null }
        nullability = Get-Nullability ($Nullability.Create($Parameter))
        attributes = @(Get-Attributes $Parameter) }
}

function Get-DefaultShape($Value, [int]$Depth = 0) {
    if ($null -eq $Value) { return [ordered]@{ kind = 'null' } }
    $type = $Value.GetType()
    if ($Depth -gt 3) { throw 'Nested default value exceeds the comparison bound.' }
    if ($type.IsPrimitive -or $type.IsEnum -or $Value -is [string] -or $Value -is [decimal] -or
        $Value -is [datetime] -or $Value -is [datetimeoffset] -or $Value -is [guid]) {
        return [ordered]@{ kind = 'scalar'; type = Get-TypeName $type
            value = [Convert]::ToString($Value, [Globalization.CultureInfo]::InvariantCulture) }
    }
    if ($Value -is [System.Collections.IDictionary]) {
        $entries = @($Value.Keys | Sort-Object -CaseSensitive | ForEach-Object {
            [ordered]@{ key = [string]$_; value = Get-DefaultShape $Value[$_] ($Depth + 1) }
        })
        return [ordered]@{ kind = 'dictionary'; type = Get-TypeName $type; count = $Value.Count; entries = $entries }
    }
    if ($Value -is [System.Collections.IList]) {
        $items = @($Value | ForEach-Object {
            if ($null -eq $_) { [ordered]@{ kind = 'null' } }
            elseif ($_.GetType().IsPrimitive -or $_.GetType().IsEnum -or $_ -is [string]) {
                [ordered]@{ kind = 'scalar'; type = Get-TypeName $_.GetType()
                    value = [Convert]::ToString($_, [Globalization.CultureInfo]::InvariantCulture) }
            } else { [ordered]@{ kind = 'object'; type = Get-TypeName $_.GetType() } }
        })
        return [ordered]@{ kind = 'list'; type = Get-TypeName $type; count = $Value.Count; items = $items }
    }
    return [ordered]@{ kind = 'object'; type = Get-TypeName $type }
}

function Get-ContractTypes([string]$Path, [string]$ServerVersion) {
    $context = [System.Runtime.Loader.AssemblyLoadContext]::new(('surface-' + [guid]::NewGuid()), $true)
    try {
        $assembly = $context.LoadFromAssemblyPath($Path)
        if ($assembly.GetName().Name -cne 'Spherewright.Contracts') { throw 'Expected Spherewright.Contracts assembly.' }
        $nullability = [System.Reflection.NullabilityInfoContext]::new()
        $flags = [Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::Instance -bor
                 [Reflection.BindingFlags]::Static -bor [Reflection.BindingFlags]::DeclaredOnly
        $productType = $assembly.GetType('Spherewright.Contracts.Versioning.SpherewrightProduct', $true)
        $versionField = $productType.GetField('CurrentVersion', $flags)
        if ($null -eq $versionField -or -not $versionField.IsStatic -or -not $versionField.IsLiteral -or
            $versionField.FieldType -ne [string] -or
            $versionField.GetRawConstantValue() -cne (Get-ProductVersionCore $ServerVersion)) {
            throw 'The public product version constant differs from the observed MCP server version.'
        }
        $result = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
        foreach ($type in $assembly.GetExportedTypes()) {
            $instance = $null; $defaultConstructible = $false
            if (-not $type.IsAbstract -and -not $type.IsInterface -and -not $type.ContainsGenericParameters -and
                ($type.IsValueType -or $null -ne $type.GetConstructor([type[]]@()))) {
                $instance = [Activator]::CreateInstance($type); $defaultConstructible = $true
            }
            $properties = @($type.GetProperties($flags) | Sort-Object Name -CaseSensitive | ForEach-Object {
                $default = if ($defaultConstructible -and $_.GetMethod -and $_.GetMethod.IsPublic -and
                               -not $_.GetMethod.IsStatic -and $_.GetIndexParameters().Length -eq 0) { Get-DefaultShape ($_.GetValue($instance)) } else { $null }
                [ordered]@{ name = $_.Name; type = Get-TypeName $_.PropertyType
                    readable = [bool]($_.GetMethod -and $_.GetMethod.IsPublic)
                    writable = [bool]($_.SetMethod -and $_.SetMethod.IsPublic)
                    static = [bool](($_.GetMethod -and $_.GetMethod.IsStatic) -or ($_.SetMethod -and $_.SetMethod.IsStatic))
                    indexParameters = @($_.GetIndexParameters() | ForEach-Object { Get-Parameter $_ $nullability })
                    nullability = Get-Nullability ($nullability.Create($_)); default = $default
                    attributes = @(Get-Attributes $_) }
            })
            $fields = @($type.GetFields($flags) | Sort-Object Name -CaseSensitive | ForEach-Object {
                [ordered]@{ name = $_.Name; type = Get-TypeName $_.FieldType; static = $_.IsStatic
                    readonly = $_.IsInitOnly; literal = $_.IsLiteral
                    value = if ($type -eq $productType -and $_.Name -ceq $versionField.Name) { '<verified product version>' }
                            elseif ($_.IsLiteral) { $_.GetRawConstantValue() } else { $null }
                    default = if ($defaultConstructible -and -not $_.IsStatic) { Get-DefaultShape ($_.GetValue($instance)) } else { $null }
                    nullability = Get-Nullability ($nullability.Create($_)); attributes = @(Get-Attributes $_) }
            })
            $methods = @($type.GetMethods($flags) | Where-Object { -not $_.IsSpecialName } | ForEach-Object {
                $parameters = @($_.GetParameters() | ForEach-Object { Get-Parameter $_ $nullability })
                [ordered]@{ name = $_.Name; static = $_.IsStatic; abstract = $_.IsAbstract; virtual = $_.IsVirtual
                    genericParameters = @(Get-GenericParameters $_.GetGenericArguments()); returnType = Get-TypeName $_.ReturnType
                    returnNullability = Get-Nullability ($nullability.Create($_.ReturnParameter))
                    returnAttributes = @(Get-Attributes $_.ReturnParameter); parameters = $parameters; attributes = @(Get-Attributes $_) }
            } | Sort-Object { Canonical-Json $_ } -CaseSensitive)
            $constructors = @($type.GetConstructors($flags) | ForEach-Object {
                [ordered]@{ parameters = @($_.GetParameters() | ForEach-Object { Get-Parameter $_ $nullability })
                    attributes = @(Get-Attributes $_) }
            } | Sort-Object { Canonical-Json $_ } -CaseSensitive)
            $events = @($type.GetEvents($flags) | Sort-Object Name -CaseSensitive | ForEach-Object {
                [ordered]@{ name = $_.Name; type = Get-TypeName $_.EventHandlerType
                    add = [bool]($_.AddMethod -and $_.AddMethod.IsPublic); remove = [bool]($_.RemoveMethod -and $_.RemoveMethod.IsPublic)
                    attributes = @(Get-Attributes $_) }
            })
            $interfaces = @($type.GetInterfaces() | ForEach-Object { Get-TypeName $_ } | Sort-Object -CaseSensitive)
            $entry = [ordered]@{ name = $type.FullName; baseType = Get-TypeName $type.BaseType
                isEnum = $type.IsEnum; isValueType = $type.IsValueType; isInterface = $type.IsInterface
                abstract = $type.IsAbstract; sealed = $type.IsSealed
                genericParameters = @(Get-GenericParameters $type.GetGenericArguments()); attributes = @(Get-Attributes $type)
                defaultConstructible = $defaultConstructible; constructors = $constructors; interfaces = $interfaces
                properties = $properties; fields = $fields; methods = $methods; events = $events }
            if (-not $result.TryAdd($type.FullName, $entry)) { throw 'Duplicate public contract type.' }
        }
        if ($result.Count -eq 0) { throw 'No public contract types were observed.' }
        return ,$result
    } finally { $context.Unload() }
}

function Get-Metadata([string]$Path) {
    $value = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable
    foreach ($key in @('initialize','tools/list','resources/list','resources/read')) {
        if (-not $value.Contains($key) -or $value[$key] -isnot [System.Collections.IDictionary]) { throw 'Incomplete MCP metadata capture.' }
    }
    $init = $value['initialize']; $server = $init['serverInfo']
    if ($init['protocolVersion'] -isnot [string] -or $server -isnot [System.Collections.IDictionary] -or
        $server['name'] -isnot [string] -or $server['version'] -isnot [string] -or
        $init['capabilities'] -isnot [System.Collections.IDictionary]) { throw 'Incomplete MCP initialization capture.' }
    if (($value['tools/list'].Contains('nextCursor') -and $value['tools/list']['nextCursor']) -or
        ($value['resources/list'].Contains('nextCursor') -and $value['resources/list']['nextCursor'])) {
        throw 'Paginated MCP metadata is incomplete.'
    }
    $identity = [ordered]@{}
    foreach ($key in $server.Keys) { if ($key -cne 'version') { $identity[$key] = $server[$key] } }
    $initialization = [ordered]@{}
    foreach ($key in $init.Keys) { $initialization[$key] = if ($key -ceq 'serverInfo') { $identity } else { $init[$key] } }
    $tools = Get-NamedObjects $value['tools/list']['tools'] 'name' 'tool'
    foreach ($tool in $tools.Values) {
        if (-not $tool.Contains('inputSchema') -or $tool['inputSchema'] -isnot [System.Collections.IDictionary]) {
            throw 'Tool input schema is missing.'
        }
    }
    $resources = Get-NamedObjects $value['resources/list']['resources'] 'uri' 'resource'
    $contents = Get-NamedObjects $value['resources/read']['contents'] 'uri' 'resource content'
    if ($resources.Count -ne $contents.Count -or @($resources.Keys | Where-Object { -not $contents.ContainsKey($_) }).Count -ne 0) {
        throw 'Not all advertised resource contents were captured.'
    }
    $envelopes = [ordered]@{}
    foreach ($entry in @(@('tools/list','tools'), @('resources/list','resources'), @('resources/read','contents'))) {
        $extra = [ordered]@{}
        foreach ($key in $value[$entry[0]].Keys) { if ($key -cne $entry[1]) { $extra[$key] = $value[$entry[0]][$key] } }
        $envelopes[$entry[0]] = $extra
    }
    return [ordered]@{ initialization = $initialization
        version = $server['version']
        tools = $tools; resources = $resources; resourceContents = $contents; envelopes = $envelopes }
}

function Compare-Named([string]$Kind, $Left, $Right, $Differences) {
    $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($name in $Left.Keys) { [void]$names.Add($name) }
    foreach ($name in $Right.Keys) { [void]$names.Add($name) }
    foreach ($name in $names) {
        if (-not $Left.ContainsKey($name)) { $Differences.Add([ordered]@{ kind = "$Kind-added"; name = $name }) }
        elseif (-not $Right.ContainsKey($name)) { $Differences.Add([ordered]@{ kind = "$Kind-removed"; name = $name }) }
        elseif ((Canonical-Json $Left[$name]) -cne (Canonical-Json $Right[$name])) {
            $Differences.Add([ordered]@{ kind = "$Kind-changed"; name = $name })
        }
    }
}

$bm = Assert-ExactFile $BaselineMetadataPath $BaselineMetadataSha256
$bc = Assert-ExactFile $BaselineContractsPath $BaselineContractsSha256
$cm = Assert-ExactFile $CandidateMetadataPath $CandidateMetadataSha256
$cc = Assert-ExactFile $CandidateContractsPath $CandidateContractsSha256
$left = Get-Metadata $bm; $right = Get-Metadata $cm
if ($left.version -cne $ExpectedBaselineServerVersion -or $right.version -cne $ExpectedCandidateServerVersion) {
    throw 'Captured MCP server version does not match the explicit artifact version.'
}
Assert-SourceStamp $bc $left.version $ExpectedBaselineSourceSha
Assert-SourceStamp $cc $right.version $ExpectedCandidateSourceSha
$leftTypes = Get-ContractTypes $bc $left.version; $rightTypes = Get-ContractTypes $cc $right.version
$differences = [Collections.Generic.List[object]]::new()
if ((Canonical-Json $left.initialization) -cne (Canonical-Json $right.initialization)) {
    $differences.Add([ordered]@{ kind = 'initialization-changed'; name = 'protocol/capabilities/server identity' })
}
Compare-Named 'tool' $left.tools $right.tools $differences
Compare-Named 'resource' $left.resources $right.resources $differences
if ((Canonical-Json $left.envelopes) -cne (Canonical-Json $right.envelopes)) {
    $differences.Add([ordered]@{ kind = 'mcp-envelope-changed'; name = 'list/read response metadata' })
}
if ((Canonical-Json $left.resourceContents) -cne (Canonical-Json $right.resourceContents)) {
    $differences.Add([ordered]@{ kind = 'resource-content-changed'; name = 'captured resources/read' })
}
Compare-Named 'contract-type' $leftTypes $rightTypes $differences
$report = [ordered]@{ passed = ($differences.Count -eq 0); baselineServerVersion = $left.version
    candidateServerVersion = $right.version; intentionallyExcludedField = 'initialize.serverInfo.version'
    normalizedConstantValue = 'Spherewright.Contracts.Versioning.SpherewrightProduct.CurrentVersion'
    baselineSourceSha = $ExpectedBaselineSourceSha; candidateSourceSha = $ExpectedCandidateSourceSha
    baselineMetadataSha256 = $BaselineMetadataSha256.ToUpperInvariant(); candidateMetadataSha256 = $CandidateMetadataSha256.ToUpperInvariant()
    baselineContractsSha256 = $BaselineContractsSha256.ToUpperInvariant(); candidateContractsSha256 = $CandidateContractsSha256.ToUpperInvariant()
    baselineTools = $left.tools.Count; candidateTools = $right.tools.Count
    baselineResources = $left.resources.Count; candidateResources = $right.resources.Count
    baselineContractTypes = $leftTypes.Count; candidateContractTypes = $rightTypes.Count
    scope = 'Supplied MCP initialization, tool/resource metadata and content plus public Contracts types/constants; behavioral compatibility and migration still require independent tests.'
    differences = @($differences.ToArray() | Sort-Object kind,name -CaseSensitive) }
$path = [IO.Path]::GetFullPath($OutputPath)
$stream = [IO.File]::Open($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
try { $writer = [IO.StreamWriter]::new($stream, [Text.UTF8Encoding]::new($false)); try {
    $writer.Write(($report | ConvertTo-Json -Depth 100)); $writer.Write("`n"); $writer.Flush()
} finally { $writer.Dispose() } } finally { $stream.Dispose() }
Write-Output ($report | ConvertTo-Json -Depth 100 -Compress)
if ($differences.Count -gt 0) { exit 1 }
