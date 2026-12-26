-- 野火副官面具 / 联盟串扰小队头盔：热成像开关的穿戴贴图切换。
-- 把原来 variants 用的 _0/_1 两张 400×400 图横向拼成 800×400 sheet，
-- 用 SourceRect 选左/右格（与 lm_fast_helmet 的 500 网格 SourceRect 切换同一思路）。

LuaUserData.MakeFieldAccessible(Descriptors["Barotrauma.Items.Components.Wearable"], "wearableSprites")
LuaUserData.MakeMethodAccessible(Descriptors["Barotrauma.Items.Components.CustomInterface"], "TickBoxToggled")

-- 关闭态 = 原 _0 图的裁切，开启态 = 原 _1 图的裁切向右平移 400。
local RECTS = {
    fkj_xz_helmet = { off = {63, 70, 282, 259}, on = {463, 70, 282, 259} },
    lm_crosstalk_helmet = { off = {79, 76, 242, 248}, on = {479, 76, 242, 248} },
}

local function get_rects(item)
    local id = item.Prefab.Identifier.Value
    if id == "fkj_xz_helmet" then return RECTS.fkj_xz_helmet end
    if id == "lm_crosstalk_helmet" then return RECTS.lm_crosstalk_helmet end
end

local function is_on(item)
    local ci = item.GetComponentString("CustomInterface")
    if ci == nil or ci.customInterfaceElementList == nil then
        return false
    end
    local el = ci.customInterfaceElementList[1]
    return el ~= nil and el.State == true
end

local function update_sprite(item)
    if SERVER then
        return
    end
    local rects = get_rects(item)
    if rects == nil then
        return
    end
    local wearable = item.GetComponentString("Wearable")
    if wearable == nil or not wearable.IsActive then
        return
    end
    local r = is_on(item) and rects.on or rects.off
    wearable.wearableSprites[1].Sprite.SourceRect = Rectangle(r[1], r[2], r[3], r[4])
end

TSM_Runtime.hook("item.equip", "tsm_helmet_switch_rect_equip", function(item, character)
    if item ~= nil and get_rects(item) ~= nil then
        update_sprite(item)
    end
end)

TSM_Runtime.hook("tsm_helmet_switch_rect_update", "tsm_helmet_switch_rect_update", function(effect, deltaTime, item, targets, worldPosition)
    if item ~= nil then
        update_sprite(item)
    end
end)

TSM_Runtime.patch("tsm_helmet_switch_rect_toggle", "Barotrauma.Items.Components.CustomInterface", "TickBoxToggled", function(instance, ptable)
    local item = instance.item
    if item ~= nil and get_rects(item) ~= nil then
        update_sprite(item)
    end
end, Hook.HookMethodType.After)
