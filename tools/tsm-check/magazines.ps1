# Sourced after the loose-shell matrix. Limit registrations to this fixture.
$cases=@{
    'tsm_lm_m4'=@('lm_556_mag','lm_556kr_mag','lm_556kr_drum')
    'tsm_fkj_ak74'=@('fkj_545_mag','fkj_545_krmag')
    'tsm_glock18_pistols'=@('tsm_9_mag','tsm_9_drum')
    'tsm_p90'=@('tsm_57_smgmag')
    'tsm_fkj_aa12'=@('tsm_shotgun_mag','tsm_shotgun_drum')
}
$wanted=@($cases.Keys)+@($cases.Values|ForEach-Object { $_ })
foreach ($name in 'bullet.xml','其他/shotgun.xml','其他/pistols.xml','木卫二联盟/coalition_weapons.xml','反抗军/separatists_weapons.xml') {
    $path="$mod/items/weapons/$name"
    $native=(Get-NativeType ItemFile).GetConstructors($instance)[0].Invoke(@($package,$pathType::FromRaw($package,$path)))
    foreach ($entry in ([Xml.Linq.XElement]::Load($path)).Elements()) {
        $key=$entry.Attribute('identifier').Value
        if ($key -notin $wanted -or $prefabs.ContainsKey($key)) { continue }
        $xml=(Get-NativeType ContentXElement).GetConstructors($instance)[0].Invoke(@($package,$entry.psobject.BaseObject))
        $prefab=$prefabType.GetConstructors($instance)[0].Invoke(@($xml,$native))
        $prefabType::Prefabs.Add($prefab,$false)
        $prefabs[$key]=$prefab
    }
}
$magChecks=0
foreach ($key in $cases.Keys) {
    foreach ($kind in $cases[$key]) {
        foreach ($mode in 'stored','world','held','silent','handoff','remove','preload','network') {
            $gun=New-TestItem $key
            $ammo=New-TestItem $kind
            $actor=New-TestActor
            $runner=if ($mode -in 'network','world','silent','remove') { $serverScript } else { $local }
            if ($mode -ne 'world') {
                $slot=if ($mode -in 'held','handoff') {0} else {2}
                Set-TestSlot $actor $slot $gun
            }
            if ($mode -eq 'network') {
                $client=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($clientType)
                $clientType.GetField('character',$instance).SetValue($client,$actor)
                $clientType.GetField('SessionId',$instance).SetValue($client,[byte]($magChecks+1))
                $runner.Globals['client']=$client
                $wire=[Barotrauma.Networking.ReadWriteMessage]::new()
                $runner.Globals['broadcast']=$wire
            }
            try {
                $ok=$runner.Call($runner.Globals.Get('magazineCheck'),[object[]]@($mode,$gun,$ammo,$actor)).Boolean
                if ($mode -in 'handoff','stored') {
                    $next=if ($mode -eq 'stored') { $actor } else { New-TestActor }
                    Set-TestSlot $next 0 $gun
                    $ok=$ok -and $runner.Call($runner.Globals.Get('finishHandoff'),[object[]]@($gun,$ammo,$next)).Boolean
                } elseif ($mode -eq 'network') {
                    $local.Globals['packet']=(Get-NativeType Networking.ReadOnlyMessage).GetConstructors()[0].Invoke(@($wire.Buffer,$false,0,$wire.LengthBytes,$null))
                    $ok=$ok -and $local.Call($local.Globals.Get('magazineCheck'),[object[]]@('snapshot',$gun,$ammo,$actor)).Boolean
                    $null=$runner.DoString('TSM_LuaReload.engine:clear()')
                }
                if (!$ok) { throw 'magazine check failed' }
                $magChecks++
            } catch {
                Write-Host "$key $kind $mode $($_.Exception.InnerException.DecoratedMessage)"
                throw
            }
        }
    }
}
"$magChecks detachable magazine checks passed"
