-- Real game items, characters, inventory, LuaCs argument tables and MoonSharp.
-- The fixture replaces UI drag state, audio/poses, callback dispatch and the wire.
local callbacks, receivers, drag = {}, {}, {}
Game = {RoundStarted=true, IsMultiplayer=false, SoundManager={LoadSound=function() end}}
local now=0
Timer = {GetTime=function() return now end}
Hook = {HookMethodType={Before=1,After=2},
    Patch=function(name,cls,method,sig,fn) callbacks[name]=fn end,
    Add=function(name,key,fn) callbacks[name]=fn end}
local packets = {}
Networking = {Receive=function(name,fn) receivers[name]=fn end,
    Start=function(name)
        if name=='tsm_reload_shells_v1' then return packet end
        return broadcast
    end,
    Send=function(msg) packets[#packets+1]=msg end}
Client={ClientList=function() end}
local pose = {
    DraggedItemCount=function() if broken then error('drag reader unavailable') end return #drag end,
    DraggedItem=function(i) return drag[i+1] end,
    Coordinate=function() return 0 end, Angle=function() return 0 end,
    SetPoint=function() end, SetAngle=function() end, Begin=function() return false end,
    ShellCapacity=function(inv,a,i) return math.min(a.Prefab.GetMaxStackSize(inv),inv.Container.GetMaxStackSize(i)) end,
    CommitShell=function(inv,a,i,user)
        return inv.TryPutItem(a,i,false,false,user,false,false,false,false,false)
    end
}
LuaUserData = {RegisterType=function() if noBridge then error('fixture: no C#') end end,
    CreateStatic=function() return pose end,
    IsTargetType=function(x,t) return (t=='Barotrauma.Character' and x==Character.Controlled)
        or (t=='Barotrauma.Item' and x~=Character.Controlled) end}
Character = {}
function dofile(path) return assert(sources[path])() end
function check(mode, gun, p, other)
    local actor, ammo = p['user'], p['item']
    Character.Controlled=actor
    Game.IsMultiplayer=SERVER or mode=='network'
    local inv=gun.OwnInventory
    local source=ammo.ParentInventory
    local function tick(n) for i=1,n do callbacks.think(0.04) end end
    local function loaded(a) return a.ParentInventory==inv end
    local function icon() return callbacks.tsm_reload_loose_held_slot(actor.Inventory,p) end
    drag=other and {other,ammo} or {ammo}
    broken=mode=='broken'
    local accepted
    if mode=='unanswered' then
        callbacks.roundEnd()
        Game.IsMultiplayer=true
        now=0
        tick(1)
        for i=1,4 do now=i*3 tick(1) end
        assert(not icon() and not p.PreventExecution,'native move blocked without server')
        receivers.tsm_reload_snapshot_v1()
        assert(icon() and p.PreventExecution,'late server acknowledgement ignored')
        callbacks.roundEnd()
        now=0
        return true
    elseif mode=='stored' then
        callbacks.tsm_reload_loose_drag(inv,p)
        assert(not p.PreventExecution,'stored gun blocked')
        assert(inv.TryPutItem(ammo,0,false,false,actor,false,false,true,false,false))
    elseif mode=='auto' then
        assert(callbacks.tsm_reload_loose_auto_slot(inv,p)==-1 and p.PreventExecution)
    elseif mode=='removed' then
        assert(icon() and p.PreventExecution)
        tick(1)
        source.RemoveItem(ammo)
        tick(150)
        assert(not loaded(ammo),'ammo moved after removal')
        return true
    elseif mode=='wrong' or mode=='full' then
        accepted=callbacks.tsm_reload_loose_drag(inv,p)
        assert(not accepted and not inv.CanBePutInSlot(ammo,0,false))
        tick(150)
        assert(ammo.ParentInventory==source)
        return true
    elseif mode=='network' then
        Game.IsMultiplayer=true
        packets={}
        assert(icon() and p.PreventExecution)
        if noBridge and other then
            local extra={user=actor,item=other,index=p['index'],triggerOnInsertedEffects=true}
            assert(callbacks.tsm_reload_loose_held_slot(actor.Inventory,extra))
        end
        assert(icon(),'repeated callback')
        tick(1)
        assert(#packets==1 and packets[1]==packet,'wrong message')
        assert(not loaded(ammo) and (not other or not loaded(other)))
        return true
    elseif mode=='server' or mode=='foreign' then
        local receive=receivers.tsm_reload_shells_v1
        packet.BitPosition=0
        receive(packet,client)
        packet.BitPosition=0
        receive(packet,client)
        assert(not loaded(ammo))
        if mode=='foreign' then
            tick(180)
            assert(ammo.ParentInventory==source and not loaded(ammo),'foreign request accepted')
            return true
        end
    else
        if mode=='slot' or mode=='tube' then accepted=callbacks.tsm_reload_loose_drag(inv,p)
        else accepted=icon() end
        assert(accepted and p.PreventExecution and not loaded(ammo),'move was not queued')
        if mode=='stack' then assert(icon(),'repeated callback must succeed') end
    end
    tick(180)
    assert(loaded(ammo),'shell missing after '..mode)
    if other then assert(loaded(other),'stack did not load') end
    if mode=='tube' then assert(inv.GetItemAt(1)==ammo,'wrong tube') end
    assert(TSM_LuaReload.engine.count==0,'reload still running')
    callbacks.roundEnd()
    return true
end

-- The inventory operation is native. Only dispatch the resulting hooks here.
function magazineCheck(mode,gun,ammo,actor)
    Character.Controlled=actor
    Game.IsMultiplayer=SERVER or mode=='snapshot'
    local inv=gun.OwnInventory
    local states=TSM_LuaReload.engine.states
    local function tick(dt) callbacks.think(dt) end
    local function gate(blocked)
        local p={}
        callbacks.tsm_reload_fire_gate({Item=gun},p)
        assert((p.PreventExecution==true)==blocked,'unexpected fire gate '..mode)
    end
    local function seated(effects)
        callbacks.tsm_reload_insert({Item=gun},{containedItem=ammo,triggerOnInsertedEffects=effects})
    end
    local function insert(effects)
        assert(inv.TryPutItem(ammo,0,false,false,actor,false,false,effects,false,false),'native insert')
        assert(ammo.ParentInventory==inv,'magazine missing')
        seated(effects)
    end
    if mode=='snapshot' then
        receivers.tsm_reload_v1(packet) -- initial broadcast
        receivers.tsm_reload_v1(packet) -- later progress snapshot
        tick(.01)
        local s=states[gun.ID]
        assert(s and s.magazine and s.elapsed>.01 and not s.paused,'snapshot progress lost')
        gate(true)
        tick(s.plan.duration-s.elapsed+.01)
        gate(false)
        callbacks.roundEnd()
        return true
    end
    if mode=='preload' then
        Game.RoundStarted=false
        insert(false)
        Game.RoundStarted=true
        gate(false)
        assert(not states[gun.ID],'save restoration triggered reload')
        callbacks.roundEnd()
        return true
    end
    insert(mode~='silent')
    local s=states[gun.ID]
    assert(s and s.magazine and s.elapsed==0,'no immediate magazine cycle')
    local duration=s.plan.duration
    gate(true)
    tick(duration*.4)
    assert(not s.paused and s.elapsed>duration*.39,'timer suspended')
    seated(false)
    assert(states[gun.ID]==s and s.elapsed>duration*.39,'duplicate insertion reset')
    if mode=='network' then
        receivers.tsm_reload_snapshot_v1(nil,client)
        return true
    elseif mode=='remove' then
        inv.RemoveItem(ammo)
        callbacks.tsm_reload_remove({Item=gun},{containedItem=ammo})
        assert(not states[gun.ID],'removed magazine kept timer')
        gate(false)
        insert(true)
        s=states[gun.ID]
        assert(s and s.elapsed==0,'reinsert skipped')
        tick(duration*.4)
    elseif mode=='handoff' then
        actor.Inventory.RemoveItem(gun)
        tick(duration*.1)
        assert(s.elapsed>duration*.49,'dropped gun paused')
        return true
    end
    tick(duration*.59)
    gate(true)
    tick(duration*.02)
    gate(false)
    seated(true)
    gate(false)
    assert(not states[gun.ID] and inv.GetItemAt(0)==ammo,'completion changed inventory or restarted')
    if mode=='stored' then
        actor.Inventory.RemoveItem(gun)
        return true
    end
    callbacks.roundEnd()
    return true
end

function finishHandoff(gun,ammo,actor)
    Character.Controlled=actor
    local s=TSM_LuaReload.engine.states[gun.ID]
    if s then callbacks.think(s.plan.duration*.51) end
    local p={}
    callbacks.tsm_reload_fire_gate({Item=gun},p)
    assert(not p.PreventExecution and not TSM_LuaReload.engine.states[gun.ID],'redraw restarted timer')
    assert(gun.OwnInventory.GetItemAt(0)==ammo)
    callbacks.roundEnd()
    return true
end
