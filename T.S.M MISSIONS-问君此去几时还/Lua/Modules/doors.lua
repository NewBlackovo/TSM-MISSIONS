if CLIENT and Game.IsMultiplayer then
    return
end

-- 版本戳：每次更新务必改这里，控制台看到这行才能确认跑的是最新版
local SCRIPT_VERSION = "正式版1.2（性能优化：自适应扫描 + 纯数字坐标 + 预制件缓存）"
print("[tsm_door] doors.lua 已加载：" .. SCRIPT_VERSION)

-- ============================================================
-- 第一部分：原有逻辑 —— 玩家按键触发传送（传送已改为队列延迟执行）
-- ============================================================

-- 存储延迟信息的表，键为信号发送者，值为最近一次处理的时间，用于限制触发频率
local delay = {}

-- 待执行的传送队列：信号回调里不直接传送，统一登记后在 think 钩子执行。
-- 原因：信号可能在 AI 的寻路/转向代码执行过程中被同步触发（例如 AI 与门互动时），
-- 在那种时机传送角色会让 AI 的路径对象在函数执行中途失效，
-- 导致游戏崩溃（IndoorsSteeringManager 的 NullReferenceException，白窗报错）。
local teleportQueue = {}

-- 处理信号接收的函数
-- 参数：signal（接收到的信号）、connection（信号连接对象）
local function HandleReceive(signal, connection)
    -- 如果信号发送者为空，则直接返回（避免空引用错误）
    if signal.sender == nil then
        return
    end

    -- 初始化最小延迟时间（默认0，无延迟）
    local minDelay = 0

    -- 根据连接物品的标签设置不同的最小延迟，用于控制传送频率
    if connection.Item.HasTag("smalldelay") then
        minDelay = 0.2 -- 小延迟：0.2秒
    elseif connection.Item.HasTag("mediumdelay") then
        minDelay = 0.5 -- 中延迟：0.5秒
    elseif connection.Item.HasTag("bigdelay") then
        minDelay = 1 -- 大延迟：1秒
    elseif connection.Item.HasTag("hugedelay") then
        minDelay = 2 -- 超大延迟：2秒
    end

    -- 检查发送者是否在最近的最小延迟时间内触发过
    -- 如果是，则不执行后续逻辑（防止短时间内重复触发）
    if delay[signal.sender] and Timer.GetTime() - delay[signal.sender] < minDelay then
        return
    end

    -- 登记传送（延迟到 think 钩子的安全时机执行，见上方注释）
    table.insert(teleportQueue, {sender = signal.sender, target = connection.Item})

    -- 记录当前时间到延迟表，更新发送者最近一次处理的时间
    delay[signal.sender] = Timer.GetTime()
end

-- 注册信号接收钩子：监听 enterable_door1 类型的信号，触发时调用 HandleReceive 处理
TSM_Runtime.hook("signalReceived.tsm_door_iron1", "tsm_open_door_iron1", HandleReceive)
-- 注册信号接收钩子：监听 enterable_door2 类型的信号，触发时调用 HandleReceive 处理
TSM_Runtime.hook("signalReceived.tsm_door_iron2", "tsm_open_door_iron2", HandleReceive)
-- 注册信号接收钩子：监听 enterable_door3 类型的信号，触发时调用 HandleReceive 处理
TSM_Runtime.hook("signalReceived.tsm_door_cave1", "tsm_open_door_cave1", HandleReceive)

-- ============================================================
-- 第二部分：AI 使用传送门（三机制，任一生效即可）
-- ------------------------------------------------------------
-- 机制一（主）：隐形锚点 + 原版梯子互动
--   每扇门中心放一个"传送门锚点"（tsm_door_anchor，只有 Ladder 组件），
--   脚本自动把锚点附近的路径点标记为"梯子路径点"，
--   AI 路径经过时会像抓梯子一样抓住锚点 -> 传送。
--
-- 机制二（兜底）：路径意图检测
--   AI 站在门口，且它当前寻路路径的后续节点在门的另一边 -> 传送。
--
-- 机制三（兜底）：徘徊判定（不依赖任何 AI 内部数据）
--   AI 在门口区域内逗留超过一定时间、且明显在来回挪动
--   （= 想过门但过不去的典型表现，比如跟随的玩家过门后
--   AI 在门口左右横跳）-> 传送。
--   站着不动的站岗 AI 挪移量≈0，不会误触发；
--   只是快步路过门口的 AI 逗留时间不够，也不会触发。
--
-- 1.1 版改动（对应玩家反馈的 rubberbanding/性能问题）：
--   a) AI 传送由"单次瞬移"改为"渐进传送"：每帧最多移动 TELEPORT_MAX_STEP
--      的距离，客户端看到的连续小位移不会触发位置插值校正（拉回），
--      从根上消除 AI 在两个门之间瞬移导致的 rubberbanding。
--   b) AI 检测逻辑降频到 5Hz（AI_CHECK_INTERVAL），不再每帧全角色扫描；
--      渐进传送的推进仍每帧执行（保证单帧位移足够小）。
--   c) 梯子路径点标记从"每 CACHE_INTERVAL 全图重扫"改为"锚点数量增加时
--      才补标一次"。原实现每 1 秒遍历全图所有路径点，是隐形大头开销。
--   d) 门坐标缓存为纯 Lua 数字，角色 WorldPosition 每轮循环只取一次，
--      减少 Lua<->C# 边界调用。
--
-- 1.2 版改动（纯 Lua 侧继续降耗，行为不变）：
--   a) 全图扫描自适应：默认 2 秒一次，连续几次门/锚点数量不变就退到 15 秒；
--      数量一变立刻回到 2 秒。原来固定 2 秒扫一遍全图，是大图上周期性掉帧的主因。
--   b) 预制件分类缓存：以 Prefab 对象为键，每个预制件只做一次
--      tostring(item.Prefab.Identifier)，不再每个物品每次扫描都转字符串。
--   c) 传送锁缓存目标坐标，解锁判定改成纯数字平方距离；
--      路径节点比较也改成数字（原来每个节点两次 Vector2.Distance）。
--   d) GetCurrentPath 探测失败后直接返回，不再每轮重复 pcall + 抛异常。
--
-- 前置条件（在潜艇/任务编辑器里完成，缺一不可）：
--   a. 每扇传送门中心放一个"传送门锚点"（游戏内隐形）；
--   b. 每扇门旁边放一个 Way Point（尽量靠近门中心），并接入本模块的路径网络；
--   c. 把两扇门旁的路径点互相链接（双向）；
--   d. 链接完不要再点"自动生成路径点"，否则手动链接会被清空；
--   e. AI 要有"去对面"的理由（移动命令/跟随/任务目标在对面）。
-- ============================================================

-- 调试开关：true 时会在服务器控制台(F3)打印每一环的状态，
-- 排查问题时打开，平时保持 false
local DEBUG = false

local function DebugLog(msg)
    if DEBUG then
        print("[tsm_door] " .. msg)
    end
end

-- 属于传送门的物品标识符
local DOOR_IDS = {
    tsm_door_iron1 = true,
    tsm_door_iron2 = true,
    tsm_door_cave1 = true,
}

-- AI 锚点物品的标识符
local ANCHOR_ID = "tsm_door_anchor"

-- 预制件分类缓存（1.2 新增）：Prefab 对象 -> "door" / "anchor" / false。
-- 1.1 每扫一个物品都要 tostring(item.Prefab.Identifier)，一次全图扫描就是几千次
-- 跨语言字符串转换；这里每个预制件只做一次，之后全是 Lua 表查找。
local prefabKind = setmetatable({}, {__mode = "k"})

local function KindOfPrefab(prefab)
    if prefab == nil then
        return false
    end
    local kind = prefabKind[prefab]
    if kind ~= nil then
        return kind
    end
    local id = tostring(prefab.Identifier)
    if DOOR_IDS[id] then
        kind = "door"
    elseif id == ANCHOR_ID then
        kind = "anchor"
    else
        kind = false
    end
    prefabKind[prefab] = kind
    return kind
end

local LADDER_MARK_RADIUS = 80 -- 锚点中心多少范围内的路径点会被自动标记为"梯子路径点"
local ANCHOR_TO_DOOR_RADIUS = 80 -- 锚点离门多远以内算"属于"这扇门
local AI_TRIGGER_HALF_WIDTH = 100 -- 门口判定区域半宽
local AI_TRIGGER_HALF_HEIGHT = 120 -- 门口判定区域半高
local LINGER_SECONDS = 1.5 -- 机制三：在门口逗留超过多少秒开始判定
local LINGER_MIN_MOVEMENT = 100 -- 机制三：逗留期间来回挪动超过多少才算"想过门"
local AI_LOCK_SECONDS = 3 -- 传送后锁定多少秒（防止在两扇门之间来回弹跳）
local AI_LEAVE_DISTANCE = 150 -- 传送后离开门口这么远会提前解锁
local CACHE_INTERVAL_MIN = 2 -- 地图有变化时：每 2 秒全扫一次
local CACHE_INTERVAL_MAX = 15 -- 连续没变化时：逐步退到 15 秒一次
local scanInterval = CACHE_INTERVAL_MIN
local AI_CHECK_INTERVAL = 0.2 -- AI 检测逻辑降频到 5Hz（0.2秒一次），渐进传送推进仍每帧执行

-- 渐进传送参数（rubberbanding 修复的核心）：
-- 客户端对远端角色位置突变（约3米以上）会触发插值校正（拉回），
-- 把单次瞬移拆成每帧小步后，客户端视为正常连续移动，不再拉回。
local TELEPORT_SPEED = 30 -- 渐进传送速度（米/秒），30m/s ≈ 每帧(60Hz)移动0.5米，远低于触发阈值
local TELEPORT_MIN_DUR = 0.12 -- 最短传送耗时（秒），保证极短距离也有几帧过渡
local TELEPORT_MAX_DUR = 0.6 -- 最长传送耗时（秒），封顶防止长距离拖太久
local TELEPORT_DIRECT_DIST = 2.0 -- 距离不超过这么多米时直接瞬移（小位移不会触发拉回）

local doorCache = {} -- 缓存当前回合中所有传送门：{ item=门, x=世界X, y=世界Y }
local anchorCache = {} -- 缓存当前回合中所有锚点物品
local cacheTime = -999
local ladderMarkedFor = 0 -- 已按多少个锚点做过梯子标记（锚点变多时才补标，见 1.1 改动c）
local aiLock = {} -- 记录每个 AI 刚被传送到哪扇门以及时间（防止来回弹跳）
local lingerState = {} -- 机制三：每个 AI 在门口的逗留状态
local moving = {} -- 渐进传送中：character -> { sx,sy, tx,ty, start,dur, reason }
local pathApiFailed = false -- 路径 API 读取失败时只警告一次
local lastDoorCount, lastAnchorCount = -1, -1
local lastCheck = -999 -- 上次 AI 检测逻辑的执行时间

-- 重新扫描地图，缓存所有传送门和锚点物品
-- 门的坐标在这里一次性转成纯 Lua 数字，后续判定不再反复跨边界取 WorldPosition
local function RefreshCache()
    doorCache = {}
    anchorCache = {}
    for item in Item.ItemList do
        if not item.Removed then
            local kind = KindOfPrefab(item.Prefab)
            if kind == "door" then
                local wp = item.WorldPosition
                table.insert(doorCache, {item = item, x = wp.X, y = wp.Y})
            elseif kind == "anchor" then
                table.insert(anchorCache, item)
            end
        end
    end
    cacheTime = Timer.GetTime()

    -- 数量变化时打印一次，方便确认物品是否被脚本看到
    if #doorCache ~= lastDoorCount or #anchorCache ~= lastAnchorCount then
        lastDoorCount, lastAnchorCount = #doorCache, #anchorCache
        DebugLog("扫描到传送门 " .. #doorCache .. " 扇，锚点 " .. #anchorCache .. " 个")
    end
end

-- 找到这扇门通过接线连接的传送目标（另一扇传送门）
local function FindLinkedDoor(item)
    local panel = item.GetComponentString("ConnectionPanel")
    if panel == nil then
        return nil
    end
    for connection in panel.Connections do
        for recipient in connection.Recipients do
            if recipient ~= nil
            and recipient.Item ~= nil
            and recipient.Item ~= item
            and not recipient.Item.Removed
            and DOOR_IDS[tostring(recipient.Item.Prefab.Identifier)]
            then
                return recipient.Item
            end
        end
    end
    return nil
end

-- 找到离锚点最近的一扇传送门（锚点就放在门中心，一一对应）
-- 用缓存的纯数字坐标做平方距离比较，避免构造 Vector2  userdata
local function FindDoorForAnchor(anchor)
    local awp = anchor.WorldPosition
    local best, bestDistSq = nil, ANCHOR_TO_DOOR_RADIUS * ANCHOR_TO_DOOR_RADIUS
    for _, d in ipairs(doorCache) do
        local dx, dy = d.x - awp.X, d.y - awp.Y
        local distSq = dx * dx + dy * dy
        if distSq < bestDistSq then
            best, bestDistSq = d.item, distSq
        end
    end
    return best
end

-- 把每个锚点附近的路径点标记为"梯子路径点"（指向这个锚点的 Ladder 组件）
-- 已有 Ladders 标记的路径点（真正的梯子）不会被覆盖
-- 注意：只在锚点数量增加时由主循环调用一次（1.1 改动c），
-- 原实现每个 CACHE_INTERVAL 都全图扫一遍路径点，开销随地图路径点数量线性增长。
local function MarkLadderWaypoints()
    local ok, err = pcall(function()
        local marked = 0
        for _, anchor in ipairs(anchorCache) do
            if not anchor.Removed then
                local ladder = anchor.GetComponentString("Ladder")
                if ladder ~= nil then
                    local awp = anchor.WorldPosition
                    local ax, ay = awp.X, awp.Y
                    local radiusSq = LADDER_MARK_RADIUS * LADDER_MARK_RADIUS
                    for wp in WayPoint.WayPointList do
                        if wp.Ladders == nil then
                            local nwp = wp.WorldPosition
                            local dx, dy = nwp.X - ax, nwp.Y - ay
                            if dx * dx + dy * dy <= radiusSq then
                                wp.Ladders = ladder
                                marked = marked + 1
                            end
                        end
                    end
                end
            end
        end
        if marked > 0 then
            DebugLog("已把 " .. marked .. " 个路径点标记为梯子路径点")
        end
    end)
    if not ok then
        print("[tsm_door] 标记梯子路径点失败。错误: " .. tostring(err))
    end
end

-- 读取 AI 当前寻路路径（读不到时返回 nil，并警告一次）
local function GetCurrentPath(character)
    -- 探测失败过就别再每轮抛一次异常（异常 + pcall 比正常路径贵两个数量级）
    if pathApiFailed then
        return nil
    end
    local ok, path = pcall(function()
        local ai = character.AIController
        if ai == nil or ai.PathSteering == nil then
            return nil
        end
        return ai.PathSteering.CurrentPath
    end)
    if ok then
        return path
    end
    if not pathApiFailed then
        pathApiFailed = true
        print("[tsm_door] 无法读取 AI 寻路路径（PathSteering API 不可用），路径意图机制停用。错误: " .. tostring(path))
    end
    return nil
end

-- 判断 AI 的寻路路径是否"已经到终点了"
-- （终点就设在门口的 AI 会长时间停在门口，这种情况不传送，
--   防止它到了目的地还被拽回去）
local function IsPathFinished(character)
    local path = GetCurrentPath(character)
    if path == nil then
        return false
    end
    local ok, result = pcall(function()
        return path.IsAtEndNode or path.Finished
    end)
    -- 读不到时按"没到终点"处理（保持可传送），锁机制兜底防弹跳
    return ok and result or false
end

-- 机制二的意图判断：AI 路径中未走完的节点里，
-- 是否存在离对面那扇门更近的节点（说明它的路线就是要穿到对面）
-- 1.2：门坐标用缓存里的数字、目标坐标由调用方一次算好传进来，
-- 节点比较全部是纯数字运算，不再每个节点调用两次 Vector2.Distance
-- （每次 Distance 都会新建 userdata，是这条路径的大头开销）。
local function IntendsToCross(character, door, targetX, targetY)
    local path = GetCurrentPath(character)
    if path == nil then
        return false
    end
    local ok, result = pcall(function()
        if path.Unreachable or path.Finished then
            return false
        end
        local startIndex = path.CurrentIndex
        if startIndex == nil or startIndex < 0 then
            startIndex = 0
        end
        local doorX, doorY = door.x, door.y
        local idx = -1
        for node in path.Nodes do
            idx = idx + 1
            if idx >= startIndex and node ~= nil then
                local np = node.WorldPosition
                local tdx, tdy = np.X - targetX, np.Y - targetY
                local ddx, ddy = np.X - doorX, np.Y - doorY
                if tdx * tdx + tdy * tdy < ddx * ddx + ddy * ddy then
                    return true
                end
            end
        end
        return false
    end)
    return ok and result or false
end

-- 判断角色是否站在某扇门的判定区域内（传入纯数字坐标，纯 Lua 比较）
local function IsAtDoor(cx, cy, door)
    return math.abs(cx - door.x) <= AI_TRIGGER_HALF_WIDTH
    and math.abs(cy - door.y) <= AI_TRIGGER_HALF_HEIGHT
end

-- 找到给定坐标正站在哪扇门的判定区域内（不在任何门口则返回 nil）
local function DoorAtCharacter(cx, cy)
    for _, door in ipairs(doorCache) do
        if IsAtDoor(cx, cy, door) then
            return door
        end
    end
    return nil
end

-- 执行瞬时传送并上锁（仅用于短距离，或渐进传送的最后一跳）
local function DoTeleport(character, target, now, reason)
    local twp = target.WorldPosition
    character.TeleportTo(twp)
    -- 落地后停止"攀爬"状态，避免保持抓握姿势
    pcall(function()
        character.StopClimbing()
    end)
    -- 锁里顺手缓存目标坐标：解锁判定就不用每轮再取一次 WorldPosition（1.2 改动）
    aiLock[character] = {door = target, time = now, x = twp.X, y = twp.Y}
    lingerState[character] = nil
    DebugLog(character.Name .. " 通过传送门传送成功（" .. reason .. "）")
end

-- 开始传送：短距离直接瞬移；长距离进入渐进传送（每帧小步移动，
-- 客户端看到的是正常连续移动，不会触发位置插值校正/拉回）。
-- 渐进传送从第一帧起就上锁，防止传送途中被检测逻辑重复触发。
local function BeginTeleport(character, target, now, reason)
    if target == nil or target.Removed then
        return
    end
    local from = character.WorldPosition
    local to = target.WorldPosition
    local ddx, ddy = to.X - from.X, to.Y - from.Y
    local dist = math.sqrt(ddx * ddx + ddy * ddy)
    if dist <= TELEPORT_DIRECT_DIST then
        DoTeleport(character, target, now, reason)
        return
    end

    -- 断开 AI 寻路，避免渐进期间 AI 按旧路径往回走
    pcall(function()
        local ai = character.AIController
        if ai ~= nil and ai.PathSteering ~= nil then
            ai.PathSteering.ResetPath()
        end
    end)

    local dur = dist / TELEPORT_SPEED
    if dur < TELEPORT_MIN_DUR then
        dur = TELEPORT_MIN_DUR
    end
    if dur > TELEPORT_MAX_DUR then
        dur = TELEPORT_MAX_DUR
    end

    moving[character] = {
        tx = to.X, ty = to.Y,
        start = now, dur = dur,
        reason = reason,
    }
    aiLock[character] = {door = target, time = now, x = to.X, y = to.Y}
    lingerState[character] = nil
    DebugLog(character.Name .. " 开始渐进传送（" .. reason .. "，" .. string.format("%.1f", dist) .. "m，" .. string.format("%.2f", dur) .. "s）")
end

-- 每帧推进渐进传送。
-- 步长 = 传送速度 × 实际帧间隔，任何服务器 tick 率下单帧位移都约为 0.5 米级
-- （远低于客户端位置校正阈值），客户端视为正常连续移动，不会拉回。
local lastFrameTime = -999
local function UpdateMoving(now)
    local dt = now - lastFrameTime
    if dt <= 0 or dt > 0.1 then
        dt = 0.017
    end -- 首帧/异常间隔按60Hz估算
    lastFrameTime = now
    local maxStep = TELEPORT_SPEED * dt

    for character, m in pairs(moving) do
        if character.Removed or character.IsDead then
            moving[character] = nil
        else
            local t = (now - m.start) / m.dur
            if t >= 1 then
                -- 最后一跳：直接瞬移到目标点
                character.TeleportTo(Vector2(m.tx, m.ty))
                pcall(function()
                    character.StopClimbing()
                end)
                moving[character] = nil
                DebugLog(character.Name .. " 渐进传送完成（" .. m.reason .. "）")
            else
                -- 从当前位置向目标直线推进一小步
                local cwp = character.WorldPosition
                local dx, dy = m.tx - cwp.X, m.ty - cwp.Y
                local remain = math.sqrt(dx * dx + dy * dy)
                if remain <= maxStep or remain == 0 then
                    character.TeleportTo(Vector2(m.tx, m.ty))
                    pcall(function()
                        character.StopClimbing()
                    end)
                    moving[character] = nil
                    DebugLog(character.Name .. " 渐进传送完成（" .. m.reason .. "）")
                else
                    character.TeleportTo(Vector2(cwp.X + dx / remain * maxStep, cwp.Y + dy / remain * maxStep))
                end
            end
        end
    end
end

TSM_Runtime.hook("think", "tsm_door_ai", function()
    local now = Timer.GetTime()

    -- 先处理排队中的传送（信号触发的传送统一在这里的安全时机执行，见第一部分注释）
    -- 玩家传送保持瞬时（玩家自己的客户端被传送是预期行为），每帧处理保响应
    if #teleportQueue > 0 then
        for _, t in ipairs(teleportQueue) do
            if t.sender ~= nil and not t.sender.Removed and t.target ~= nil and not t.target.Removed then
                t.sender.TeleportTo(t.target.WorldPosition)
                -- 如果发送者有选中的角色，也将该角色传送到相同位置
                if t.sender.SelectedCharacter then
                    t.sender.SelectedCharacter.TeleportTo(t.target.WorldPosition)
                end
            end
        end
        teleportQueue = {}
    end

    -- 渐进传送推进：每帧执行，保证单帧位移足够小（客户端不拉回）
    UpdateMoving(now)

    -- 以下 AI 检测逻辑降频到 5Hz 执行（1.1 改动b）。
    -- 传送响应延迟最多 0.2 秒，人耳人眼不可感知；负载降为原来的 1/12。
    if now - lastCheck < AI_CHECK_INTERVAL then
        return
    end
    lastCheck = now

    -- 自适应刷新缓存（1.2 改动）：默认 2 秒一次，连续几次数量没变就逐步退到 15 秒；
    -- 一旦门/锚点数量变化（新放的物品、换图）立刻回到 2 秒。
    -- 门和锚点都是关卡开始时摆好的静态物品，稳定期没必要每 2 秒扫全图。
    if now - cacheTime > scanInterval then
        local before = #doorCache + #anchorCache
        RefreshCache()
        if #doorCache + #anchorCache == before then
            scanInterval = math.min(scanInterval * 2, CACHE_INTERVAL_MAX)
        else
            scanInterval = CACHE_INTERVAL_MIN
        end
    end
    -- 梯子路径点标记：只在锚点数量增加时补标一次（路径点列表中途不会变化）
    if #anchorCache > 0 and #anchorCache > ladderMarkedFor then
        MarkLadderWaypoints()
        ladderMarkedFor = #anchorCache
    end
    if #doorCache == 0 and #anchorCache == 0 then
        return
    end

    -- 清理 delay 表里超过 30 秒没再触发的发送者记录，防止表无限增长
    for sender, t in pairs(delay) do
        if now - t > 30 then
            delay[sender] = nil
        end
    end

    -- 清理已从游戏中移除的角色记录，避免表无限增长
    for character in pairs(aiLock) do
        if character.Removed then
            aiLock[character] = nil
        end
    end
    for character in pairs(lingerState) do
        if character.Removed then
            lingerState[character] = nil
        end
    end

    for character in Character.CharacterList do
        -- 只处理活着的 AI 人类角色（机器人船员、人类 NPC）
        -- 想让怪物/宠物也能传送的话，删掉 IsHuman 这个条件即可
        -- 注意：玩家控制的角色也带着 AIController（只是被禁用），
        -- 所以必须显式排除玩家，否则玩家站在门口也会被徘徊判定传送
        local isControlledByPlayer = character.IsPlayer or Character.Controlled == character
        if character.AIController ~= nil and character.IsHuman and not character.IsDead and not isControlledByPlayer then

            -- 每个角色每轮只取一次世界坐标，后面全部用纯数字（1.2 改动）
            local cwp = character.WorldPosition
            local cx, cy = cwp.X, cwp.Y

            -- 传送后有一段锁定时间，防止在两扇门之间来回弹跳；
            -- 超时或走得足够远都会解锁（超时解锁是为了让想立刻折返的 AI 不至于卡死）
            -- 渐进传送期间锁一直有效（落地即在目标门旁，距目标门为0，不会提前解锁）
            local lock = aiLock[character]
            if lock ~= nil then
                local ldx, ldy = cx - lock.x, cy - lock.y
                if lock.door.Removed
                or now - lock.time > AI_LOCK_SECONDS
                or ldx * ldx + ldy * ldy > AI_LEAVE_DISTANCE * AI_LEAVE_DISTANCE
                then
                    aiLock[character] = nil
                    lock = nil
                end
            end

            if lock == nil then
                local teleported = false

                -- 机制一（主）：AI 像抓梯子一样抓住了锚点
                local grabbed = character.SelectedSecondaryItem
                if grabbed ~= nil
                and not grabbed.Removed
                and tostring(grabbed.Prefab.Identifier) == ANCHOR_ID
                then
                    local door = FindDoorForAnchor(grabbed)
                    if door == nil then
                        DebugLog(character.Name .. " 抓住了锚点，但附近找不到传送门（锚点没放在门中心？）")
                    else
                        local target = FindLinkedDoor(door)
                        if target == nil then
                            DebugLog(character.Name .. " 抓住了锚点，但这扇门没有接线到另一扇传送门")
                        elseif IsPathFinished(character) then
                            DebugLog(character.Name .. " 抓住了锚点，但它的路径终点就在这里，跳过传送（防拽回）")
                        else
                            BeginTeleport(character, target, now, "抓握锚点")
                            teleported = true
                        end
                    end
                end

                if not teleported then
                    local door = DoorAtCharacter(cx, cy)

                    -- 机制二（兜底）：站在门口 + 路径确实要穿到对面
                    -- 1.2：目标坐标只取一次，节点比较全部在 Lua 里用数字完成
                    if door ~= nil then
                        local target = FindLinkedDoor(door.item)
                        if target ~= nil and not IsPathFinished(character) then
                            local twp = target.WorldPosition
                            if IntendsToCross(character, door, twp.X, twp.Y) then
                                BeginTeleport(character, target, now, "路径意图")
                                teleported = true
                            end
                        end
                    end

                    -- 机制三（兜底）：在门口徘徊（想过过不去）就传送
                    if not teleported then
                        if door ~= nil then
                            local L = lingerState[character]
                            if L == nil or L.door ~= door.item then
                                lingerState[character] = {
                                    enterTime = now, moved = 0, door = door.item,
                                    lastX = cx, lastY = cy,
                                }
                            else
                                L.moved = L.moved
                                + math.abs(cx - L.lastX)
                                + math.abs(cy - L.lastY)
                                L.lastX, L.lastY = cx, cy
                                if now - L.enterTime > LINGER_SECONDS and L.moved > LINGER_MIN_MOVEMENT then
                                    local target = FindLinkedDoor(door.item)
                                    if target ~= nil and not IsPathFinished(character) then
                                        BeginTeleport(character, target, now,
                                        "徘徊判定 " .. string.format("%.1f", now - L.enterTime) .. "s")
                                        teleported = true
                                    end
                                end
                            end
                        else
                            lingerState[character] = nil
                        end
                    end
                end
            end

        elseif character.IsHuman and isControlledByPlayer and not character.IsDead then
            -- 玩家护栏：锚点游戏内隐形，万一玩家误抓了它，立刻解除攀爬，
            -- 不影响玩家对门的正常选中、接线和按键传送
            local grabbed = character.SelectedSecondaryItem
            if grabbed ~= nil and tostring(grabbed.Prefab.Identifier) == ANCHOR_ID then
                pcall(function()
                    character.StopClimbing()
                end)
            end
        end
    end
end)

local function resetDoors()
    delay, teleportQueue, doorCache, anchorCache = {}, {}, {}, {}
    aiLock, lingerState, moving = {}, {}, {}
    pathApiFailed, ladderMarkedFor = false, 0
    cacheTime, lastCheck, lastDoorCount, lastAnchorCount = -999, -999, -1, -1
end
TSM_Runtime.hook('roundEnd', 'tsm_door_clear', resetDoors)
TSM_Runtime.onStop(resetDoors)
