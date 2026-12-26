local activeCharge = {}

TSM_Runtime.hook("roundEnd", "tsm_jz_c4_reset_on_round_end", function()
    for i, v in pairs(activeCharge) do
        i.GetComponentString("Projectile").IgnoredBodies = {}
        i.GetComponentString("LightComponent").isOn = false
    end
    activeCharge = {}
end)

TSM_Runtime.hook("character.death", "tsm_jz_c4_reset_on_character_death", function(character)
    --Reset on death
    if activeCharge == nil or character == nil then
        return
    end
    for i, c in pairs(activeCharge) do
        if c == character then
            i.GetComponentString("Projectile").IgnoredBodies = {}
            i.GetComponentString("LightComponent").isOn = false
            activeCharge[i] = nil
        end
    end
end)

TSM_Runtime.hook("tsm_jz_m57detonator_onuse", "tsm_jz_m57detonator_onuse", function(effect, deltaTime, item, targets, worldPosition)
    local usingCharacter = targets[1]
    if usingCharacter == nil then
        return
    end
    -- local count = 0
    for i, c in pairs(activeCharge) do
        if i.Removed then
            activeCharge[i] = nil
        elseif c == usingCharacter then
            -- count = count + 1
            i.Condition = 0
            activeCharge[i] = nil
        end
    end
    -- print("//TSM DEBUG MESSAGE// C4 DETONATOR USED BY", usingCharacter.Name .. ":", count, "CHARGE(S) DETONATED")
end)

TSM_Runtime.hook("tsm_jz_c4_onuse", "tsm_jz_c4_onuse", function(effect, deltaTime, item, targets, worldPosition)
    local usingCharacter = targets[1]
    if usingCharacter == nil then
        return
    end
    activeCharge[item] = usingCharacter
    -- print("//TSM DEBUG MESSAGE// C4 CHARGE THROWN BY", usingCharacter.Name)
    local ignoredBodies = {}
    for limb in usingCharacter.AnimController.Limbs do
        table.insert(ignoredBodies, limb.body.FarseerBody)
    end
    item.GetComponentString("Projectile").IgnoredBodies = ignoredBodies
    item.body.LinearVelocity = item.body.LinearVelocity * 0.5
    item.GetComponentString("LightComponent").isOn = true
end)

TSM_Runtime.hook("tsm_jz_c4_onpicked", "tsm_jz_c4_onpicked", function(effect, deltaTime, item, targets, worldPosition)
    local pickingCharacter = targets[1]
    if pickingCharacter == nil or activeCharge[item] == nil then
        return
    end
    -- local usingCharacter = activeCharge[item]
    -- print("//TSM DEBUG MESSAGE//", pickingCharacter.Name, "PICKED UP A C4 CHARGE THROWN BY", usingCharacter.Name)
    item.GetComponentString("Projectile").IgnoredBodies = {}
    item.GetComponentString("LightComponent").isOn = false
    activeCharge[item] = nil
end)

-- TSM 名片跨巡回保留（方案 A）。
-- 原版 CampaignMode.End 会在回合结束时删除仍在 despawncontainer（duffelbag）里的
-- identitycard 物品。这里给 Barotrauma.Item.Remove() 加前缀：在 GameSession.RoundEnding
-- 期间（正好覆盖该清理）遇到符合条件的 TSM 名片就跳过这一次 Remove，
-- 让它继续留在 duffelbag 里，和其它死亡掉落物一样。identitycard 标签与功能都不变。
local TSM_NAMED_CARD_IDS = {
    tsm_chris = true,
    tsm_hxl = true,
    tsm_youmu = true,
    tsm_pifu = true,
    tsm_mark = true,
    tsm_suger = true,
    tsm_lerentine = true,
    tsm_lin = true,
    tsm_yan = true,
}

TSM_Runtime.patch("tsm_keep_named_cards_on_round_end", "Barotrauma.Item", "Remove", function(item, ptable)
    if item == nil or ptable == nil then return end
    local session = Game.GameSession
    if session == nil or not session.RoundEnding then return end
    if not item.HasTag("identitycard") then return end
    if not TSM_NAMED_CARD_IDS[item.Prefab.Identifier.Value] then return end
    local container = item.Container
    if container ~= nil and container.HasTag("despawncontainer") then
        ptable.PreventExecution = true
    end
end)

