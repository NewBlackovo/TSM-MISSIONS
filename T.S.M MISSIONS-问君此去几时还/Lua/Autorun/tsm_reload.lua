-- TSM Lua Reload. All gameplay decisions are authoritative; no ammo is spawned/deleted.
local path = ...
local FixedTiming = LuaUserData.CreateStatic('Barotrauma.Timing', true)
if TSM_LuaReload then
    error('[TSM换弹] 重复加载，请只启用一份换弹重制。')
end
local Core = dofile(path .. '/Lua/Reload/core.lua')
local Profiles = dofile(path .. '/Lua/Reload/profiles.lua')
for name, profile in pairs(dofile(path .. '/Lua/Reload/crewprofiles.lua')) do
    Profiles[name] = profile
    if name ~= string.lower(name) then
        Profiles[string.lower(name)] = profile
    end
end
local ready = false
local function authority()
    return SERVER or not Game.IsMultiplayer
end
local NET = 'tsm_reload_v1'
local objects, blocked, sequences, pending = {}, {}, {}, {}
local observedMagazines = {}
local tickClock = 0
local shellQueues = {}
local heldShellPoses = {}
local stockPoseOnly = true
local chargeLocks = {}
-- 换弹事件会改武器耐久（例如双管猎枪换弹中把耐久设为 0 来锁枪，完成时再设回）。
-- 这里记下换弹开始改耐久之前的值：换弹没完成就结束时（取下子弹、切枪、巡回结束）恢复回去，
-- 否则耐久会停在 0，下一巡回打不响，只能再完整换一次弹。
local conditionBefore = {}
local insertingShell
local shellFinish
local SHELL_REQUEST = 'tsm_reload_shells_v1'
local MAX_SHELL_REQUEST = 32
local shellRate = {}
local serverReload
local sounds, warnings = {}, {}
local cacheUse, cacheClock = {}, 0
local function warn(key, err)
    if warnings[key] then
        return
    end;
    warnings[key] = true
    print('[TSM换弹] ' .. key .. ': ' .. tostring(err))
end
local function id(item)
    return item and item.Prefab and item.Prefab.Identifier.Value
end
local function config(item)
    return item and Profiles[id(item)]
end
local function resolveAmmo(cfg, ammo)
    local aid = id(ammo);
    if not aid then
        return nil
    end
    if cfg.ammo[aid] then
        return cfg.ammo[aid]
    end
    for gi, g in ipairs(cfg.groups) do
        for _, token in ipairs(g.tokens) do
            if token == aid or ammo.HasTag(token) then
                local m = {group = gi, kind = 'normal', extra = 0};
                cfg.ammo[aid] = m;
                return m
            end
        end
    end
end
local function owner(item)
    local o = item.GetRootInventoryOwner()
    if o and LuaUserData.IsTargetType(o, 'Barotrauma.Character') then
        return o
    end
end
-- 枪还在手上。拿在手上的换弹只有死亡会打断：眩晕、昏迷都照常装完。
local function holds(item, char)
    if not char or char.Removed or char.IsDead then
        return false
    end
    for held in char.HeldItems do
        if held == item then
            return true
        end
    end
    return false
end
local function stunned(char)
    return char ~= nil and char.Stun > 0
end
-- 能主动操作这把枪：拿在手上、清醒且没有眩晕（用于开始换弹、处理客户端请求）
local function isHeld(item, char)
    return holds(item, char) and not char.IsUnconscious and not stunned(char)
end
-- Initialize optional pose APIs on first use. A missing static descriptor
-- must not prevent the inventory hooks or the firing gate from registering.
-- 新版 LuaCs 默认会询问是否运行 C#；玩家拒绝时这个类型不存在，这里返回 false，调用方降级处理，不再每帧报错。
local poseAccess, poseAccessFailed
local function preparePoseAccess()
    if poseAccess then
        return true
    end
    if poseAccessFailed then
        return false
    end
    local name = 'Barotrauma.TSM.ReloadPoseAccess'
    local ok, res = pcall(function()
        LuaUserData.RegisterType(name)
        return LuaUserData.CreateStatic(name)
    end)
    if ok and res then
        poseAccess = res;
        return true
    end
    poseAccessFailed = true
    warn('pose access', tostring(res) .. '（找不到 C# ' .. name .. '，LuaCs 可能未启用 C#；逐发装填改走原版库存接口）')
    return false
end
local function makeVector2(x, y)
    return {x = x, y = y}
end
local function movePoint(hold, f, a, b, t)
    poseAccess.SetPoint(hold, f, a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t)
end
local function lockCharge(item)
    if chargeLocks[item.ID] then
        return
    end
    local weapon = item.GetComponentString('RangedWeapon')
    if not weapon then
        return
    end
    if not preparePoseAccess() then
        return
    end
    local previous = poseAccess.ReadChargeLimit(weapon)
    poseAccess.ChargeLimit(weapon, 999)
    chargeLocks[item.ID] = {item = item, weapon = weapon, previous = previous}
end
local function restoreCharge(key)
    local lock = chargeLocks[key]
    if not lock then
        return
    end
    chargeLocks[key] = nil
    if not lock.item.Removed and poseAccess.ReadChargeLimit(lock.weapon) == 999 then
        poseAccess.ChargeLimit(lock.weapon, lock.previous)
    end
end
local function setChargeLock(item)
    local ok, err = pcall(lockCharge, item)
    if not ok then
        warn('charge ' .. id(item), err)
    end
end
local poseFields = {'HoldPos', 'AimPos', 'HoldAngle', 'AimAngle', 'Handle1', 'Handle2'}
local angleFields = {HoldAngle = true, AimAngle = true}
local function writePose(hold, pose)
    for _, field in ipairs(poseFields) do
        local v = pose[field]
        if v ~= nil then
            if angleFields[field] then
                poseAccess.SetAngle(hold, field, v)
            else
                poseAccess.SetPoint(hold, field, v.x, v.y)
            end
        end
    end
end

-- 解析 profile 事件里的姿势参数（"x,y" 与角度字符串）为可直接写入 Holdable 的字段
local poseKeyMap = {holdpos = 'HoldPos', aimpos = 'AimPos', holdangle = 'HoldAngle', aimangle = 'AimAngle', handle1 = 'Handle1', handle2 = 'Handle2'}
local function parsePose(pose)
    if not pose then
        return nil
    end
    local to = {}
    for k, v in pairs(pose) do
        local f = poseKeyMap[k]
        if f then
            if angleFields[f] then
                local n = tonumber(v)
                if n then
                    to[f] = n
                end
            else
                local x, y = tostring(v):match('^%s*([%d%.%-]+)%s*,%s*([%d%.%-]+)%s*$')
                if x and y then
                    to[f] = makeVector2(tonumber(x), tonumber(y))
                end
            end
        end
    end
    if next(to) then
        return to
    end
end
local function snapshot(h)
    preparePoseAccess()
    local r = {}
    for _, f in ipairs(poseFields) do
        if angleFields[f] then
            r[f] = poseAccess.Angle(h, f)
        else
            r[f] = makeVector2(poseAccess.Coordinate(h, f, true), poseAccess.Coordinate(h, f, false))
        end
    end
    return r
end
local function restore(s)
    if s.item and not s.item.Removed and s.hold and s.saved then
        local ok, err = pcall(writePose, s.hold, s.saved)
        if not ok then
            warn('pose restore ' .. id(s.item), err)
        end
    end
end
local function releaseShellPose(key)
    local pose = heldShellPoses[key]
    if pose then
        heldShellPoses[key] = nil
        restore(pose)
    end
end
-- 停止一个换弹声音：优先走 C# 的 ReloadPoseAccess.StopReloadSound，失败再退回 Lua 直接调用。
-- 两种方式都失败时打一次警告（以前是静默失败，导致上一次换弹的声音停不掉、和新的叠在一起）。
local function stopChannel(channel)
    local ok, err = pcall(function()
        poseAccess.StopReloadSound(channel)
    end)
    if ok then
        return
    end
    local ok2, err2 = pcall(function()
        channel.Dispose()
    end)
    if not ok2 then
        warn('sound stop', tostring(err) .. ' / ' .. tostring(err2))
    end
end
local function channelPlaying(channel)
    local ok, playing = pcall(function()
        return poseAccess.IsReloadSoundPlaying(channel)
    end)
    if ok then
        return playing
    end
    local ok2, playing2 = pcall(function()
        return channel.IsPlaying
    end)
    if not ok2 then
        warn('sound state', tostring(playing) .. ' / ' .. tostring(playing2))
        return false
    end
    return playing2
end
local function stopAudio(s)
    for _, channel in ipairs(s.channels or {}) do
        stopChannel(channel)
    end
    s.channels = {};
    s.audioFiles = {};
    s.awaitingAudio = {}
end
local engine
local function loadSound(file)
    cacheClock = cacheClock + 1;
    cacheUse[file] = cacheClock
    if sounds[file] then
        return sounds[file]
    end
    local count = 0;
    local oldest, age = nil, math.huge
    for name in pairs(sounds) do
        count = count + 1;
        local active = false
        if engine then
            for _, s in pairs(engine.states) do
                if s.audioFiles and s.audioFiles[name] then
                    active = true;
                    break
                end
            end
        end
        if not active and (cacheUse[name] or 0) < age then
            oldest = name;
            age = cacheUse[name] or 0
        end
    end
    if count >= 32 then
        if not oldest then
            cacheUse[file] = nil;
            return nil
        end
        sounds[oldest].Dispose();
        sounds[oldest] = nil;
        cacheUse[oldest] = nil
    end
    local ok, v = pcall(function()
        return Game.SoundManager.LoadSound(file)
    end)
    if ok then
        sounds[file] = v;
        return v
    end
    warn('sound ' .. file, v)
end
local function context(item, char)
    local c = {slots = {}, afflictions = {}, skills = {weapons = char and char.GetSkillLevel('weapons') or 0}}
    local inv = item.OwnInventory
    for i = 0, inv.Capacity - 1 do
        local v = inv.GetItemAt(i)
        if v then
            local tags = {}
            for token in tostring(v.Tags):gmatch('[^,]+') do
                tags[token] = true
            end
            c.slots[i] = {id = id(v), tags = tags}
        end
    end
    for _, aff in ipairs({'tsm_reload_grip_buff', 'tsm_mounts_grip_buff', 'tsm_grip_rk1_buff'}) do
        c.afflictions[aff] = char and char.CharacterHealth.GetAfflictionStrengthByIdentifier(aff) or 0
    end
    -- Read the actual reload grip. Recent attachment packages stopped applying
    -- the legacy character affliction, and a stored buff can belong to another gun.
    c.afflictions.tsm_reload_grip_buff = 0
    c.afflictions.tsmattachment_tsm_shotgun_bulletbag_reload = 0
    for _, slot in pairs(c.slots) do
        if slot.id == 'tsm_grip_reload' then
            c.afflictions.tsm_reload_grip_buff = 1
        end
        if slot.id == 'tsm_shotgun_bulletbag' then
            c.afflictions.tsmattachment_tsm_shotgun_bulletbag_reload = 1
        end
    end
    c.afflictions.tsmattachment_tsm_reload_grip_buff = c.afflictions.tsm_reload_grip_buff
    return c
end
local function broadcast(s, op, client)
    if not SERVER or not Game.IsMultiplayer then
        return
    end
    local m = Networking.Start(NET)
    -- Op 4 carries the same start payload, including late-join snapshots.
    -- A remote client need not see the magazine in its inventory yet.
    m.WriteByte(op == 1 and s.magazine and 4 or op);
    m.WriteUInt16(s.key);
    m.WriteUInt32(s.sequence or 0)
    if op == 1 then
        m.WriteString(id(s.item));
        m.WriteSingle(s.plan.duration);
        m.WriteSingle(s.elapsed)
        m.WriteUInt16(#s.plan.events)
        for _, ev in ipairs(s.plan.events) do
            m.WriteByte(ev.group);
            m.WriteByte(ev.sourceIndex);
            m.WriteSingle(ev.time)
            m.WriteSingle(ev.sounds[1] and ev.sounds[1].duration or 0)
        end
    end
    if client then
        Networking.Send(m, client.Connection)
    else
        for c in Client.ClientList do
            if c.Connection then
                Networking.Send(m, c.Connection)
            end
        end
    end
end
local function boltBeat(plan)
    local selected
    for _, event in ipairs(plan.events) do
        for _, sound in ipairs(event.sounds or {}) do
            for _, marker in ipairs(sound.markers or {}) do
                local t = event.time + marker / Core.playbackRate(sound)
                if t >= plan.duration * .5 and t <= plan.duration and (not selected or t > selected) then
                    selected = t
                end
            end
        end
    end
    return selected or plan.duration * .80
end
local trialPlayer
-- 这些重武器在 profiles 里编排了自己的分阶段姿势，由 preparePose 播放，不启用通用 C# 试验动作
local POSE_DRIVEN = {tsm_rpg = true, tsm_bazooka = true}
local function beginTrial(s)
    if SERVER or not stockPoseOnly or not config(s.item) or POSE_DRIVEN[id(s.item)] then
        return
    end
    local ok, active = pcall(function()
        if not trialPlayer then
            local name = 'Barotrauma.TSM.TrialReloadMotion'
            LuaUserData.RegisterType(name)
            trialPlayer = LuaUserData.CreateStatic(name)
        end
        local first = s.plan.events[1]
        local group = first and config(s.item).groups[first.group]
        return trialPlayer.Begin(s.item, group and group.loose == true or false, s.plan.duration, boltBeat(s.plan))
    end)
    if ok then
        s.trial = active
    else
        warn('trial begin', active)
    end
end
local function endTrial(s)
    if s.trial then
        trialPlayer.Finish(s.item);
        s.trial = nil
    end
end
local backend = {}
function backend.start(s)
    local o = objects[s.key];
    s.item = o.item;
    s.hold = s.item.GetComponentString('Holdable')
    local first = s.plan.events[1]
    local loose = stockPoseOnly and first and config(s.item).groups[first.group].loose
    local held = heldShellPoses[s.key]
    if held and (not loose or held.item ~= s.item) then
        releaseShellPose(s.key);
        held = nil
    end
    if held then
        s.saved = held.saved
        if held.raised then
            s.transition = {applied = true}
        end
    elseif preparePoseAccess() then
        local ok, saved = pcall(snapshot, s.hold)
        if ok then
            s.saved = saved
            if loose then
                heldShellPoses[s.key] = {item = s.item, hold = s.hold, saved = saved}
            end
        else
            s.poseDisabled = true;
            warn('pose ' .. id(s.item), saved)
        end
    else
        s.poseDisabled = true
    end
    s.channels = {};
    s.audioFiles = {};
    s.awaitingAudio = {};
    s.pose = {};
    s.applied = {};
    s.sequence = o.sequence;
    s.ammo = o.ammo;
    s.magazine = o.magazine
    blocked[s.key] = s.item
    setChargeLock(s.item)
    beginTrial(s)
end
function backend.status(s)
    if s.item.Removed then
        return 'removed'
    end
    if s.shell then
        if not holds(s.item, s.shell.actor) then
            -- 枪还在本人身上（收枪/切武器）只暂停；离开本人才取消这一发
            return owner(s.item) == s.shell.actor and 'paused' or 'removed'
        end
        return 'held'
    end
    if s.ammo and s.ammo.ParentInventory ~= s.item.OwnInventory then
        return 'removed'
    end
    -- Once seated, a detachable magazine uses the gun's clock. The shell
    -- queue above still needs its loader because those rounds have not moved.
    if s.magazine then
        return 'held'
    end
    if s.paused and tickClock < (s.nextResumeCheck or 0) then
        return 'paused'
    end
    if s.paused then
        s.nextResumeCheck = tickClock + .1
    end
    local o = owner(s.item)
    if not holds(s.item, o) then
        return 'paused'
    end
    return 'held'
end
function backend.pause(s)
    s.pausedBy = s.shell and s.shell.actor or owner(s.item)
    endTrial(s)
    stopAudio(s);
    restore(s);
    s.transition = nil
    if heldShellPoses[s.key] then
        heldShellPoses[s.key].raised = false
    end
end
local function preparePose(s, ev)
    if s.trial or heldShellPoses[s.key] then
        return
    end
    if ev == nil then
        -- 重新拿起武器时：采用下一个待播放事件的姿势
        local nextEv = s.plan and s.plan.events[s.next]
        if nextEv and nextEv.pose and next(nextEv.pose) then
            ev = nextEv
        end
    end
    local to = ev and parsePose(ev.pose)
    if not to then
        -- 分段动作保留自己的起始姿态。其他枪如果没有自定义动作，仍使用默认翘枪。
        if ev and (s.transition or POSE_DRIVEN[id(s.item)]) then
            return
        end
        -- 兜底：默认翘枪姿势
        local stockPose = makeVector2(20, -40)
        to = {HoldPos = stockPose, AimPos = stockPose, HoldAngle = 70, AimAngle = 70}
    end
    if s.transition and not s.transition.applied then
        -- 上一段过渡尚未播完（例如补同步回放）：直接更新目标姿势
        s.transition.to = to
        s.pose = to
        return
    end
    s.transition = {
        from = snapshot(s.hold),
        to = to,
        start = s.elapsed,
        duration = math.min(.10, s.plan.duration * .32)
    }
    s.pose = s.transition.to
end
local function poseStep(s, fn, ...)
    if s.poseDisabled then
        return
    end
    local ok, err = pcall(fn, s, ...)
    if not ok then
        s.poseDisabled = true;
        s.transition = nil
        restore(s)
        warn('pose ' .. id(s.item), err)
    end
end
function backend.resume(s)
    stopAudio(s);
    restore(s)
    if owner(s.item) ~= s.pausedBy then
        -- 枪换了主人：从头换弹
        s.elapsed = 0;
        s.next = 1;
        s.pose = {};
        beginTrial(s)
        return
    end
    -- 收枪/切武器后拿回来：保留进度，接着装填；重新举起换弹姿势
    s.pose = {};
    s.transition = nil
    poseStep(s, preparePose)
    beginTrial(s)
end
local function playReadySound(s, asset, sound, file)
    local ok, channel = pcall(function()
        return poseAccess.PlayReloadSound(asset, s.item, tonumber(sound.volume) or .7,
        tonumber(sound.range) or 250, Core.playbackRate(sound))
    end)
    if ok and channel then
        s.channels[#s.channels + 1] = channel
    elseif not ok then
        warn('sound playback ' .. file, channel)
    end
end
function backend.event(s, ev)
    poseStep(s, preparePose, ev)
    if authority() and ev.condition and not s.applied[ev] then
        if conditionBefore[s.key] == nil then
            conditionBefore[s.key] = s.item.Condition
        end
        if ev.set then
            s.item.Condition = ev.condition
        else
            s.item.Condition = s.item.Condition + ev.condition
        end
        s.applied[ev] = true
    end
    if not SERVER then
        for _, sound in ipairs(ev.sounds or {}) do
            local file = path .. '/' .. sound.asset
            local asset = loadSound(file)
            s.audioFiles[file] = true
            if asset then
                if asset.Loading then
                    s.awaitingAudio[#s.awaitingAudio + 1] = {asset = asset, sound = sound, file = file, untilTime = ev.time + sound.duration}
                else
                    playReadySound(s, asset, sound, file)
                end
            end
        end
        for _, particle in ipairs(ev.particles or {}) do
            pcall(function()
                Game.ParticleManager.CreateParticle(particle.particle, s.item.WorldPosition, Vector2.__new(0, 100))
            end)
        end
    end
end
local function animatePose(s)
    local t = s.transition
    if not t or t.applied then
        return
    end
    local p = math.min(1, math.max(0, (s.elapsed - t.start) / t.duration))
    local blend = p * p * (3 - 2 * p)
    for f, v in pairs(t.to) do
        local from = t.from[f]
        if angleFields[f] then
            poseAccess.SetAngle(s.hold, f, from + (v - from) * blend)
        else
            movePoint(s.hold, f, from, v, blend)
        end
    end
    t.applied = p == 1
    if t.applied and heldShellPoses[s.key] then
        heldShellPoses[s.key].raised = true
    end
end
function backend.animate(s)
    poseStep(s, animatePose)
    if s.trial then
        local ok, err = pcall(trialPlayer.Sample, s.item, s.elapsed)
        if not ok then
            endTrial(s);
            warn('trial animation', err)
        end
    end
    for i = #s.awaitingAudio, 1, -1 do
        local entry = s.awaitingAudio[i]
        if s.elapsed >= entry.untilTime then
            table.remove(s.awaitingAudio, i)
        elseif not entry.asset.Loading then
            playReadySound(s, entry.asset, entry.sound, entry.file)
            table.remove(s.awaitingAudio, i)
        end
    end
    -- Only active channels are tracked, only active reloads are visited.
    for i = #s.channels, 1, -1 do
        local ch = s.channels[i]
        if not channelPlaying(ch) then
            stopChannel(ch)
            table.remove(s.channels, i)
        elseif not s.fixedSoundPosition then
            local moved = pcall(function()
                return poseAccess.MoveReloadSound(ch, s.item)
            end)
            if not moved then
                s.fixedSoundPosition = true
            end
        end
    end
end
function backend.finish(s, reason)
    endTrial(s)
    stopAudio(s)
    -- 被新换弹替换时保留记录，交给接手的那次换弹；其他情况：完成则丢弃记录，未完成则恢复耐久
    if reason ~= 'replaced' then
        local before = conditionBefore[s.key]
        if before ~= nil then
            conditionBefore[s.key] = nil
            if reason ~= 'complete' and authority() and not s.item.Removed then
                s.item.Condition = before
            end
        end
    end
    local held = heldShellPoses[s.key]
    if not held then
        restore(s)
    elseif reason ~= 'complete' and reason ~= 'replaced' then
        releaseShellPose(s.key)
    end
    if reason ~= 'replaced' then
        blocked[s.key] = nil;
        objects[s.key] = nil
    end
    if authority() and s.shell then
        shellFinish(s, reason)
    end
    if reason ~= 'replaced' and not shellQueues[s.key] and not heldShellPoses[s.key] then
        restoreCharge(s.key)
    end
    if authority() then
        if not (held and s.shell and reason == 'complete') then
            broadcast(s, 2)
        end
    end
end
engine = Core.new(backend)
local function start(item, ammo, magazine)
    -- Inventory restoration can already have a character owner while the round
    -- is still loading. Its preloaded magazine must remain immediately ready.
    if not Game.RoundStarted then
        return
    end
    local cfg = config(item);
    local mag = cfg and resolveAmmo(cfg, ammo)
    if not mag or cfg.groups[mag.group].loose or id(item) == 'tsm_qbs' then
        return
    end
    local char = owner(item)
    -- Unowned magazines use base timing plus the gun's actual attachments.
    if not char and not magazine then
        return
    end
    local key = item.ID
    local plan, why = Core.plan(cfg, id(ammo), context(item, char))
    if not plan then
        warn('profile ' .. id(item), why);
        return
    end
    if not engine.states[key] or (not cfg.sequential and engine.states[key].token ~= ammo.ID) then
        sequences[key] = (sequences[key] or 0) + 1
        objects[key] = {item = item, ammo = ammo, sequence = sequences[key], magazine = magazine}
    end
    local ok, err
    if cfg.sequential and engine.states[key] then
        ok, err = engine:append(key, plan, ammo.ID)
    else
        ok, err = engine:begin(key, plan, ammo.ID)
    end
    if ok then
        local s = engine.states[key];
        sequences[key] = (sequences[key] or 0) + 1;
        s.sequence = sequences[key]
        broadcast(s, 1)
    elseif err ~= 'duplicate' then
        warn('start ' .. id(item), err)
    end
end

local function isDetachableMagazine(cfg, ammo)
    if not cfg or not ammo or not ammo.OwnInventory or not ammo.HasTag('magazine') then
        return false
    end
    local profile = resolveAmmo(cfg, ammo)
    return profile and not cfg.groups[profile.group].loose
end

local function rememberMagazine(item, ammo)
    observedMagazines[item.ID] = {item = item, ammo = ammo}
end

-- Fallback for inventory changes which bypass OnItemContained entirely.
-- First sight of a preloaded weapon leaves it ready.
local function checkMagazineChange(item)
    local cfg = config(item)
    if not cfg or not item.OwnInventory then
        return
    end
    local ammo = item.OwnInventory.GetItemAt(0)
    if not isDetachableMagazine(cfg, ammo) then
        return
    end
    local previous = observedMagazines[item.ID]
    if previous and previous.item == item and previous.ammo == ammo then
        return
    end
    rememberMagazine(item, ammo)
    if previous and previous.item == item then
        start(item, ammo, true)
    end
end

-- Gate the actual firing entry. Native shot cooldown, charge time, damage and ammo use remain intact.
Hook.Patch('tsm_reload_fire_gate', 'Barotrauma.Items.Components.RangedWeapon', 'Use',
{'System.Single', 'Barotrauma.Character'}, function(instance, p)
    if not ready then
        return
    end
    local item = instance.Item
    if Game.RoundStarted and authority() and not engine.states[item.ID] then
        checkMagazineChange(item)
    end
    local queue = shellQueues[item.ID]
    if blocked[item.ID] == item or (queue and queue.item == item and queue.first <= queue.last and holds(item, queue.actor)) then
        p.PreventExecution = true
        return false
    end
end, Hook.HookMethodType.Before)
Hook.Patch('tsm_reload_insert', 'Barotrauma.Items.Components.ItemContainer', 'OnItemContained',
{'Barotrauma.Item', 'System.Boolean'}, function(container, p)
    if not ready or not Game.RoundStarted or not authority() then
        return
    end
    local item, ammo = container.Item, p['containedItem']
    local cfg = config(item)
    if not cfg or not ammo or not item.OwnInventory or ammo.ParentInventory ~= item.OwnInventory then
        return
    end
    local magazine = isDetachableMagazine(cfg, ammo)
    if magazine then
        -- Inventory swaps can suppress inserted effects or report the same
        -- insertion twice. Only an actual removal permits a new cycle.
        local last = observedMagazines[item.ID]
        if last and last.item == item and last.ammo == ammo then
            return
        end
        rememberMagazine(item, ammo)
    elseif p['triggerOnInsertedEffects'] == false then
        return
    end
    start(item, ammo, magazine)
end, Hook.HookMethodType.After)
-- Queue item references only. The native inventory move happens when the shell
-- animation completes, with the actor, source inventory and slot checked again.
local function isItem(entity)
    return entity and LuaUserData.IsTargetType(entity, 'Barotrauma.Item')
end
local function isLooseShell(cfg, ammo)
    local profile = resolveAmmo(cfg, ammo)
    return profile and cfg.groups[profile.group].loose
end
local function canLoadShell(item, cfg, ammo, actor)
    if not ammo or ammo.Removed or ammo.Condition <= 0 then
        return false
    end
    local source = ammo.ParentInventory
    if not source or source == item.OwnInventory or not isLooseShell(cfg, ammo) then
        return false
    end
    if owner(ammo) == actor then
        return true
    end
    return actor.CanAccessInventory(source) and actor.CanInteractWith(ammo)
end
local function shellSlot(item, cfg, ammo, preferred)
    local inv = item.OwnInventory
    if preferred and cfg.looseSlots[tostring(preferred)] and inv.CanBePutInSlot(ammo, preferred, false) then
        return preferred
    end
    for slot = 0, inv.Capacity - 1 do
        if slot ~= preferred and cfg.looseSlots[tostring(slot)] and inv.CanBePutInSlot(ammo, slot, false) then
            return slot
        end
    end
end
local function enqueueShells(item, actor, ammoList, preferred)
    if not Game.RoundStarted or not item or item.Removed or not item.OwnInventory or not isHeld(item, actor) then
        return false
    end
    local cfg = config(item)
    if not cfg or not cfg.looseSlots then
        return false
    end
    local queue = shellQueues[item.ID]
    if queue and (queue.item ~= item or queue.actor ~= actor) then
        return false
    end
    local added = false
    for _, ammo in ipairs(ammoList) do
        if canLoadShell(item, cfg, ammo, actor) and shellSlot(item, cfg, ammo, preferred) then
            if not queue then
                queue = {item = item, actor = actor, first = 1, last = 0, seen = {}, rounds = {}}
                shellQueues[item.ID] = queue
                setChargeLock(item)
            end
            if queue.last - queue.first + 1 >= MAX_SHELL_REQUEST then
                break
            end
            if not queue.seen[ammo.ID] then
                queue.last = queue.last + 1
                queue.rounds[queue.last] = {ammo = ammo, source = ammo.ParentInventory, preferred = preferred}
                queue.seen[ammo.ID] = true
                added = true
            end
        end
    end
    return added
end
-- The old XML locked firing once for a full reload. Divide that budget by the
-- physical capacity, including both tubes where fitted, so top-ups are proportional.
local function timeShell(plan, item, cfg, ammo)
    local inventory = item.OwnInventory
    local hasBridge = preparePoseAccess()
    local capacity = 0
    for slot in pairs(cfg.looseSlots) do
        local index = tonumber(slot)
        if hasBridge then
            capacity = capacity + poseAccess.ShellCapacity(inventory, ammo, index)
        else
            capacity = capacity + math.min(ammo.Prefab.GetMaxStackSize(inventory), inventory.Container.GetMaxStackSize(index))
        end
    end
    if capacity <= 1 then
        return
    end
    local scale = 1 / capacity
    plan.duration = plan.duration * scale
    for _, event in ipairs(plan.events) do
        event.time = event.time * scale
        for _, sound in ipairs(event.sounds or {}) do
            sound.duration = sound.duration * scale
        end
    end
end
local function endShellQueue(key)
    shellQueues[key] = nil
    if stockPoseOnly then
        releaseShellPose(key)
        sequences[key] = (sequences[key] or 0) + 1
        broadcast({key = key, sequence = sequences[key]}, 3)
    end
    restoreCharge(key)
end
local function serviceShellQueues()
    for key, queue in pairs(shellQueues) do
        local item, actor = queue.item, queue.actor
        if engine.states[key] then
            -- The active stage already checks weapon ownership and interruption.
        elseif item.Removed or queue.first > queue.last or (not holds(item, actor) and owner(item) ~= actor) then
            endShellQueue(key)
        elseif not holds(item, actor) then
            -- 收枪（枪仍在本人身上）：队列保留，拿回来后继续装下一发
        elseif engine.count < engine.maxActive then
            local cfg = config(item)
            while queue.first <= queue.last do
                local entry = queue.rounds[queue.first]
                queue.rounds[queue.first] = nil;
                queue.first = queue.first + 1
                local ammo = entry.ammo
                if ammo.ParentInventory == entry.source and canLoadShell(item, cfg, ammo, actor) then
                    local slot = shellSlot(item, cfg, ammo, entry.preferred)
                    local plan = slot and Core.plan(cfg, id(ammo), context(item, actor), cfg.looseSlots[tostring(slot)])
                    if plan then
                        local ok, err = pcall(timeShell, plan, item, cfg, ammo)
                        if not ok then
                            warn('shell timing ' .. id(item), err)
                        end
                        sequences[key] = (sequences[key] or 0) + 1
                        objects[key] = {item = item, sequence = sequences[key]}
                        engine:begin(key, plan, ammo.ID)
                        local state = engine.states[key]
                        state.shell = {actor = actor, ammo = ammo, source = entry.source, slot = slot}
                        state.elapsed = math.min(queue.carry or 0, plan.duration)
                        queue.carry = nil
                        broadcast(state, 1)
                        break
                    end
                end
                queue.seen[ammo.ID] = nil
            end
            if not engine.states[key] and queue.first > queue.last then
                endShellQueue(key)
            end
        end
    end
end
shellFinish = function(state, reason)
    local entry = state.shell
    local queue = shellQueues[state.key]
    if queue then
        queue.seen[entry.ammo.ID] = nil
    end
    if reason ~= 'complete' then
        shellQueues[state.key] = nil;
        return
    end
    if queue then
        queue.carry = state.overrun
    end
    local item, actor, ammo = state.item, entry.actor, entry.ammo
    if item.Removed or not holds(item, actor) or ammo.ParentInventory ~= entry.source or
    not canLoadShell(item, config(item), ammo, actor) then
        return
    end
    local slot = shellSlot(item, config(item), ammo, entry.slot)
    if not slot then
        return
    end
    local inventory = item.OwnInventory
    insertingShell = ammo
    local ok, inserted = pcall(function()
        if preparePoseAccess() then
            local bridgeOk, result = pcall(function()
                return poseAccess.CommitShell(inventory, ammo, slot, actor)
            end)
            if bridgeOk then
                return result
            end
            warn('shell bridge ' .. id(item), result)
            if ammo.ParentInventory ~= entry.source then
                return ammo.ParentInventory == inventory
            end
        end
        -- Match the C# transaction: no swapping, combining or inserted effects.
        -- Synchronize the two settled inventories rather than broadcasting a drop.
        if not inventory.TryPutItem(ammo, slot, false, false, actor, false, false, false, false, false) then
            return false
        end
        if SERVER then
            entry.source.CreateNetworkEvent()
            inventory.CreateNetworkEvent()
        end
        return true
    end)
    insertingShell = nil
    if not ok or not inserted then
        warn('shell insert ' .. id(item), ok and '库存拒绝装入这发子弹' or inserted)
    end
end
-- The inventory reports one move per item. A callback may start anywhere
-- in the drag list. Only acknowledge a duplicate after the first move succeeded.
local acceptedDrag, outgoingDrags = {}, {}
local function draggedShells(item, cfg, ammo, actor)
    if not preparePoseAccess() then
        return {ammo}
    end
    local result, found = {ammo}, false
    local count = poseAccess.DraggedItemCount()
    for i = 0, count - 1 do
        local shell = poseAccess.DraggedItem(i)
        if shell == ammo then
            found = true
        elseif #result < MAX_SHELL_REQUEST and canLoadShell(item, cfg, shell, actor) then
            result[#result + 1] = shell
        end
    end
    return found and result or {ammo}
end
local function requestShells(item, actor, selected, destination)
    if authority() then
        return enqueueShells(item, actor, selected, destination)
    end
    -- Without the C# drag reader the UI calls TryPutItem once per shell.
    -- Batch those callbacks too so the server never rate-limits part of a stack.
    local batch = outgoingDrags[item.ID]
    if not batch then
        batch = {item = item, actor = actor, slot = destination, rounds = {}}
        outgoingDrags[item.ID] = batch
    end
    if batch.item ~= item or batch.actor ~= actor or batch.slot ~= destination then
        return false
    end
    for _, shell in ipairs(selected) do
        if not acceptedDrag[shell] and #batch.rounds < MAX_SHELL_REQUEST then
            batch.rounds[#batch.rounds + 1] = shell
            acceptedDrag[shell] = item
        end
    end
    return acceptedDrag[selected[1]] == item
end
local function flushShellDrags()
    for key, batch in pairs(outgoingDrags) do
        outgoingDrags[key] = nil
        if not batch.item.Removed and batch.actor == Character.Controlled and isHeld(batch.item, batch.actor) then
            local m = Networking.Start(SHELL_REQUEST)
            m.WriteUInt16(key)
            m.WriteByte(batch.slot)
            m.WriteByte(#batch.rounds)
            for _, shell in ipairs(batch.rounds) do
                m.WriteUInt16(shell.ID)
            end
            Networking.Send(m)
        end
    end
end
local function takeOverShellMove(inv, p, slot)
    local item, ammo, actor = inv.Owner, p['item'], p['user']
    if not ready or not isItem(item) or not Game.RoundStarted or not actor or not ammo or ammo == insertingShell or
    p['triggerOnInsertedEffects'] == false or ammo.ParentInventory == inv then
        return
    end
    local cfg = config(item)
    if not cfg or not cfg.looseSlots or not isLooseShell(cfg, ammo) then
        return
    end
    if not SERVER and (actor ~= Character.Controlled or (Game.IsMultiplayer and serverReload == false)) then
        return
    end
    -- Stored guns use the game's own access, capacity and network checks.
    -- Never allow an in-progress reload to be bypassed by putting the gun away.
    if not holds(item, actor) and not shellQueues[item.ID] and not blocked[item.ID] then
        return
    end
    p.PreventExecution = true
    if slot and not cfg.looseSlots[tostring(slot)] then
        return false
    end
    if not isHeld(item, actor) or not canLoadShell(item, cfg, ammo, actor) then
        return false
    end
    if SERVER then
        enqueueShells(item, actor, {ammo}, slot)
        return false
    end
    if acceptedDrag[ammo] == item then
        return true
    end
    local destination = shellSlot(item, cfg, ammo, slot)
    if not destination then
        return false
    end
    local ok, selected = pcall(draggedShells, item, cfg, ammo, actor)
    if not ok then
        warn('drag stack ' .. id(item), selected)
        selected = {ammo}
    end
    if not requestShells(item, actor, selected, destination) then
        return false
    end
    if authority() then
        for _, shell in ipairs(selected) do
            acceptedDrag[shell] = item
        end
    end
    return true
end
-- 1.15.30（Companion Update）给 TryPutItem 增加了 ignoreStuckInHand、allowReplacingIntactLimb 两个参数。
-- 先按新签名挂，失败再退回旧的 8 参数签名；两者都失败只记一次警告，不中断本文件后续的补丁注册。
local TRY_PUT_SIGNATURES = {
    {
        'Barotrauma.Item',
        'System.Int32',
        'System.Boolean',
        'System.Boolean',
        'Barotrauma.Character',
        'System.Boolean',
        'System.Boolean',
        'System.Boolean',
        'System.Boolean',
        'System.Boolean'
    },
    {
        'Barotrauma.Item',
        'System.Int32',
        'System.Boolean',
        'System.Boolean',
        'Barotrauma.Character',
        'System.Boolean',
        'System.Boolean',
        'System.Boolean'
    },
}
local function patchTryPutItem(id, className, fn)
    local lastErr
    for _, signature in ipairs(TRY_PUT_SIGNATURES) do
        local ok, err = pcall(Hook.Patch, id, className, 'TryPutItem', signature, fn, Hook.HookMethodType.Before)
        if ok then
            return true
        end
        lastErr = err
    end
    warn('patch ' .. id, lastErr)
    return false
end
patchTryPutItem('tsm_reload_loose_drag', 'Barotrauma.ItemInventory',
function(inv, p)
    return takeOverShellMove(inv, p, p['i'])
end)
-- Dragging onto a held gun's inventory icon normally reaches CharacterInventory
-- before any gun slot. A recognized shell drag must never fall through to a swap.
patchTryPutItem('tsm_reload_loose_held_slot', 'Barotrauma.CharacterInventory',
function(inv, p)
    local actor, ammo, index = p['user'], p['item'], p['index']
    if not ready or not actor or not ammo or not index or
    inv.Owner ~= actor or p['triggerOnInsertedEffects'] == false then
        return
    end
    local gun = inv.GetItemAt(index)
    if not gun or not gun.OwnInventory or not isHeld(gun, actor) then
        return
    end
    local request = {item = ammo, user = actor}
    local accepted = takeOverShellMove(gun.OwnInventory, request, nil)
    if request.PreventExecution then
        p.PreventExecution = true
        return accepted
    end
end)
-- The inventory's automatic path asks this method for an index before it
-- moves an item. Queue the local player's drag and report no native slot.
if not SERVER then
    Hook.Patch('tsm_reload_loose_auto_slot', 'Barotrauma.ItemInventory', 'FindAllowedSlot',
    {'Barotrauma.Item', 'System.Boolean'}, function(inv, p)
        if not Character.Controlled then
            return
        end
        local request = {item = p['item'], user = Character.Controlled}
        takeOverShellMove(inv, request, nil)
        if request.PreventExecution then
            p.PreventExecution = true
            return -1
        end
    end, Hook.HookMethodType.Before)
end
if SERVER then
    Networking.Receive(SHELL_REQUEST, function(m, client)
        local actor = client and client.Character
        if not ready or not actor or not Game.RoundStarted then
            return
        end
        local now = Timer.GetTime()
        local key = client.SessionId
        -- Permit a short burst (e.g. both tubes), still bound work per client.
        local rate = shellRate[key]
        if not rate or now - rate.start >= 1 then
            rate = {start = now, count = 0}
            shellRate[key] = rate
        end
        if rate.count >= 8 then return end
        rate.count = rate.count + 1
        local item = Entity.FindEntityByID(m.ReadUInt16())
        local slot, count = m.ReadByte(), m.ReadByte()
        local cfg = isItem(item) and config(item)
        if not cfg or not cfg.looseSlots or not cfg.looseSlots[tostring(slot)] or count < 1 or count > MAX_SHELL_REQUEST or not isHeld(item, actor) then
            return
        end
        local selected = {}
        for _ = 1, count do
            local ammo = Entity.FindEntityByID(m.ReadUInt16())
            if isItem(ammo) and canLoadShell(item, cfg, ammo, actor) then
                selected[#selected + 1] = ammo
            end
        end
        enqueueShells(item, actor, selected, slot)
    end)
end
-- Inventory invalidation is immediate: no delayed closure may unlock a later reload.
Hook.Patch('tsm_reload_remove', 'Barotrauma.Items.Components.ItemContainer', 'OnItemRemoved',
{'Barotrauma.Item'}, function(container, p)
    if not authority() then
        return
    end
    local item, ammo = container.Item, p['containedItem'];
    local cfg = config(item)
    if Game.RoundStarted and isDetachableMagazine(cfg, ammo) then
        local last = observedMagazines[item.ID]
        if not last or last.item ~= item or last.ammo == ammo then
            rememberMagazine(item, nil)
        end
    end
    if cfg and cfg.looseSlots and ammo and cfg.ammo[id(ammo)] and cfg.groups[cfg.ammo[id(ammo)].group].loose then
        return
    end
    local state = engine.states[item.ID]
    if state and ammo and (state.ammo == ammo or state.seen and state.seen[ammo.ID]) then
        engine:stop(item.ID, 'ammo_removed')
    end
end, Hook.HookMethodType.After)
if not SERVER then
    Networking.Receive(NET, function(m)
        if not Game.IsMultiplayer then
            return
        end
        local op, key, seq = m.ReadByte(), m.ReadUInt16(), m.ReadUInt32()
        serverReload = true -- Active reloads also identify pre-0.2.5 servers.
        if seq < (sequences[key] or 0) then
            return
        end
        sequences[key] = seq
        if op == 2 or op == 3 then
            pending[key] = nil;
            engine:stop(key, 'server_finished')
            releaseShellPose(key);
            restoreCharge(key);
            blocked[key] = nil
            return
        end
        local wid, duration, elapsed = tostring(m.ReadString()), m.ReadSingle(), m.ReadSingle()
        local cfg = Profiles[wid];
        local count = m.ReadUInt16();
        if not cfg or count > 256 or duration > 30 then
            return
        end
        local plan = {duration = duration, events = {}}
        for i = 1, count do
            local gi, ei, time, length = m.ReadByte(), m.ReadByte(), m.ReadSingle(), m.ReadSingle()
            local g = cfg.groups[gi];
            local ev = g and g.events[ei];
            if not ev then
                return
            end
            local e = {
                sourceIndex = ei,
                group = gi,
                time = time,
                pose = ev.pose,
                sounds = {},
                particles = ev.particles,
                finish = ev.finish
            }
            for _, v in ipairs(ev.sounds or {}) do
                local sound = {}
                for k, x in pairs(v) do
                    sound[k] = x
                end
                sound.duration = length
                e.sounds[#e.sounds + 1] = sound
            end
            plan.events[#plan.events + 1] = e
        end
        pending[key] = {
            plan = plan,
            elapsed = elapsed,
            sequence = seq,
            weapon = wid,
            magazine = op == 4,
            expires = Timer.GetTime() + 3
        }
    end)
end
-- Late joining clients request a bounded state snapshot, never author reload state.
local SYNC = 'tsm_reload_snapshot_v1'
local syncAt = {};
local wasRunning = false;
local syncRetries = 0;
local nextSync = 0
if SERVER then
    Networking.Receive(SYNC, function(_, client)
        if not client or not client.Character then
            return
        end
        local now = Timer.GetTime();
        local key = client.SessionId
        if now - (syncAt[key] or -2) < 1 then
            return
        end
        syncAt[key] = now
        -- Acknowledge even an empty snapshot. Without a server listener a
        -- custom request would swallow the native inventory move indefinitely.
        Networking.Send(Networking.Start(SYNC), client.Connection)
        for _, s in pairs(engine.states) do
            broadcast(s, 1, client)
        end
    end)
else
    Networking.Receive(SYNC, function()
        serverReload = true
    end)
end
Hook.Add('think', 'tsm_reload_tick', function(deltaTime)
    if not Game.RoundStarted then
        wasRunning = false;
        return
    end
    if not SERVER and Game.Paused then
        return
    end
    local dt = type(deltaTime) == 'number' and deltaTime or FixedTiming.Step
    if dt < 0 or dt ~= dt then
        return
    end
    tickClock = tickClock + dt
    if not SERVER then
        if not wasRunning then
            syncRetries = 3;
            nextSync = Timer.GetTime() + .5;
            wasRunning = true
        end
        if Game.IsMultiplayer and (syncRetries > 0 or serverReload == nil) and Character.Controlled and Timer.GetTime() >= nextSync then
            if syncRetries > 0 then
                Networking.Send(Networking.Start(SYNC))
                syncRetries = syncRetries - 1
                nextSync = Timer.GetTime() + 2
            elseif serverReload == nil then
                serverReload = false
                warn('server sync', '服务端没有回应换弹同步，暂用游戏原生库存。请核对双方的 TSM 版本和服务端 LuaCs。')
            end
        end
        for key, p in pairs(pending) do
            local item = Entity.FindEntityByID(key)
            if item and id(item) == p.weapon then
                objects[key] = {item = item, sequence = p.sequence, magazine = p.magazine};
                engine:begin(key, p.plan, p.sequence)
                local s = engine.states[key]
                if s then
                    s.elapsed = p.elapsed
                    -- Reconstruct current pose but do not replay past sound/condition events.
                    while s.next <= #s.plan.events and s.plan.events[s.next].time < s.elapsed do
                        local ev = s.plan.events[s.next]
                        s.next = s.next + 1
                        poseStep(s, preparePose, ev)
                    end
                    poseStep(s, function(current)
                        writePose(current.hold, current.pose)
                    end)
                end
                pending[key] = nil
            elseif Timer.GetTime() > p.expires then
                pending[key] = nil;
                warn('network ' .. key, 'weapon did not arrive')
            end
        end
    end
    if next(outgoingDrags) then flushShellDrags() end
    if next(acceptedDrag) then acceptedDrag = {} end
    engine:step(dt)
    if authority() and next(shellQueues) then
        serviceShellQueues()
    end
end)
Hook.Add('roundEnd', 'tsm_reload_reset', function()
    engine:clear();
    for key in pairs(heldShellPoses) do
        releaseShellPose(key)
    end;
    for key in pairs(chargeLocks) do
        restoreCharge(key)
    end
    conditionBefore = {}
    shellQueues = {};
    shellRate = {};
    serverReload = nil
    acceptedDrag, outgoingDrags = {}, {}
    objects = {};
    blocked = {};
    observedMagazines = {};
    sequences = {};
    pending = {};
    syncAt = {}
    cacheUse = {};
    wasRunning = false
    if not SERVER then
        for _, sound in pairs(sounds) do
            pcall(function()
                sound.Dispose()
            end)
        end;
        sounds = {}
    end
end)
ready = true
TSM_LuaReload = {version = '0.2.6-magazine', profiles = Profiles, engine = engine}
print('[TSM换弹] Lua换弹重制 0.2.6 弹匣入枪计时版已加载。')
