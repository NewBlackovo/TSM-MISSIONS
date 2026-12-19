-- ============================================
-- T.S.M 激光指示器 - 按钮循环 10 色
-- ============================================

-- 全局状态表（确保跨调用持久）
TSMLaserStates = TSMLaserStates or {}

-- 10 种颜色（Color 对象，整数 0-255）
local colors = {
    Color(255, 0, 0, 255),
    -- 1 红
    Color(0, 255, 0, 255),
    -- 2 绿
    Color(0, 128, 255, 255),
    -- 3 蓝
    Color(255, 255, 0, 255),
    -- 4 黄
    Color(128, 0, 255, 255),
    -- 5 紫
    Color(0, 255, 255, 255),
    -- 6 青
    Color(255, 255, 255, 255),
    -- 7 白
    Color(255, 128, 0, 255),
    -- 8 橙
    Color(255, 0, 128, 255),
    -- 9 粉
    Color(200, 0, 0, 255) -- 10 深红
}

local colorNames = {"红", "绿", "蓝", "黄", "紫", "青", "白", "橙", "粉", "深红"}

-- 供 StatusEffect <Lua> 调用的函数
-- 优先使用传入的参数，其次尝试全局变量 item
function TSMCycleLaserColor(targetItem)
    local item = targetItem

    -- 如果参数为空，尝试从全局环境获取（Barotrauma StatusEffect 的 Lua 上下文）
    if not item then
        pcall(function()
            if _G.item and _G.item.ID then
                item = _G.item
            end
        end)
    end

    if not item then
        return
    end

    local id = tostring(item.ID)
    local idx = TSMLaserStates[id] or 1

    -- 循环到下一色
    idx = idx + 1
    if idx > #colors then
        idx = 1
    end
    TSMLaserStates[id] = idx

    -- 修改第一个 LightComponent 的颜色（所以 XML 中主激光必须放前面！）
    local light = item.GetComponentString("LightComponent")
    if light then
        light.LightColor = colors[idx]
    end

    -- 本地玩家提示
    pcall(function()
        if character and character.IsHuman and character.IsLocalPlayer and character.Speak then
            character:Speak("激光颜色: " .. colorNames[idx], nil, 0.0, "radio", 1.0)
        end
    end)
end

TSM_Runtime.hook('roundEnd', 'tsm_laser_clear', function() TSMLaserStates = {} end)
TSM_Runtime.onStop(function() TSMLaserStates, TSMCycleLaserColor = nil, nil end)
