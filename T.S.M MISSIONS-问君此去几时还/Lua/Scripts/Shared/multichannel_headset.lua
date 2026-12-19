local FILTER_ID = "tsm_channel_filter"

local HEADSET_IDS = {
    ["tsm_fkj_headset"] = true,
    ["tsm_lm_fast_headset"] = true,
    ["tsm_3m_headset"] = true,
    ["tsm_jz_headset"] = true,
    ["tsm_lm_adv_headset"] = true,
    ["tsm_adv_headset"] = true,
    ["tsm_operatorassistancesystems"] = true,
}

local function parseChannelList(str)
    local result = {}
    local n = 0
    local hasDigit = false
    local isValid = true

    local function addToResult()
        if hasDigit and isValid then
            table.insert(result, n)
        end
        n = 0
        hasDigit = false
        isValid = true
    end

    for i = 1, #str do
        local ch = string.sub(str, i, i)
        if ch == "," or ch == "，" then -- nang suger
            addToResult()
        elseif ch ~= " " then -- ignore white space
            local ascii = string.byte(ch)
            if 48 <= ascii and ascii <= 57 then
                hasDigit = true
                n = n * 10 + (ascii - 48)
            else
                -- invalid character
                isValid = false
            end
        end
    end

    addToResult()
    return result
end

local LABEL_REFRESH_SECONDS = 1

-- A missing entry means unclassified, false means ordinary Wi-Fi.
local radios = {}

local function classify(wifi)
    local entry = false
    if HEADSET_IDS[tostring(wifi.Item.Prefab.Identifier)] then
        entry = { item = wifi.Item }
    end
    radios[wifi] = entry
    return entry
end

local function refresh(wifi, entry, now, force)
    local inventory = entry.item.OwnInventory
    local filter = inventory and inventory.FindItemByIdentifier(FILTER_ID)
    local label = filter and filter.SonarLabel or ""
    entry.nextRead = now + LABEL_REFRESH_SECONDS
    if not force and label == entry.label then return end

    local list = parseChannelList(label)
    local set = {}
    for channel in list do
        set[channel] = true
    end
    entry.list, entry.set, entry.label = list, set, label
    wifi.Channel = list[1] or 0
end

local function patch(instance, ptable)
    local sender = ptable["sender"]
    if sender == nil then return end

    local tx, rx = radios[sender], radios[instance]
    if tx == nil then tx = classify(sender) end
    if rx == nil then rx = classify(instance) end
    if not tx and not rx then return end

    local now = Timer.GetTime()
    if tx and (not tx.nextRead or now >= tx.nextRead) then
        refresh(sender, tx, now, false)
    end
    if rx and (not rx.nextRead or now >= rx.nextRead) then
        refresh(instance, rx, now, false)
    end

    if tx and rx then
        -- The sender's filter determines which shared channel takes priority.
        for _, channel in ipairs(tx.list) do
            if rx.set[channel] then
                sender.Channel = channel
                instance.Channel = channel
                return
            end
        end
        sender.Channel = tx.list[1] or 0
        instance.Channel = rx.list[1] or 0
    elseif tx then
        local channel = instance.Channel
        if tx.set[channel] then sender.Channel = channel end
    else
        local channel = sender.Channel
        if rx.set[channel] then instance.Channel = channel end
    end
end

TSM_Runtime.patch("tsm_multichannel_headset_CanReceive", "Barotrauma.Items.Components.WifiComponent", "CanReceive", patch)
TSM_Runtime.patch("tsm_multichannel_headset_CanTransmit", "Barotrauma.Items.Components.WifiComponent", "CanTransmit", {"Barotrauma.Items.Components.WifiComponent"}, patch)

TSM_Runtime.hook("tsm_headset_channel_update", "tsm_headset_channel_update", function(effect, deltaTime, item, targets, worldPosition)
    local wifi = item.GetComponentString("WifiComponent")
    local entry = radios[wifi]
    if entry == nil then entry = classify(wifi) end
    if entry then refresh(wifi, entry, Timer.GetTime(), true) end
end)

TSM_Runtime.patch("tsm_multichannel_headset_RemoveComponentSpecific", "Barotrauma.Items.Components.WifiComponent", "RemoveComponentSpecific", function(wifi)
    radios[wifi] = nil
end)

TSM_Runtime.hook("roundEnd", "tsm_headset_clear_radios", function()
    radios = {}
end)
