#Requires -Version 7.2
# Run each side in a separate pwsh process. Use an isolated copy of the game.
param([Parameter(Mandatory)][string]$Game,[Parameter(Mandatory)][string]$LuaCs,
      [Parameter(Mandatory)][string]$Mod,[Parameter(Mandatory)][string]$Assemblies,
      [Parameter(Mandatory)][ValidateSet('Client','Server')][string]$Side,[string]$Scripts=$Mod)
$ErrorActionPreference='Stop'
$modRoot=(Resolve-Path -LiteralPath $Scripts).Path
$testAsm=(Resolve-Path -LiteralPath $Assemblies).Path
$lc=(Resolve-Path -LiteralPath $LuaCs).Path
. "$PSScriptRoot/inventory.ps1" -Game $game -Mod $mod -ClientFixture:($Side -eq 'Client') -SkipGuns
foreach ($lib in 'MonoMod.Utils','MonoMod.Backports','MonoMod.Core','MonoMod.ILHelpers','MonoMod.Iced','0Harmony') {
    if (Test-Path "$game/$lib.dll") { $null=[Reflection.Assembly]::LoadFrom("$game/$lib.dll") }
}
$null=[Reflection.Assembly]::LoadFrom("$lc/Windows/$Side/LuaCsForBarotraumaPlugin$Side.dll")
$patch=[Reflection.Assembly]::LoadFrom("$testAsm/$Side.dll")
$plugins=@($patch.GetTypes() | Where-Object {$_.GetInterfaces().Name -contains 'IAssemblyPlugin'})
if ($plugins.Count -ne 1 -or $plugins[0].Name -ne 'TsmPlugin') {throw 'Expected one TSM entry point'}
$prefabType=Get-NativeType ItemPrefab
$files=@{
 'items/suit/suit.xml'=@('tsm_rap_suit','tsm_rz_3a')
 'items/misc/videoscreen.xml'=@('set_videoscreen')
 'TSMQuartermaster/Terminal.xml'=@('tsmqm_terminal')
 'items/fogveil/FogVeil.xml'=@('tsm_radiation_zone')
}
$withCards=Test-Path -LiteralPath "$modRoot/CSharp/Shared/TsmTransmogWearable.cs"
if ($withCards) {
    $files += @{
        'npc/chris/chris_items.xml'=@('tsm_chris')
        'npc/hxl/hxl_items.xml'=@('tsm_hxl')
        'npc/lerentine/lerentine_items.xml'=@('tsm_lerentine')
        'npc/linheyin/lin_items.xml'=@('tsm_lin')
        'npc/mark/mark_items.xml'=@('tsm_mark')
        'npc/pifu/pifu.xml'=@('tsm_pifu')
        'npc/suger/suger_items.xml'=@('tsm_suger')
        'npc/yan/yan_items.xml'=@('tsm_yan')
        'npc/youmu/youmu_items.xml'=@('tsm_youmu')
    }
}
foreach($rel in $files.Keys){
    $native=(Get-NativeType ItemFile).GetConstructors($instance)[0].Invoke(@($package,$pathType::FromRaw($package,"$mod/$rel")))
    foreach($entry in ([Xml.Linq.XElement]::Load("$modRoot/$rel")).Elements()){
        $key=$entry.Attribute('identifier').Value
        if ($key -notin $files[$rel]) {continue}
        $xml=(Get-NativeType ContentXElement).GetConstructors($instance)[0].Invoke(@($package,$entry.psobject.BaseObject))
        $prefab=$prefabType.GetConstructors($instance)[0].Invoke(@($xml,$native))
        $prefabType::Prefabs.Add($prefab,$false)
        $prefabs[$key]=$prefab
    }
}
$readOffers=$patch.GetType('TSM.Quartermaster.Requisition',$true).GetMethod('OfferElements',$static)
$count=@($readOffers.Invoke($null,@($prefabs['tsmqm_terminal']))).Count
$source=([xml](Get-Content "$modRoot/TSMQuartermaster/Terminal.xml" -Raw)).SelectNodes('//TSMTerminalOffer').Count
if (!$count -or $count -ne $source) {throw "Offers $count, expected $source"}
Write-Output "Offers $count"
$baseline=@{}
$expected=@{tsm_rz_3a='TsmScalingWearable';tsm_rap_suit='TsmScalingWearable'; set_videoscreen='VideoScreenComponent';tsmqm_terminal='TSMTerminal';tsm_radiation_zone='FogZoneComponent'}
$cards='tsm_chris','tsm_hxl','tsm_lerentine','tsm_lin','tsm_mark','tsm_pifu','tsm_suger','tsm_yan','tsm_youmu'
if ($withCards) { foreach ($key in $cards) { $expected[$key]='TsmTransmogWearable' } }
foreach ($enabled in $false,$true,$false,$true,$false) {
    if ($enabled) {
        $bridge=[Activator]::CreateInstance($patch.GetType('TSM.Runtime.TsmPlugin',$true))
        $bridge.PreInitPatching()
        $bridge.PreInitPatching()
        $hostState=$bridge.GetType().GetField('host',$instance).GetValue($bridge)
        if ($hostState.Failures) {throw "Preparation failed: $($hostState.Failures)"}
        # Exercise the native save loader and check the input document is unchanged.
        foreach ($xmlText in @(
            '<Item ID="0" name="test" identifier="set_videoscreen" rect="0,0,100,100"><VideoScreenComponent ShowVideo="false" IsPaused="true" AudioVolume="0.3" /></Item>',
            '<Item ID="0" name="test" identifier="tsm_rz_3a" rect="0,0,100,100"><TsmScalingWearable ScaleMultiplier="1.4" /></Item>'
        )) {
            $legacy=[Xml.Linq.XElement]::Parse($xmlText)
            $sourceXml=$legacy.ToString()
            $xml=(Get-NativeType ContentXElement).GetConstructors($instance)[0].Invoke(@($package,$legacy.psobject.BaseObject))
            $remap=(Get-NativeType IdRemap).GetConstructors($instance)[0].Invoke(@($null,0))
            $saved=(Get-NativeType Item)::Load($xml,$null,$remap,$false,$false)
            if (!$saved -or $legacy.ToString() -ne $sourceXml) {throw 'Save input was changed'}
            if ($xmlText.Contains('set_videoscreen')) {
                $video=$saved.Components | Where-Object { $_.GetType().Name -eq 'VideoScreenComponent' }
                if (!$video -or $video.ShowVideo -or !$video.IsPaused -or [math]::Abs($video.AudioVolume - 0.3) -gt 0.0001) {throw 'Screen state lost'}
                if ($Side -eq 'Client') {
                    $sync=$patch.GetType('TSM.Runtime.ScreenSync',$true)
                    $sync.GetField('enabled',$static).SetValue($null,$true)
                    $receive=$sync.GetMethod('Receive',$static)
                    foreach ($bits in 0,1,2,3,255,-1) {
                        $message=[Barotrauma.Networking.ReadWriteMessage]::new()
                        $message.WriteUInt16($saved.ID)
                        if ($bits -ge 0) {$message.WriteByte([byte]$bits)}
                        $message.BitPosition=0
                        $receive.Invoke($null,@($message))
                        $expect=if ($bits -in 0,1,2,3) {$bits} else {3}
                        if ([int]$video.ShowVideo + 2*[int]$video.IsPaused -ne $expect) {throw "Bad screen packet $bits"}
                    }
                }
            } else {
                $wear=$saved.GetComponent[Barotrauma.Items.Components.Wearable]()
                if (!$wear -or [math]::Abs($wear.ScaleMultiplier - 1.4) -gt 0.0001) {throw 'Saved scale lost'}
            }
        }
    }
    foreach ($key in $expected.Keys) {
        $item=New-TestItem $key
        $types=@($item.Components|ForEach-Object {$_.GetType().Name})
        $shape=($item.Components |ForEach-Object { $_.Name+'='+($_.GetType().GetInterfaces().Name -contains 'IServerSerializable') }) -join ','
        if (!$baseline.ContainsKey($key)) {$baseline[$key]=$shape}
        Write-Output "$enabled $key $types $shape"
        if ($baseline[$key] -ne $shape -or ($types -contains $expected[$key]) -ne $enabled) {throw "Unstable component $key"}
        if ($key -like 'tsm_*suit' -or $key -eq 'tsm_rz_3a'){
            $wear=$item.GetComponent[Barotrauma.Items.Components.Wearable]()
            if (!$wear -or !$item.OwnInventory) {throw 'Missing wearable or inventory'}
            $factor=if ($key -eq 'tsm_rap_suit') {1.05} else {1.2}
            if ($enabled -and [math]::Abs($wear.ScaleMultiplier - $factor) -gt 0.0001) {throw "Scale $key"}
        }
    }
    if ($enabled -and $withCards) { . "$PSScriptRoot/cards.ps1" }
    if($enabled){$bridge.Dispose(); $bridge.Dispose(); if ($hostState.Failures) {throw "Shutdown failed: $($hostState.Failures)"}}
}
if ($cardLayoutFixture) { $cardLayoutFixture.UnpatchSelf() }
'PASS'
