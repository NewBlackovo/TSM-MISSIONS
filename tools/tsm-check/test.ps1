#Requires -Version 7.2
param([Parameter(Mandatory)][string]$Game,[Parameter(Mandatory)][string]$LuaCs,
      [Parameter(Mandatory)][string]$Mod,[string]$Scripts=$Mod)
$ErrorActionPreference='Stop'
$Scripts=(Resolve-Path -LiteralPath $Scripts).Path
. "$PSScriptRoot/inventory.ps1" -Game $Game -Mod $Mod
foreach ($name in 'MonoMod.Utils','MonoMod.Backports','0Harmony') { $null=[Reflection.Assembly]::LoadFrom("$game/$name.dll") }
$null=[Reflection.Assembly]::LoadFrom("$LuaCs/Windows/Server/MoonSharp.Interpreter.dll")
$plugin=[Reflection.Assembly]::LoadFrom("$LuaCs/Windows/Server/LuaCsForBarotraumaPluginServer.dll")
[Barotrauma.LuaConverters]::new($null).RegisterLuaConverters()
[MoonSharp.Interpreter.UserData]::RegistrationPolicy=[MoonSharp.Interpreter.Interop.InteropRegistrationPolicy]::Automatic
$ptable=$plugin.GetType('Barotrauma.LuaCs.LuaPatcherService+ParameterTable',$true).GetConstructors()[0]
$desc=[MoonSharp.Interpreter.UserData]::RegisterType((Get-NativeType Item),[MoonSharp.Interpreter.InteropAccessMode]::Default,$null)
function New-ReloadScript([bool]$Server,[bool]$NoBridge) {
    $l=[MoonSharp.Interpreter.Script]::new()
    $desc.AddDynValue("GetComponentString",$l.DoString("return function() return nil end"))
    $l.Globals['SERVER']=$Server
    $l.Globals['noBridge']=$NoBridge
    $l.Globals.Set('Entity',[MoonSharp.Interpreter.UserData]::CreateStatic((Get-NativeType Entity)))
    $l.Globals['broadcast']=[Barotrauma.Networking.ReadWriteMessage]::new()
    $null=$l.DoString("sources={}")
    $sources=$l.Globals.Get("sources").Table
    foreach ($n in 'Reload/core','Reload/profiles','Reload/crewprofiles','Runtime/loader','Modules/tsm_reload') {
        $file="/Lua/$n.lua"
        $sources.Set($file,$l.LoadString([IO.File]::ReadAllText("$Scripts$file"),$null,$n))
    }
    $null=$l.DoString([IO.File]::ReadAllText("$PSScriptRoot/fixture.lua"),$null,'fixture')
    $null=$l.Call($l.LoadString([IO.File]::ReadAllText("$Scripts/Lua/Autorun/tsm_reload.lua"),$null,'reload'),[object[]]@(''))
    $l
}
$local=New-ReloadScript $false $false
$serverScript=New-ReloadScript $true $false
$plain=New-ReloadScript $false $true
$plainServer=New-ReloadScript $true $true
$clientType=Get-NativeType Networking.Client
$tests=0
foreach ($key in $guns) {
    $four=$key -in $guns[0..2]
    $round=if ($four) { 'tsm_shotgunammo_4' } else { 'tsm_12_ld' }
    $modes=@('slot','icon','stack','stored','auto','removed','wrong','broken','network','plain','single','foreign','unanswered')
    if ($key -in 'tsm_ksg','tsm_lm_dp12') { $modes+='tube' } else { $modes+='full' }
    $modes+=@($prefabs.Keys | Where-Object { $_ -notin $guns -and $_ -ne $round -and ($_ -like 'tsm_shotgunammo_4*') -eq $four } | Sort-Object)
    foreach ($mode in $modes) {
        $variant=$mode -like 'tsm_*'
        $net=$variant -or $mode -in 'network','plain','single','foreign'
        $sender=if ($mode -eq 'plain') { $plain } else { $local }
        $receiver=if ($mode -eq 'plain') { $plainServer } else { $serverScript }
        $actor=New-TestActor
        $gun=New-TestItem $key
        $index=if ($mode -eq 'stored') { 2 } else { 0 }
        Set-TestSlot $actor $index $gun
        $kind=if ($variant) { $mode } elseif ($mode -ne 'wrong') { $round } elseif ($four) { 'tsm_12_ld' } else { 'tsm_shotgunammo_4' }
        $shell=New-TestItem $kind
        Set-TestSlot $actor 3 $shell
        $other=$null
        if ($mode -in 'stack','network','plain') {
            $other=New-TestItem $round
            Set-TestSlot $actor 3 $other
        }
        if ($mode -eq 'full') {
            $inv=$gun.OwnInventory
            $count=[Math]::Min($inv.Container.GetMaxStackSize(0),$shell.Prefab.GetMaxStackSize($inv))
            for ($i=0;$i -lt $count;$i++) {
                if (!$inv.TryPutItem((New-TestItem $round),0,$false,$false,$null,$false,$false,$false,$false,$false)) { throw "cannot fill $key" }
            }
        }
        $d=[Collections.Generic.Dictionary[string,object]]::new()
        $d.Add('user',$actor)
        $d.Add('index',$index)
        $d.Add('i',[int]($mode -eq 'tube'))
        $d.Add('item',$shell)
        $d.Add('triggerOnInsertedEffects',$true)
        $p=$ptable.Invoke(@($d))
        if ($net) {
            $packet=[Barotrauma.Networking.WriteOnlyMessage]::new()
            $sender.Globals['packet']=$packet
            $client=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($clientType)
            $player=if ($mode -eq 'foreign') { New-TestActor } else { $actor }
            $clientType.GetField('character',$instance).SetValue($client,$player)
            $clientType.GetField('SessionId',$instance).SetValue($client,[byte](1+$tests))
            $receiver.Globals['client']=$client
        }
        try {
            $action=if ($net) { 'network' } else { $mode }
            $ok=$sender.Call($sender.Globals.Get('check'),[object[]]@($action,$gun,$p,$other)).Boolean
            if ($net) {
                $bits=if ($other) { 64 } else { 48 }
                if ($packet.BitPosition -ne $bits) { throw 'Invalid request length' }
                $action=if ($mode -eq 'foreign') { 'foreign' } else { 'server' }
                $receiver.Globals['packet']=(Get-NativeType Networking.ReadOnlyMessage).GetConstructors()[0].Invoke(@($packet.Buffer,$false,0,$packet.LengthBytes,$null))
                $ok=$ok -and $receiver.Call($receiver.Globals.Get('check'),[object[]]@($action,$gun,$p,$other)).Boolean
            }
            if (!$ok) { throw 'check failed' }
            $tests++
        } catch {
            Write-Host "$key $mode $($_.Exception.InnerException.DecoratedMessage)"
            throw
        }
    }
    "$key OK"
}
"$tests reload checks passed"
. "$PSScriptRoot/magazines.ps1"
