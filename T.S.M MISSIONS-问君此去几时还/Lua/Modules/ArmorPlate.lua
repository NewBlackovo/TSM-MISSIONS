-- ============================================================
-- 防弹插板 (armorplate)
-- 原版防弹衣 bodyarmor 增加插板槽，插入 armorplate 后：
--   1. 每次命中躯干的受击扣插板 5 点耐久；
--   2. 攻击携带 gunshotwound（枪伤）时，枪伤强度固定 -3（不足 3 按 0 算）；
--   3. 耐久归零，插板损坏消失。
-- 只在服务端执行（单人=主机，联机避免客户端重复处理）。
-- API 写法参考：东方潜渊行动组Lua补丁 Touhou_Hooked_Jade_Durability.lua
-- ============================================================

local VEST_ID = "bodyarmor"
local PLATE_ID = "armorplate"
local GUNSHOT_REDUCTION = 3
local DURABILITY_LOSS = 5
local TORSO_ONLY = true

-- affliction 的标识符在不同 LuaCs 版本里可能是 string 也可能是结构体，
-- 统一 tostring 取出来，pcall 兜底防字段缺失。
local function AfflictionId(affliction)
    if affliction == nil then
        return nil
    end
    local id = nil
    pcall(function()
        if affliction.Identifier ~= nil then
            id = tostring(affliction.Identifier)
        end
    end)
    if id == nil or id == "" then
        pcall(function()
            if affliction.Prefab ~= nil and affliction.Prefab.Identifier ~= nil then
                id = tostring(affliction.Prefab.Identifier)
            end
        end)
    end
    return id
end

TSM_Runtime.hook("character.applyDamage", "armorplate.onDamage", function(characterHealth, attackResult, hitLimb)
    if not SERVER then
        return
    end
    if characterHealth == nil or attackResult == nil then
        return
    end

    local character = characterHealth.Character
    if character == nil or character.IsDead or character.Inventory == nil then
        return
    end

    -- 原版防弹衣只护躯干：非躯干命中不做任何事
    if TORSO_ONLY then
        if hitLimb == nil then
            return
        end
        if hitLimb.type ~= LimbType.Torso then
            return
        end
    end

    -- 外衣槽必须是防弹衣
    local armor = character.Inventory.GetItemInLimbSlot(InvSlotType.OuterClothes)
    if armor == nil or tostring(armor.Prefab.Identifier) ~= VEST_ID then
        return
    end

    -- 插板槽（容量 1，第 0 格）
    local inv = armor.OwnInventory
    if inv == nil or inv.Capacity < 1 then
        return
    end
    local plate = inv.GetItemAt(0)
    if plate == nil or tostring(plate.Prefab.Identifier) ~= PLATE_ID then
        return
    end
    if plate.Condition == nil or plate.Condition <= 0 then
        return
    end

    -- 1) 插板耐久：每次受击固定 -5，归零损坏
    plate.Condition = math.max(plate.Condition - DURABILITY_LOSS, 0)
    if plate.Condition <= 0 then
        Entity.Spawner.AddEntityToRemoveQueue(plate)
    end

    -- 2) 枪伤固定 -3（只减第一处枪伤）
    if attackResult.Afflictions ~= nil then
        for affliction in attackResult.Afflictions do
            if AfflictionId(affliction) == "gunshotwound" then
                affliction.Strength = math.max(affliction.Strength - GUNSHOT_REDUCTION, 0)
                break
            end
        end
    end
end)

print("[防弹插板] 脚本已加载")
