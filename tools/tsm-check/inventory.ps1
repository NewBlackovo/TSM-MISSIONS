#Requires -Version 7.2
param([Parameter(Mandatory)][string]$Game,[Parameter(Mandatory)][string]$Mod,[switch]$ClientFixture,[switch]$SkipGuns)
$ErrorActionPreference='Stop'
$game=(Resolve-Path -LiteralPath $Game).Path
$mod=(Resolve-Path -LiteralPath $Mod).Path
if ($ClientFixture) {
    [Environment]::CurrentDirectory = $game
    Set-Location -LiteralPath $game
    $null = [Reflection.Assembly]::LoadFrom("$game/XNATypes.dll")
    $physics = [Reflection.Assembly]::LoadFrom("$game/Farseer.NetStandard.dll")
    $null = [Reflection.Assembly]::LoadFrom("$game/MonoGame.Framework.Windows.NetStandard.dll")
    $base = [Reflection.Assembly]::LoadFrom("$game/Barotrauma.dll")
    $static = [Reflection.BindingFlags]'Static,Public,NonPublic'
    $instance = [Reflection.BindingFlags]'Instance,Public,NonPublic'
    function Get-NativeType([string]$name) { $base.GetType("Barotrauma.$name",$true) }
    $main = Get-NativeType GameMain
    $worldType = $physics.GetType('FarseerPhysics.Dynamics.World')
    $main.GetProperty("World",$static).SetValue($null,[Activator]::CreateInstance($worldType))
    $main.GetProperty("MainThread",$static).SetValue($null,[Threading.Thread]::CurrentThread)
    # Provide the game graphics service and native content manager, without starting
    # a game window, audio device, platform services or network. All objects are local.
    $pr=[Microsoft.Xna.Framework.Graphics.PresentationParameters]::new()
    $adapter=[Microsoft.Xna.Framework.Graphics.GraphicsAdapter]::DefaultAdapter
    $device = [Microsoft.Xna.Framework.Graphics.GraphicsDevice]::new($adapter,'HiDef',$pr)
    (Get-NativeType TextureLoader).GetMethod('Init',$static).Invoke($null,@($device,$false))
    $main.GetProperty('GraphicsWidth',$static).SetValue($null,1280)
    $main.GetProperty('GraphicsHeight',$static).SetValue($null,720)

    $inst = [System.Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($main)
    [GC]::SuppressFinalize($inst)
    $main.GetProperty('Instance',$static).SetValue($null,$inst)
    $graphicsManager=[System.Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([Microsoft.Xna.Framework.GraphicsDeviceManager])
    [GC]::SuppressFinalize($graphicsManager)
    $graphicsManager.GetType().GetField('_graphicsDevice',$instance).SetValue($graphicsManager,$device)
    $main.GetProperty('GraphicsDeviceManager',$static).SetValue($null,$graphicsManager)
    [Microsoft.Xna.Framework.Game].GetField('_graphicsDeviceService',$instance).SetValue($inst,$graphicsManager)
    $audio = [System.Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject((Get-NativeType Sounds.SoundManager))
    [GC]::SuppressFinalize($audio)
    $audio.GetType().GetProperty('Disabled',$instance).SetValue($audio,$true)
    $main.GetField('SoundManager',$static).SetValue($null,$audio)
    $services=[Microsoft.Xna.Framework.GameServiceContainer]::new()
    $services.AddService([Microsoft.Xna.Framework.Graphics.IGraphicsDeviceService],$graphicsManager)
    [Microsoft.Xna.Framework.Game].GetField('_services',$instance).SetValue($inst,$services)
    $cm=[Microsoft.Xna.Framework.Content.ContentManager]::new($services,"$game/Content")
    [Microsoft.Xna.Framework.Game].GetField('_content',$instance).SetValue($inst,$cm)
    $screen=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject((Get-NativeType GameScreen))
    [GC]::SuppressFinalize($screen)
    (Get-NativeType Screen).GetField('<Selected>k__BackingField',$static).SetValue($null,$screen)
    $lcType=Get-NativeType 'Lights.LightManager'
    $light=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($lcType)
    [GC]::SuppressFinalize($light)
    $field=$lcType.GetField('lights',$instance)
    $field.SetValue($light,[Activator]::CreateInstance($field.FieldType))
    $main.GetField('LightManager',$static).SetValue($null,$light)
    $indicator=(Get-NativeType Inventory).GetField('DraggableIndicator',$static)
    $sprite=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($indicator.FieldType)
    [GC]::SuppressFinalize($sprite)
    $indicator.SetValue($null,$sprite)
} else {
    $null=[Reflection.Assembly]::LoadFrom("$game/XNATypes.dll")
    $physics=[Reflection.Assembly]::LoadFrom("$game/Farseer.NetStandard.dll")
    $base=[Reflection.Assembly]::LoadFrom("$game/DedicatedServer.dll")
    $instance=[Reflection.BindingFlags]'Public,NonPublic,Instance'
    $static=[Reflection.BindingFlags]'Public,NonPublic,Static'
    function Get-NativeType([string]$Name) { $base.GetType("Barotrauma.$Name",$true) }
    (Get-NativeType 'GameMain').GetProperty('World',$static).SetValue($null,[Activator]::CreateInstance($physics.GetType('FarseerPhysics.Dynamics.World',$true)))
}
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
if (!$SkipGuns) {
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
}
$makeItem=(Get-NativeType Item).GetConstructors($instance).Where({$_.GetParameters()[0].ParameterType.Name -eq 'ItemPrefab'})[0]
function New-TestItem([string]$Key) {
    if (!$prefabs[$Key]) { throw "Missing $Key" }
    $makeItem.Invoke(@($prefabs[$Key],[Microsoft.Xna.Framework.Vector2]::Zero,$null,[uint16]0,$true))
}
# Headless character with native hand and storage slots. No world, network or save is opened.
function New-TestActor([switch]$WithCard, [switch]$Bot) {
    $ct=Get-NativeType Character
    $actorType=if ($Bot) {Get-NativeType AICharacter} else {$ct}
    $actor=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($actorType)
    if ($Bot) {
        $ai=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject((Get-NativeType HumanAIController))
        $ai.Enabled=$true
        $actorType.GetField('aiController',$instance).SetValue($actor,$ai)
        if (!$actor.IsBot -or $actor.IsPlayer) {throw 'Expected an active human AI'}
    }
    $x=[Xml.Linq.XElement]::Parse('<inventory slots="RightHand,LeftHand,Any,Any,Any,Any" accessiblewhenalive="true" accessiblebyowner="true"/>')
    if ($WithCard) { $x.SetAttributeValue("slots","RightHand,LeftHand,Card,Any,Any,Any") }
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
