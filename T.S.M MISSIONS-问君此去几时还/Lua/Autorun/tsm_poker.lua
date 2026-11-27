local path = ...
if TSM_Poker then
    error('[问君牌桌] 请只启用一份牌桌模组。')
end
local Core = dofile(path .. '/Lua/Cards/core.lua')
local Wire = dofile(path .. '/Lua/Cards/wire.lua')
local REQ, SNAP, STATUS = 'tsm_poker_req_v1', 'tsm_poker_snap_v1', 'tsm_poker_status_v1'
local ops = {
    'open',
    'close',
    'join',
    'leave',
    'ready',
    'mode',
    'count',
    'start',
    'bid',
    'play',
    'pass',
    'reset',
    'deal'
}
local opids = {}
for i, v in ipairs(ops) do
    opids[v] = i
end
local tables, watching, rate = {}, {}, {};
local sweep = 0;
local UI
-- 牌桌界面键由 C# 的 Barotrauma.TSM.TsmKeybinds 管理（Esc 菜单 → TSM 按键设置，默认 F6）；C# 没加载时退回 F6。
local TSMKeys
function TSM_PokerKeyHit()
    if CLIENT and TSMKeys == nil then
        TSMKeys = false
        pcall(function()
            LuaUserData.RegisterType('Barotrauma.TSM.TsmKeybinds');
            TSMKeys = LuaUserData.CreateStatic('Barotrauma.TSM.TsmKeybinds')
        end)
    end
    if TSMKeys then
        local ok, hit = pcall(function()
            return TSMKeys.IsHit('poker')
        end);
        if ok then
            return hit
        end
    end
    return PlayerInput.KeyHit(Keys.F6)
end
local RNG
-- The new LuaCs sandbox permits game types, not System.Security.* registration.
-- Use the server's UNSYNCED stream so card dealing never consumes campaign RNG.
local function random(n)
    if not RNG then
        LuaUserData.RegisterType('Barotrauma.Rand');
        RNG = LuaUserData.CreateStatic('Barotrauma.Rand')
    end
    return math.min(n, math.floor(RNG.Range(0, n, RandSync.Unsynced)) + 1)
end
local reports = {}
local function report(where, err)
    local text = '[问君牌桌] ' .. where .. '：' .. tostring(err)
    if TSM_Poker then
        TSM_Poker.lastError = text
    end
    local now = Timer.GetTime()
    if not reports[where] or now - reports[where] >= 5 then
        reports[where] = now;
        print(text)
    end
end
local function status(client, id, message)
    if SERVER then
        -- A nil recipient means broadcast in LuaCs. Never use that fallback for a
        -- player's private state, including on disconnect/error paths.
        if not client or not client.Connection then
            return
        end
        local m = Networking.Start(STATUS);
        m.WriteByte(1);
        m.WriteUInt16(id);
        m.WriteString(message);
        Networking.Send(m, client.Connection)
    elseif UI then
        UI.status(id, message)
    end
end
local function charFor(client)
    if SERVER then
        return client and client.Character
    end
    return Character.Controlled
end
local function keyFor(client)
    return SERVER and tostring(client.SessionId) or 'local'
end
local function living(c)
    return c and not c.Removed and not c.IsDead and not c.IsUnconscious and c.Stun <= 0
end
local function anchor(id)
    local item = Entity.FindEntityByID(id)
    if not item or item.Removed or not item.HasTag('tsm_poker_anchor') then
        return
    end
    return item
end
local function near(item, c)
    if not item or not c or c.Removed or c.IsDead then
        return false
    end
    local p, q = item.WorldPosition, c.WorldPosition
    local x, y = p.X - q.X, p.Y - q.Y
    return x * x + y * y <= 300 * 300
end
local function send(t, key, client, notice)
    local view = Core.view(t, key, Timer.GetTime());
    view.epoch = t.epoch;
    view.notice = notice or ''
    if SERVER then
        if not client or not client.Connection then
            return false
        end
        local m = Networking.Start(SNAP);
        Wire.write(m, view);
        Networking.Send(m, client.Connection)
    elseif UI then
        UI.receive(view)
    end
end
local function broadcast(t)
    for key, client in pairs(t.watchers) do
        send(t, key, client)
    end
end
local function dropWatch(key)
    local old = watching[key];
    local t = old and tables[old]
    if t then
        t.watchers[key] = nil
        if Core.leave(t, key) then
            broadcast(t)
        end
    end
    watching[key] = nil
end
local function request(client, id, epoch, rev, op, value, cards)
    if not Game.RoundStarted then
        status(client, id, '服务器尚未开始回合');
        return
    end
    local key = keyFor(client);
    local c = charFor(client);
    local item = anchor(id)
    if not near(item, c) then
        status(client, id, item and '请让服务器中的角色靠近牌桌' or '服务器未找到该牌桌，请确认两端模组一致');
        dropWatch(key);
        return
    end
    local t = tables[id]
    if op == 'open' then
        if not t then
            local n = 0;
            for _ in pairs(tables) do
                n = n + 1
            end;
            if n >= 16 then
                status(client, id, '活跃牌桌已满，请先结束一桌');
                return
            end
            t = Core.new(id);
            t.epoch = random(2147483646);
            t.watchers = {};
            tables[id] = t
        end
        if watching[key] and watching[key] ~= id then
            dropWatch(key)
        end
        local n = 0;
        for _ in pairs(t.watchers) do
            n = n + 1
        end
        if not t.watchers[key] and n >= 16 then
            status(client, id, '这桌旁观席已满');
            return
        end
        watching[key] = id;
        t.watchers[key] = client or true;
        send(t, key, client);
        return
    end
    if not t or watching[key] ~= id or not t.watchers[key] or epoch ~= t.epoch then
        return
    end
    if op == 'close' then
        -- Closing the UI keeps the seat while the player remains nearby.
        -- Seated users stay subscribed for state but clients do no hidden rendering.
        if not Core.index(t, key) then
            t.watchers[key] = nil;
            watching[key] = nil
        end;
        return
    end
    -- Independent lobby intents may arrive from the same snapshot. An explicit
    -- ready value is idempotent; gameplay and configuration edits still require
    -- the exact current revision. A changed rule set must be acknowledged first.
    local independent = op == 'join' or op == 'leave' or (op == 'ready' and t.phase == 'lobby' and rev >= (t.settingsRev or 1))
    if rev > t.rev or (rev ~= t.rev and not independent) then
        send(t, key, client, '牌局或设置已更新，请再操作一次');
        return
    end
    if op ~= 'leave' and not living(c) then
        send(t, key, client, '当前无法操作，清醒后可继续');
        return
    end
    local ok, err
    if op == 'join' then
        ok, err = Core.join(t, key, tostring(c.Name))
    elseif op == 'leave' then
        ok = Core.leave(t, key)
    else
        ok, err = Core.act(t, key, op, value, cards, Timer.GetTime(), random)
    end
    if ok then
        broadcast(t)
    else
        send(t, key, client, err or '操作未生效')
    end
end
local function localRequest(op, value, cards)
    if not UI or not UI.state then
        return
    end
    local v = UI.state
    if Game.IsMultiplayer then
        local m = Networking.Start(REQ);
        m.WriteByte(1);
        m.WriteUInt16(v.id);
        m.WriteUInt32(v.epoch or 0);
        m.WriteUInt32(v.rev or 0);
        m.WriteByte(opids[op]);
        m.WriteByte(value == 'free' and 2 or value == 'ddz' and 1 or value or 0);
        m.WriteByte(#(cards or {}));
        for _, c in ipairs(cards or {}) do
            m.WriteByte(c)
        end;
        Networking.Send(m)
    else
        request(nil, v.id, v.epoch, v.rev, op, value, cards)
    end
end
if SERVER then
    Networking.Receive(REQ, function(m, client)
        if not client then
            return
        end
        local key = keyFor(client);
        local now = Timer.GetTime();
        local r = rate[key]
        if not r or now - r.time >= 1 then
            r = {time = now, n = 0};
            rate[key] = r
        end
        r.n = r.n + 1;
        if r.n > 12 then
            return
        end
        local requestId
        local ok, err = pcall(function()
            if m.ReadByte() ~= 1 then
                return
            end
            local id, epoch, rev, op, value, n = m.ReadUInt16(), m.ReadUInt32(), m.ReadUInt32(), ops[m.ReadByte()], m.ReadByte(), m.ReadByte()
            requestId = id
            if not op or n > 27 then
                return
            end
            local cards = {};
            for i = 1, n do
                local card = m.ReadByte();
                if card < 1 or card > 54 then
                    return
                end;
                cards[i] = card
            end
            if op == 'mode' then
                value = value == 2 and 'free' or value == 1 and 'ddz' or nil
            end
            request(client, id, epoch, rev, op, value, cards)
        end)
        if not ok then
            report('服务器请求处理失败', err)
            if requestId then
                local sent, e = pcall(status, client, requestId, '服务器处理牌桌请求失败，请查看房主F3控制台');
                if not sent then
                    report('错误回传失败', e)
                end
            end
        end
    end)
    Hook.Add('client.disconnected', 'tsm_poker_disconnect', function(client)
        if client then
            local k = keyFor(client);
            dropWatch(k);
            rate[k] = nil
        end
    end)
else
    UI = dofile(path .. '/Lua/Cards/ui.lua')(path, Core, localRequest)
    -- Register before joining a server too; autorun may execute in the menu.
    Networking.Receive(SNAP, function(m)
        local ok, err = pcall(function()
            local v = Wire.read(m);
            if not v then
                error('无法解码牌桌快照')
            end;
            UI.receive(v)
        end);
        if not ok then
            report('牌桌状态解码失败', err);
            if UI.state then
                UI.status(UI.state.id, '收到牌桌回传，但解码失败；请确认服务器和客户端版本一致')
            end
        end
    end)
    Networking.Receive(STATUS, function(m)
        local ok, err = pcall(function()
            if m.ReadByte() ~= 1 then
                return
            end;
            local id = m.ReadUInt16();
            local message = m.ReadString();
            message = type(message) == 'string' and message or message.Value;
            UI.status(id, message)
        end);
        if not ok then
            report('提示解码失败', err)
        end
    end)
    local lastOpen, lastOpenTime = nil, -1
    local function openItem(item)
        if not near(item, Character.Controlled) then
            return
        end
        local now = Timer.GetTime();
        if lastOpen == item.ID and now >= lastOpenTime and now - lastOpenTime < .15 then
            return
        end
        lastOpen = item.ID;
        lastOpenTime = now
        UI.open(item.ID)
        localRequest('open')
    end
    Hook.Add('tsm_poker.open', 'tsm_poker_open', function(effect, dt, item)
        openItem(item)
    end)
    -- Open on the local native button click as well: multiplayer authority may
    -- execute an XML LuaHook only on the server. Old/new button signatures differ,
    -- so resolve the unique method by name instead of hardcoding parameter types.
    Hook.Patch('tsm_poker_button', 'Barotrauma.Items.Components.CustomInterface', 'ButtonClicked', function(instance)
        if instance.Item and instance.Item.HasTag('tsm_poker_anchor') then
            openItem(instance.Item)
        end
    end, Hook.HookMethodType.After)
    Hook.Add('think', 'tsm_poker_key', function(dt)
        if not Game.RoundStarted then
            return
        end
        if UI.visible() then
            UI.tick(dt);
            return
        end
        if GUI.KeyboardDispatcher.Subscriber or GUI.InputBlockingMenuOpen or not TSM_PokerKeyHit() then
            return
        end
        local c = Character.Controlled;
        if not living(c) then
            return
        end
        local nearest, best = nil, 300 * 300
        for item in Item.ItemList do
            if item.HasTag('tsm_poker_anchor') then
                local a, b = item.WorldPosition, c.WorldPosition;
                local x, y = a.X - b.X, a.Y - b.Y;
                local d = x * x + y * y;
                if d <= best then
                    nearest = item;
                    best = d
                end
            end
        end
        if nearest then
            openItem(nearest)
        end
    end)
end
do
    local Timing = LuaUserData.CreateStatic('Barotrauma.Timing', true)
    Hook.Add('think', 'tsm_poker_authority', function(dt)
        if not SERVER and Game.IsMultiplayer then
            return
        end
        if not Game.RoundStarted or next(tables) == nil then
            return
        end
        if not SERVER and Game.Paused then
            return
        end
        sweep = sweep + (type(dt) == 'number' and dt or Timing.Step);
        if sweep < 1 then
            return
        end;
        sweep = 0
        local now = Timer.GetTime()
        for id, t in pairs(tables) do
            local item = anchor(id);
            local gone = {}
            for key, client in pairs(t.watchers) do
                if (SERVER and not client.Connection) or not near(item, charFor(SERVER and client or nil)) then
                    gone[#gone + 1] = key
                end
            end
            for _, key in ipairs(gone) do
                dropWatch(key)
            end
            if not item or next(t.watchers) == nil then
                tables[id] = nil
            elseif Core.timeout(t, now, random) then
                broadcast(t)
            end
        end
    end)
end
Hook.Add('roundEnd', 'tsm_poker_reset', function()
    tables = {};
    watching = {};
    rate = {};
    if UI then
        UI.close(false)
    end
end)
Hook.Add('stop', 'tsm_poker_stop', function()
    if UI then
        UI.dispose()
    end
end)
TSM_Poker = {version = '0.1.4', core = Core}
