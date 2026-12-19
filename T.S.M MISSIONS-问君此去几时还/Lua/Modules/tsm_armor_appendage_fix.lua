--[[
====================================================================
 TSM「戎装」3号A型 肩甲附肢 · 联机显示修复（方案B · 客户端专用）
 -------------------------------------------------------------------
 问题: 肩甲附肢借用 AfflictionHusk(尸变)机制挂载。联机时客户端侧的
       affliction 由同步产生, 而同步只写强度、不刷新 duration, 客户端
       侧的 aff 每 ~1 秒过期一次 -> 附肢随之消失/闪烁(单人无此问题)。
 方案: 客户端接管附肢视觉:
       1) 拦截游戏自带的 ActivateHusk(仅针对本 affliction), 避免它与本
          脚本重复挂载、以及同步间隙中的反复挂载/摘除闪烁;
       2) 定时扫描角色: 有本 affliction(或仍穿着戎装3A 且近期见过 aff)
         且尚未挂载 -> 调用 AfflictionHusk.AttachHuskAppendage 挂上;
       3) aff 消失且已脱甲超过阈值 -> 摘除。
 注意:
       - 仅客户端生效, 单人模式不执行(保持原行为);
       - 服务端的肩甲功能(防弹判定)不受影响;
       - 所有玩家客户端都要更新本文件。
====================================================================
--]]

if not CLIENT or not Game.IsMultiplayer then
    return
end

local AFFLICTION_ID = "tsm_rz_3a_rightarmor" -- 肩甲 affliction
local SUIT_ID = "tsm_rz_3a" -- 戎装3A 衣服
local HUSKED_SPECIES = "HumanArmor" -- 目标变体物种(与 Characters/human/HumanArmor.xml 一致)
local SCAN_MS = 200 -- 扫描间隔(毫秒)
local REMOVE_MS = 1500 -- 信号消失后延迟摘除(毫秒)
local SUIT_GRACE_MS = 1500 -- 仅靠"仍穿着衣服"维持显示的宽限期(毫秒)

local AfflictionHusk = nil
local huskPrefab = nil
local warned = {}

local function once(id, msg)
    if not warned[id] then
        warned[id] = true
        print("[TSM肩甲修复] " .. msg)
    end
end

-- 初始化: AfflictionHusk 不在 LuaCs 白名单内, 需要手动注册
do
    local ok = pcall(function()
        LuaUserData.RegisterType("Barotrauma.AfflictionHusk")
    end)
    if not ok then
        print("[TSM肩甲修复] 注册 Barotrauma.AfflictionHusk 失败")
        return
    end
    AfflictionHusk = LuaUserData.CreateStatic("Barotrauma.AfflictionHusk")
    if AfflictionHusk == nil then
        print("[TSM肩甲修复] CreateStatic 失败")
        return
    end
    local okPrefab = pcall(function()
        huskPrefab = AfflictionPrefab.Prefabs[AFFLICTION_ID]
    end)
    if not okPrefab or huskPrefab == nil then
        print("[TSM肩甲修复] 找不到 affliction 预制件: " .. AFFLICTION_ID)
        return
    end
end

-- 拦截游戏自带的挂载逻辑(只拦本 affliction), 视觉统一由本脚本管理
do
    local ok = pcall(function()
        TSM_Runtime.patch(
        "tsm_armorfix_suppress_activate",
        "Barotrauma.AfflictionHusk",
        "ActivateHusk",
        function(instance, ptable)
            if instance ~= nil and instance.Prefab ~= nil
            and tostring(instance.Prefab.Identifier) == AFFLICTION_ID then
                ptable.PreventExecution = true
            end
        end,
        Hook.HookMethodType.Before)
    end)
    if not ok then
        print("[TSM肩甲修复] 拦截 ActivateHusk 失败(可能出现重复挂载)")
    end
end

local state = {} -- character -> { limbs=List<Limb>|nil, absentMs=number, lastSeenMs=number }
local prevPresence = {}
local tickMs = 0

local function hasAffliction(character)
    local ok, aff = pcall(function()
        return character.CharacterHealth.GetAffliction(AFFLICTION_ID)
    end)
    return ok and aff ~= nil and aff.Strength > 0
end

local function isWearingSuit(character)
    local ok, worn = pcall(function()
        return character.HasEquippedItem(SUIT_ID, true)
    end)
    return ok and worn == true
end

local function presenceOf(character)
    if character == nil or character.Removed or character.IsDead
    or character.CharacterHealth == nil then
        return false
    end
    if hasAffliction(character) then
        local st = state[character]
        if st ~= nil then
            st.lastSeenMs = tickMs
        end
        return true
    end
    -- aff 在联机里会随同步节拍闪烁, 若仍穿着衣服则用衣服信号兜底(带宽限期)
    local st = state[character]
    if st ~= nil and st.lastSeenMs ~= nil
    and tickMs - st.lastSeenMs <= SUIT_GRACE_MS
    and isWearingSuit(character) then
        return true
    end
    return false
end

local function attach(character)
    local ok, limbs = pcall(function()
        return AfflictionHusk.AttachHuskAppendage(character, huskPrefab, HUSKED_SPECIES)
    end)
    local hasLimbs = false
    if ok and limbs ~= nil then
        for _ in limbs do
            hasLimbs = true
            break
        end
    end
    if hasLimbs then
        state[character] = {limbs = limbs, absentMs = 0, lastSeenMs = tickMs}
        return true
    end
    once("attach", "挂载肩甲附肢失败: " .. (ok and "返回空列表" or tostring(limbs)))
    return false
end

local function detach(character)
    local st = state[character]
    if st == nil then
        return
    end
    if st.limbs ~= nil then
        local ok = pcall(function()
            for l in st.limbs do
                character.AnimController.RemoveLimb(l)
            end
        end)
        if not ok then
            once("detach", "摘除肩甲附肢时出错(可能已被游戏移除)")
        end
    end
    state[character] = nil
end

local function scan()
    tickMs = tickMs + SCAN_MS
    for c in Character.CharacterList do
        if c == nil or c.Removed then
            if c ~= nil and (state[c] ~= nil or prevPresence[c] ~= nil) then
                state[c] = nil
                prevPresence[c] = nil
            end
        else
            local now = presenceOf(c)
            local was = prevPresence[c]
            prevPresence[c] = now
            local st = state[c]
            if now then
                if st ~= nil and st.limbs ~= nil then
                    st.absentMs = 0
                elseif not was then
                    -- 上升沿且尚未挂载: 尝试挂载(失败则等下一个上升沿重试)
                    attach(c)
                end
            else
                if st ~= nil and st.limbs ~= nil then
                    st.absentMs = st.absentMs + SCAN_MS
                    if st.absentMs >= REMOVE_MS then
                        detach(c)
                    end
                end
            end
        end
    end
end

local running = true
local function reset()
    for character in pairs(state) do
        if not character.Removed then detach(character) end
    end
    state, prevPresence, tickMs = {}, {}, 0
end
TSM_Runtime.hook('roundEnd', 'tsm_appendage_clear', reset)
TSM_Runtime.onStop(function()
    running = false
    reset()
end)

local function loop()
    if not running then return end
    -- 用 pcall 包裹, 任何一次扫描出错都不会中断定时循环
    local ok, err = pcall(scan)
    if not ok then
        once("scan", "扫描出错: " .. tostring(err))
    end
    Timer.Wait(loop, SCAN_MS)
end

Timer.Wait(loop, SCAN_MS)
