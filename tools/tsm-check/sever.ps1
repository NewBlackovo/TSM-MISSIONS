# Dot-sourced by gait.ps1 after setting up the isolated DedicatedServer world.
$variants = 'eyirunner','eyirunner2','eyirunner3'
[xml]$content = Get-Content -LiteralPath $manifest -Raw
$manifestFiles = $content.contentpackage.Character.file
foreach ($name in $variants) {
    $file = "%ModDir%/Characters/eyi/eyirunner/$name.xml"
    if ($file -notin $manifestFiles) { throw "Missing from filelist: $file" }
    $xmlPath = $pathType::FromRaw($package,"$src/Characters/eyi/eyirunner/$name.xml")
    $definition = (Get-TestType CharacterFile).GetConstructors($instance)[0].Invoke(@($package,$xmlPath))
    $definition.LoadFile()
}
# Runner OnSpawn applies a small impulse via Explosion, which reads GameScreen.Cam.
$main::GameScreen = (Get-TestType GameScreen)::new()
$entity = Get-TestType Entity
$entity::Spawner = (Get-TestType EntitySpawner)::new()
$actor = New-Body 'Eyichimeras' $true
$limbs = $actor.AnimController.Limbs
function Test-Cut([int]$id,[single]$probability=1,[single]$damage=30) {
    $actor.TrySeverLimbJoints($limbs[$id],$probability,$damage,$true,$true,$null)
}
function Assert-Spawn([int]$expected,$position=$null,[string]$species='') {
    $before = @($ct::CharacterList)
    $entity::Spawner.Update($false)
    $spawned = @($ct::CharacterList | Where-Object { $_ -notin $before })
    if ($spawned.Count -ne $expected) { throw "Expected $expected, spawned $($spawned.Count)" }
    foreach ($runner in $spawned) {
        if ($runner.SpeciesName.Value -notin $variants -or $runner.IsDead -or !$runner.AIController) {
            throw "Unexpected spawn $runner"
        }
        if ($position -and [Microsoft.Xna.Framework.Vector2]::Distance($position,$runner.WorldPosition) -gt 0.01) {
            throw "Spawned outside sever point $position"
        }
        if ($species -and $runner.SpeciesName.Value -ne $species) { throw "Expected $species" }
        "Spawned $($runner.SpeciesName) at $($runner.WorldPosition)"
    }
}
if ((Test-Cut 6 1 11) -or (Test-Cut 9 0) -or (Test-Cut 12)) { throw 'Unexpected detachment' }
Assert-Spawn 0
foreach ($id in 6,9) {
    $effects = $limbs[$id].StatusEffects[(Get-TestType ActionType)::OnSevered]
    $pool = @($effects[0].SpawnCharacters | ForEach-Object { $_.SpeciesName.Value })
    if ($effects.Count -ne 1 -or (Compare-Object $variants $pool)) { throw "Invalid pool on $id" }
    if (!(Test-Cut $id) -or !$limbs[$id].IsSevered -or !$limbs[($id+1)].IsSevered) { throw "Failed to sever foreleg $id" }
    Assert-Spawn 1 $limbs[$id].WorldPosition
    if (Test-Cut $id) { throw "Duplicate sever $id" }
    Assert-Spawn 0
}
$actor = New-Body 'Eyichimeras' $true
$limbs = $actor.AnimController.Limbs
# KillProjSpecific requires a running server and client list. Set only the corpse flag here.
$ct.GetField('isDead',$instance).SetValue($actor,$true)
if (!$actor.IsDead -or !(Test-Cut 6)) { throw 'Expected postmortem dismemberment' }
Assert-Spawn 0
$actor = New-Body 'Eyichimeras' $true
if (!$actor.AnimController.SeverLimbJoint($actor.AnimController.LimbJoints[8],$false,$true,$false)) { throw 'Suppressed sever failed' }
Assert-Spawn 0
# Check each variant deterministically, even if both cuts picked the same one.
foreach ($entry in $effects[0].SpawnCharacters) {
    $entity::Spawner.AddCharacterToSpawnQueue($entry.SpeciesName,[Microsoft.Xna.Framework.Vector2]::new(200,1200))
    Assert-Spawn 1 $null $entry.SpeciesName.Value
}
'PASS: severed forelegs, no duplicate, postmortem or suppressed spawns'
