# Loaded by components.ps1. Use the real item slots, textures and wearable factory.
# Only skip the client inventory window layout. A single head isolates sprite replacement.
function New-BlankInstance([string]$n) {
    $v=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject((Get-NativeType $n))
    [GC]::SuppressFinalize($v)
    return $v
}
if ($Side -eq 'Client' -and !$cardLayoutFixture) {
    Add-Type 'public static class CardLayoutOffline { public static bool Skip() => false; }'
    $cardLayoutFixture=[HarmonyLib.Harmony]::new('tsm.test.layout')
    $null=$cardLayoutFixture.Patch((Get-NativeType CharacterInventory).GetMethod('InitProjSpecific',$instance),[HarmonyLib.HarmonyMethod]::new([CardLayoutOffline].GetMethod('Skip')))
}
if ($Side -eq 'Client') {
    $zoomType=$patch.GetType('TSM.WeaponAttachments.SightWheelZoomPatch',$true)
    $zoomPatch=[HarmonyLib.Harmony]::new('tsm.test.zoom')
    try {
        $zoomPatch.PatchAll($zoomType)
        $stateType=$patch.GetType('TSM.WeaponAttachments.AttachmentState',$true)
        $scope=[Activator]::CreateInstance($stateType)
        $scope.WheelZoomMin=1
        $scope.WheelZoomMax=2
        $scope.WheelZoomKey='scope'
        $adj=$zoomType.GetMethod('Adjust',$static)
        if ($adj.Invoke($null,@($scope,2000)) -ne 2 -or $adj.Invoke($null,@($scope,-2000)) -ne 1) {throw 'Invalid wheel limits'}
        if ($zoomType.GetMethod('SelectSight',$static).Invoke($null,@($null,$scope)) -ne $scope) {throw 'Left scope not selected'}
        $params=[object[]]@([float]3.0,[float]1.5)
        $zoomType.GetMethod('Finalizer',$static).Invoke($null,$params)
        if ($params[0] -ne 1.5) { throw 'Camera scale was not restored' }
        'PASS camera zoom patch and scale restoration'
    } finally { $zoomPatch.UnpatchSelf() }
}
foreach ($key in $cards) {
    $person=New-TestActor -WithCard
    foreach ($field in 'wearableStatValues','wearableSkillModifiers'){
        $f=$person.GetType().GetField($field,$instance)
        $f.SetValue($person,[Activator]::CreateInstance($f.FieldType))
    }
    $card=New-TestItem $key
    $wear=$card.GetComponent[Barotrauma.Items.Components.Wearable]()
    Set-TestSlot $person 2 $card
    $wear.Equip($person)
    if (!$wear.GetType().GetMethod('IsInWearableSlots',$instance).Invoke($wear,@($person)) -or !$wear.Picker) {throw "Equip failed $key"}
    if ($Side -eq 'Client') {
        $anim=New-BlankInstance HumanoidAnimController
        $person.GetType().GetField('AnimController',$instance).SetValue($person,$anim)
        $rag=Get-NativeType Ragdoll
        $rag.GetField('character',$instance).SetValue($anim,$person)
        $rp=New-BlankInstance HumanRagdollParams
        $rp.TextureScale=1.0
        (Get-NativeType RagdollParams).GetField('limbScale',$instance).SetValue($rp,[float]1)
        $anim.GetType().GetField('_ragdollParams',$instance).SetValue($anim,$rp)
        $head=New-BlankInstance Limb
        $lt=$head.GetType()
        foreach ($f in $lt.GetFields($instance)) {
            if ($f.FieldType.FullName -match '^System.Collections.Generic.(List|Dictionary|HashSet)') { $f.SetValue($head,[Activator]::CreateInstance($f.FieldType)) }
        }
        $lt.GetField('type',$instance).SetValue($head,[Barotrauma.LimbType]::Head)
        $lt.GetField('character',$instance).SetValue($head,$person)
        $lt.GetField('ragdoll',$instance).SetValue($head,$anim)
        $lp=New-BlankInstance 'RagdollParams+LimbParams'
        $lp.Scale=1.0
        (Get-NativeType 'RagdollParams+SubParam').GetProperty('Ragdoll',$instance).SetValue($lp,$rp)
        $lt.GetField('Params',$instance).SetValue($head,$lp)
        $head.body=New-BlankInstance PhysicsBody
        $headSprite=(Get-NativeType Sprite)::new("$mod/npc/chris/heads.png",[Microsoft.Xna.Framework.Vector2]::Zero)
        $lt.GetProperty('Sprite',$instance).SetValue($head,$headSprite)
        $rag.GetField('limbs',$instance).SetValue($anim,[Barotrauma.Limb[]]@($head))
        $f=$rag.GetField('limbDictionary',$instance)
        $f.SetValue($anim,[Activator]::CreateInstance($f.FieldType))
        $form=$patch.GetType('TsmTransmog.Components.TsmTransmogState',$true)
        $form.GetMethod('Reconcile',$static).Invoke($null,@($person))
        if ($head.ConditionalSprites.Count -ne 1 -or $head.ActiveSprite.GetType().Name -ne 'TsmFormSprite' -or !$head.ActiveSprite.Texture) {
            $table=$form.GetField('LoggedErrors',$static).GetValue($null)
            throw "Form not visible $key $table"
        }
        $form.GetMethod('BeforeRecreate',$static).Invoke($null,@($head))
        if ($head.ConditionalSprites.Count) {throw 'Reload kept a temporary head'}
        $form.GetMethod('Reconcile',$static).Invoke($null,@($person))
        if ($head.ConditionalSprites.Count -ne 1) {throw 'Reapply failed'}
        $form.GetMethod('RestoreAll',$static).Invoke($null,@())
        if ($head.ConditionalSprites.Count -or $head.ActiveSprite -ne $headSprite) {throw 'Form not restored'}
        "PASS render instance $key"
    }
    $wear.Unequip($person)
    if ($wear.IsActive) {throw "Unequip failed $key"}
}
'PASS native card equip'
