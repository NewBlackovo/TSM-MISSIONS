LuaUserData.MakeFieldAccessible(Descriptors["Barotrauma.StatusEffect"], "user")

validmarker = {}

TSM_Runtime.hook("Firesupport.callsupportinit", "Firesupport.callsupportinit", function(effect, deltaTime, item, targets, worldPosition)
    for i, v in pairs(targets) do
        if v.IsHuman and v ~= targets[1] then
            --and v.IsPlayer
            local targetinv = v.Inventory
            local targetitem = targetinv.FindItemByIdentifier("tsm_firesupportbinocle", false)
            if targetitem ~= nil then
                local targetitm = targetitem.OwnInventory and targetitem.OwnInventory.GetItemAt(0)
                if targetitm then validmarker[targetitm] = targetitm.ID end
                return
            end
        end
    end
end)

TSM_Runtime.hook("Firesupport.supportinbound", "Firesupport.supportinbound", function(effect, deltaTime, item, targets, worldPosition)
    if validmarker == nil then
        return
    end
    if validmarker[item] ~= nil then
        item.Condition = 0
        return
    end
end)

TSM_Runtime.hook("roundEnd", "tsm_firesupport_reset", function() validmarker = {} end)
TSM_Runtime.onStop(function() validmarker = nil end)
