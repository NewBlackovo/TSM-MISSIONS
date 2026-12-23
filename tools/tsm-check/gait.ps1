#Requires -Version 7.2
# Use an isolated server folder. Samples forced horizontal modes without terrain, AI or network.
param([Parameter(Mandatory)][string]$Game,[Parameter(Mandatory)][string]$Mod,
      [Parameter(Mandatory)][string]$OutputDirectory,[string]$Assemblies,[string]$LuaCs,
      [ValidateSet('Eyichimeras','Eyimudraptor','wendigo')][string]$Species='Eyichimeras', [switch]$Attacks, [ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$Label='eyi',[switch]$Hits, [switch]$Sever)
$ErrorActionPreference='Stop'
if ($Assemblies) {
    $Assemblies=(Resolve-Path -LiteralPath $Assemblies).Path
    $LuaCs=(Resolve-Path -LiteralPath $LuaCs).Path
}
if ($Hits -and (!$Assemblies -or !$Attacks)) { throw 'Hit checks require -Attacks, -Assemblies and -LuaCs' }
$game=(Resolve-Path -LiteralPath $Game).Path
$src=(Resolve-Path -LiteralPath $Mod).Path
$lab=(Resolve-Path -LiteralPath $OutputDirectory).Path
[Threading.Thread]::CurrentThread.CurrentCulture=[Globalization.CultureInfo]::InvariantCulture
[Environment]::CurrentDirectory = $game
Set-Location -LiteralPath $game
$null = [Reflection.Assembly]::LoadFrom("$game/XNATypes.dll")
$physics = [Reflection.Assembly]::LoadFrom("$game/Farseer.NetStandard.dll")
$base = [Reflection.Assembly]::LoadFrom("$game/DedicatedServer.dll")
$static = [Reflection.BindingFlags]'Static,Public,NonPublic'
$instance = [Reflection.BindingFlags]'Instance,Public,NonPublic'
function Get-TestType([string]$name) { $base.GetType("Barotrauma.$name",$true) }
$main = Get-TestType GameMain
$worldType = $physics.GetType('FarseerPhysics.Dynamics.World')
$main.GetProperty("World",$static).SetValue($null,[Activator]::CreateInstance($worldType))
$main.GetProperty("MainThread",$static).SetValue($null,[Threading.Thread]::CurrentThread)
$settings = Get-TestType GameSettings
$configField = $settings.GetField('currentConfig',$static)
$cfg = $configField.FieldType.GetMethod('GetDefault',$static).Invoke($null,@())
$configField.SetValue($null,$cfg)
$manager = Get-TestType ContentPackageManager
$enabled = Get-TestType 'ContentPackageManager+EnabledPackages'
$type = Get-TestType RegularPackage
(Get-TestType CoreEntityPrefab).GetMethod("InitCorePrefabs",$static).Invoke($null,@())
(Get-TestType GameModePreset).GetMethod("Init",$static).Invoke($null,@())
$manager.GetMethod('LoadVanillaFileList',$static).Invoke($null,@())
$vanilla = $manager::VanillaCorePackage
"Vanilla: $($vanilla.Name)"
$enabled.GetMethod("SetCore",$static).Invoke($null,(,$vanilla))
"Core loaded: $($enabled::Core.Name)"
$manifest="$src/filelist.xml"
$package=$type.GetConstructors($instance)[0].Invoke(@([xml.linq.xdocument]::Load($manifest),$manifest))
$pathType=Get-TestType 'ContentPath'
$native=(Get-TestType CharacterFile).GetConstructors($instance)[0].Invoke(@($package,$pathType::FromRaw($package,"$src/Characters/eyi/$Species/$Species.xml")))
$native.LoadFile()
(Get-TestType AfflictionPrefab).GetMethod('LoadAllEffectsAndTreatmentSuitabilities',$static).Invoke($null,@())
$ct=Get-TestType Character
$make=$ct.GetMethods($static)|Where-Object {$_.Name -eq 'Create' -and $_.GetParameters()[0].ParameterType -eq [string]}|Select-Object -First 1
function New-Body([string]$species,[bool]$hasAi=$false){
 $make.Invoke($null,@($species,[Microsoft.Xna.Framework.Vector2]::new(0,1000),'tsm-measure',$null,[uint16]0,$false,$hasAi,$false,$null,$true,$false,$false))
}
$world=$main::World
if ($Species -eq 'wendigo') {
    if (!$Assemblies -or !$LuaCs -or $Sever) { throw 'Wendigo needs -Assemblies and -LuaCs without -Sever' }
    . "$PSScriptRoot/wendigo.ps1"
    return
}
if ($Sever) {
    if ($Species -ne 'Eyichimeras' -or $Attacks -or $Hits) { throw 'Run -Sever separately for Eyichimeras' }
    . "$PSScriptRoot/sever.ps1"
    return
}

$animType=Get-TestType AnimationType
$rag=Get-TestType Ragdoll
$dt=[single](1/60)
if ($Assemblies) {
    foreach($lib in 'MonoMod.Utils','MonoMod.Backports','MonoMod.Core','MonoMod.ILHelpers','MonoMod.Iced','0Harmony'){
        if(Test-Path "$game/$lib.dll"){$null=[Reflection.Assembly]::LoadFrom("$game/$lib.dll")}
    }
    $null=[Reflection.Assembly]::LoadFrom("$LuaCs/Windows/Server/LuaCsForBarotraumaPluginServer.dll")
    $patch=[Reflection.Assembly]::LoadFrom("$Assemblies/Server.dll")
    $plugin=[Activator]::CreateInstance($patch.GetType('TSM.Runtime.EyiCombat',$true))
    # Headless server has no KarmaManager. Leave damage, line of sight, cooldowns and physics intact.
    Add-Type 'public static class OfflineKarmaFixture { public static bool Skip() => false; }'
    $fixture=[HarmonyLib.Harmony]::new('tsm.offline.karma')
    $skip=[HarmonyLib.HarmonyMethod]::new([OfflineKarmaFixture].GetMethod('Skip'))
    $null=$fixture.Patch($ct.GetMethod('OnAttackedProjSpecific',$instance),$skip)
    $plugin.PreInitPatching()
}
function Measure-Gait([string]$species,[string]$mode,[string]$label,[int]$strike=-1){
    $time=(Get-TestType Timing).GetField('TotalTime',$static)
    $time.SetValue($null,[double]0)
    $a=(New-Body $species).AnimController
    $time.SetValue($null,[double]0.2) # Past animation startup, before the network event interval.
    $water=$mode -like 'Swim*'
    $p=$a.($mode+'Params')
    if ($a.Limbs.Length -ne $limbCount) { throw "Unexpected rig for $species" }
    if ([math]::Abs($p.MovementSpeed - $speeds[$mode]) -gt 0.0001) { throw "Changed travel speed for $mode" }
    $a.ForceSelectAnimationType=[enum]::Parse($animType,$mode)
    $a.TargetMovement=[Microsoft.Xna.Framework.Vector2]::new($p.MovementSpeed,0)
    $rag.GetField('onGround',$instance).SetValue($a,!$water)
    $rag.GetField('inWater',$instance).SetValue($a,$water)
    $stepName=if($water){'UpdateSineAnim'}else{'UpdateWalkAnim'}
    if ($Assemblies) {
        $stepName='UpdateAnim'
        $a.forceStanding=!$water
    }
    $step=$a.GetType().GetMethod($stepName,$instance)
    $reset=$a.GetType().GetMethod('ResetPullJoints',$instance)
    $world.Gravity=[Microsoft.Xna.Framework.Vector2]::new(0,$(if($water){0}else{-9.81}))
    $a.Collider.FarseerBody.IgnoreGravity=$true
    $a.Collider.Enabled=$true
    $a.Collider.FarseerBody.Awake=$true
    $a.Collider.FarseerBody.FixedRotation=!$water
    $pos=[Microsoft.Xna.Framework.Vector2]::new(10,10)
    $a.SetPosition($pos,$false,$true,$true,$false)
    $floorY=$a.Collider.SimPosition.Y-$a.Collider.Radius-$a.Collider.Height/2-$a.ColliderHeightFromFloor

    "Start $mode main $($a.MainLimb.SimPosition) at $($a.Collider.SimPosition), floor $floorY $($a.Dir), worldBodies=$($world.BodyList.Count), params=$($a.CurrentAnimationParams.AnimationType) vel=$($a.TargetMovement)"
    $rows=[Collections.Generic.List[string]]::new()
    $rows.Add("frame,id,x,y,angle,vx,vy,phase,cx,cy,tx,ty")
    if ($strike -ge 0) {
        $attacker=$a.Limbs[$strike]
        "Limb $strike id $($attacker.Params.ID) $($attacker.Name) $($attacker.attack.ApplyForceOnLimbs) f $($attacker.attack.Force) dur $($attacker.attack.Duration) vel $($p.CycleSpeed)"
        if (!$attacker.attack) { throw "Missing attack $strike" }
        $attackFrames=[math]::Ceiling([single]$attacker.attack.Duration/$dt)
        $action=$attacker.GetType().GetMethod('UpdateAttack',$instance)
        $attackArgs=[object[]]@($dt,$pos,$null,$null,[single]-1,$null)
    }
    $target=$null
    $willThrow=$strike -eq 10 -and $Assemblies
    $held=$released=$false
    $hitFrame=-1
    $maxAngle=$maxAnkle=$maxSpeed=0
    $peak=10
    $victim=[Collections.Generic.List[string]]::new()
    $victim.Add('frame,x,y,held')
    $args1=[object[]]@($dt)
    for($i=0;$i -lt 300;$i++){
        if ($strike -eq 7 -and $Assemblies -and $i -gt 100) {
            $airborne=$a.Collider.SimPosition.Y -gt 10.10
            $rag.GetField('onGround',$instance).SetValue($a,!$airborne)
            $a.Collider.FarseerBody.IgnoreGravity=!$airborne
            if (!$airborne -and $a.Collider.LinearVelocity.Y -lt 0) {
                $a.Collider.LinearVelocity=[Microsoft.Xna.Framework.Vector2]::new($p.MovementSpeed,0)
            }
        } elseif (!$water) {
            $a.Collider.LinearVelocity=[Microsoft.Xna.Framework.Vector2]::new($p.MovementSpeed,0)
        }
        # For explicit hit checks put an unarmored target at contact distance.
        if (($willThrow -or $Hits) -and $i -eq 100) {
            $target=New-Body 'human'
            foreach ($part in $target.AnimController.Limbs) { $part.body.FarseerBody.IgnoreGravity=$true }
            $target.AnimController.SetPosition(($attacker.SimPosition+[Microsoft.Xna.Framework.Vector2]::new(.57,.15)),$false,$true,$true,$false)
            $attackArgs[2]=$target
            $attackArgs[5]=$target.AnimController.MainLimb
        }
        if ($strike -ge 0 -and $i -eq 100) {
            $attackArgs[1]=$attacker.SimPosition+[Microsoft.Xna.Framework.Vector2]::new($attacker.attack.Range/100,0.15)
        }
        if ($strike -ge 0 -and $i -ge 100 -and $i -lt 100+$attackFrames -and ($i -eq 100 -or $attacker.attack.IsRunning)) {
            if ($target) {
                if ($Hits -and !$willThrow) {
                    $target.AnimController.SetPosition(($attacker.SimPosition+[Microsoft.Xna.Framework.Vector2]::new(.45,.1)),$false,$true,$true,$false)
                }
                $attackArgs[1]=$target.AnimController.MainLimb.SimPosition
            }
            $hit=$action.Invoke($attacker,$attackArgs)
            if ($hit) {
                if ($hitFrame -ne -1 -or $attackArgs[3].Damage -le 0) {throw "Invalid hit $strike"}
                $hitFrame=$i
                "HIT $strike frame $i damage $($attackArgs[3].Damage)"
            }
        }
        if($reset){$reset.Invoke($a,(,$null))}
        $step.Invoke($a,$args1)
        if ($willThrow -and $target -and $i -le 170) {
            $active=$patch.GetType('TSM.Runtime.EyiCombat').GetField('actions',$static).GetValue($null)
            $motion=$null
            $ok=$active.TryGetValue($a.Character,[ref]$motion)
            $core=$target.AnimController.MainLimb
            $grip=$ok -and $null -ne $motion.Held
            if ($grip) {
                if ($released) {throw 'Repeated grab'}
                $held=$true
            } elseif ($held -and !$released) {
                if ($core.LinearVelocity.X -lt 2 -or $core.LinearVelocity.Y -lt 1) {throw 'No throw impulse'}
                $released=$true
                foreach ($part in $target.AnimController.Limbs) { $part.body.FarseerBody.IgnoreGravity=$false }
                "Released frame $i speed $($core.LinearVelocity)"
            }
            $victim.Add((@($i,$core.SimPosition.X,$core.SimPosition.Y,[int]$grip) -join ','))
        }
        $world.Step($dt)
        $center=$a.Collider.SimPosition
        if ($strike -ge 0 -and $i -ge 100 -and $i -lt 170) {
            $peak=[math]::Max([double]$peak,$center.Y)
            $maxSpeed=[math]::Max([double]$maxSpeed,$a.Collider.LinearVelocity.X)
            if ($species -eq 'Eyimudraptor') {
                $bend=[math]::Abs([math]::IEEERemainder(($a.Limbs[0].Rotation-$a.Limbs[2].Rotation),2*[math]::PI))
                $maxAngle=[math]::Max([double]$maxAngle,$bend*180/[math]::PI)
                foreach ($foot in 7,11) {
                    $ankle=[math]::Abs([math]::IEEERemainder(($a.Limbs[$foot].Rotation-$a.Limbs[$foot-1].Rotation),2*[math]::PI))
                    $maxAnkle=[math]::Max([double]$maxAnkle,$ankle*180/[math]::PI)
                }
            }
        }
        foreach ($limb in $a.Limbs) {
            $v=$limb.SimPosition;$vel=$limb.LinearVelocity
            if (![single]::IsFinite($v.X) -or ![single]::IsFinite($v.Y) -or ![single]::IsFinite($limb.Rotation)) {
                throw "Non-finite pose $mode frame $i limb $($limb.Params.ID)"
            }
            $rows.Add((@($i,$limb.Params.ID,$v.X,$v.Y,$limb.Rotation,$vel.X,$vel.Y,$a.WalkPos,$center.X,$center.Y,$limb.AnimTargetPos.X,$limb.AnimTargetPos.Y) -join ','))
        }
    }
    if ($rows.Count -ne (300*$limbCount+1)) { throw "Missing limbs during $mode" }
    [IO.File]::WriteAllLines("$lab/$label-$mode.csv",$rows)
    "End $mode main $($a.MainLimb.SimPosition) at $($a.Collider.SimPosition) walkpos=$($a.WalkPos)"
    if ($Assemblies -and $strike -ge 0) {
        $active=$patch.GetType('TSM.Runtime.EyiCombat').GetField('actions',$static).GetValue($null)
        $remaining=$null
        if ($active.TryGetValue($a.Character,[ref]$remaining)) {throw "Attack state leaked for $strike"}
    }
    if ($target) {
        if ($hitFrame -lt 100) {throw "No contact $strike $mode"}
        $target.Remove()
    }
    if ($willThrow) {
        if ($hitFrame -lt 105) {throw 'Missed throw anticipation'}
        if (!$released) {throw "Throw failed $mode"}
        [IO.File]::WriteAllLines("$lab/$label-$mode-target.csv",$victim)
    }
    if ($strike -ge 0 -and $Assemblies) {
        if ($strike -eq 7 -and ($peak -lt 10.45 -or $peak -gt 11.2 -or [math]::Abs($center.Y-10) -gt .15)) {throw "Leap $peak -> $center"}
        if ($strike -eq 0 -and $maxSpeed -lt 5) {throw 'Charge did not accelerate'}
        if ($species -eq 'Eyimudraptor') {
            "Peak bend $maxAngle ankle $maxAnkle"
            if ($maxAngle -gt 10 -or $maxAnkle -gt 145) {throw "Folded rig $strike $mode"}
        }
    }
    $a.Character.Remove()
}


if ($Species -eq 'Eyimudraptor') {
    $limbCount=23
    $speeds=@{ Walk=1.598776; Run=5.2545853; SwimSlow=2.5; SwimFast=6.5 }
} else {
    $limbCount=17
    $speeds=@{ Walk=1.5; Run=3.4; SwimSlow=1.4; SwimFast=3.2 }
}
foreach ($mode in 'Walk','Run','SwimSlow','SwimFast') {
    if (!$Attacks) { Measure-Gait $Species $mode $Label; continue }
    $ids=if ($Species -eq 'Eyimudraptor') { if ($mode -like 'Swim*') {20,22} else {20,21,22} }
         else { if ($mode -like 'Swim*') {1} else {0,1,7,10} }
    foreach ($id in $ids) { Measure-Gait $Species $mode "$Label-$id" $id }
}
if ($plugin) {$plugin.Dispose();$fixture.UnpatchSelf()}
'PASS simulated native animation steps'
