if SERVER then
    return
end

LuaUserData.MakeFieldAccessible(Descriptors['Barotrauma.Items.Components.CustomInterface'], 'uiElements')

local function toggleTickBox(ci, label)
    local index = 1
    for element in ci.uiElements do
        if LuaUserData.IsTargetType(element, "Barotrauma.GUITickBox") and ci.customInterfaceElementList[index].Label == label then
            element.Selected = not element.Selected
            break
        end
        index = index + 1
    end
end

-- 按键由 C# 的 Barotrauma.TSM.TsmKeybinds 统一管理（Esc 菜单 → TSM 按键设置，玩家可改）。
-- C# 没加载时退回原来写死的 Alt+F / Alt+G / Alt+V。
local TSMKeys
pcall(function()
    LuaUserData.RegisterType('Barotrauma.TSM.TsmKeybinds')
    TSMKeys = LuaUserData.CreateStatic('Barotrauma.TSM.TsmKeybinds')
end)
local function keyHit(id, fallbackKey)
    if TSMKeys then
        local ok, hit = pcall(function()
            return TSMKeys.IsHit(id)
        end)
        if ok then
            return hit
        end
    end
    return PlayerInput.IsAltDown() and PlayerInput.KeyHit(fallbackKey)
end

Hook.Add("think", "tsm_hotkeys", function()
    if Character.Controlled == nil then
        return
    end
    if GUI.KeyboardDispatcher.Subscriber ~= nil then
        return
    end
    if GUI.InputBlockingMenuOpen then
        return
    end

    if keyHit("gun_up", Keys.F) then
        local weapon = nil
        for item in Character.Controlled.HeldItems do
            if item.HasTag("tsm_allowoverheadshooting") then
                weapon = item
            end
        end
        if weapon ~= nil then
            local ci = weapon.GetComponentString("CustomInterface")
            toggleTickBox(ci, "tsm_gun_up")
        end
    end

    if keyHit("helmet", Keys.G) then
        local helmet = Character.Controlled.GetEquippedItem("tsm_hashelmetinterface", InvSlotType.Head)
        if helmet ~= nil then
            local ci = helmet.GetComponentString("CustomInterface")
            if ci.DrawHudWhenEquipped then
                toggleTickBox(ci, "tsm_on")
            end
        end
    end
    if keyHit("weapon_case", Keys.V) then
        local weaponcrate = Character.Controlled.GetEquippedItem("tsm_weaponbackpack", InvSlotType.Bag)
        if weaponcrate ~= nil then
            local ci = weaponcrate.GetComponentString("CustomInterface")
            if ci.DrawHudWhenEquipped then
                toggleTickBox(ci, "Close")
            end
        end
    end

end)
