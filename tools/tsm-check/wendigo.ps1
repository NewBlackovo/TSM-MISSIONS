# Dot-sourced by gait.ps1 in an isolated world. No connection, logging or karma services.
(Get-TestType Screen)::SelectNull()
$es=Get-TestType EntitySpawner
(Get-TestType Entity)::Spawner=$es::new()
$spawn=(Get-TestType Entity)::Spawner
$rel="Characters/monsteritem.xml"
$ipt=Get-TestType ItemPrefab
$nf=(Get-TestType ItemFile).GetConstructors($instance)[0].Invoke(@($package,$pathType::FromRaw($package,"$src/$rel")))
$entry=([xml.linq.xelement]::Load("$src/$rel")).Elements().Where({$_.Attribute('identifier').Value -eq "tsm_wendigo_glaive"})[0]
$xml=(Get-TestType ContentXElement).GetConstructors($instance)[0].Invoke(@($package,$entry.psobject.BaseObject))
$pref=$ipt.GetConstructors($instance)[0].Invoke(@($xml,$nf))
$ipt::Prefabs.Add($pref,$false)
$time=(Get-TestType Timing).GetField('TotalTime',$static)
function New-Wendigo {
 $char=$make.Invoke($null,@('wendigo',[Microsoft.Xna.Framework.Vector2]::new(0,1000),'tsm-measure',$null,[uint16]0,$false,$true,$false,$null,$true,$true,$false))
 $spawn.Update($false)
 $right=$char.Inventory.GetItemInLimbSlot('RightHand')
 if(!$right -or $right -ne $char.Inventory.GetItemInLimbSlot('LeftHand') -or
    $right.Prefab -ne $pref -or $char.HeldItems.Count -ne 1){throw 'Expected a single two-handed blade'}
 $char
}

foreach($lib in 'MonoMod.Utils','MonoMod.Backports','MonoMod.Core','MonoMod.ILHelpers','MonoMod.Iced','0Harmony'){
 if(Test-Path "$game/$lib.dll"){$null=[Reflection.Assembly]::LoadFrom("$game/$lib.dll")}
}
$null=[Reflection.Assembly]::LoadFrom("$LuaCs/Windows/Server/LuaCsForBarotraumaPluginServer.dll")
Add-Type 'public static class OfflineCombatFixture { public static bool Skip() => false; }'
$fixture=[HarmonyLib.Harmony]::new('tsm.offline.combat')
$skip=[HarmonyLib.HarmonyMethod]::new([OfflineCombatFixture].GetMethod('Skip'))
$null=$fixture.Patch($ct.GetMethod('OnAttackedProjSpecific',$instance),$skip)
$null=$fixture.Patch((Get-TestType Networking.GameServer).GetMethod('CharacterLogName',$static),$skip)

$patch=[Reflection.Assembly]::LoadFrom("$Assemblies/Server.dll")
$wc=$patch.GetType('TSM.Runtime.WendigoCombat',$true)
$plugin=[Activator]::CreateInstance($wc)
$plugin.PreInitPatching()
$wc.GetMethod('Load',$static).Invoke($null,@("$src/Config/WendigoMoves.xml"))
$rag=Get-TestType Ragdoll
$dt=[single](1/60)
$world.Gravity=[Microsoft.Xna.Framework.Vector2]::new(0,-9.81)
$moves=([xml.linq.xelement]::Load("$src/Config/WendigoMoves.xml")).Elements('Move')
function New-Warrior([float]$baseX){
 $time.SetValue($null,[double]0)
 $actor=New-Wendigo
 $time.SetValue($null,[double]0.2)
 $rig=$actor.AnimController
 $rig.ForceSelectAnimationType=[Barotrauma.AnimationType]::Walk
 $rig.TargetMovement=[Microsoft.Xna.Framework.Vector2]::Zero
 $rag.GetField('onGround',$instance).SetValue($rig,$true)
 $rag.GetField('inWater',$instance).SetValue($rig,$false)
 $rig.Collider.FarseerBody.IgnoreGravity=$true
 $rig.Collider.Enabled=$true
 $rig.Collider.FarseerBody.Awake=$true
 $rig.Collider.FarseerBody.FixedRotation=$true
 $rig.SetPosition([Microsoft.Xna.Framework.Vector2]::new($baseX,10),$false,$true,$true,$false)
 $actor
}

function Set-Offset($victim,$origin,[float]$offset){
 $victim.Enabled=$true
 $victim.AnimController.SetPosition(($victim.SimPosition+($origin-$victim.AnimController.MainLimb.SimPosition)+[Microsoft.Xna.Framework.Vector2]::new($offset,0)),$false,$true,$true,$false)
}
function Get-Choices($char,$target){
 $method=$char.AIController.GetType().GetMethod('IsValidAttack',$instance)
 $ctx=$ct.GetMethod('GetAttackContexts',$instance).Invoke($char,@())
 foreach($idx in 3,5,14,13,2,4,12){
   if($method.Invoke($char.AIController,@($char.AnimController.Limbs[$idx],$ctx,$target))){$idx}
 }
}
# Native AI resets the timer without cooldown if it loses range during windup.
# No stale pose may keep the other limbs locked out on the following tick.
$actor=New-Warrior 165
$target=New-Body human
Set-Offset $target $actor.SimPosition .75
$a=$actor.AnimController
foreach($id in 3,5,14,13,2,4,12){
 $atk=$a.Limbs[$id]
 if($atk.attack.AfterAttack.ToString() -ne 'Pursue'){throw "Idle cooldown on $id"}
 $argsHit=[object[]]@($dt,$target.AnimController.MainLimb.SimPosition,$target,$null,[single]-1,$target.AnimController.MainLimb)
 if($atk.GetType().GetMethod('UpdateAttack',$instance).Invoke($atk,$argsHit)){throw 'Hit during windup'}
 $atk.attack.ResetAttackTimer()
 if((Get-Choices $actor $target) -join ',' -ne '3,5,13,2'){throw "Stale pose after cancelling $id"}
}
$actor.Remove()
$target.Remove()
'All seven windup resets released selection'
# Exercise native attack selection and pull in the isolated physics world.
# No target repositioning during a successful pull.
function Test-Chain([string]$mode,[float]$distance){
 $actor=New-Warrior 940
 $a=$actor.AnimController
 $target=New-Body human
 $b=$target.AnimController
 $rag.GetField('inWater',$instance).SetValue($b,$false)
 Set-Offset $target $actor.SimPosition $distance
 $b.Collider.FarseerBody.IgnoreGravity=$true
 foreach($part in $b.Limbs){$part.body.FarseerBody.IgnoreGravity=$true}
 foreach($part in $a.Limbs){$part.body.FarseerBody.IgnoreGravity=$true}
 $atk=$a.Limbs[12]
 $strike=$atk.GetType().GetMethod('UpdateAttack',$instance)
 $hits=0
 $first=-1
 $wall=$null
 $start=$target.SimPosition.X
 $anchor=$a.Collider.SimPosition
 $arg=[object[]]@($dt,$b.MainLimb.SimPosition,$target,$null,[single]-1,$b.MainLimb)
 for($f=0;$f -lt 100;$f++){
   if($f -gt 0 -and !$atk.attack.IsRunning){break}
   if($f -eq 22 -and $mode -eq 'dodge'){Set-Offset $target $anchor ($distance+1.2)}
   if($f -eq 37 -and $mode -eq 'wall'){
     $category=(Get-TestType Physics).GetField('CollisionWall',$static).GetValue($null)
     $wall=$world.CreateRectangle(.2,4,1,[Microsoft.Xna.Framework.Vector2]::new(942,10),0,'Static',$category,'All',$false)
   }
   if($f -eq 37 -and $mode -eq 'drop'){$actor.Inventory.RemoveItem($actor.Inventory.GetItemInLimbSlot('RightHand'))}
   if($f -eq 37 -and $mode -eq 'water'){$rag.GetField('inWater',$instance).SetValue($b,$true)}
   $arg[1]=$b.MainLimb.SimPosition
   if($strike.Invoke($atk,$arg)){$hits++;$first=$f}
   if($hits -gt 0){
     # Verify the native strike actually ended, rather than masking a second hit.
     if($atk.attack.IsRunning -or $atk.attack.CoolDownTimer -le 0){throw 'Finisher did not enter cooldown'}
     break
   }
   $world.Step($dt)
 }
 $dx=$start-$target.SimPosition.X
 "chain $mode range=$distance hits=$hits tick=$first displacement=$dx"
 if($mode -in 'water','drop','wall' -and $dx -gt 1.6){throw 'Pull retained excessive speed after release'}
 if($mode -eq 'pull'){
   if($hits -ne 1 -or $first -lt 78 -or $first -gt 89 -or $dx -lt $distance-1.6 -or $target.Vitality -ge 100){throw 'Failed chain finisher'}
 }elseif($hits -ne 0 -or $target.Vitality -lt 100){throw 'Invalid chain hit'}
 if($wall){$world.Remove($wall)}
 $actor.Remove()
 $target.Remove()
}
Test-Chain pull 5.8
Test-Chain pull 7.15
Test-Chain dodge 5.8
Test-Chain drop 5.8
Test-Chain water 5.8
Test-Chain wall 5.8

$baseX=0
foreach($id in 3,5,14,13,2,4){
 $baseX+=20
 $actor=New-Warrior $baseX
 $a=$actor.AnimController
 $move=@($moves | Where-Object {[int]$_.Attribute('limb').Value -eq $id})[0]
 $atk=$a.Limbs[$id]
 $strike=$atk.GetType().GetMethod('UpdateAttack',$instance)
 $target=New-Body human
 if($id -eq 3){
   $rag.GetField('inWater',$instance).SetValue($target.AnimController,$false)
   foreach($d in .65,1.24,1.55,2.8,3.39,3.43,5.4,5.6){
    Set-Offset $target $actor.SimPosition $d
    $choices=(Get-Choices $actor $target) -join ','
    $expected=@{.65='3,5,13,2';1.24='3,5,13';1.55='3';2.8='14';3.39='14';3.43='4';5.4='4';5.6='12'}
   if($choices -ne $expected[$d]){throw "Unexpected AI choices at $d ($choices)"}
  }
 }
 Set-Offset $target $atk.SimPosition .55
 $center=$target.AnimController.MainLimb.SimPosition
 $near=New-Body human
 $far=New-Body human
 $ally=New-Warrior ($baseX+1)
 Set-Offset $near $center .75
 Set-Offset $far $center 2
 Set-Offset $ally $center .85
 $before=@($target.Vitality,$near.Vitality,$far.Vitality,$ally.Vitality)
 $aa=[object[]]@($dt,$center,$target,$null,[single]-1,$target.AnimController.MainLimb)
 $hitCount=0
 $stunTarget=0.0
 $stunNear=0.0
 for($f=0;$f -le 90;$f++){
    if ($f -gt 0 -and !$atk.attack.IsRunning){break}
    if ($strike.Invoke($atk,$aa)){
      $hitCount++
      $seconds=($f+1)*$dt
      if($seconds -lt [float]$move.Attribute('hit').Value -or $seconds -gt [float]$move.Attribute('end').Value -or
         $aa[3].Damage -le 0){ throw "Bad hit window or damage on $id" }
      $stunTarget=[double]$target.CharacterHealth.Stun
      $stunNear=[double]$near.CharacterHealth.Stun
      if($stunTarget -le 0 -or $stunNear -le 0){ throw "Missing splash stun on $id" }
      if($ally.CharacterHealth.Stun -ne 0 -or $far.CharacterHealth.Stun -ne 0){ throw "Stun leaked outside radius on $id" }
      "id=$id hit $f damage=$($aa[3].Damage) stun=$stunTarget/$stunNear"
    }
 }
 if ($hitCount -ne 1 -or $before[0] -le $target.Vitality -or $before[2] -ne $far.Vitality -or $before[3] -ne $ally.Vitality){
   throw "Wrong recipients for $id"
 }
 if ($stunTarget -le 0 -or $stunNear -le 0){ throw "No stun recorded for $id" }
 $expectedNear=$target.Vitality
 if([math]::Abs($near.Vitality-$expectedNear) -gt .001){throw "Bad splash damage for $id"}
 foreach($obj in $actor,$target,$near,$far,$ally){$obj.Remove()}
}

$actor=New-Warrior 140
$target=New-Body human
Set-Offset $target $actor.SimPosition .6
$a=$actor.AnimController
$rag.GetField('inWater',$instance).SetValue($a,$true)
$water=(Get-Choices $actor $target) -join ','
"water=$water"
if($water -ne '3,5'){throw 'Unexpected water choices'}
$rag.GetField('inWater',$instance).SetValue($a,$false)
$weapon=$actor.Inventory.GetItemInLimbSlot('RightHand')
$atk=$a.Limbs[3]
$aa=[object[]]@($dt,$target.AnimController.MainLimb.SimPosition,$target,$null,[single]-1,$target.AnimController.MainLimb)
for($f=0;$f -lt 35;$f++){
 if($f -eq 8){$actor.Inventory.RemoveItem($weapon)}
 if($strike.Invoke($atk,$aa)){throw 'Disarmed attack hit'}
}
if((Get-Choices $actor $target) -or $target.Vitality -ne 100){ throw 'Disarm failed' }
"disarm ok"
$actor.Remove()
$target.Remove()


# Exercise complete attacks, including missed swings and the return to idle.
# A 60 Hz physical sample is not a render frame. Wrap rotations across +/- pi.
function Test-WendigoMotion([int]$limbId, [int]$facing, [switch]$Running) {
    $actor = New-Warrior 240
    $rig = $actor.AnimController
    if ($facing -lt 0) {
        $rig.Flip()
        $rig.TargetDir = [Barotrauma.Direction]::Left
    }
    if ($Running) { $rig.ForceSelectAnimationType = [Barotrauma.AnimationType]::Run }
    $blade = $actor.Inventory.GetItemInLimbSlot('RightHand')
    $hold = $blade.GetComponent[Barotrauma.Items.Components.Holdable]()
    $part = $rig.Limbs[$limbId]
    $strike = $part.GetType().GetMethod('UpdateAttack', $instance)
    $reset = $rig.GetType().GetMethod('ResetPullJoints', $instance)
    $origin = $rig.Collider.SimPosition
    $peak = [double[]]::new(16)
    $peakAt = [int[]]::new(16)
    $previous = [double[]]::new(16)
    $gap = 0.0
    $height = 0.0
    $state = $wc.GetField('active', $static).GetValue($null)
    $motion = $null
    try {
        for ($tick = -90; $tick -le 122; $tick++) {
            if ($Running) { $rig.TargetMovement = [Microsoft.Xna.Framework.Vector2]::new(2.5 * $facing, 0) }
            $air = $limbId -eq 14 -and $rig.Collider.SimPosition.Y -gt $origin.Y + .002
            $rag.GetField('onGround', $instance).SetValue($rig, !$air)
            $rig.Collider.FarseerBody.IgnoreGravity = !$air
            if (!$air -and ($limbId -ne 4 -or $tick -lt 0)) { $rig.Collider.LinearVelocity = [Microsoft.Xna.Framework.Vector2]::Zero }
            if ($tick -eq 0) {
                $pos = $part.SimPosition + [Microsoft.Xna.Framework.Vector2]::new(1.1 * $facing, 0)
                $arguments = [object[]]@($dt, $pos, $null, $null, [single]-1, $null)
            }
            if ($tick -eq 0 -or ($tick -gt 0 -and $part.attack.IsRunning)) {
                if ($strike.Invoke($part, $arguments)) { throw 'An empty attack hit a target' }
            }
            $null = $reset.Invoke($rig, (,$null))
            $hold.Update($dt, $null)
            $rig.UpdateAnimations($dt)
            $world.Step($dt)
            $rig.UpdateAnimationsAfterPhysicsStep()
            if ($tick -lt -1) { continue }
            if ($rig.Dir -ne $facing) { throw "Wrong direction on move $limbId" }
            if ($tick -eq 1 -and !$state.TryGetValue($actor, [ref]$motion)) { throw 'Missing active pose' }
            $height = [math]::Max($height, [double]($rig.Collider.SimPosition.Y - $origin.Y))
            $angle = [double]$blade.body.Rotation
            for ($j = 0; $j -lt 16; $j++) {
                $now = if ($j -eq 15) { $angle } else { [double]$rig.Limbs[$j].Rotation }
                if (![double]::IsFinite($now)) { throw "Nonfinite angle $limbId/$j" }
                $delta = [math]::Abs([math]::IEEERemainder($now - $previous[$j], 2 * [math]::PI))
                if ($tick -ge 0) {
                    $deg = $delta * 180 / [math]::PI
                    if ($deg -gt $peak[$j]) { $peak[$j] = $deg; $peakAt[$j] = $tick }
                }
                $previous[$j] = $now
            }
            foreach ($id in 3,5) {
                # The left hand deliberately lets go of the pole during the cast.
                if($id -eq 5 -and $limbId -eq 12 -and $tick -gt 0 -and $tick -lt 81){continue}
                $offset = $rig.Limbs[$id].PullJointWorldAnchorA - $blade.SimPosition
                $errorPx = 100 * [math]::Abs($offset.Y * [math]::Cos($angle) - $offset.X * [math]::Sin($angle))
                $gap = [math]::Max($gap, $errorPx)
            }
        }
        if ($state.TryGetValue($actor, [ref]$motion)) { throw "Pose left active after move $limbId" }
        $hand = [math]::Max($peak[3], $peak[5])
        $foot = [math]::Max($peak[8], $peak[11])
        $arm = ($peak[2,4,13,14] | Measure-Object -Maximum).Maximum
        $dx = $facing * ($rig.Collider.SimPosition.X - $origin.X)
        "Motion $limbId dir $facing run=$Running  hand={0:F2} arm={1:F2} head={2:F2} foot={3:F2} blade={4:F2} gap={5:F2}" -f $hand,$arm,$peak[1],$foot,$peak[15],$gap
        if ($hand -gt 23 -or $arm -gt 20 -or $peak[1] -gt 14 -or $foot -gt 32 -or $peak[15] -gt 19 -or $gap -gt 8) {
            throw "Pose discontinuity on move $limbId facing $facing; peak ticks: hand3=$($peakAt[3]) hand5=$($peakAt[5]) head=$($peakAt[1]) foot8=$($peakAt[8]) foot11=$($peakAt[11]) arm2=$($peakAt[2]) arm4=$($peakAt[4]) arm13=$($peakAt[13]) arm14=$($peakAt[14]) blade=$($peakAt[15])"
        }
        if (!$Running -and $limbId -eq 14 -and ($dx -lt 1.9 -or $dx -gt 2.3 -or $height -lt .3 -or $height -gt .5)) {
            throw "Invalid leap trajectory $dx, $height"
        }
    } finally {
        $actor.Remove()
    }
}
foreach ($limbId in 3,5,14,13,2,4,12) {
    foreach ($facing in 1,-1) {
        Test-WendigoMotion $limbId $facing
        Test-WendigoMotion $limbId $facing -Running
    }
}

# Suppress only the outgoing target event in the offline server. Run native AI and physics at 60 Hz.
Add-Type @"
using System;
using System.Reflection;
public static class OfflineNetworkFixture {
 public static void SkipPacket(object __instance,object __2,object __4) {
  var t=__instance.GetType();
  var flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
  t.GetField("lastDamageTarget",flags).SetValue(__instance,__2);
  t.GetField("lastAttackLimb",flags).SetValue(__instance,t.GetProperty("AttackLimb",flags).GetValue(__instance));
  t.GetField("lastTargetLimb",flags).SetValue(__instance,__4);
 }
}
"@
$aiType=Get-TestType EnemyAIController
$null=$fixture.Patch($aiType.GetMethod('UpdateLimbAttack',$instance),[HarmonyLib.HarmonyMethod]::new([OfflineNetworkFixture].GetMethod('SkipPacket')))
$update=$aiType.GetMethod('UpdateAttack',$instance)
$baseX=0
$cases = foreach($d in 3.405,2.9,3.39,2.1,1.71,1.64,1.46,1.21,.94,.67,3.43,4.5,5.4){
 @{distance=$d;speed=0}
}
# Scripted horizontal movement in m/s. Require the intended move on the first swing.
$cases += @(@{distance=1.55;speed=.65;limb='RightHand'},
            @{distance=3.15;speed=.45;limb='RightForearm'},
            @{distance=2.6;speed=-.7;limb='RightForearm'},
            @{distance=4.5;speed=.6;limb='LeftArm'},
            @{distance=1.20;speed=.32;limb='LeftForearm';slam=$true},
            @{distance=6.4;speed=0;limb='Waist';chain=$true},
            @{distance=3.0;speed=0;limb='Waist';chain=$true})
$jumpSamples=@{}
foreach($case in $cases){
 $dist=$case.distance
 $baseX+=20
 $actor=New-Warrior $baseX
 $target=New-Body human
 foreach($body in $target.AnimController.Limbs){$body.body.FarseerBody.IgnoreGravity=$true}
 $a=$actor.AnimController
 $weapon=$actor.Inventory.GetItemInLimbSlot('RightHand')
 $hold=$weapon.GetComponent[Barotrauma.Items.Components.Holdable]()
 $ai=$actor.AIController
 $ai.SelectTarget($target.AiTarget)
 $human=[Barotrauma.Identifier]::new('human')
 $field=$aiType.GetField("currentTargetingParams",$instance)
 $par=@($ai.AIParams.GetTargets($human))[0]
 $field.SetValue($ai,$par)
 $ai.State='Attack'
 $reset=$a.GetType().GetMethod('ResetPullJoints',$instance)
 # Hold the other close-range attacks on cooldown to exercise the overhead slam.
 if($case.slam){foreach($other in 2,3,5){$a.Limbs[$other].attack.SetCoolDown($false)}}
 if($case.chain){
   $rag.GetField('inWater',$instance).SetValue($target.AnimController,$false)
   $target.AnimController.Collider.FarseerBody.IgnoreGravity=$true
   if($dist -lt 5.5){$a.Limbs[14].attack.SetCoolDown($false)}
 }
 $started=$false
 $maxY=10
 $hitType=$null
 for($f=-70;$f -le 85;$f++){
  $air=$a.Collider.SimPosition.Y -gt 10.002
  $rag.GetField('onGround',$instance).SetValue($a,!$air)
  $a.Collider.FarseerBody.IgnoreGravity=!$air
  if(!$air){$a.Collider.LinearVelocity=[Microsoft.Xna.Framework.Vector2]::Zero}
  if($f -ge 0){
   if(!$case.chain -or $f -eq 0){
     Set-Offset $target ([Microsoft.Xna.Framework.Vector2]::new($baseX,10)) ($dist+$case.speed*$dt*$f)
     $target.AnimController.Collider.LinearVelocity=[Microsoft.Xna.Framework.Vector2]::new($case.speed,0)
   }
   $null=$update.Invoke($ai,@($dt))
   if($case.limb -and $target.Vitality -ge 100){
     if($started -and !$ai.AttackLimb.attack.IsRunning){throw "Interrupted first swing at $dist"}
     if($ai.AttackLimb.attack.IsRunning){
       if($case.limb -ne $ai.AttackLimb.type.ToString()){throw "Wrong first swing at $dist"}
       $started=$true
     }
   }
   if ($f -eq 28 -and !$case.chain -and $dist -ge 1.68 -and $dist -le 3.4){
     if($ai.AttackLimb.type.ToString() -ne 'RightForearm'){throw "Expected leap at $dist"}
     $travel=$a.Collider.SimPosition.X-$baseX
     if(!$case.speed){$jumpSamples[[double]$dist]=$travel}
     "Leap sample distance=$dist speed=$($case.speed) travel=$travel"
   }
   if ($target.Vitality -lt 100){$hitType=$ai.AttackLimb.type.ToString();"AI hit $dist frame=$f attack=$hitType height=$($maxY-10) advance=$([math]::Round($a.Collider.SimPosition.X-$baseX,2))";break}
  }
  $null=$reset.Invoke($a,(,$null))
  $hold.Update($dt,$null)
  $a.UpdateAnimations($dt)
  $world.Step($dt)
  $a.UpdateAnimationsAfterPhysicsStep()
  $maxY=[math]::Max($maxY,[double]$a.Collider.SimPosition.Y)
 }
 if($target.Vitality -ge 100){throw "AI failed to hit at $dist"}
 if($case.limb -and $hitType -ne $case.limb){throw "Wrong attack on moving target at $dist"}
 if($case.chain){
   if($f -lt 78 -or [math]::Abs($target.SimPosition.X-$actor.SimPosition.X) -gt 1.6){throw 'Chain hit too early or at range'}
 }elseif($dist -ge 1.68 -and $dist -le 3.4 -and ($maxY -lt 10.2 -or ($a.Collider.SimPosition.X -le $baseX -or $a.Collider.SimPosition.X -ge $target.SimPosition.X))){
   throw "Leap failed at $dist"
 }
 if(!$case.chain -and $dist -gt 3.4){
   if($hitType -ne 'LeftArm'){throw "Expected far-range charge at $dist but used $hitType"}
   if($a.Collider.SimPosition.X-$baseX -lt 1 -or $maxY -gt 10.02){throw "Charge did not close in at $dist"}
 }
 $actor.Remove()
 $target.Remove()
}
# Same tick before the hit window, so timing differences cannot mimic scaling.
$lastTravel=0
foreach($range in 1.71,2.1,2.9,3.39){
 if(!$jumpSamples.ContainsKey($range) -or $jumpSamples[$range] -lt $lastTravel+.08){throw "Leap distance did not adapt at $range"}
 $lastTravel=$jumpSamples[$range]
}
# Every move must launch its primary target; before V3, the impulses only nudged it.
$probeX=400
foreach($id in 3,5,14,13,2,4){
 $probeX+=20
 $actor=New-Warrior $probeX
 $target=New-Body human
 Set-Offset $target $actor.SimPosition .55
 $a=$actor.AnimController
 $atk=$a.Limbs[$id]
 $strike=$atk.GetType().GetMethod('UpdateAttack',$instance)
 $aa=[object[]]@($dt,$target.AnimController.MainLimb.SimPosition,$target,$null,[single]-1,$target.AnimController.MainLimb)
 $hit=$false
 for($f=0;$f -le 90;$f++){
  if($f -gt 0 -and !$atk.attack.IsRunning){break}
  if($strike.Invoke($atk,$aa)){$hit=$true;break}
 }
 if(!$hit){throw "Impact test failed to hit for $id"}
 $start=$target.AnimController.MainLimb.SimPosition
 $stun=$target.CharacterHealth.Stun
 $vx=$target.AnimController.MainLimb.body.LinearVelocity.X
 $maxdx=0.0
 for($i=0;$i -lt 60;$i++){
  $world.Step($dt)
  $dx=$target.AnimController.MainLimb.SimPosition.X-$start.X
  if($dx -gt $maxdx){$maxdx=$dx}
 }
 if($stun -le .5 -or $vx -lt 10 -or $maxdx -lt 5){throw "Weak hit response for $id`: stun=$stun vx=$vx dx=$maxdx"}
 "Impact $id stun=$stun vx=$([math]::Round($vx,2)) dx=$([math]::Round($maxdx,2))"
 $actor.Remove()
 $target.Remove()
}
# A committed charge is stun-immune through both the direct setter and affliction write paths.
$baseX=600
$actor=New-Warrior $baseX
$target=New-Body human
Set-Offset $target $actor.SimPosition 3.43
$a=$actor.AnimController
$atk=$a.Limbs[4]
$strike=$atk.GetType().GetMethod('UpdateAttack',$instance)
$aa=[object[]]@($dt,$target.AnimController.MainLimb.SimPosition,$target,$null,[single]-1,$target.AnimController.MainLimb)
$state=$wc.GetField('active',$static).GetValue($null)
$blade=$actor.Inventory.GetItemInLimbSlot('RightHand')
$hold=$blade.GetComponent[Barotrauma.Items.Components.Holdable]()
$reset=$a.GetType().GetMethod('ResetPullJoints',$instance)
$stunPrefab=[Barotrauma.AfflictionPrefab]::Stun
$hit=$false
$motion=$null
for($tick=0;$tick -le 110;$tick++){
 if($tick -eq 0 -or $atk.attack.IsRunning){$null=$strike.Invoke($atk,$aa)}
 if($tick -eq 2){
  $charging=$state.TryGetValue($actor,[ref]$motion)
  if(!$charging){throw 'Missing active charge for stun guard'}
  if($actor.CharacterHealth.Stun -ne 0){throw 'Charge started with pre-existing stun'}
  $actor.SetStun([single]1,$false,$false)
  $afterSet=$actor.CharacterHealth.Stun
  $aff=[Barotrauma.Affliction]::new($stunPrefab,[single]1.5)
  $actor.CharacterHealth.ApplyAffliction($null,$aff,$true,$false,$true)
  $afterAff=$actor.CharacterHealth.Stun
  if($afterSet -gt 0 -or $afterAff -gt 0){throw "Charge was stunned: set=$afterSet aff=$afterAff"}
  "ChargeStun guarded set=$afterSet aff=$afterAff"
 }
 $rag.GetField('onGround',$instance).SetValue($a,$true)
 $a.Collider.FarseerBody.IgnoreGravity=$true
 $null=$reset.Invoke($a,(,$null))
 $hold.Update($dt,$null)
 $a.UpdateAnimations($dt)
 $world.Step($dt)
 $a.UpdateAnimationsAfterPhysicsStep()
 Set-Offset $target ([Microsoft.Xna.Framework.Vector2]::new($baseX,10)) 3.43
 if($target.Vitality -lt 100 -and !$hit){$hit=$true}
 if($hit -and !$state.TryGetValue($actor,[ref]$motion)){break}
}
$still=$null
$has=$state.TryGetValue($actor,[ref]$still)
if(!$hit -or $has -or $actor.CharacterHealth.Stun -ne 0){throw 'Charge was interrupted or left active'}
$aff2=[Barotrauma.Affliction]::new($stunPrefab,[single]1.5)
$actor.CharacterHealth.ApplyAffliction($null,$aff2,$true,$false,$true)
$postAff=$actor.CharacterHealth.Stun
if($postAff -le 0){throw 'Stun remained blocked after charge ended'}
$actor.SetStun([single]2,$false,$false)
if($actor.CharacterHealth.Stun -le $postAff){throw 'SetStun remained blocked after charge ended'}
"ChargeStun expired aff=$postAff set=$($actor.CharacterHealth.Stun)"
$actor.Remove()
$target.Remove()
$plugin.Dispose()
$fixture.UnpatchSelf()
'Wendigo tests passed'
