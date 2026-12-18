#Requires -Version 7.2
param([Parameter(Mandatory)][string]$Game,[Parameter(Mandatory)][string]$Mod)
$ErrorActionPreference='Stop'
$game=(Resolve-Path -LiteralPath $Game).Path
$mod=(Resolve-Path -LiteralPath $Mod).Path
$null=[Reflection.Assembly]::LoadFrom("$game/XNATypes.dll")
$physics=[Reflection.Assembly]::LoadFrom("$game/Farseer.NetStandard.dll")
$base=[Reflection.Assembly]::LoadFrom("$game/DedicatedServer.dll")
$instance=[Reflection.BindingFlags]'Public,NonPublic,Instance'
$static=[Reflection.BindingFlags]'Public,NonPublic,Static'
function Get-NativeType([string]$Name) { $base.GetType("Barotrauma.$Name",$true) }
(Get-NativeType 'GameMain').GetProperty('World',$static).SetValue($null,[Activator]::CreateInstance($physics.GetType('FarseerPhysics.Dynamics.World',$true)))
$configField=(Get-NativeType 'GameSettings').GetField('currentConfig',$static)
$config=$configField.GetValue($null)
$config.Language=(Get-NativeType 'TextManager')::DefaultLanguage
$configField.SetValue($null,$config)
$pathType=Get-NativeType 'ContentPath'
$vanilla="$game/Content/ContentPackages/Vanilla.xml"
$core=(Get-NativeType 'CorePackage').GetConstructors($instance)[0].Invoke(@([Xml.Linq.XDocument]::Load($vanilla),$vanilla))
foreach ($tag in 'Text','Afflictions') {
    $file=if ($tag -eq 'Text') { 'Content/Texts/English/EnglishVanilla.xml' } else { 'Content/Afflictions.xml' }
    $type=Get-NativeType ($tag+'File')
    $type.GetConstructors($instance)[0].Invoke(@($core,$pathType::FromRaw($core,"$game/$file"))).LoadFile()
}
$package=(Get-NativeType 'RegularPackage').GetConstructors($instance)[0].Invoke(@([Xml.Linq.XDocument]::Load("$mod/filelist.xml"),"$mod/filelist.xml"))
$prefabs=@{}
$guns='tsm_sg','tsm_fkj_striker4','tsm_lm_ks23','tsm_fpss','tsm_lm_spas12','tsm_m1014','tsm_ksg','tsm_lm_dp12','tsm_qbs','tsmmissions_hx870','tsmmissions_hxl_ju'
$prefabType=Get-NativeType ItemPrefab
foreach ($file in 'items/weapons/bullet.xml','items/weapons/其他/shotgun.xml','npc/hxl/hxl_items.xml') {
    $native=(Get-NativeType ItemFile).GetConstructors($instance)[0].Invoke(@($package,$pathType::FromRaw($package,"$mod/$file")))
    foreach ($entry in ([Xml.Linq.XElement]::Load("$mod/$file")).Elements()) {
        $key=$entry.Attribute('identifier').Value
        if ($key -notin $guns -and $entry.Attribute('tags').Value -notmatch 'shotgunammo') { continue }
        $xml=(Get-NativeType ContentXElement).GetConstructors($instance)[0].Invoke(@($package,$entry.psobject.BaseObject))
        $prefab=$prefabType.GetConstructors($instance)[0].Invoke(@($xml,$native))
        $prefabType::Prefabs.Add($prefab,$false)
        $prefabs[$key]=$prefab
    }
}
$makeItem=(Get-NativeType Item).GetConstructors($instance).Where({$_.GetParameters()[0].ParameterType.Name -eq 'ItemPrefab'})[0]
function New-TestItem([string]$Key) {
    if (!$prefabs[$Key]) { throw "Missing $Key" }
    $makeItem.Invoke(@($prefabs[$Key],[Microsoft.Xna.Framework.Vector2]::Zero,$null,[uint16]0,$true))
}
# Headless character with native hand and storage slots. No world, network or save is opened.
function New-TestActor {
    $ct=Get-NativeType Character
    $actor=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($ct)
    $x=[Xml.Linq.XElement]::Parse('<inventory slots="RightHand,LeftHand,Any,Any,Any,Any" accessiblewhenalive="true" accessiblebyowner="true"/>')
    $xml=(Get-NativeType ContentXElement).GetConstructors($instance)[0].Invoke(@($package,$x))
    $ci=(Get-NativeType CharacterInventory).GetConstructors($instance)[0].Invoke(@($xml,$actor,$false))
    $ct.GetField('<Inventory>k__BackingField',$instance).SetValue($actor,$ci)
    $healthType=Get-NativeType CharacterHealth
    $health=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($healthType)
    foreach ($field in $healthType.GetFields($instance)) {
        if ($field.FieldType.FullName -match "^System.Collections.Generic.(List|Dictionary|HashSet)") { $field.SetValue($health,[Activator]::CreateInstance($field.FieldType)) }
    }
    $healthType.GetField("Character",$instance).SetValue($health,$actor)
    $healthType.GetField("stunAffliction",$instance).SetValue($health,[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject((Get-NativeType Affliction)))
    $ct.GetField('<CharacterHealth>k__BackingField',$instance).SetValue($actor,$health)
    $healthType.GetField('vitality',$instance).SetValue($health,[float]99)
    $actor
}
function Set-TestSlot($Actor,[int]$Index,$Item) {
    $slots=(Get-NativeType Inventory).GetField('slots',$instance).GetValue($Actor.Inventory)
    $slots[$Index].Add($Item)
    $Item.ParentInventory=$Actor.Inventory
}
