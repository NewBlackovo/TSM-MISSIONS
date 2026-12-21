#Requires -Version 7.2
# Run with compile.ps1 output in separate pwsh processes. No active round, saves or network.
param([Parameter(Mandatory)][string]$Game, [Parameter(Mandatory)][string]$LuaCs,
      [Parameter(Mandatory)][string]$Mod, [Parameter(Mandatory)][string]$Assemblies,
      [Parameter(Mandatory)][ValidateSet('Client','Server')][string]$Side)
$ErrorActionPreference='Stop'
trap { $_.ScriptStackTrace; $_.Exception.ToString().Substring(0,[Math]::Min(1400,$_.Exception.ToString().Length));exit 1 }
$lc=(Resolve-Path -LiteralPath $LuaCs).Path
$asm=(Resolve-Path -LiteralPath $Assemblies).Path
. "$PSScriptRoot/inventory.ps1" -Game $game -Mod $mod -ClientFixture:($Side -eq 'Client') -SkipGuns
foreach ($lib in 'MonoMod.Utils','MonoMod.Backports','MonoMod.Core','MonoMod.ILHelpers','MonoMod.Iced','0Harmony') {
    if (Test-Path "$game/$lib.dll") { $null=[Reflection.Assembly]::LoadFrom("$game/$lib.dll") }
}
$null=[Reflection.Assembly]::LoadFrom("$lc/Windows/$Side/LuaCsForBarotraumaPlugin$Side.dll")
$patch=[Reflection.Assembly]::LoadFrom("$asm/$Side.dll")
$plugin=[Activator]::CreateInstance($patch.GetType('TSM.WeaponAttachments.WeaponAttachmentsPlugin',$true))
function New-Element($pkg, $element) {
    (Get-NativeType ContentXElement).GetConstructors($instance)[0].Invoke(@($pkg,$element.psobject.BaseObject))
}
function New-Source($kind, $pkg, $fullpath) {
    (Get-NativeType $kind).GetConstructors($instance)[0].Invoke(@($pkg,$pathType::FromRaw($pkg,$fullpath)))
}
function New-Shell([string]$name) {
    [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject((Get-NativeType $name))
}

function Test-WreckLoading {
    $rail=[Xml.Linq.XElement]::Load("$game/Content/Items/Weapons/railgun.xml")
    $ammo=[Xml.Linq.XElement]::Load("$mod/items/weapons/bullet.xml")
    $itemFile=New-Source ItemFile $package "$mod/items/weapons/bullet.xml"
    $prefabClass=Get-NativeType ItemPrefab
    # Use actual item IDs, tags and loader containment rules. Omit unrelated projectile effects and art.
    function Add-FixtureItem($id) {
        $source=if($id -eq 'tsm_df42g'){$ammo}else{$rail}
        $original=$source.Elements('Item').Where({$_.Attribute('identifier').Value -eq $id})[0]
        if (!$original){throw "No item $id"}
        $entry=[Xml.Linq.XElement]::Parse('<Item name="test" category="Weapon" linkable="true"/>')
        $entry.SetAttributeValue('identifier',$id)
        $entry.SetAttributeValue('tags',$original.Attribute('tags').Value)
        if($id -eq 'railgunloadersmall'){
            $box=[Xml.Linq.XElement]::Parse('<ItemContainer capacity="1"/>')
            $box.Add([Xml.Linq.XElement]::Parse($original.Element('ItemContainer').Element('Containable').ToString()))
            $entry.Add($box)
        }
        $native=New-Element $package $entry
        $prefabs[$id]=$prefabClass.GetConstructors($instance)[0].Invoke(@($native,$itemFile))
        $prefabClass::Prefabs.Add($prefabs[$id],$false)
    }
    foreach($id in 'railgun','railgunloadersmall','nuclearshell','tsm_df42g'){Add-FixtureItem $id}
    $configPath="$game/Content/Map/Thalamus/ThalamusAI.xml"
    $configFile=New-Source WreckAIConfigFile $core $configPath
    $configXml=New-Element $core ([Xml.Linq.XElement]::Load($configPath))
    $config=(Get-NativeType WreckAIConfig).GetConstructors($instance)[0].Invoke(@($configXml,$configFile))
    $wreck=New-Shell WreckAI
    $aiClass=Get-NativeType SubmarineTurretAI
    $wreck.GetType().GetProperty('Config',$instance).SetValue($wreck,$config)
    $turret=New-Shell Items.Components.Turret
    $gun=New-TestItem 'railgun'
    (Get-NativeType Items.Components.ItemComponent).GetField('item',$instance).SetValue($turret,$gun)
    $field=$aiClass.GetField('turrets',$instance)
    $turrets=[Activator]::CreateInstance($field.FieldType)
    $turrets.Add($turret)
    $field.SetValue($wreck,$turrets)
    $links=(Get-NativeType MapEntity).GetField('linkedTo',$instance).GetValue($gun)
    function Test-Slot([string]$expect, [switch]$Filled) {
        $loader=New-TestItem 'railgunloadersmall'
        $links.Clear()
        $links.Add($loader)
        if ($Filled) {
            $shell=New-TestItem 'tsm_df42g'
            if (!$loader.OwnInventory.TryPutItem($shell,0,$false,$false,$null,$false,$false,$true,$false,$false)) {throw 'manual load failed'}
        }
        $wreck.GetType().GetMethod('LoadAllTurrets',$instance).Invoke($wreck,@())
        $actual=[string]$loader.OwnInventory.GetItemAt(0).Prefab.Identifier
        if ($actual -ne $expect) {throw "Expected [$expect], got [$actual]"}
    }
    # DF-42G is the only railgun round accepted by this test pool before patching.
    Test-Slot 'tsm_df42g'
    # Route in-game console writes away from the absent game loop.
    Add-Type 'public static class TestPatchLog { public static bool Capture(string __0) { System.Console.WriteLine(__0); return false; } }'
    $logger=[HarmonyLib.Harmony]::new("tsm.tests.log")
    foreach($method in [Barotrauma.LuaCsLogger].GetMethods($static).Where({$_.Name -in 'LogMessage','LogError'})) {
        $null=$logger.Patch($method,[HarmonyLib.HarmonyMethod]::new([TestPatchLog].GetMethod('Capture')))
    }
    try { $plugin.OnLoadCompleted() } finally { $logger.UnpatchSelf() }
    $groups=$plugin.GetType().GetField('groups',$instance).GetValue($plugin)
    if (!$groups.ContainsKey('TSM.WreckAmmo') -or (($Side -eq 'Client') -ne $groups.ContainsKey('TSM.TalentIcons'))) {
        throw "Unexpected active patch groups $($groups.Keys -join ',')"
    }
    Test-Slot ''
    Add-FixtureItem 'railgunshell'
    Test-Slot 'railgunshell'
    Test-Slot 'tsm_df42g' -Filled
    "PASS $Side native WreckAI. Before DF-42G, after empty, normal railgun round allowed, nuclear shell excluded, manual DF-42G preserved."
}

function Test-TalentIcons {
    $class=Get-NativeType AfflictionPrefab
    $prefix=$patch.GetType('TSM.TalentIcons.TalentIconPatch').GetMethod('Prefix',$static)
    $icons=@{}
    foreach($rel in 'job/TalentAffliction.xml','Afflictions/Afflictions.xml') {
        $src=New-Source AfflictionsFile $package "$mod/$rel"
        foreach ($entry in ([Xml.Linq.XElement]::Load("$mod/$rel")).Elements('Affliction')) {
            $ico=$entry.Elements().Where({$_.Name.LocalName -eq 'icon'})[0]
            if (!$ico -or $ico.Attribute('texture').Value -notmatch '/job/soldier_icon1?\.png$') {continue}
            $key=$entry.Attribute('identifier').Value
            $native=New-Element $package $entry
            $af=$class.GetConstructors($instance)[0].Invoke(@($native,$src,(Get-NativeType Affliction)))
            $aff=$af.Instantiate([float]$af.MaxStrength)
            $icons[$key]=$aff
            $icon=$af.Icon
            if (!$icon -or $icon.Origin.LengthSquared() -ne 0) {throw "Off-center $key"}
            $sidePx=[Math]::Max($icon.SourceRect.Width,$icon.SourceRect.Height)
            foreach($zoom in 0.125,0.25,0.375) {
                $par=[object[]]@($aff,[float]$zoom)
                $prefix.Invoke($null,$par)
                if ([Math]::Abs($par[1]*$sidePx - 128*$zoom) -gt 0.001) {throw "Size $key $($par[1]) from $($icon.FilePath.Value)"}
            }
        }
    }
    if ($icons.Count -ne 19) {throw "Icon count $($icons.Count)"}
    $bleed=$class::Prefabs | Where-Object {[string]$_.Identifier -eq 'bleeding'} | Select-Object -First 1
    $par=[object[]]@($bleed.Instantiate([float]10),[float]0.25)
    $prefix.Invoke($null,$par)
    if ($par[1] -ne 0.25) {throw "vanilla bleeding icon rescaled"}
    "PASS 19 native status sprites at three zoom levels, zero origins, unchanged vanilla bleeding."

    # Run the real client drawing code against an off-screen buffer. Measure nontransparent pixels.
    $health=New-Shell CharacterHealth
    $draw=$health.GetType().GetMethod('DrawLimbAfflictionIcon',$instance)
    $target=[Microsoft.Xna.Framework.Graphics.RenderTarget2D]::new($device,256,256)
    $batch=[Microsoft.Xna.Framework.Graphics.SpriteBatch]::new($device)
    try {
        $device.SetRenderTarget($target)
        $device.Clear([Microsoft.Xna.Framework.Color]::Transparent)
        $batch.Begin()
        $values=[object[]]@($batch,$icons['weaknessanalysis'],[float]0.25,[Microsoft.Xna.Framework.Vector2]::new(128,128))
        $draw.Invoke($health,$values)
        $batch.End()
        $device.SetRenderTarget($null)
        $pixels=[Microsoft.Xna.Framework.Color[]]::new(256*256)
        $target.GetData[Microsoft.Xna.Framework.Color]($pixels)
        $x0=256;$y0=256;$x1=-1;$y1=-1
        for ($n=0;$n -lt $pixels.Length;$n++) {
            if ($pixels[$n].A -lt 10){continue}
            $x=$n -band 255; $y=$n -shr 8
            $x0=[Math]::Min($x0,$x);$x1=[Math]::Max($x1,$x)
            $y0=[Math]::Min($y0,$y);$y1=[Math]::Max($y1,$y)
        }
        "Weakness Analysis visible pixels x=$x0..$x1 y=$y0..$y1"
        if($x0 -lt 111 -or $x0 -gt 115 -or $x1 -lt 140 -or $x1 -gt 144 -or $y0 -lt 111 -or $y0 -gt 115 -or $y1 -lt 140 -or $y1 -gt 144) {
            throw 'Weakness Analysis rendered off-center, oversized or missing'
        }
    } finally {
        $device.SetRenderTarget($null)
        $target.Dispose()
        $batch.Dispose()
    }
}
try {
    Test-WreckLoading
    if ($Side -eq 'Client') { Test-TalentIcons }
} finally {
    $plugin.Dispose()
}
