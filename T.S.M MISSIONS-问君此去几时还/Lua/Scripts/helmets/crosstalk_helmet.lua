-- The native checkbox replicates its state. Rendering is local to each client.
-- Both visor variants use the same 242x248 source rectangle on separate textures.
local runtime = TSM_Runtime
local wearableType = Descriptors["Barotrauma.Items.Components.Wearable"]
LuaUserData.MakePropertyAccessible(wearableType, "Variant")
local hudType = Descriptors["Barotrauma.Items.Components.StatusHUD"]
LuaUserData.MakePropertyAccessible(hudType, "DrawHudWhenEquipped")

local function refresh(item)
    if not item or item.Removed then return end
    local wear = item.GetComponentString("Wearable")
    local hud = item.GetComponentString("StatusHUD")
    if not wear or not hud or not wear.IsActive then return end

    local ci = item.GetComponentString("CustomInterface")
    local controls = ci and ci.customInterfaceElementList
    local toggle = controls and controls[1]
    -- The one-slot container accepts the mobilebattery tag, including upgraded cells.
    local cell = item.OwnInventory and item.OwnInventory.GetItemAt(0)
    local powered = toggle ~= nil and toggle.State == true and cell ~= nil and
        not cell.Removed and cell.Condition > 0 and not item.InWater
    local variant = powered and 1 or 0
    -- Assigning Variant re-equips the wearable. Avoid doing it on every update.
    if wear.Variant ~= variant then wear.Variant = variant end
    hud.DrawHudWhenEquipped = powered
end

runtime.hook("tsm_crosstalk_helmet_update", "tsm_crosstalk_helmet_update", function(_, _, item)
    refresh(item)
end)

runtime.hook("item.equip", "tsm_crosstalk_equip", function(item)
    if item and not item.Removed and item.HasTag("tsm_crosstalk_interface") then refresh(item) end
end)
