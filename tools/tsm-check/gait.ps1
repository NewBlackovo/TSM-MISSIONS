#Requires -Version 7.2
# Use an isolated server folder. Samples forced horizontal modes without terrain, AI or network.
param([Parameter(Mandatory)][string]$Game,[Parameter(Mandatory)][string]$Mod,
      [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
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
$native=(Get-TestType CharacterFile).GetConstructors($instance)[0].Invoke(@($package,$pathType::FromRaw($package,"$src/Characters/eyi/eyichimeras/Eyichimeras.xml")))
$native.LoadFile()
$ct=Get-TestType Character
$make=$ct.GetMethods($static)|Where-Object {$_.Name -eq 'Create' -and $_.GetParameters()[0].ParameterType -eq [string]}|Select-Object -First 1
function New-Body([string]$species){
 $make.Invoke($null,@($species,[Microsoft.Xna.Framework.Vector2]::new(0,1000),'tsm-measure',$null,[uint16]0,$false,$false,$false,$null,$true,$false,$false))
}
$world=$main::World

$animType=Get-TestType AnimationType
$rag=Get-TestType Ragdoll
$dt=[single](1/60)
function Measure-Gait([string]$species,[string]$mode,[string]$label){
    $a=(New-Body $species).AnimController
    $water=$mode -like 'Swim*'
    $p=$a.($mode+'Params')
    if ($a.Limbs.Length -ne 17) { throw "Unexpected rig for $species" }
    if ([math]::Abs($p.MovementSpeed - $speeds[$mode]) -gt 0.0001) { throw "Changed travel speed for $mode" }
    $a.ForceSelectAnimationType=[enum]::Parse($animType,$mode)
    $a.TargetMovement=[Microsoft.Xna.Framework.Vector2]::new($p.MovementSpeed,0)
    $rag.GetField('onGround',$instance).SetValue($a,!$water)
    $rag.GetField('inWater',$instance).SetValue($a,$water)
    $stepName=if($water){'UpdateSineAnim'}else{'UpdateWalkAnim'}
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
    $args1=[object[]]@($dt)
    for($i=0;$i -lt 300;$i++){
        if(!$water){$a.Collider.LinearVelocity=[Microsoft.Xna.Framework.Vector2]::new($p.MovementSpeed,0)}
        if($reset){$reset.Invoke($a,(,$null))}
        $step.Invoke($a,$args1)
        $world.Step($dt)
        $center=$a.Collider.SimPosition
        foreach ($limb in $a.Limbs) {
            $v=$limb.SimPosition;$vel=$limb.LinearVelocity
            if (![single]::IsFinite($v.X) -or ![single]::IsFinite($v.Y) -or ![single]::IsFinite($limb.Rotation)) {
                throw "Non-finite pose $mode frame $i limb $($limb.Params.ID)"
            }
            $rows.Add((@($i,$limb.Params.ID,$v.X,$v.Y,$limb.Rotation,$vel.X,$vel.Y,$a.WalkPos,$center.X,$center.Y,$limb.AnimTargetPos.X,$limb.AnimTargetPos.Y) -join ','))
        }
    }
    if ($rows.Count -ne 5101) { throw "Missing limbs during $mode" }
    [IO.File]::WriteAllLines("$lab/$label-$mode.csv",$rows)
    "End $mode main $($a.MainLimb.SimPosition) at $($a.Collider.SimPosition) walkpos=$($a.WalkPos)"
    $a.Character.Remove()
}

$speeds=@{ Walk=1.5; Run=3.4; SwimSlow=1.4; SwimFast=3.2 }
foreach ($mode in 'Walk','Run','SwimSlow','SwimFast') { Measure-Gait Eyichimeras $mode 'eyi' }
'PASS 4 animations, 300 frames each'
