-- Smoke test every active entry on each side. LuaCs owns Harmony patches.
local function nop() end
local function color() return {} end
Color = setmetatable({__new=color, White={}}, {__call=color})
Descriptors = {}
AfflictionPrefab = {Prefabs={tsm_rz_3a_rightarmor={}}}
function dofile(path) assert(sources[path], path) return sources[path]() end

local entries = {'init','tsm_reload','tsm_poker','TSMLaserPointer','tsm_armor_appendage_fix','ArmorPlate','doors','accessoriesbuff'}
for side = 1, 3 do
    SERVER, CLIENT = side == 3, side ~= 3
    Game = {IsMultiplayer=side ~= 1, IsSingleplayer=side == 1}
    local hooks, receivers, timers, clock, keys = {}, {}, {}, 0, nil
    local patches, installed = 0, {}
    Hook = { HookMethodType={Before=1, After=2}, Patch=function(id, cls, name, sig, fn, phase)
            assert(not installed[id], id)
            if type(sig)=='function' then phase, fn, sig = fn, sig, nil end
            assert(type(fn)=='function' and phase)
            installed[id]={cls,name,sig,phase}
            patches=patches+1
        end,
        RemovePatch=function(id, cls, name, sig, phase)
            if not phase then phase, sig = sig, nil end
            local before=assert(installed[id])
            assert(cls==before[1] and name==before[2] and sig==before[3] and phase==before[4])
            installed[id]=nil
        end,
        Add=function(event, id, fn)
            assert(not hooks[id], id .. ' re-registered')
            hooks[id]={event=event, fn=fn}
        end,
        Remove=function(event, id) assert(hooks[id].event==event) hooks[id]=nil end }
    Timer = { GetTime=function() return clock end, Wait=function(fn) timers[#timers+1]=fn end }
    Networking = { Receive=function(name, fn) receivers[name]=fn end }
    LuaUserData = { MakeFieldAccessible=nop, MakeMethodAccessible=nop, MakePropertyAccessible=nop,
        RegisterType=nop, CreateStatic=function(name)
            if name=='Barotrauma.TSM.TsmKeybinds' then return keys end
            return {}
        end }
    NT, NTC, HF = true, {HumanUpdateHooks={nop}}, {}
    local function launch(reverse)
        for index = 1, #entries do
            local id = entries[reverse and #entries+1-index or index]
            sources['/Lua/Autorun/' .. id .. '.lua']('')
        end
    end
    launch(side == 2)
    local count = patches
    launch(side ~= 2)
    assert(count>0 and count == patches, 'patch duplication')
    local runtime = assert(TSM_Runtime)
    for id, record in pairs(runtime.modules) do
        assert(record.state=='ready', id .. ' / ' .. tostring(record.error))
    end
    -- Both visor variants and their HUD are managed by the native XML again.
    assert(runtime.modules.crosstalkHelmet == nil, 'unexpected helmet module')
    assert(hooks.tsm_crosstalk_equip == nil and hooks.tsm_crosstalk_helmet_update == nil,
        'unexpected helmet hook')
    assert(TSM_Poker and TSM_LuaReload and JZ_Main)
    assert((runtime.modules.keys ~= nil)==CLIENT)
    assert((runtime.modules.charges ~= nil)==(side ~= 2))
    if CLIENT then
        assert(runtime.keyHit('poker') == nil)
        keys = { IsHit=function(id) return id=='poker' end }
        clock = 6
        assert(runtime.keyHit('poker') and runtime.keyHit('other')==false)
    end
    if side ~= 2 then
        timers[1]()
        assert(#NTC.HumanUpdateHooks == 2)
        local n = 0
        HF.HasAffliction=function() return true end
        NTC.SetMultiplier=function() n=n+1 end
        NTC.HumanUpdateHooks[2]({})
        assert(n==52, 'missing buffs')
    end
    local calls = 0
    sources['/Lua/fail.lua']=function()
        runtime.hook('think', 'partial', nop)
        runtime.patch('failed_patch', 'Example', 'Tick', nop)
        runtime.receive('partial', function() calls=calls+1 end)
        error('intentional startup failure')
    end
    assert(not runtime.load('', 'fault', 'fail'))
    receivers.partial()
    assert(not installed.failed_patch and not hooks.partial and calls==0)
    sources['/Lua/ok.lua']=function() calls=calls+1 end
    assert(runtime.load('', 'next', 'ok') and calls==1)
    assert(not runtime.load('other', 'duplicate', 'ok') and calls==1)
    for _, entry in pairs(hooks) do if entry.event=='roundEnd' then entry.fn() end end
    hooks.tsm_runtime_shutdown.fn()
    hooks.tsm_runtime_shutdown.fn()
    assert(not TSM_Runtime and not TSM_Poker and not TSM_LuaReload and not JZ_Main)
    assert(next(installed)==nil, 'leaked patch')
    for key in pairs(hooks) do assert(key=='tsm_runtime_shutdown',key) end
    local before=#timers
    for i=1,before do timers[i]() end
    assert(#NTC.HumanUpdateHooks==1 and #timers==before)
    print('PASS runtime side ' .. side .. ' patches=' .. count)
end
