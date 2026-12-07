param(
    [Parameter(Mandatory = $true)][string]$GameFolder,
    [string]$ModuleFolder,
    [switch]$WithMasterCompat
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$gameBin = Join-Path $GameFolder 'bin/Win64_Shipping_Client'
$modules = Join-Path $GameFolder 'Modules'
$moduleBin = 'bin/Win64_Shipping_Client'
if (-not $ModuleFolder) { $ModuleFolder = Join-Path $PSScriptRoot "../bin/Release/net472/module/PlayerSettlement" }
$ModuleFolder = (Resolve-Path -LiteralPath $ModuleFolder).Path
$moduleNames = @('Native', 'SandBox', 'StoryMode', 'CustomBattle', 'NavalDLC', 'Bannerlord.Harmony',
    'Bannerlord.ButterLib', 'Bannerlord.UIExtenderEx', 'Bannerlord.MBOptionScreen')
if ($WithMasterCompat) { $moduleNames += 'MasterCompat' }
$lookup = @{}
foreach ($dir in @($gameBin) + @($moduleNames | ForEach-Object { Join-Path (Join-Path $modules $_) $moduleBin })) {
    Get-ChildItem -LiteralPath $dir -Filter '*.dll' | ForEach-Object {
        if (-not $lookup.ContainsKey($_.BaseName)) { $lookup[$_.BaseName] = $_.FullName }
    }
}
[AppDomain]::CurrentDomain.add_AssemblyResolve({
    param($sender, $eventArgs)
    $name = ([Reflection.AssemblyName]::new($eventArgs.Name)).Name
    if ($lookup.ContainsKey($name)) { return [Reflection.Assembly]::LoadFrom($lookup[$name]) }
}.GetNewClosure())

function Assert-True([string]$description, [bool]$ok) {
    if (-not $ok) { throw "FAIL: $description" }
    "OK: $description"
}
function Get-Assembly([string]$name) {
    [Reflection.Assembly]::LoadFrom($lookup[$name])
}
function Test-Patched([string]$assembly, [string]$type, [string]$method) {
    $target = [HarmonyLib.AccessTools]::DeclaredMethod((Get-Assembly $assembly).GetType($type), $method)
    Assert-True "$type.$method patched" ($null -ne $target -and @($harmony.GetPatchedMethods()) -contains $target)
}

$null = Get-Assembly '0Harmony'
$mod = [Reflection.Assembly]::LoadFrom((Join-Path (Join-Path $ModuleFolder $moduleBin) 'PlayerSettlement.dll'))
$references = @{}
$mod.GetReferencedAssemblies() | ForEach-Object { $references[$_.Name] = $_.Version }
foreach ($name in @('0Harmony', 'Bannerlord.ButterLib', 'Bannerlord.UIExtenderEx', 'MCMv5')) {
    $version = (Get-Assembly $name).GetName().Version
    Assert-True "$name $version matches the assembly reference" ($references[$name] -eq $version)
}

$harmony = [HarmonyLib.Harmony]::new('PlayerSettlement.OfflineChecks')
$harmony.PatchAll($mod)
Test-Patched 'SandBox.View' 'SandBox.View.Map.MapScreen' 'TaleWorlds.CampaignSystem.GameState.IMapStateHandler.AfterWaitTick'
Test-Patched 'SandBox.View' 'SandBox.View.Map.MapScreen' 'HandleLeftMouseButtonClick'
Test-Patched 'SandBox.View' 'SandBox.View.Map.MapScreen' 'OnFrameTick'
Test-Patched 'SandBox.View' 'SandBox.View.Map.MapScreen' 'OnFinalize'
"Base patches: $(@($harmony.GetPatchedMethods()).Count)"

$campaign = Get-Assembly 'TaleWorlds.CampaignSystem'
$crafting = $campaign.GetType('TaleWorlds.CampaignSystem.CampaignBehaviors.CraftingCampaignBehavior')
$createOrder = $crafting.GetMethod('CreateTownOrder')
$addTown = $mod.GetType('BannerlordPlayerSettlement.Extensions.CraftingCampaignBehaviorExtensions').GetMethod('AddTown')
$referencesToOrder = @([HarmonyLib.PatchProcessor]::GetOriginalInstructions($addTown) |
    Where-Object { $_.operand -is [Reflection.MethodInfo] -and $_.operand -eq $createOrder })
Assert-True 'Smithing orders call CreateTownOrder(Town, Hero, int)' ($createOrder.GetParameters().Count -eq 3 -and $referencesToOrder.Count -eq 1)

$naval = Get-Assembly 'NavalDLC'
$compat = [Activator]::CreateInstance($mod.GetType('BannerlordPlayerSettlement.Patches.Compatibility.WarSailsDLCCompatibility'))
$main = $mod.GetType('BannerlordPlayerSettlement.Main')
# The engine normally initializes the active-module list. Set only the DLC flag in this process.
Add-Type -TypeDefinition 'public static class PlayerSettlementTestDlc {
    public static bool Enabled;
    public static bool Active(ref bool __result) { __result = Enabled; return false; }
}'
$stubHarmony = [HarmonyLib.Harmony]::new('PlayerSettlement.OfflineChecks.DLCStub')
$null = $stubHarmony.Patch($main.GetProperty('IsWarSails').GetGetMethod(),
    [HarmonyLib.HarmonyMethod]::new([PlayerSettlementTestDlc].GetMethod('Active')))
$compat.PatchSubmoduleLoad($harmony)
$shipCost = $naval.GetType('NavalDLC.GameComponents.NavalDLCShipCostModel')
$shipBase = [HarmonyLib.AccessTools]::DeclaredMethod($shipCost, 'GetShipBaseValue')
Assert-True 'Naval hooks stay inactive without an enabled DLC' (@($harmony.GetPatchedMethods()) -notcontains $shipBase)
[PlayerSettlementTestDlc]::Enabled = $true
$compat.PatchSubmoduleLoad($harmony)
Test-Patched 'NavalDLC' 'NavalDLC.CampaignBehaviors.ShipTradeCampaignBehavior' 'TryPurchasingShipFromTown'
Test-Patched 'NavalDLC' 'NavalDLC.GameComponents.NavalDLCShipCostModel' 'GetShipTradeValue'
Test-Patched 'NavalDLC' 'NavalDLC.GameComponents.NavalDLCShipCostModel' 'GetShipBaseValue'
Assert-True 'Naval distance hook applied to the intended five-argument overload' ([bool](@($harmony.GetPatchedMethods()) |
    Where-Object { $_.DeclaringType.FullName -eq 'NavalDLC.GameComponents.NavalDLCMapDistanceModel' -and $_.Name -eq 'GetDistance' -and $_.GetParameters().Length -eq 5 }))
$null = $stubHarmony.UnpatchAll($stubHarmony.Id)

$binding = [Reflection.BindingFlags]'Static,NonPublic'
$inputType = 'TaleWorlds.InputSystem.Input'
$engineInput = 'TaleWorlds.Engine.InputSystem.EngineInputManager'
foreach ($method in @('IsKeyDown', 'IsKeyDownImmediate', 'IsKeyPressed', 'IsKeyReleased', 'GetKeyState')) {
    Test-Patched 'TaleWorlds.InputSystem' $inputType $method
    Test-Patched 'TaleWorlds.Engine' $engineInput ('TaleWorlds.InputSystem.IInputManager.' + $method)
}
$textQueryType = 'TaleWorlds.MountAndBlade.ViewModelCollection.Inquiries.TextQueryPopUpVM'
Test-Patched 'TaleWorlds.MountAndBlade.ViewModelCollection' $textQueryType 'SetData'
Test-Patched 'TaleWorlds.MountAndBlade.ViewModelCollection' $textQueryType 'OnClearData'
Test-Patched 'TaleWorlds.GauntletUI' 'TaleWorlds.GauntletUI.BaseTypes.EditableTextWidget' 'HandleInput'
Test-Patched 'SandBox.View' 'SandBox.View.Map.MapCameraView' 'OnBeforeTick'
Test-Patched 'SandBox.View' 'SandBox.View.Map.MapCameraView' 'GetMapCameraInput'
Test-Patched 'SandBox.View' 'SandBox.View.Map.MapCameraView' 'HandleMouse'

$netStandard = [Reflection.Assembly]::Load('netstandard, Version=2.0.0.0, Culture=neutral, PublicKeyToken=cc7b13ffcd2ddd51').Location
Add-Type -ReferencedAssemblies @($lookup['TaleWorlds.InputSystem'], $lookup['TaleWorlds.Library'], $netStandard) -TypeDefinition '
using System;
using TaleWorlds.InputSystem;
public static class PlayerSettlementTestKeyboard {
    public static InputKey[] Held = new InputKey[0];
    public static bool Pressed(ref bool __result) { __result = true; return false; }
    public static bool Down(InputKey __0, ref bool __result) {
        __result = Array.IndexOf(Held, __0) >= 0;
        return false;
    }
}'
$keyboardHarmony = [HarmonyLib.Harmony]::new('PlayerSettlement.OfflineChecks.KeyboardStub')
$pressed = (Get-Assembly 'TaleWorlds.InputSystem').GetType($inputType).GetMethod('IsKeyPressed')
$stubPressed = [HarmonyLib.HarmonyMethod]::new([PlayerSettlementTestKeyboard].GetMethod('Pressed'))
$stubPressed.priority = [HarmonyLib.Priority]::Last
$null = $keyboardHarmony.Patch($pressed, $stubPressed)
$key = [TaleWorlds.InputSystem.InputKey]
$keyDown = (Get-Assembly 'TaleWorlds.InputSystem').GetType($inputType).GetMethod('IsKeyDown')
$stubDown = [HarmonyLib.HarmonyMethod]::new([PlayerSettlementTestKeyboard].GetMethod('Down'))
$stubDown.priority = [HarmonyLib.Priority]::Last
$null = $keyboardHarmony.Patch($keyDown, $stubDown)
$placementInput = $mod.GetType('BannerlordPlayerSettlement.UI.PlacementInput')
$showNameInquiry = $placementInput.GetMethod('ShowNameInquiry', $binding)
$named = [TaleWorlds.Library.TextInquiryData]::new('Settlement name', '', $true, $true, 'OK', 'Cancel', $null, $null)
$other = [TaleWorlds.Library.TextInquiryData]::new('Other prompt', '', $true, $true, 'OK', 'Cancel', $null, $null)
$query = [TaleWorlds.MountAndBlade.ViewModelCollection.Inquiries.TextQueryPopUpVM]::new($null)
$query.SetData($other)
Assert-True 'Unrelated text inquiries preserve keyboard polling' ($pressed.Invoke($null, @($key::Q)))
$showNameInquiry.Invoke($null, @($named, $false, $false))
$query.SetData($named)
Assert-True 'Settlement naming hides letter, space and function key presses from global polling' (
    -not $pressed.Invoke($null, @($key::Q)) -and
    -not $pressed.Invoke($null, @($key::Space)) -and
    -not $pressed.Invoke($null, @($key::F1)))
Assert-True 'Enter, Escape and mouse buttons remain available when naming a settlement' (
    $pressed.Invoke($null, @($key::Enter)) -and
    $pressed.Invoke($null, @($key::NumpadEnter)) -and
    $pressed.Invoke($null, @($key::Escape)) -and
    $pressed.Invoke($null, @($key::LeftMouseButton)) -and
    $pressed.Invoke($null, @($key::RightMouseButton)))
$query.OnClearData()
Assert-True 'Closing the settlement name inquiry restores normal keyboard polling' ($pressed.Invoke($null, @($key::Q)))
$readCamera = $placementInput.GetMethod('ReadKeyboardCamera', $binding)
$cameraContext = [TaleWorlds.InputSystem.InputContext]::new()
$cameraContext.IsKeysAllowed = $true
$emptyInput = [Activator]::CreateInstance((Get-Assembly 'TaleWorlds.InputSystem').GetType('TaleWorlds.InputSystem.EmptyInputManager'), $true)
[TaleWorlds.InputSystem.Input]::Initialize($emptyInput, $cameraContext)
function Read-CameraKeys([TaleWorlds.InputSystem.InputKey[]]$keys) {
    [PlayerSettlementTestKeyboard]::Held = $keys
    $cameraArgs = @($cameraContext, [SandBox.View.Map.MapCameraView+InputInformation]::new())
    $readCamera.Invoke($null, $cameraArgs)
    $cameraArgs[1]
}
$cameraNorthEast = Read-CameraKeys -keys @($key::W, $key::D, $key::Q)
$cameraSouthWest = Read-CameraKeys -keys @($key::S, $key::A, $key::E)
Assert-True 'WASD feeds the native map camera axes and Q/E rotate in opposite directions' (
    $cameraNorthEast.RX -eq 1 -and $cameraNorthEast.RY -eq 1 -and
    $cameraNorthEast.RotateLeftKeyDown -and -not $cameraNorthEast.RotateRightKeyDown -and
    $cameraSouthWest.RX -eq -1 -and $cameraSouthWest.RY -eq -1 -and
    $cameraSouthWest.RotateRightKeyDown -and -not $cameraSouthWest.RotateLeftKeyDown)
Assert-True 'Camera key polling leaves the party movement flags untouched' (
    -not $cameraNorthEast.PartyMoveUpKey -and -not $cameraNorthEast.PartyMoveRightKey -and
    -not $cameraSouthWest.PartyMoveDownKey -and -not $cameraSouthWest.PartyMoveLeftKey)
$modifiedKeys = Read-CameraKeys -keys @($key::LeftShift, $key::W, $key::Q)
Assert-True 'Holding a model-editing modifier leaves the camera axes and rotation untouched' (
    $modifiedKeys.RX -eq 0 -and $modifiedKeys.RY -eq 0 -and -not $modifiedKeys.RotateLeftKeyDown)
$consumePartScroll = $placementInput.GetMethod('ConsumeSelectionScroll', $binding)
function Read-PartScroll([single]$delta, [TaleWorlds.InputSystem.InputKey[]]$keys) {
    [PlayerSettlementTestKeyboard]::Held = $keys
    $info = [SandBox.View.Map.MapCameraView+InputInformation]::new()
    $info.DeltaMouseScroll = $delta
    $info.MapZoomIn = 1
    $info.MapZoomOut = 2
    $scrollArgs = @($cameraContext, $info)
    [pscustomobject]@{
        Direction = $consumePartScroll.Invoke($null, $scrollArgs)
        Camera = $scrollArgs[1]
    }
}
$up = Read-PartScroll -delta 1 -keys @($key::LeftControl)
$down = Read-PartScroll -delta -1 -keys @($key::RightControl)
Assert-True 'Ctrl+wheel up selects the next part and Ctrl+wheel down selects the previous' (
    $up.Direction -eq 1 -and $down.Direction -eq -1)
Assert-True 'Part scrolling consumes both camera zoom directions' (
    $up.Camera.DeltaMouseScroll -eq 0 -and $up.Camera.MapZoomIn -eq 0 -and $up.Camera.MapZoomOut -eq 0 -and
    $down.Camera.DeltaMouseScroll -eq 0 -and $down.Camera.MapZoomIn -eq 0 -and $down.Camera.MapZoomOut -eq 0)
$plain = Read-PartScroll -delta 1 -keys @()
$modified = Read-PartScroll -delta -1 -keys @($key::LeftControl, $key::LeftShift)
$held = Read-PartScroll -delta 0 -keys @($key::LeftControl)
Assert-True 'Plain wheel and modified wheel are untouched, and holding Ctrl alone does not cycle' (
    $plain.Direction -eq 0 -and $plain.Camera.DeltaMouseScroll -eq 1 -and
    $plain.Camera.MapZoomIn -eq 1 -and $plain.Camera.MapZoomOut -eq 2 -and
    $modified.Direction -eq 0 -and $modified.Camera.DeltaMouseScroll -eq -1 -and
    $held.Direction -eq 0)
$null = $keyboardHarmony.UnpatchAll($keyboardHarmony.Id)

$mouse = $mod.GetType('BannerlordPlayerSettlement.UI.PlacementMouseControls')
$getGesture = $mouse.GetMethod('GetGesture', $binding)
$applyGesture = $mouse.GetMethod('Apply', $binding)
$rotate = $getGesture.Invoke($null, @($true, $false, $false))
$tilt = $getGesture.Invoke($null, @($false, $true, $false))
$scale = $getGesture.Invoke($null, @($false, $false, $true))
$height = $getGesture.Invoke($null, @($false, $true, $true))
Assert-True 'Alt, Ctrl, Shift and Ctrl+Shift select the four expected right-mouse gestures' (
    $rotate.ToString() -eq 'Rotate' -and $tilt.ToString() -eq 'Tilt' -and
    $scale.ToString() -eq 'Scale' -and $height.ToString() -eq 'Height' -and
    $getGesture.Invoke($null, @($false, $false, $false)).ToString() -eq 'None' -and
    $getGesture.Invoke($null, @($true, $true, $false)).ToString() -eq 'None')
function Invoke-Drag($gesture, [single]$x, [single]$y) {
    $dragArgs = @($gesture, [TaleWorlds.Library.MatrixFrame]::Identity, $x, $y, [single]1, [single]1)
    if (-not $applyGesture.Invoke($null, $dragArgs)) { throw "Gesture $gesture made no change" }
    $dragArgs[1]
}
function Get-Coordinate($vector, [string]$axis) {
    [TaleWorlds.Library.Vec3].GetField($axis).GetValue($vector)
}
$rotated = Invoke-Drag $rotate 30 0
$tiltedX = Invoke-Drag $tilt 30 0
$tiltedY = Invoke-Drag $tilt 0 30
Assert-True 'Rotation changes heading and tilt uses both independent axes' (
    [Math]::Abs((Get-Coordinate $rotated.rotation.s 'y')) -gt 0.01 -and
    [Math]::Abs((Get-Coordinate $tiltedX.rotation.s 'z')) -gt 0.01 -and
    [Math]::Abs((Get-Coordinate $tiltedY.rotation.f 'z')) -gt 0.01)
$larger = Invoke-Drag $scale 0 -30
$smaller = Invoke-Drag $scale 0 30
Assert-True 'Scale increases and decreases uniformly with vertical drag' (
    (Get-Coordinate $larger.GetScale() 'x') -gt 1 -and (Get-Coordinate $smaller.GetScale() 'x') -lt 1 -and
    [Math]::Abs((Get-Coordinate $larger.GetScale() 'x') - (Get-Coordinate $larger.GetScale() 'z')) -lt 0.001)
$raised = Invoke-Drag $height 0 -30
$lowered = Invoke-Drag $height 0 30
Assert-True 'Height changes vertically without moving the placement point in X or Y' (
    (Get-Coordinate $raised.origin 'z') -gt 0 -and (Get-Coordinate $lowered.origin 'z') -lt 0 -and
    (Get-Coordinate $raised.origin 'x') -eq 0 -and (Get-Coordinate $raised.origin 'y') -eq 0)

$pickerType = $mod.GetType('BannerlordPlayerSettlement.UI.PlacementPartPicker')
$intersect = $pickerType.GetMethod('IntersectBounds', $binding)
$ordered = $pickerType.GetMethod('OrderHits', $binding)
$pick = $pickerType.GetMethod('Pick', [Reflection.BindingFlags]'Instance,NonPublic')
$picker = [Activator]::CreateInstance($pickerType, $true)
$boxMin = [TaleWorlds.Library.Vec3]::new(-1, -1, -1, -1)
$boxMax = [TaleWorlds.Library.Vec3]::new(1, 1, 1, -1)
$frame = [TaleWorlds.Library.MatrixFrame]::Identity
$rayTop = [TaleWorlds.Library.Vec3]::new(0, 0, 10, -1)
$rayBottom = [TaleWorlds.Library.Vec3]::new(0, 0, -10, -1)
$hitFraction = $intersect.Invoke($null, @($rayTop, $rayBottom, $frame, $boxMin, $boxMax))
$shortRay = [TaleWorlds.Library.Vec3]::new(0, 0, 8, -1)
Assert-True 'Bounds intersection returns the nearest depth and rejects beyond the ray segment' (
    $null -ne $hitFraction -and [Math]::Abs($hitFraction - 0.45) -lt 0.0001 -and
    $null -eq $intersect.Invoke($null, @($rayTop, $shortRay, $frame, $boxMin, $boxMax)))
$rotation = $frame.rotation
$rotation.RotateAboutUp([single]([Math]::PI / 2))
$frame.rotation = $rotation
$factors = [TaleWorlds.Library.Vec3]::new(2, 0.5, 0.75, -1)
$frame.Scale([ref]$factors)
$longSideTop = [TaleWorlds.Library.Vec3]::new(0, 1.5, 10, -1)
$longSideBottom = [TaleWorlds.Library.Vec3]::new(0, 1.5, -10, -1)
$shortSideTop = [TaleWorlds.Library.Vec3]::new(1, 0, 10, -1)
$shortSideBottom = [TaleWorlds.Library.Vec3]::new(1, 0, -10, -1)
Assert-True 'Picking bounds follow rotation and non-uniform scale' (
    $null -ne $intersect.Invoke($null, @($longSideTop, $longSideBottom, $frame, $boxMin, $boxMax)) -and
    $null -eq $intersect.Invoke($null, @($shortSideTop, $shortSideBottom, $frame, $boxMin, $boxMax)))

$hits = [System.Collections.Generic.List[System.ValueTuple[int,single]]]::new()
$hits.Add([System.ValueTuple[int,single]]::new(5, 8))
$hits.Add([System.ValueTuple[int,single]]::new(0, 12))
$hits.Add([System.ValueTuple[int,single]]::new(3, 5))
$stack = $ordered.Invoke($null, @(,$hits))
$cursor = [TaleWorlds.Library.Vec2]::new(640, 480)
Assert-True 'Repeated clicks start at the nearest part, visit deeper parts, and wrap' (
    $pick.Invoke($picker, @($stack, $cursor)) -eq 3 -and
    $pick.Invoke($picker, @($stack, $cursor)) -eq 5 -and
    $pick.Invoke($picker, @($stack, $cursor)) -eq 0 -and
    $pick.Invoke($picker, @($stack, $cursor)) -eq 3)
$moved = [TaleWorlds.Library.Vec2]::new(680, 480)
Assert-True 'Moving the cursor or missing all parts restarts picking at the nearest hit' (
    $pick.Invoke($picker, @($stack, $moved)) -eq 3 -and
    $null -eq $pick.Invoke($picker, @([int[]]@(), $moved)) -and
    $pick.Invoke($picker, @($stack, $moved)) -eq 3)

$panel = $mod.GetType('BannerlordPlayerSettlement.UI.PlacementControlsPanel')
$map = (Get-Assembly 'SandBox.View').GetType('SandBox.View.Map.MapScreen')
$mapTick = [HarmonyLib.AccessTools]::DeclaredMethod($map, 'OnFrameTick')
$replaceLegacy = $panel.GetMethod('ReplaceLegacyPanel', $binding)
$formatKey = $panel.GetMethod('FormatKey', $binding)
$replaceLegacy.Invoke($null, @($harmony))
Assert-True 'Built-in map panel patch works without the legacy panel' (@($harmony.GetPatchedMethods()) -contains $mapTick)

$legacy = if ($WithMasterCompat) { (Get-Assembly 'MasterCompat').GetType('MasterCompat.Patches.PlayerSettlementControlsPanel') }
if ($legacy) {
    $legacyInstance = [Activator]::CreateInstance($legacy, $true)
    $legacyHarmony = [HarmonyLib.Harmony]::new('PlayerSettlement.OfflineChecks.Legacy')
    $legacyInstance.Apply($legacyHarmony)
    Assert-True 'Legacy panel patches the map and all four placement help methods' (
        @($legacyHarmony.GetPatchedMethods()).Count -eq 6 -and
        $legacyInstance.SelfTest() -eq 'modes: IsPlacingPort, IsPlacingGate, IsDeepEdit, IsPlacingSettlement')
    $keepHarmony = [HarmonyLib.Harmony]::new('PlayerSettlement.OfflineChecks.KeepOtherOwner')
    Add-Type -TypeDefinition 'public static class PlayerSettlementOtherMapPatch { public static void Postfix() {} }'
    $null = $keepHarmony.Patch($mapTick, $null, [HarmonyLib.HarmonyMethod]::new([PlayerSettlementOtherMapPatch].GetMethod('Postfix')))
    $replaceLegacy.Invoke($null, @($harmony))
    Assert-True 'Built-in panel retires all six legacy hooks on maps and help popups' (@($legacyHarmony.GetPatchedMethods()).Count -eq 0)
    Assert-True 'The built-in panel and unrelated mod retain their map hooks' (
        @($harmony.GetPatchedMethods()) -contains $mapTick -and @($keepHarmony.GetPatchedMethods()) -contains $mapTick)
}

$null = Get-Assembly 'TaleWorlds.Localization'
$localization = Join-Path $ModuleFolder 'ModuleData/Languages'
[xml]$meta = Get-Content -LiteralPath (Join-Path $localization 'RU/language_data.xml') -Raw
$english = @{}
$translated = @{}
Get-ChildItem -LiteralPath $localization -Filter '*.xml' | ForEach-Object {
    ([xml](Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8)).SelectNodes('/base/strings/string') | ForEach-Object {
        $english.Add([string]$_.id, [string]$_.text)
    }
}
foreach ($entry in $meta.LanguageData.LanguageFile) {
    ([xml](Get-Content -LiteralPath (Join-Path $localization $entry.xml_path) -Raw -Encoding UTF8)).SelectNodes('/base/strings/string') | ForEach-Object {
        $translated.Add([string]$_.id, [string]$_.text)
    }
}
function Get-Tokens([string]$text) {
    ([regex]::Matches($text, '\{[A-Z_][A-Z_.0-9]*\}|\[(?:ib|if|rf):[^\]]+\]') | ForEach-Object Value | Sort-Object) -join '|'
}
Assert-True 'Exact English and Russian key coverage' ($english.Count -eq $translated.Count -and -not @($english.Keys | Where-Object { -not $translated.ContainsKey($_) }))
$invalid = @($english.Keys | Where-Object { (Get-Tokens $english[$_]) -cne (Get-Tokens $translated[$_]) })
Assert-True 'No changed variables or dialogue tags' ($invalid.Count -eq 0)
$languageModules = @((Join-Path $modules 'Native'), $ModuleFolder)
$gwyn = Join-Path $modules 'GwynRussianModPack'
if (Test-Path -LiteralPath $gwyn) { $languageModules += $gwyn }
[TaleWorlds.Localization.LocalizedTextManager]::LoadLocalizationXmls($languageModules)
[void][TaleWorlds.Localization.MBTextManager]::ChangeLanguage('Русский')
$localizedWrong = @($translated.Keys | Where-Object {
    [TaleWorlds.Localization.LocalizedTextManager]::GetTranslatedText('Русский', $_) -cne $translated[$_]
})
Assert-True 'The game loads all bundled Russian values, including with Gwyn loaded later if present' ($localizedWrong.Count -eq 0)

[xml]$prefab = Get-Content -LiteralPath (Join-Path $ModuleFolder 'GUI/Prefabs/PlayerSettlementControls.xml') -Raw
$viewModel = [Activator]::CreateInstance($mod.GetType('BannerlordPlayerSettlement.UI.PlacementControlsVM'))
foreach ($node in $prefab.SelectNodes('//@*[starts-with(., "@")]')) {
    $property = $node.Value.Substring(1)
    Assert-True "Panel binding $property is exposed by the view model" ($null -ne $viewModel.GetType().GetProperty($property))
}
$setPanel = $viewModel.GetType().GetMethod('Set', [Reflection.BindingFlags]'NonPublic,Instance')
$hidePanel = $viewModel.GetType().GetMethod('Hide', [Reflection.BindingFlags]'NonPublic,Instance')
$title = [TaleWorlds.Localization.TextObject]::new('{=player_settlement_panel_port}Port Position', $null)
$body = [TaleWorlds.Localization.TextObject]::new('{=player_settlement_panel_help_port}Set port position.', $null)
[void]$body.SetTextVariable('ESC_KEY', 'Esc')
[void]$body.SetTextVariable('MOUSE_CLICK', $formatKey.Invoke($null, @([TaleWorlds.InputSystem.InputKey]::LeftMouseButton)))
$setPanel.Invoke($viewModel, @($title, $body, 'F1', $true))
Assert-True 'Expanded panel exposes translated title, multiline help and fold action' (
    $viewModel.IsVisible -and $viewModel.IsExpanded -and $viewModel.Title -eq 'Положение порта' -and
    $viewModel.Text.Contains([char]10) -and $viewModel.Text.Contains('WASD') -and $viewModel.MouseControls.StartsWith('ЛКМ') -and $viewModel.Footer -eq 'F1 — свернуть')
$setPanel.Invoke($viewModel, @($title, $body, 'F1', $false))
Assert-True 'Collapsed panel remains visible and offers expand action' (
    $viewModel.IsVisible -and -not $viewModel.IsExpanded -and $viewModel.Footer -eq 'F1 — показать управление')
Assert-True 'Remapped keyboard keys are shown as plain labels' (
    $formatKey.Invoke($null, @([TaleWorlds.InputSystem.InputKey]::F4)) -eq 'F4' -and
    $formatKey.Invoke($null, @([TaleWorlds.InputSystem.InputKey]::RightControl)) -eq 'RCtrl' -and
    $viewModel.Text -notmatch '<img' -and $viewModel.MouseControls -notmatch '<img' -and $viewModel.Footer -notmatch '<img')
foreach ($mode in @{'place'=16; 'deep'=19; 'gate'=4; 'port'=4}.GetEnumerator()) {
    $id = 'player_settlement_panel_help_' + $mode.Key
    Assert-True "Keyboard and mouse help have two sections in both languages for $($mode.Key)" (
        $translated[$id].Split([char]10).Count -eq $mode.Value -and
        $english[$id].Split([char]10).Count -eq $mode.Value -and
        $translated[$id] -match 'WASD.*Q/E[\s\S]*\n\n' -and
        $english[$id] -match 'WASD.*Q/E[\s\S]*\n\n')
}
foreach ($mode in @('place', 'deep')) {
    $id = 'player_settlement_panel_help_' + $mode
    $expectedCombos = @('Alt', 'Ctrl', 'Shift', 'Ctrl+Shift')
    foreach ($strings in @($english, $translated)) {
        $combos = @([regex]::Matches($strings[$id], '(?m)^([a-zA-Z+]+)\+\{RIGHT_MOUSE\}') | ForEach-Object { $_.Groups[1].Value })
        Assert-True "Every mouse gesture is listed for $mode" (($combos -join '|') -eq ($expectedCombos -join '|'))
    }
}
Assert-True 'Deep-edit help lists both wheel directions and restores the Ctrl+RMB tilt action' (
    $english['player_settlement_panel_help_deep'].Contains('Ctrl+wheel up/down — Next/previous part') -and
    $translated['player_settlement_panel_help_deep'].Contains('Ctrl+колёсико вверх/вниз — след./пред. деталь') -and
    $english['player_settlement_panel_help_deep'].Contains('Ctrl+{RIGHT_MOUSE} — Tilt on both axes') -and
    $translated['player_settlement_panel_help_deep'].Contains('Ctrl+{RIGHT_MOUSE} — наклон по двум осям') -and
    $english['player_settlement_panel_help_place'].Contains('Ctrl+{RIGHT_MOUSE} — Tilt on both axes'))
Assert-True 'Both panels describe the new click and model-scroll actions in both languages' (
    $english['player_settlement_panel_help_deep'].Contains('Ctrl+{MOUSE_CLICK} — Select part under cursor') -and
    $translated['player_settlement_panel_help_deep'].Contains('Ctrl+{MOUSE_CLICK} — выбрать деталь под курсором') -and
    $english['player_settlement_panel_help_place'].Contains('Ctrl+wheel up/down — Next/previous model') -and
    $translated['player_settlement_panel_help_place'].Contains('Ctrl+колёсико вверх/вниз — след./пред. модель'))
Assert-True 'Right mouse is a plain Russian text label in the controls panel' (
    $formatKey.Invoke($null, @([TaleWorlds.InputSystem.InputKey]::RightMouseButton)) -eq 'ПКМ')
$panelLayout = $prefab.SelectSingleNode('//*[@IsVisible="@IsVisible"]')
Assert-True 'Panel background sizes to title, body and footer with a hard height limit' (
    $panelLayout.Name -eq 'ListPanel' -and $panelLayout.GetAttribute('HeightSizePolicy') -eq 'CoverChildren' -and
    [int]$panelLayout.GetAttribute('MaxHeight') -eq 410 -and [int]$panelLayout.GetAttribute('SuggestedWidth') -eq 420 -and
    $panelLayout.GetAttribute('StackLayout.LayoutMethod') -eq 'VerticalTopToBottom' -and
    $panelLayout.GetAttribute('ClipContents') -eq 'true' -and
    $panelLayout.SelectNodes('./Children/TextWidget[@Text]').Count -eq 4 -and
    $panelLayout.SelectNodes('./Children/*[@Text]')[0].GetAttribute('Text') -eq '@Title' -and
    $panelLayout.SelectSingleNode('.//*[@HeightSizePolicy="StretchToParent"]') -eq $null)
$keyboardBody = $panelLayout.SelectSingleNode('./Children/TextWidget[@Text="@Text"]')
$divider = $keyboardBody.NextSibling
Assert-True 'Expanded panel draws a separator between the keyboard and mouse controls' (
    $divider.Name -eq 'Widget' -and $divider.GetAttribute('SuggestedHeight') -eq '1' -and
    $divider.GetAttribute('IsVisible') -eq '@IsExpanded' -and
    $divider.NextSibling.GetAttribute('Text') -eq '@MouseControls')
$hidePanel.Invoke($viewModel, @())
Assert-True 'Panel hides after leaving placement' (-not $viewModel.IsVisible)

