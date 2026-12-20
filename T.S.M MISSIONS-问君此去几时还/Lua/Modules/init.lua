local runtime = TSM_Runtime
local path = runtime.root
JZ_Main = { Path = path }
runtime.onStop(function() JZ_Main = nil end)

runtime.load(path, 'helmets', 'Scripts/helmets/helmet')
runtime.load(path, 'helmetDamage', 'Scripts/helmets/helmet_ondamaged')
if Game.IsSingleplayer or SERVER then
    runtime.load(path, 'cqb', 'Server/tsm_cqb_combatinship')
    runtime.load(path, 'support', 'Scripts/Shared/Firesupport')
    runtime.load(path, 'charges', 'Scripts/Shared/Shared')
    runtime.load(path, 'headset', 'Scripts/Shared/multichannel_headset')
end
if CLIENT then
    runtime.load(path, 'crosstalkHelmet', 'Scripts/helmets/crosstalk_helmet')
    runtime.load(path, 'keys', 'Scripts/Shared/hotkeys')
end
if SERVER or not Game.IsMultiplayer then
    runtime.load(path, 'neurotrauma', 'Modules/neurotrauma')
end
if CLIENT then
    runtime.load(path, 'nightmare', 'Modules/nightmare')
end
