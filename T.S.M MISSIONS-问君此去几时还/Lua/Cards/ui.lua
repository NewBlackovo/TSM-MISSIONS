return function(path, Core, send)
    local U = {state = nil};
    local Art = dofile(path .. '/Lua/Cards/art.lua')
    local frame, canvas, atlas, felt, tsmLogo;
    local portraits = {}
    local sprites = {};
    local showing = false
    local selectionValid = false;
    local alpha = .28;
    local help = false
    local nameCache = {}
    local chosen, hitcards, hitbuttons = {}, {}, {};
    local lift = {};
    local prev, received, dealAt, playAt, kittyAt = nil, 0, -10, -10, -10
    local C = {
        bg = Color.__new(15, 23, 30, 250),
        felt = Color.__new(27, 47, 53, 255),
        line = Color.__new(76, 96, 98, 255),
        gold = Color.__new(190, 164, 112, 255),
        ink = Color.__new(238, 232, 215, 255),
        muted = Color.__new(160, 177, 177, 255),
        accent = Color.__new(118, 182, 170, 255),
        red = Color.__new(193, 92, 100, 255),
        white = Color.White
    }
    local function now()
        return Timer.GetTime()
    end
    local function rect(x, y, w, h)
        return Rectangle.__new(math.floor(x), math.floor(y), math.max(1, math.floor(w)), math.max(1, math.floor(h)))
    end
    local function box(sb, x, y, w, h, color, filled)
        GUI.DrawRectangle(sb, rect(x, y, w, h), color, filled ~= false, 0, 1)
    end
    local function text(sb, x, y, s, col)
        GUI.DrawString(sb, Vector2.__new(x, y), tostring(s), col or C.ink)
    end
    local function inside(r, p)
        return p.X >= r.x and p.X <= r.x + r.w and p.Y >= r.y and p.Y <= r.y + r.h
    end
    local function ease(t)
        t = math.max(0, math.min(1, t));
        return 1 - (1 - t) ^ 3
    end
    local function sprite(id)
        if not atlas then
            atlas = Sprite.__new(path .. '/TSMCards/Textures/cards.png', Vector2.Zero)
        end
        if not sprites[id] then
            local s = Sprite.__new(atlas);
            s.SourceRect = Rectangle.__new(((id - 1) % 8) * 256, math.floor((id - 1) / 8) * 360, 256, 360);
            s.Origin = Vector2.Zero;
            sprites[id] = s
        end
        return sprites[id]
    end
    local function card(sb, id, x, y, w, h, scale, angle)
        local factor = scale or 1;
        local ww = math.max(2, w * factor)
        box(sb, x + 3, y + 5, ww, h, Color.__new(0, 0, 0, 90))
        sprite(id).Draw(sb, Vector2.__new(x + (w - ww) / 2, y), C.white, Vector2.Zero, angle or 0, Vector2.__new(ww / 256, h / 360))
        if id == 53 or id == 54 then
            if not portraits[id] then
                portraits[id] = Sprite.__new(path .. '/TSMCards/Textures/jokers.png', Rectangle.__new((id - 53) * Art.jokerWidth, 0, Art.jokerWidth, Art.jokerHeight), Vector2.Zero, 0)
            end
            local a = angle or 0;
            local ox, oy = ww * .04, h * .26
            portraits[id].Draw(sb, Vector2.__new(x + (w - ww) / 2 + ox * math.cos(a) - oy * math.sin(a), y + ox * math.sin(a) + oy * math.cos(a)), C.white, Vector2.Zero, a, Vector2.__new(ww * .92 / Art.jokerWidth, h * .64 / Art.jokerHeight))
        end
    end
    local function button(sb, id, label, x, y, w, enabled, action)
        local m = PlayerInput.MousePosition;
        local r = {x = x, y = y, w = w, h = 34}
        box(sb, x, y, w, 34, enabled and (inside(r, m) and Color.__new(63, 103, 107, 255) or Color.__new(41, 64, 72, 255)) or Color.__new(28, 38, 44, 255))
        box(sb, x, y, w, 34, enabled and C.gold or C.line, false);
        text(sb, x + 9, y + 5, label, enabled and C.ink or C.muted)
        r.action = enabled and action or nil;
        hitbuttons[#hitbuttons + 1] = r
    end
    local function fitName(name, width)
        local key = name .. '/' .. math.floor(width);
        if nameCache[key] then
            return nameCache[key]
        end
        local result = name
        if GUI.Style and GUI.Style.Font then
            while #result > 1 and GUI.Style.Font.MeasureString(result .. '…').X > width do
                result = result:sub(1, -2)
            end
            if result ~= name then
                result = result .. '…'
            end
        end
        nameCache[key] = result;
        return result
    end
    local function selected()
        local a = {};
        for _, c in ipairs(U.state.hand or {}) do
            if chosen[c] then
                a[#a + 1] = c
            end
        end
        return a
    end
    local function refresh()
        local a = selected();
        selectionValid = #a > 0 and (U.state.mode == 'free' or Core.classify(a, U.state.shape) ~= nil)
    end
    local function draw(sb, component)
        if not showing then
            return
        end
        local v = U.state;
        local R = component.Rect;
        local x, y, w, h = R.X, R.Y, R.Width, R.Height;
        local time = now();
        hitcards = {};
        hitbuttons = {}
        box(sb, x, y, w, h, C.bg);
        box(sb, x + 1, y + 1, w - 2, h - 2, C.line, false)
        box(sb, x, y, 5, h, C.gold);
        text(sb, x + 24, y + 17, '问君 · 舱内牌局', C.gold)
        text(sb, x + 24, y + 47, v.mode == 'free' and '自由牌桌  /  顺序发牌与出牌，规则自定' or '斗地主  /  三人叫分 · 标准五十四张牌', C.muted)
        button(sb, 'help', '规则', x + w - 164, y + 17, 68, true, function()
            help = not help
        end)
        button(sb, 'close', '收起', x + w - 82, y + 17, 62, true, function()
            U.close(true)
        end)
        if v.phase == 'waiting' then
            text(sb, x + 25, y + 110, (v.notice or (now() - received > 5 and '未收到服务器回传：房主端也需启用同版牌桌与LuaCs，请查看房主F3控制台' or '正在等待服务器打开牌桌…')), C.muted);
            return
        end
        if help then
            local lines = {
                '斗地主：3人，各17张；三张底牌归最高叫分者。',
                '支持单张、对子、三张及带牌、顺子、连对、飞机、四带二、炸弹、王炸。',
                '顺子与连续本体不含2和王；飞机翅膀不能使用本体点数。',
                '四带二单可带对子；飞机单翅可同点，对翅须不同点数的对子。',
                '两家不出后由上次出牌者重新领出；春天、反春天及炸弹翻倍。',
                '自由牌桌：按座次发牌和出牌，不判断牌型、胜负。',
                '庄家可顺序补发；不出可跳过。不兑换马克、物品或战役收益。',
                '收起保留附近的座位；离席、断线、离开范围会结束本局。'
            }
            for i, line in ipairs(lines) do
                text(sb, x + 30, y + 104 + i * 36, line, C.ink)
            end;
            return
        end
        local me = v.seats[v.self];
        local host = v.self > 0 and v.self == v.host;
        local active = v.phase == 'play' or v.phase == 'free'
        local fx, fy, fw, fh = x + 22, y + 88, w - 44, h - 246
        if not felt then
            felt = Sprite.__new(path .. '/TSMCards/Textures/felt.png', Vector2.Zero)
        end
        felt.Draw(sb, Vector2.__new(fx, fy), C.white, Vector2.Zero, 0, Vector2.__new(fw / 1024, fh / 512))
        if not tsmLogo then
            tsmLogo = Sprite.__new(path .. '/TSMCards/Textures/logo.png', Vector2.Zero)
        end
        local emblemScale = math.min(fw / 258, fh / 230) * .235
        tsmLogo.Draw(sb, Vector2.__new(fx + fw * .5 - 129 * emblemScale, fy + fh * .42 - 115 * emblemScale), Color.__new(61, 61, 61, 61), Vector2.Zero, 0, Vector2.__new(emblemScale, emblemScale))
        -- Public seat rail; counts and role only, never remote hands.
        local seatw = math.min(170, (fw - 30) / math.max(3, #v.seats))
        for i, s in ipairs(v.seats) do
            local sx = fx + 15 + (i - 1) * seatw;
            local turn = i == v.turn and (active or v.phase == 'bid')
            box(sb, sx, fy + 15, seatw - 8, 65, turn and Color.__new(49, 81, 83, 255) or Color.__new(24, 40, 47, 255));
            box(sb, sx, fy + 15, seatw - 8, 2, i == v.landlord and C.red or C.accent);
            if turn then
                box(sb, sx, fy + 15, 3, 65, C.gold)
            end
            local name = fitName(s.name, seatw - 40)
            text(sb, sx + 9, fy + 21, tostring(i) .. '  ' .. name, i == v.self and C.accent or C.ink)
            local role = i == v.landlord and '地主' or v.landlord > 0 and '农民' or s.ready and '已准备' or '未准备'
            text(sb, sx + 9, fy + 48, role .. ' · ' .. s.count .. ' 张', C.muted)
        end
        if #v.seats == 0 then
            text(sb, fx + 22, fy + 30, '牌桌空闲，点击入座', C.muted)
        end
        local message = v.notice ~= '' and v.notice or v.note
        text(sb, fx + 20, fy + 96, message, v.notice ~= '' and C.red or C.ink)
        if v.phase == 'bid' or v.phase == 'play' then
            local secs = math.max(0, v.remaining - math.floor(time - received));
            local who = v.seats[v.turn]
            text(sb, fx + 20, fy + 126, (who and '轮到 ' .. who.name or '') .. ' · ' .. secs .. ' 秒  /  倍数 ' .. v.multiplier, C.gold)
        elseif v.phase == 'free' then
            text(sb, fx + 20, fy + 126, '剩余牌 ' .. v.deck .. ' 张 · 轮到 ' .. (v.seats[v.turn] and v.seats[v.turn].name or ''), C.gold)
        end
        -- Kitty reveal, flip once when the landlord receives the three cards.
        if v.mode == 'ddz' then
            local cw = math.min(45, fw * .05);
            local ky = fy + 88
            for i = 1, 3 do
                local f = math.max(0, math.min(1, (time - kittyAt) / .3));
                local id = v.kitty[i] or 55
                if #v.kitty > 0 and f < .5 then
                    id = 55
                end
                card(sb, id, fx + fw - 3 * (cw + 6) - 14 + (i - 1) * (cw + 6), ky, cw, cw * 180 / 128, #v.kitty > 0 and math.abs(2 * f - 1) or 1)
            end
        end
        -- Last public play slides from the seat to the center. Already-authorized
        -- cards only; animations never reveal unrevealed server data.
        local count = #v.top;
        local cw = math.min(66, (fw - 100) / math.max(1, count) * 1.7);
        local ch = cw * 180 / 128;
        local gap = math.min(cw * .72, (fw - 90 - cw) / math.max(1, count - 1))
        local begin = fx + (fw - (cw + math.max(0, count - 1) * gap)) / 2;
        local targetY = fy + math.max(160, (fh - ch) * .62)
        local a = ease((time - playAt) / .32)
        for i, id in ipairs(v.top) do
            local tx = begin + (i - 1) * gap;
            local sx = fx + (v.topseat - .5) * seatw;
            card(sb, id, sx + (tx - sx) * a, fy + 60 + (targetY - fy - 60) * a - math.sin(math.pi * a) * 24, cw, ch, nil, (1 - a) * .07)
        end
        if count == 0 and (active or v.phase == 'bid') then
            text(sb, fx + fw * .38, fy + fh * .65, v.phase == 'bid' and '等待叫分' or '等待出牌', C.muted)
        end
        -- Stable fan layout: no GUI tree rebuilding and no per-card physics objects.
        local hand = v.hand;
        local n = #hand;
        local hw = math.min(76, w * .075);
        local hh = hw * 180 / 128
        local hg = math.min(hw * .78, (w - 100 - hw) / math.max(1, n - 1));
        local hx = x + (w - (hw + math.max(0, n - 1) * hg)) / 2;
        local hy = y + h - hh - 86
        local mouse = PlayerInput.MousePosition;
        local hovered
        for i = 1, n do
            local xx = hx + (i - 1) * hg;
            if mouse.X >= xx and mouse.X <= xx + (i == n and hw or hg) and mouse.Y >= hy - 30 and mouse.Y <= hy + hh then
                hovered = hand[i]
            end
        end
        for i, id in ipairs(hand) do
            local target = (chosen[id] and 25 or 0) + (hovered == id and 8 or 0);
            lift[id] = (lift[id] or 0) + (target - (lift[id] or 0)) * alpha
            local xx, yy = hx + (i - 1) * hg, hy - lift[id];
            local d = ease((time - dealAt - (i - 1) * .022) / .24)
            local dx, dy = x + w * .5, y + h * .3;
            xx = dx + (xx - dx) * d;
            yy = dy + (yy - dy) * d - math.sin(math.pi * d) * 22
            if chosen[id] then
                box(sb, xx - 2, yy - 2, hw + 4, hh + 4, C.gold)
            end
            card(sb, id, xx, yy, hw, hh, nil, (1 - d) * .06);
            hitcards[#hitcards + 1] = {x = xx, y = yy, w = i == n and hw or hg, h = hh, id = id}
        end
        local by = y + h - 43;
        local bx = x + 22;
        local function b(label, width, enabled, fn)
            button(sb, label, label, bx, by, width, enabled, fn);
            bx = bx + width + 9
        end
        if v.self == 0 then
            b('入座', 80, v.phase == 'lobby', function()
                send('join')
            end)
        elseif v.phase == 'lobby' then
            b(me and me.ready and '取消准备' or '准备', 96, true, function()
                send('ready', me and me.ready and 0 or 1)
            end)
            b('开始', 70, host, function()
                send('start')
            end)
            b(v.mode == 'free' and '改斗地主' or '改自由桌', 110, host, function()
                send('mode', v.mode == 'free' and 'ddz' or 'free')
            end)
            if v.mode == 'free' then
                b('−', 34, host and v.dealCount > 1, function()
                    send('count', v.dealCount - 1)
                end);
                text(sb, bx, by + 6, v.dealCount .. '张/人', C.muted);
                bx = bx + 76;
                b('+', 34, host and v.dealCount < 27, function()
                    send('count', v.dealCount + 1)
                end)
            end
        elseif v.phase == 'bid' then
            b('不叫', 70, v.self == v.turn, function()
                send('bid', 0)
            end)
            for bid = 1, 3 do
                local value = bid;
                b(bid .. '分', 64, v.self == v.turn and bid > v.bid, function()
                    send('bid', value)
                end)
            end
        elseif active then
            local valid = selectionValid
            b('出牌', 80, v.self == v.turn and valid, function()
                send('play', 0, selected())
            end)
            b('不出', 76, v.self == v.turn and (v.mode == 'free' or #v.top > 0), function()
                send('pass')
            end)
            b('取消选牌', 100, next(chosen) ~= nil, function()
                chosen = {};
                refresh()
            end)
            if v.mode == 'free' then
                b('顺序补发', 100, host and v.deck > 0, function()
                    send('deal')
                end)
            end
        end
        if host and v.phase ~= 'lobby' then
            b('收牌重开', 100, true, function()
                send('reset')
            end)
        end
        if v.self > 0 then
            button(sb, 'leave', '离席', x + w - 86, by, 64, true, function()
                send('leave')
            end)
        end
        text(sb, x + 23, y + h - 68, v.self > 0 and '单击选牌 · F6 收起 · 离席或走远结束本局' or '旁观只显示公开牌面', C.muted)
    end
    local function update(dt)
        if not showing then
            return
        end
        alpha = 1 - math.exp(-18 * math.min(dt, .1))
        if PlayerInput.PrimaryMouseButtonClicked() then
            local p = PlayerInput.MousePosition
            for i = #hitbuttons, 1, -1 do
                local r = hitbuttons[i];
                if inside(r, p) then
                    if r.action then
                        r.action()
                    end;
                    return
                end
            end
            for i = #hitcards, 1, -1 do
                local r = hitcards[i];
                if inside(r, p) then
                    chosen[r.id] = not chosen[r.id];
                    refresh();
                    return
                end
            end
        end
    end
    local drawError
    local function safeDraw(sb, component)
        if not showing then
            return
        end
        if not drawError then
            local ok, err = pcall(draw, sb, component)
            if ok then
                return
            end
            drawError = tostring(err);
            hitcards = {};
            hitbuttons = {}
            print('[问君牌桌] 界面绘制失败：' .. drawError)
        end
        -- Keep a small usable close control, without retrying broken art each frame.
        -- Escape/F6 also remain available from the normal input tick.
        hitcards = {};
        hitbuttons = {}
        local R = component.Rect;
        local x, y, w, h = R.X, R.Y, R.Width, R.Height
        box(sb, x, y, w, h, C.bg);
        text(sb, x + 24, y + 24, '牌桌界面绘制失败，请查看F3控制台', C.red)
        button(sb, 'close', '收起', x + w - 82, y + 17, 62, true, function()
            U.close(true)
        end)
    end
    local HUD
    -- Read the game's own reserved chat rectangle instead of guessing its width.
    -- Older LuaCs builds may not expose this static type; keep a left gutter then.
    if LuaUserData and LuaUserData.CreateStatic then
        local ok, value = pcall(LuaUserData.CreateStatic, 'Barotrauma.HUDLayoutSettings', true)
        if ok then
            HUD = value
        end
    end
    local lastWidth, lastHeight, lastChat, lastRect
    local function dock(rt)
        local r = GUI.GUI.Canvas.Rect
        if not r then
            return
        end
        local width, height = r.Width, r.Height
        if width <= 0 or height <= 0 then
            return
        end
        local chat = width * .36
        if HUD then
            local ok, value = pcall(function()
                return HUD.ChatBoxArea.Right
            end);
            if ok and type(value) == 'number' and value > 0 then
                chat = value
            end
        end
        if rt == lastRect and width == lastWidth and height == lastHeight and chat == lastChat then
            return
        end
        local left = math.max(12, chat + 12)
        rt.RelativeSize = Vector2.__new(math.max(1, width - left - 12) / width, .9)
        rt.RelativeOffset = Vector2.__new(left / width, .05)
        lastWidth, lastHeight, lastChat, lastRect = width, height, chat, rt
    end
    local function create()
        if frame then
            return
        end
        local newFrame, newCanvas, childRect
        local ok, err = pcall(function()
            newFrame = GUI.Frame.__new(GUI.RectTransform.__new(Vector2.__new(.62, .9), GUI.GUI.Canvas, GUI.Anchor.TopLeft), nil, C.bg)
            dock(newFrame.RectTransform)
            newFrame.CanBeFocused = true
            childRect = GUI.RectTransform.__new(Vector2.One, newFrame.RectTransform)
            -- LuaCs registers Action<SpriteBatch,GUICustomComponent>, but NOT
            -- Action<float,GUICustomComponent>. Supplying onUpdate fails CLR binding.
            newCanvas = GUI.CustomComponent.__new(childRect, safeDraw)
            newCanvas.CanBeFocused = true
        end)
        if not ok then
            -- Constructor arguments attach the RectTransform before delegate binding.
            -- Detach the orphan first or AddChildrenToGUIUpdateList later dereferences
            -- a null GUIComponent and floods the console on every frame.
            if childRect then
                childRect.Parent = nil
            end
            if newFrame then
                newFrame.Visible = false;
                newFrame.RemoveFromGUIUpdateList(false);
                newFrame.RectTransform.Parent = nil
            end
            error('[问君牌桌] 窗口创建失败：' .. tostring(err))
        end
        frame = newFrame;
        canvas = newCanvas
    end
    function U.open(id)
        create();
        drawError = nil;
        showing = true;
        frame.Visible = true;
        chosen = {};
        lift = {};
        nameCache = {};
        received = now()
        if not U.state or U.state.id ~= id then
            U.state = {id = id, epoch = 0, rev = 0, mode = 'ddz', phase = 'waiting', seats = {}, hand = {}}
        end
    end
    function U.receive(v)
        if not U.state or v.id ~= U.state.id then
            return
        end
        if v.epoch == U.state.epoch and v.rev < U.state.rev then
            return
        end
        local old = U.state;
        local time = now()
        if old.round ~= v.round or (#old.hand == 0 and #v.hand > 0) then
            dealAt = time;
            chosen = {};
            lift = {}
        end
        if table.concat(old.top or {}, ',') ~= table.concat(v.top, ',') then
            playAt = time
        end
        if #(old.kitty or {}) == 0 and #v.kitty > 0 then
            kittyAt = time
        end
        local keep = {};
        for _, c in ipairs(v.hand) do
            if chosen[c] then
                keep[c] = true
            end
        end;
        chosen = keep
        U.state = v;
        received = time;
        refresh()
    end
    function U.status(id, message)
        if U.state and U.state.id == id then
            U.state.notice = tostring(message)
        end
    end
    function U.visible()
        return showing
    end
    function U.close(notify)
        if notify and U.state then
            send('close')
        end;
        showing = false;
        if frame then
            frame.Visible = false;
            frame.RemoveFromGUIUpdateList(true)
        end
    end
    function U.tick(dt)
        if frame then
            dock(frame.RectTransform)
        end
        local item = U.state and Entity.FindEntityByID(U.state.id);
        local c = Character.Controlled
        if not item or not c then
            U.close(true);
            return
        end
        local p, q = item.WorldPosition, c.WorldPosition;
        local dx, dy = p.X - q.X, p.Y - q.Y;
        if dx * dx + dy * dy > 300 * 300 then
            U.close(true);
            return
        end
        local keyHit = TSM_PokerKeyHit and TSM_PokerKeyHit() or (not TSM_PokerKeyHit and PlayerInput.KeyHit(Keys.F6))
        if keyHit or PlayerInput.KeyHit(Keys.Escape) or Character.Controlled.IsDead then
            U.close(true);
            return
        end
        -- One input update per existing visible-UI think callback, no CLR onUpdate.
        if type(dt) ~= 'number' or dt ~= dt or dt <= 0 then
            dt = 1 / 60
        end
        update(dt)
    end
    function U.dispose()
        U.close(false);
        if frame then
            frame.RectTransform.Parent = nil;
            frame = nil;
            canvas = nil
        end
        for _, s in pairs(portraits) do
            s.Remove()
        end;
        portraits = {}
        if felt then
            felt.Remove();
            felt = nil
        end;
        if tsmLogo then
            tsmLogo.Remove();
            tsmLogo = nil
        end
        for _, s in pairs(sprites) do
            s.Remove()
        end;
        sprites = {};
        if atlas then
            atlas.Remove();
            atlas = nil
        end
    end
    TSM_Runtime.patch('tsm_poker_gui', 'Barotrauma.GameScreen', 'AddToGUIUpdateList', {}, function()
        if showing and frame then
            frame.AddToGUIUpdateList()
        end
    end, Hook.HookMethodType.After)
    return U
end
