-- 联盟串扰小队头盔：热成像开关 + 穿戴贴图切换
-- 开关：开 -> 贴图切成"热成像仪展开、红镜片亮"；关 -> 回到"热成像仪挂载、镜片不亮"
-- 热成像视野需要头盔里装入电池(mobilebattery)、有电、且不在水中才生效

LuaUserData.MakeFieldAccessible(Descriptors["Barotrauma.Items.Components.Wearable"], "wearableSprites")
LuaUserData.MakeMethodAccessible(Descriptors["Barotrauma.Items.Components.CustomInterface"], "TickBoxToggled")
LuaUserData.MakePropertyAccessible(Descriptors["Barotrauma.Items.Components.CustomInterface"], "DrawHudWhenEquipped")
LuaUserData.MakePropertyAccessible(Descriptors["Barotrauma.Items.Components.StatusHUD"], "DrawHudWhenEquipped")
if CLIENT then
    LuaUserData.MakePropertyAccessible(Descriptors["Barotrauma.Items.Components.StatusHUD"], "ThermalGoggles")
    LuaUserData.MakePropertyAccessible(Descriptors["Barotrauma.Items.Components.StatusHUD"], "OverlayColor")
    LuaUserData.MakePropertyAccessible(Descriptors["Barotrauma.Items.Components.StatusHUD"], "ShowDeadCharacters")
    LuaUserData.MakePropertyAccessible(Descriptors["Barotrauma.Items.Components.StatusHUD"], "ShowTexts")
end

local TAG = "tsm_crosstalk_interface"
local RECT_NORMAL = { 1769, 635, 228, 264 }   -- 关：热成像仪挂载、镜片不亮
local RECT_THERMAL = { 1393, 635, 228, 264 }  -- 开：热成像仪展开、红镜片亮

local function is_on(item)
    local ci = item.GetComponentString("CustomInterface")
    if ci == nil or ci.customInterfaceElementList == nil then
        return false
    end
    local el = ci.customInterfaceElementList[1]
    return el ~= nil and el.State == true
end

local function get_battery(item)
    local inv = item.OwnInventory
    if inv == nil then
        return nil
    end
    return inv.FindItemByIdentifier("mobilebattery")
end

local function update_sprite(item)
    if SERVER then
        return
    end
    local wearable = item.GetComponentString("Wearable")
    if wearable == nil or not wearable.IsActive then
        return
    end
    local r
    if is_on(item) then
        r = RECT_THERMAL
    else
        r = RECT_NORMAL
    end
    wearable.wearableSprites[1].Sprite.SourceRect = Rectangle(r[1], r[2], r[3], r[4])
end

local function update_hud(item)
    local hud = item.GetComponentString("StatusHUD")
    if hud == nil then
        return
    end
    local battery = get_battery(item)
    local powered = is_on(item) and battery ~= nil and battery.Condition > 0 and not item.InWater
    if powered then
        if CLIENT then
            hud.OverlayColor = Color(176, 0, 0, 120)
            hud.ThermalGoggles = true
            hud.ShowDeadCharacters = false
            hud.ShowTexts = false
        end
        hud.DrawHudWhenEquipped = true
    else
        if CLIENT then
            hud.ThermalGoggles = false
        end
        hud.DrawHudWhenEquipped = false
    end
end

local function refresh(item)
    if item == nil or item.Removed then
        return
    end
    local ci = item.GetComponentString("CustomInterface")
    if ci ~= nil then
        ci.DrawHudWhenEquipped = true
    end
    update_sprite(item)
    update_hud(item)
end

Hook.Add("item.equip", "tsm_crosstalk_equip", function(item, character)
    if item ~= nil and item.HasTag(TAG) then
        refresh(item)
    end
end)

Hook.Add("tsm_crosstalk_helmet_update", "tsm_crosstalk_helmet_update", function(effect, deltaTime, item, targets, worldPosition)
    refresh(item)
end)

Hook.Patch("Barotrauma.Items.Components.CustomInterface", "TickBoxToggled", function(instance, ptable)
    local item = instance.item
    if item == nil or not item.HasTag(TAG) then
        return
    end
    refresh(item)
    local wearable = item.GetComponentString("Wearable")
    local character = wearable ~= nil and wearable.Picker or nil
    if character ~= nil and Character.Controlled == character then
        if is_on(item) then
            instance.PlaySound(ActionType.OnUse)
        else
            instance.PlaySound(ActionType.OnSecondaryUse)
        end
    end
end, Hook.HookMethodType.After)

Hook.Patch("Barotrauma.Items.Components.Wearable", "Unequip", function(instance, ptable)
    local item = instance.item
    if item == nil or not item.HasTag(TAG) then
        return
    end
    local hud = item.GetComponentString("StatusHUD")
    if hud ~= nil then
        hud.DrawHudWhenEquipped = false
        if CLIENT then
            hud.ThermalGoggles = false
        end
    end
end, Hook.HookMethodType.After)
