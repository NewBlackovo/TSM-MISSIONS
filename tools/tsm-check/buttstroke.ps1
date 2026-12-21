#Requires -Version 7.2
# Run in separate pwsh processes for Client and Server. No game, saves or network.
param([Parameter(Mandatory)][string]$Game, [Parameter(Mandatory)][string]$LuaCs,
      [Parameter(Mandatory)][string]$Mod, [Parameter(Mandatory)][string]$Assemblies,
      [Parameter(Mandatory)][ValidateSet('Client','Server')][string]$Side)
$ErrorActionPreference='Stop'
trap { $_.ScriptStackTrace; $_.Exception.ToString().Substring(0,[Math]::Min(900,$_.Exception.ToString().Length));exit 1 }
$lc=(Resolve-Path -LiteralPath $LuaCs).Path
$asm=(Resolve-Path -LiteralPath $Assemblies).Path
. "$PSScriptRoot/inventory.ps1" -Game $game -Mod $mod -ClientFixture:($Side -eq 'Client') -SkipGuns
foreach ($lib in 'MonoMod.Utils','MonoMod.Backports','MonoMod.Core','MonoMod.ILHelpers','MonoMod.Iced','0Harmony') {
    if (Test-Path "$game/$lib.dll") { $null=[Reflection.Assembly]::LoadFrom("$game/$lib.dll") }
}
$null=[Reflection.Assembly]::LoadFrom("$lc/Windows/$Side/LuaCsForBarotraumaPlugin$Side.dll")
$patch=[Reflection.Assembly]::LoadFrom("$asm/$Side.dll")
$bash=$patch.GetType('TSM.WeaponAttachments.Buttstroke',$true)
$weapons=$patch.GetType('TSM.WeaponAttachments.ButtstrokeWeapons',$true)
$harmony=[HarmonyLib.Harmony]::new('tsm.test.buttstroke')
if ($Side -eq 'Client') {
    Add-Type 'public static class BashLayoutOffline { public static bool Skip() => false; }'
    $null=$harmony.Patch((Get-NativeType CharacterInventory).GetMethod('InitProjSpecific',$instance),[HarmonyLib.HarmonyMethod]::new([BashLayoutOffline].GetMethod('Skip')))
}
$registry=$weapons.GetField('Classes',$static).GetValue($null)
$files=@{}
foreach($record in ([xml][IO.File]::ReadAllText("$mod/filelist.xml")).contentpackage.Item) {
    $path=$record.file.Replace('%ModDir%', $mod)
    foreach($node in ([Xml.Linq.XElement]::Load($path)).Descendants('Item')) {
        if ($null -ne $node.Element('RangedWeapon')) { $files[$node.Attribute('identifier').Value]=$node }
    }
}
$vanilla='revolver','machinepistol','handcannon','rifle','assaultrifle','shotgun','autoshotgun','shotgununique'
foreach ($k in $registry.Keys) {
    if (!$files.ContainsKey($k) -and $k -notin $vanilla) {throw "missing weapon $k"}
}
function New-BashItem([string]$id) {
    if (!$prefabs[$id]) {
        # Use the real grip values, omit materials, sprites and unrelated item components.
        $entry=[Xml.Linq.XElement]::Parse('<Item name="test" category="Weapon" scale="0.5"><RangedWeapon /></Item>')
        $entry.SetAttributeValue('identifier',$id)
        $entry.AddFirst([Xml.Linq.XElement]::Parse($files[$id].Element('Holdable').ToString()))
        $native=(Get-NativeType ItemFile).GetConstructors($instance)[0].Invoke(@($package,$pathType::FromRaw($package,"$mod/filelist.xml")))
        $xml=(Get-NativeType ContentXElement).GetConstructors($instance)[0].Invoke(@($package,$entry))
        $prefabs[$id]=(Get-NativeType ItemPrefab).GetConstructors($instance)[0].Invoke(@($xml,$native))
    }
    New-TestItem $id
}
$cases=@{
    'Pistol'=@('tsm_glock18_pistols','tsm_m500','tsm_usp45_pistols')
    'Rifle'=@('tsm_lm_m4','tsm_fkj_akm','tsm_thbq','tsm_fkj_akm_ai')
    'Shotgun'=@('tsm_m1014','tsm_fkj_aa12','tsmmissions_hxl_ju')
    'None'=@('tsm_lm_m110','tsm_lm_hk417','tsm_lm_mk14ebr','tsm_qbu_191','tsm_gybq','tsm_gybq_ap',
        'tsm_fkj_svd','tsm_lm_awm','tsm_fkj_vss','tsm_fkj_svd_ai','tsm_p90','tsm_fkj_uzi','tsm_fkj_rpk16',
        'tsm_lm_m249','tsm_rpg','tsm_m32_launcher','tsm_qlu11','tsm_fire_gun','tsm_kep','tsm_lin_tool')
}
foreach ($kind in $cases.Keys) {
    foreach($id in $cases[$kind]) {
        if ([string]$weapons.GetMethod('Classify',$static).Invoke($null,@($id)) -ne $kind) {throw "wrong class $id"}
        $actor=New-TestActor
        $gun=New-BashItem $id
        Set-TestSlot $actor 0 $gun
        $held=$bash.GetMethod('HeldGun',$static).Invoke($null,@($actor))
        if (($kind -eq 'None' -and $held) -or ($kind -ne 'None' -and $held -ne $gun)) {throw "wrong held weapon $id"}
    }
}
foreach($id in 'unknown_weapon','smg','smgunique','stungun','grenadelauncher','tsm_lm_lockbox','tsm_ammobox','tsm_fkj_tac9','tsm_lm_97') {
    if ([string]$weapons.GetMethod('Classify',$static).Invoke($null,@($id)) -ne 'None') {throw "unexpected permit $id"}
}
"PASS $Side checked $($registry.Count) IDs and hand selection"
if ($Side -eq 'Server') {return}
$poses=$patch.GetType('TSM.WeaponAttachments.ButtstrokePoses',$true)
$path="$mod/Config/Buttstroke.xml"
$poses.GetMethod('Load',$static).Invoke($null,@($path))
$an=Get-NativeType AnimController
$ct=Get-NativeType Character
$harmony.PatchAll($poses.GetNestedType('ButtstrokeHoldPatch',$static))
function New-PoseActor {
    $actor=New-TestActor
    $controller=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject((Get-NativeType HumanoidAnimController))
    [GC]::SuppressFinalize($controller)
    $field=$an.GetField("queuedHoldParams",$instance)
    $field.SetValue($controller,[Activator]::CreateInstance($field.FieldType))
    $ct.GetField('AnimController',$instance).SetValue($actor,$controller)
    $keys=[Array]::CreateInstance((Get-NativeType Key),12)
    $keys[2]=(Get-NativeType Key).GetConstructors($instance)[0].Invoke(@([Barotrauma.InputType]::Aim))
    $ct.GetField('keys',$instance).SetValue($actor,$keys)
    $actor
}
function Assert-Near([float]$Actual,[float]$Expected,[string]$What) {
    if (![float]::IsFinite($Actual) -or [Math]::Abs($Expected-$Actual) -gt 0.001) {throw "$What = $Actual, expected $Expected"}
}
function Read-BashFrame([float]$Step,[bool]$Aim) {
    $poses.GetMethod('Update',$static).Invoke($null,@($Step))
    $zero=[Microsoft.Xna.Framework.Vector2]::Zero
    $handles=[Microsoft.Xna.Framework.Vector2[]]@($zero,$zero)
    $actor.AnimController.HoldItem([float]0.016,$gun,$handles,$zero,$Aim,[float]0,[float]0,$false,$null)
    $result=$an.GetField('queuedHoldParams',$instance).GetValue($actor.AnimController)[$gun]
    if ($handles[1] -ne $zero -or $handles[0] -ne $zero) {throw 'Wrote into original handles'}
    $result
}
function Get-PoseState {
    $h=$gun.GetComponent[Barotrauma.Items.Components.Holdable]()
    "$($h.HoldPos) $($h.AimPos) $($h.AimAngle) $($h.HoldAngle) $($h.Handle1) $($h.Handle2)"
}
function Start-Bash {
    $poses.GetMethod('Start',$static).Invoke($null,@($actor))
}
function Test-BashPose([string]$Id,[bool]$Aim) {
    $actor=New-PoseActor
    $gun=New-BashItem $Id
    $hold=$gun.GetComponent[Barotrauma.Items.Components.Holdable]()
    Set-TestSlot $actor 0 $gun
    $initial=Get-PoseState
    Start-Bash
    $frame=Read-BashFrame 0.12 $Aim
    $x=$frame.ItemPos.X*100
    $angle=$frame.HoldAngle*180/[math]::PI
    if ($Id -eq 'tsm_glock18_pistols') {
        if ($Aim) {
            Assert-Near ($x+$hold.AimPos.X) 50 'pistol aimpos'
            Assert-Near ($frame.ItemAngleRelativeToHoldAngle*180/[math]::PI+$hold.AimAngle) 34 'pistol aimangle'
        } else {
            Assert-Near ($x+$hold.HoldPos.X) 49 'pistol holdpos'
            Assert-Near ($angle+$hold.HoldAngle) 25 'pistol holdangle'
        }
    } else {
        Assert-Near $x 26 'long gun forward'
        Assert-Near ($frame.ItemPos.Y*100) 2 'long gun up'
        Assert-Near $angle 28 'long gun rotation'
    }
    if ($initial -ne (Get-PoseState)) {throw "mutated holdable $Id"}
    $end=Read-BashFrame 0.25 $Aim
    Assert-Near $end.ItemPos.LengthSquared() 0 'end position'
    Assert-Near $end.HoldAngle 0 'end rotation'
    if ($initial -ne (Get-PoseState)) {throw "residual pose $Id"}
}
foreach ($id in 'tsm_lm_m4','tsm_m1014','tsm_glock18_pistols') {
    Test-BashPose $id $false
    Test-BashPose $id $true
}
"PASS actual HoldItem patch, aimed/idle, pistol absolute, common long gun offsets, return to rest"
$inputXml=[IO.File]::ReadAllText($path)
$special='<Pose group="longgun" weapons="tsm_lm_m4" crouching="true" aiming="false" inwater="false" mode="offset" duration="0.30"><Frame time="0.1" holdpos="9,3" handle1="6,0" handle2="0,8"/></Pose>'
$custom=$inputXml.Replace('<Buttstroke>',"<Buttstroke>$special")
$temp=Join-Path $asm "bash-$([guid]::NewGuid()).xml"
try {
    [IO.File]::WriteAllText($temp,$custom)
    $load=$poses.GetMethod('Load',$static)
    $load.Invoke($null,@($temp.psobject.BaseObject))
    $actor=New-PoseActor
    $gun=New-BashItem 'tsm_lm_m4'
    Set-TestSlot $actor 0 $gun
    $actor.AnimController.Crouching=$true
    Start-Bash
    $frame=Read-BashFrame 0.1 $false
    Assert-Near ($frame.ItemPos.X*100) 9 'conditional pose'
    Assert-Near ($frame.HandlePos[0].X*100) 3 'scaled handle1'
    Assert-Near ($frame.HandlePos[1].Y*100) 4 'scaled handle2'
    $rule=$poses.GetField('poses',$static).GetValue($null)[0]
    foreach ($check in @(@('tsm_lm_m4',$true,$true,$false),@('tsm_lm_m4',$false,$true,$true),@('tsm_lm_m4',$false,$false,$false),@('tsm_fkj_akm',$false,$true,$false))) {
        if ($rule.GetType().GetMethod('Matches',$instance).Invoke($rule,@($check[0],$false,$check[1],$check[2],$check[3]))) {throw 'condition ignored'}
    }
    foreach($bad in @($custom.Replace('9,3','NaN,3'),$custom.Replace('time="0.1"','time="0.3"'),$custom.Replace('tsm_lm_m4','tsm_fkj_svd'),$custom.Replace('handle2=','hangle2='))) {
        [IO.File]::WriteAllText($temp,$bad)
        $rejected=$false
        try {$load.Invoke($null,@($temp.psobject.BaseObject))} catch {$rejected=$true}
        if (!$rejected -or $rule -ne $poses.GetField('poses',$static).GetValue($null)[0]) {throw 'invalid reload was not rejected atomically'}
    }
    # Stowing the gun cancels the action, even if the same gun comes straight back.
    $newOwner=New-PoseActor
    $ownerInventory=(Get-NativeType Character).GetField('<Inventory>k__BackingField',$instance)
    $old=$actor.Inventory
    $ownerInventory.SetValue($actor,$newOwner.Inventory)
    $poses.GetMethod('Update',$static).Invoke($null,@([float]0.01))
    $ownerInventory.SetValue($actor,$old)
    $frame=Read-BashFrame 0 $false
    Assert-Near $frame.ItemPos.LengthSquared() 0 'interrupted by weapon change'
    Start-Bash
    $poses.GetMethod('Clear',$static).Invoke($null,@())
    $frame=Read-BashFrame 0 $false
    Assert-Near $frame.ItemPos.LengthSquared() 0 'round end'
    "PASS weapon/aim/crouch/water filters, handles, safe reload, weapon change, round end"
} finally {
    $poses.GetMethod('Unload',$static).Invoke($null,@())
    $harmony.UnpatchSelf()
    if (Test-Path -LiteralPath $temp) {Remove-Item -LiteralPath $temp}
}
