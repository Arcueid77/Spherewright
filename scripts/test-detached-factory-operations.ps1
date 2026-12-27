#Requires -Version 7.4
<#
Run in a fresh pwsh process after the Release Plugin build. Pass a trusted,
complete DSPGAME_Data/Managed directory. No game process, profile or save is used.
The fixtures exercise data projections and readback predicates, not Unity gameplay.

在新的 pwsh 进程中使用 Release 插件和可信的 DSPGAME_Data/Managed 程序集目录。
仅验证独立对象的预览与回读，不连接游戏进程，不读写存档，不能替代实机验证。
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ManagedDirectory,
    [string]$PluginDirectory = (Join-Path $PSScriptRoot '../src/Spherewright.Plugin/bin/Release/net472'),
    [string]$BepInExLibrary = (Join-Path $PSScriptRoot '../.local/game-refs/BepInEx.dll')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
foreach ($path in @(
    "$ManagedDirectory/UnityEngine.CoreModule.dll"
    "$ManagedDirectory/UnityEngine.dll"
    "$ManagedDirectory/Assembly-CSharp.dll"
    $BepInExLibrary
    "$PluginDirectory/Spherewright.Contracts.dll"
    "$PluginDirectory/Spherewright.Bridge.Core.dll"
    "$PluginDirectory/Spherewright.Plugin.dll"
)) {
    $file = (Resolve-Path -LiteralPath $path).Path
    $assembly = [Reflection.Assembly]::LoadFrom($file)
    if ($assembly.Location -ne $file) { throw "An assembly from another build is loaded. Use a fresh pwsh process." }
}

$flags = [Reflection.BindingFlags]'Static, NonPublic'
# Exercise the real navigation serializer without calling the Unity logger or issuing player orders.
$released = $assembly.GetType('Spherewright.Plugin.Game.NavigationOffer', $true).GetMethod('Released', $flags)
$route = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([PlayerNavigation])
$route.navigating = $true
$route.useFly = $true
$route.naviAstroId = 101
$route.naviTarget = [VectorLF3]::new(0, 200, 0)
$buffer = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($buffer)
$reader = [IO.BinaryReader]::new($buffer)
try {
    $route.Export($writer)
    $writer.Flush()
    $buffer.Position = 0
    $restored = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([PlayerNavigation])
    $restored.Import($reader)
    if (!$restored.hasTask -or !$restored.navigating -or !$restored.useFly -or
        $restored.naviAstroId -ne 101 -or $restored.naviTarget.y -ne 200 -or
        $released.Invoke($null, @($restored))) { throw 'Unexpected navigation round-trip.' }
    $restored.navigating = $false
    $restored.naviAstroId = 0
    $restored.naviTarget = [VectorLF3]::zero
    if ($restored.hasTask -or $released.Invoke($null, @($restored))) { throw 'A residual flight flag was accepted.' }
    $restored.useFly = $false
    if (!$released.Invoke($null, @($restored))) { throw 'The cleared task was rejected.' }
} finally {
    $writer.Dispose()
    $reader.Dispose()
    $buffer.Dispose()
}

$coordinator = $assembly.GetType('Spherewright.Plugin.Game.NormalGameActionCoordinator', $true)
if (!$coordinator.GetMethod('KnownFoundationInterface', $flags).Invoke($null, @())) {
    throw 'Unknown one-tile reform API.'
}

# Test all non-degenerate assignments of four physical ports. Reuse each
# splitter so that successive operations also exercise native reordering.
$set = $coordinator.GetMethod('ApplyPriority', $flags)
$matches = $coordinator.GetMethod('MatchesPriority', $flags)
$transitions = 0
foreach ($mask in 1..14) {
    $device = [SplitterComponent]::new()
    $inPorts = @(-1)
    $outPorts = @(-1)
    foreach ($i in 0..3) {
        $isInput = ($mask -band (1 -shl $i)) -ne 0
        $device.AlterBelt($i, 100 + $i, $isInput)
        if ($isInput) { $inPorts += $i } else { $outPorts += $i }
    }
    foreach ($source in $inPorts) {
        foreach ($destination in $outPorts) {
            foreach ($filter in 0, 1001) {
                if ($destination -lt 0 -and $filter -ne 0) { continue }
                $priority = [Spherewright.Contracts.Actions.SplitterPriorityPlan]::new()
                $priority.InputSlot = $source
                $priority.OutputSlot = $destination
                $priority.FilterItemId = $filter
                $arguments = [object[]]@($device, $priority)
                $set.Invoke($null, $arguments)
                $device = $arguments[0]
                if (!$matches.Invoke($null, $arguments) -or $device.outFilter -ne $filter -or
                    ($source -ge 0 -and $device.input0 -ne 100 + $source) -or
                    ($destination -ge 0 -and $device.output0 -ne 100 + $destination)) {
                    throw "Incorrect priority under port mask $mask."
                }
                foreach ($slot in 0..3) {
                    if ($device.GetSlotBelt($slot) -ne 100 + $slot) { throw 'A physical port changed.' }
                }
                $transitions++
            }
        }
    }
}
if ($transitions -ne 194) { throw 'Incomplete priority matrix.' }

# Index one sorter, then reuse or clear its Native slot before the diagnostic read.
# A stale binding must invalidate both outputs, never appear as an empty demand.
$diagnostic = $assembly.GetType('Spherewright.Plugin.Game.GameStateReader', $true).GetMethod('TryFindDirectDiagnosticDemandBindings', $flags)
$probeFactory = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([PlanetFactory])
$system = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([FactorySystem])
$probeFactory.factorySystem = $system
$system.inserterPool = [InserterComponent[]]::new(2)
$system.inserterCursor = 2
$index = $null
$bindings = [Spherewright.Bridge.Core.Diagnostics.OverseerDiagnosticInputSorterBinding[]]@(
    [Spherewright.Bridge.Core.Diagnostics.OverseerDiagnosticInputSorterBinding]::new(1, 1, 2))
if (![Spherewright.Bridge.Core.Diagnostics.OverseerDiagnosticInputSorterIndex]::TryCreate($bindings, 1, 1, [ref]$index)) {
    throw 'The synthetic input sorter index is invalid.'
}
foreach ($scenario in 'cleared','retargeted') {
    $inserter = [InserterComponent]::new()
    if ($scenario -eq 'retargeted') { $inserter.id = 1; $inserter.insertTarget = 3 }
    $system.inserterPool[1] = $inserter
    $parameters = [object[]]@($probeFactory, 2, [int[]]@(1001), $null, $index, [long]0, $null, $null)
    $failure = $diagnostic.Invoke($null, $parameters)
    if ($null -eq $failure -or $failure.Code -cne 'BRIDGE_NOT_READY' -or
        $null -ne $parameters[6] -or $null -ne $parameters[7]) {
        throw "The $scenario input sorter escaped topology validation."
    }
}

# Supply a uniform synthetic surface patch. Isolate the native managed
# projection from Unity's renderer, collider objects and GPU buffers.
$project = $coordinator.GetMethod('TryProjectVeins', $flags)
$verify = $coordinator.GetMethod('VerifyReformedVeins', $flags)
$raw = [PlanetRawData]::new(64)
$null = $raw.InitModData($null)
$unit = [UnityEngine.Vector3]::up
[Array]::Fill[uint16]($raw.heightData, 20000)
[Array]::Fill[UnityEngine.Vector3]($raw.vertices, $unit)
$planet = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([PlanetData])
$planet.data = $raw
$planet.radius = 200
$planet.scale = 1
$factory = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([PlanetFactory])
[PlanetFactory].GetProperty('planet').SetValue($factory, $planet)
$factory.veinPool = [VeinData[]]::new(8)
$factory.veinCursor = 3
$physics = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([PlanetPhysics])
$planet.physics = $physics
$physics.colChunks = [ColliderContainer[]]::new(600)
for ($i = 0; $i -lt $physics.colChunks.Length; $i++) {
    $chunk = [ColliderContainer]::new()
    $chunk.colliderPool = [ColliderData[]]::new(5)
    $chunk.cursor = 1
    $physics.colChunks[$i] = $chunk
}
$physics.nearColliderLogic = [NearColliderLogic]::new()
$physics.nearColliderLogic.Init($planet)
$centre = $unit * 200.2
$collider = [ColliderData]::new()
$collider.ext = [UnityEngine.Vector3]::one
$collider.radius = 0.5
foreach ($index in 1, 2) {
    $vein = [VeinData]::new()
    $vein.id = $index
    $vein.type = [EVeinType]::Iron
    $vein.productId = 1001
    $vein.groupIndex = 1
    $vein.amount = 12300 + $index
    $vein.pos = [UnityEngine.Vector3]::new((($index - 1) * 2.5), 200, 0).normalized * 199.87
    $entry = $collider.BindToObject($index, 0, [EObjectType]::Vein, ($vein.pos.normalized * 200.27), [UnityEngine.Quaternion]::identity)
    $block = [PlanetPhysics]::HashPhysBlock($entry.pos)
    $chunk = $physics.colChunks[$block]
    $slot = $chunk.cursor
    $chunk.colliderPool[$slot] = $entry
    $chunk.cursor++
    $vein.colliderId = ($block -shl 20) + $slot
    $factory.veinPool[$index] = $vein
}

$changes = [Collections.Generic.Dictionary[int,int]]::new()
$changes[0] = 3
$plan = [Spherewright.Contracts.Actions.TerrainFoundationPlan]::new()
$plan.BuryVeins = $true
function Invoke-DetachedFoundationPreview {
    $plan.AffectedVeins.Clear()
    $arguments = [object[]]@($factory, $centre, [float]4.5, $changes, $plan.AffectedVeins, $null, '')
    $ok = $project.Invoke($null, $arguments)
    if ($raw.modData[0] -ne 0 -or $arguments[5][0] -eq 0) { throw 'Preview did not isolate the terrain change.' }
    return $ok
}
$vein = $factory.veinPool[1]
$vein.minerCount = 1
$factory.veinPool[1] = $vein
if (Invoke-DetachedFoundationPreview) { throw 'An active miner was accepted.' }
$vein.minerCount = 0
$factory.veinPool[1] = $vein
if (!(Invoke-DetachedFoundationPreview) -or $plan.AffectedVeins.Count -ne 2 -or
    !$plan.AffectedVeins[0].WillBury -or $plan.AffectedVeins[1].WillBury -or
    $plan.AffectedVeins[0].ExpectedPosition.Y -ne 150) {
    throw 'Expected one target and one nearby exposed vein.'
}
if ($verify.Invoke($null, @($factory, $plan))) { throw 'The pre-operation state was accepted as completed.' }

# Synthetic readback. Do not invoke the native terrain writer here.
foreach ($row in $plan.AffectedVeins) {
    $vein = $factory.veinPool[$row.NodeId]
    $expected = $row.ExpectedPosition
    $vein.pos = [UnityEngine.Vector3]::new($expected.X, $expected.Y, $expected.Z)
    $factory.veinPool[$row.NodeId] = $vein
    $chunk = $physics.colChunks[$vein.colliderId -shr 20]
    $slot = $vein.colliderId -band 1048575
    $entry = $chunk.colliderPool[$slot]
    $entry.pos = $vein.pos.normalized * ($vein.pos.magnitude + 0.4)
    $chunk.colliderPool[$slot] = $entry
}
if (!$verify.Invoke($null, @($factory, $plan))) { throw 'Matching simulated positions were rejected.' }
$vein = $factory.veinPool[1]
$vein.minerId2 = 19
$factory.veinPool[1] = $vein
if ($verify.Invoke($null, @($factory, $plan))) { throw 'An inconsistent miner binding was accepted.' }
$vein.minerId2 = 0
$factory.veinPool[1] = $vein
$chunk = $physics.colChunks[$vein.colliderId -shr 20]
$slot = $vein.colliderId -band 1048575
$entry = $chunk.colliderPool[$slot]
$originalPosition = $entry.pos
foreach ($y in 152.0, ([float]::NaN)) {
    $entry.pos = [UnityEngine.Vector3]::new(0, $y, 0)
    $chunk.colliderPool[$slot] = $entry
    if ($verify.Invoke($null, @($factory, $plan))) { throw 'A shifted or non-finite buried collider was accepted.' }
}
$entry.pos = $originalPosition
$chunk.colliderPool[$slot] = $entry
if (!$verify.Invoke($null, @($factory, $plan))) { throw 'Restoring the native collider did not restore the proof.' }
$vein.amount--
$factory.veinPool[1] = $vein
if ($verify.Invoke($null, @($factory, $plan))) { throw 'Lost ore was accepted.' }

[pscustomobject]@{
    RejectedStaleInputSorters = $true
    NavigationRoundTrip = $true
    RejectedResidualFlightFlag = $true
    SplitterTransitions = $transitions
    AffectedVeins = $plan.AffectedVeins.Count
    RejectedActiveMiner = $true
    RejectedMissingBurial = $true
    RejectedMinerBinding = $true
    RejectedInvalidBurialCollider = $true
    RejectedOreLoss = $true
    InGame = $false
}
