-- 多频道耳机：让问君 mod 的耳机通过"频道过滤器"同时监听多个无线电频道。
-- 原理：patch WifiComponent 的 CanReceive/CanTransmit（this=接收方，sender=发送方），
-- 在原方法按 channel 字段比较之前，把双方 Channel 临时改成匹配的频道。
-- 注意：Barotrauma Lua 里 Prefab.Identifier 是 userdata，必须 tostring 后才能与字符串比较。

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

local channelTableMap = {}

local function getIdentifier(item)
    if item == nil or item.Prefab == nil then
        return nil
    end
    return tostring(item.Prefab.Identifier)
end

local function isChannelHeadset(item)
    local id = getIdentifier(item)
    return id ~= nil and HEADSET_IDS[id] == true
end

local function createTable(list)
    local set = {}
    for _, v in ipairs(list) do
        set[v] = true
    end
    return { list = list, set = set }
end

local function matchTables(A, B)
    for _, v in ipairs(A.list) do
        if B.set[v] then
            return v
        end
    end
    return -1
end

local function matchTable(A, int)
    return A.set[int] == true
end

-- 解析频道列表：支持英文逗号 "," 与全角逗号 "，" 分隔，
-- 忽略空白，只接受非负整数；其它字符会令当前数字失效。
-- 兼容 MoonSharp string.byte 返回 Unicode 码点或 UTF-8 字节两种语义。
local function parseChannelList(str)
    local result = {}
    if type(str) ~= "string" then
        return result
    end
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

    local len = #str
    local i = 1
    while i <= len do
        local b = string.byte(str, i)
        local fullWidth = (b == 65292) -- U+FF0C：string.byte 返回码点时
        if not fullWidth and b == 239 and i + 2 <= len
            and string.byte(str, i + 1) == 188 and string.byte(str, i + 2) == 140 then
            fullWidth = true -- UTF-8 EF BC 8C：string.byte 返回字节时
        end

        if b == 44 or fullWidth then
            addToResult()
            if fullWidth and b == 239 then
                i = i + 3
            else
                i = i + 1
            end
        elseif b >= 48 and b <= 57 then
            hasDigit = true
            n = n * 10 + (b - 48)
            i = i + 1
        elseif b == 32 or b == 9 or b == 13 or b == 10 then
            i = i + 1
        else
            isValid = false
            i = i + 1
        end
    end
    addToResult()
    return result
end

local function getFilterItem(headset)
    if headset == nil or headset.OwnInventory == nil then
        return nil
    end
    return headset.OwnInventory.FindItemByIdentifier(FILTER_ID)
end

-- SonarLabel 在 C# 里是 LocalizedString 类型，也可能是 string，做兼容读取
local function getFilterLabel(filterItem)
    if filterItem == nil then
        return ""
    end
    local ok, label = pcall(function()
        return filterItem.SonarLabel
    end)
    if not ok or label == nil then
        return ""
    end
    if type(label) == "string" then
        return label
    end
    local ok2, value = pcall(function()
        return label.Value
    end)
    if ok2 and type(value) == "string" then
        return value
    end
    local ok3, s = pcall(function()
        return tostring(label)
    end)
    if ok3 and type(s) == "string" then
        return s
    end
    return ""
end

-- 更新耳机的频道表；过滤器文本未变时直接复用缓存
local function ensureChannelList(headset)
    if headset == nil then
        return
    end
    local wifi = headset.GetComponentString("WifiComponent")
    if wifi == nil then
        return
    end
    local filterItem = getFilterItem(headset)
    local label = getFilterLabel(filterItem)
    local cache = channelTableMap[headset]
    if cache ~= nil and cache.label == label then
        return
    end
    channelTableMap[headset] = createTable(parseChannelList(label))
    channelTableMap[headset].label = label
    local first = channelTableMap[headset].list[1]
    wifi.Channel = first or 0
    print("[多频道耳机] " .. getIdentifier(headset) .. " 频道表更新: " .. label .. " -> 默认频道 " .. tostring(first or 0))
end

local function patch(instance, ptable)
    local sender = ptable["sender"]
    if sender == nil then
        return
    end
    local senderItem = sender.Item
    local receiverItem = instance.Item

    if isChannelHeadset(senderItem) and isChannelHeadset(receiverItem) then
        -- 耳机对耳机：频道表有交集则切到交集频道
        ensureChannelList(senderItem)
        ensureChannelList(receiverItem)
        local result = matchTables(channelTableMap[senderItem], channelTableMap[receiverItem])
        if result ~= -1 then
            sender.Channel = result
            instance.Channel = result
        else
            sender.Channel = channelTableMap[senderItem].list[1] or 0
            instance.Channel = channelTableMap[receiverItem].list[1] or 0
        end
    elseif isChannelHeadset(senderItem) then
        -- 耳机 -> 普通无线电：对方频道在自己的表里则切过去
        ensureChannelList(senderItem)
        local receiverChannel = instance.Channel
        if matchTable(channelTableMap[senderItem], receiverChannel) then
            sender.Channel = receiverChannel
        end
    elseif isChannelHeadset(receiverItem) then
        -- 普通无线电 -> 耳机
        ensureChannelList(receiverItem)
        local senderChannel = sender.Channel
        if matchTable(channelTableMap[receiverItem], senderChannel) then
            instance.Channel = senderChannel
        end
    end
end

Hook.Patch("Barotrauma.Items.Components.WifiComponent", "CanReceive", patch)
Hook.Patch("Barotrauma.Items.Components.WifiComponent", "CanTransmit", { "Barotrauma.Items.Components.WifiComponent" }, patch)

Hook.Add("tsm_headset_channel_update", "tsm_headset_channel_update", function(effect, deltaTime, item, targets, worldPosition)
    if item ~= nil then
        channelTableMap[item] = nil
        ensureChannelList(item)
    end
end)
