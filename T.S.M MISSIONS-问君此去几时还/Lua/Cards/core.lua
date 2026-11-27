-- Pure rules/state. No game objects, clocks, UI or network code.
local M = {VERSION = 1}
local function copy(a)
    local b = {}
    for i, v in ipairs(a) do
        b[i] = v
    end
    return b
end
local function fail(s)
    return nil, s
end
function M.rank(id)
    if id == 53 then
        return 16
    elseif id == 54 then
        return 17
    end
    return math.floor((id - 1) / 4) + 3
end
function M.sorted(a)
    local b = copy(a);
    table.sort(b, function(x, y)
        local a, b = M.rank(x), M.rank(y);
        if a == b then
            return x < y
        end
        return a < b
    end);
    return b
end
local function consecutive(r)
    for i = 2, #r do
        if r[i] ~= r[i - 1] + 1 then
            return false
        end
    end
    return #r > 0 and r[#r] <= 14
end
local function pattern(kind, main, len, n)
    return {kind = kind, main = main, len = len or 1, n = n}
end
function M.patterns(cards)
    local n = #cards;
    if n < 1 or n > 20 then
        return {}
    end
    local counts, seen, ranks = {}, {}, {}
    for _, id in ipairs(cards) do
        if type(id) ~= 'number' or id % 1 ~= 0 or id < 1 or id > 54 or seen[id] then
            return {}
        end
        seen[id] = true;
        local r = M.rank(id);
        counts[r] = (counts[r] or 0) + 1
    end
    for r in pairs(counts) do
        ranks[#ranks + 1] = r
    end;
    table.sort(ranks)
    local p = {};
    local function add(k, m, l)
        p[#p + 1] = pattern(k, m, l, n)
    end
    if n == 1 then
        add('single', ranks[1])
    end
    if n == 2 and #ranks == 1 then
        add('pair', ranks[1])
    end
    if n == 2 and counts[16] and counts[17] then
        add('rocket', 17)
    end
    if n == 3 and #ranks == 1 then
        add('triple', ranks[1])
    end
    if n == 4 and #ranks == 1 then
        add('bomb', ranks[1])
    end
    for _, r in ipairs(ranks) do
        if counts[r] == 3 then
            if n == 4 and #ranks == 2 then
                add('triple_single', r)
            end
            if n == 5 and #ranks == 2 then
                for q, c in pairs(counts) do
                    if q ~= r and c == 2 then
                        add('triple_pair', r)
                    end
                end
            end
        elseif counts[r] == 4 then
            if n == 6 then
                add('four_singles', r)
            end
            if n == 8 and #ranks == 3 then
                local good = true;
                for q, c in pairs(counts) do
                    if q ~= r and c ~= 2 then
                        good = false
                    end
                end;
                if good then
                    add('four_pairs', r)
                end
            end
        end
    end
    if n >= 5 and #ranks == n and consecutive(ranks) then
        add('straight', ranks[#ranks], #ranks)
    end
    if n >= 6 and n % 2 == 0 and #ranks == n / 2 and consecutive(ranks) then
        local good = true;
        for _, c in pairs(counts) do
            if c ~= 2 then
                good = false
            end
        end;
        if good then
            add('pairs', ranks[#ranks], #ranks)
        end
    end
    -- Enumerate all interpretations: a 12-card selection may be a four-triple
    -- airplane, or three triples with three single wings. Match the table's shape.
    for start = 3, 13 do
        for len = 2, math.min(6, 15 - start) do
            local good = true;
            for r = start, start + len - 1 do
                if counts[r] ~= 3 then
                    good = false
                end
            end
            if good then
                local wings, pairWings = 0, true
                for r, c in pairs(counts) do
                    if r < start or r >= start + len then
                        wings = wings + c;
                        if c ~= 2 then
                            pairWings = false
                        end
                    end
                end
                if wings == 0 and n == len * 3 then
                    add('plane', start + len - 1, len)
                end
                if wings == len and n == len * 4 then
                    add('plane_singles', start + len - 1, len)
                end
                if wings == len * 2 and pairWings and n == len * 5 then
                    add('plane_pairs', start + len - 1, len)
                end
            end
        end
    end
    return p
end
function M.beats(a, b)
    if not b then
        return true
    end
    if a.kind == 'rocket' then
        return b.kind ~= 'rocket'
    end
    if b.kind == 'rocket' then
        return false
    end
    if a.kind == 'bomb' and b.kind ~= 'bomb' then
        return true
    end
    return a.kind == b.kind and a.len == b.len and a.n == b.n and a.main > b.main
end
function M.classify(cards, previous)
    local ps = M.patterns(cards)
    for _, p in ipairs(ps) do
        if M.beats(p, previous) then
            return p
        end
    end
    return fail(#ps == 0 and '这些牌不是有效牌型' or '需要同牌型、同张数且更大，或使用炸弹/王炸')
end
local function shuffle(rng)
    local a = {}
    for i = 1, 54 do
        a[i] = i
    end
    for i = 54, 2, -1 do
        local j = rng(i);
        assert(j >= 1 and j <= i and j % 1 == 0, 'invalid rng');
        a[i], a[j] = a[j], a[i]
    end
    return a
end
local function bump(t)
    t.rev = t.rev + 1
end
local function nextseat(t, i)
    return i % #t.seats + 1
end
local function index(t, key)
    for i, s in ipairs(t.seats) do
        if s.key == key then
            return i
        end
    end
end
M.index = index
function M.new(id)
    return {
        id = id,
        rev = 1,
        settingsRev = 1,
        round = 0,
        mode = 'ddz',
        phase = 'lobby',
        seats = {},
        host = nil,
        turn = 0,
        landlord = 0,
        bid = 0,
        bidder = 0,
        bids = 0,
        multiplier = 1,
        deck = {},
        kitty = {},
        used = {},
        top = {},
        topseat = 0,
        passes = 0,
        dealCount = 5,
        note = '入座后准备，庄家可选择玩法',
        deadline = 0
    }
end
local function lobby(t, note)
    t.phase = 'lobby';
    t.turn = 0;
    t.top = {};
    t.shape = nil;
    t.topseat = 0;
    t.deck = {};
    t.kitty = {};
    t.used = {};
    t.landlord = 0;
    t.bid = 0;
    t.bidder = 0;
    t.multiplier = 1;
    t.deadline = 0;
    t.winner = 0
    for _, s in ipairs(t.seats) do
        s.hand = {};
        s.ready = false
    end
    t.settingsRev = t.rev + 1;
    t.note = note or '牌局已重置'
end
function M.join(t, key, name)
    if index(t, key) then
        return true
    end
    if t.phase ~= 'lobby' then
        return fail('本局进行中，可先旁观')
    end
    if #t.seats >= (t.mode == 'ddz' and 3 or 6) then
        return fail('座位已满')
    end
    t.seats[#t.seats + 1] = {
        key = key,
        name = tostring(name):gsub('%c', ' '):sub(1, 96),
        hand = {},
        ready = false
    };
    t.host = t.host or key;
    t.note = '等待准备';
    bump(t);
    return true
end
function M.leave(t, key)
    local i = index(t, key);
    if not i then
        return false
    end
    -- No bots/autoplay owning another player's hidden cards. Departure aborts a
    -- competitive hand; nobody gains money or loses a stored inventory item.
    table.remove(t.seats, i)
    if t.host == key then
        t.host = t.seats[1] and t.seats[1].key or nil
    end
    lobby(t, '有玩家离席，本局结束；其余玩家可重新准备');
    bump(t);
    return true
end
function M.act(t, key, op, value, cards, now, rng)
    local i = index(t, key);
    if not i then
        return fail('请先入座')
    end
    local me = t.seats[i];
    cards = cards or {};
    now = now or 0
    if op == 'ready' then
        if t.phase ~= 'lobby' then
            return fail('牌局已开始')
        end
        if value ~= nil and value ~= 0 and value ~= 1 then
            return fail('无效准备状态')
        end
        me.ready = value == nil and not me.ready or value == 1
    elseif op == 'mode' or op == 'count' then
        if t.host ~= key or t.phase ~= 'lobby' then
            return fail('仅庄家可在等候时调整')
        end
        if op == 'mode' then
            if value ~= 'ddz' and value ~= 'free' then
                return fail('无效玩法')
            end
            if value == 'ddz' and #t.seats > 3 then
                return fail('斗地主需要三名玩家，请先空出座位')
            end
            t.mode = value
        else
            if type(value) ~= 'number' or value % 1 ~= 0 or value < 1 or value > 27 then
                return fail('发牌张数应为1至27')
            end;
            t.dealCount = value
        end
        for _, s in ipairs(t.seats) do
            s.ready = false
        end;
        t.settingsRev = t.rev + 1
    elseif op == 'reset' then
        if t.host ~= key then
            return fail('仅庄家可收牌重开')
        end;
        lobby(t, '庄家收牌，重新准备')
    elseif op == 'start' then
        if t.host ~= key or t.phase ~= 'lobby' then
            return fail('仅庄家可开始')
        end
        if (t.mode == 'ddz' and #t.seats ~= 3) or #t.seats < 2 then
            return fail('斗地主需3人，自由牌桌需2至6人')
        end
        for _, s in ipairs(t.seats) do
            if not s.ready then
                return fail('等待所有玩家准备')
            end
        end
        local count = t.mode == 'ddz' and 17 or t.dealCount
        if count * #t.seats > 54 then
            return fail('牌不够，请减少每人张数')
        end
        t.used = {};
        t.deck = shuffle(assert(rng, 'rng required'));
        t.round = t.round + 1;
        t.top = {};
        t.shape = nil;
        t.topseat = 0;
        t.passes = 0;
        t.landlord = 0;
        t.bid = 0;
        t.bidder = 0;
        t.bids = 0;
        t.multiplier = 1;
        t.winner = 0
        for _, s in ipairs(t.seats) do
            s.hand = {};
            s.played = 0
        end
        for _ = 1, count do
            for _, s in ipairs(t.seats) do
                s.hand[#s.hand + 1] = table.remove(t.deck)
            end
        end
        for _, s in ipairs(t.seats) do
            s.hand = M.sorted(s.hand)
        end
        t.turn = t.mode == 'ddz' and rng(#t.seats) or 1;
        t.phase = t.mode == 'ddz' and 'bid' or 'free';
        t.deadline = now + (t.mode == 'ddz' and 20 or 60)
        t.kitty = t.mode == 'ddz' and copy(t.deck) or {};
        if t.mode == 'ddz' then
            t.deck = {}
        end
        t.note = t.mode == 'ddz' and '依次叫分，最高分者成为地主' or '依座次出牌；不判断牌型和胜负'
    elseif op == 'bid' then
        if t.phase ~= 'bid' or i ~= t.turn then
            return fail('尚未轮到你叫分')
        end
        if type(value) ~= 'number' or value % 1 ~= 0 or value < 0 or value > 3 or (value > 0 and value <= t.bid) then
            return fail('叫分须高于当前分数，也可不叫')
        end
        t.bids = t.bids + 1
        if value > 0 then
            t.bid = value;
            t.bidder = i
        end
        if value == 3 or t.bids == #t.seats then
            if t.bidder == 0 then
                lobby(t, '无人叫分，请重新准备');
                bump(t);
                return true
            end
            t.landlord = t.bidder;
            t.turn = t.landlord;
            t.phase = 'play';
            t.multiplier = t.bid
            local hand = t.seats[t.landlord].hand;
            for _, c in ipairs(t.kitty) do
                hand[#hand + 1] = c
            end;
            t.seats[t.landlord].hand = M.sorted(hand)
            t.note = t.seats[t.landlord].name .. '成为地主'
        else
            t.turn = nextseat(t, t.turn)
        end
        t.deadline = now + (t.phase == 'bid' and 20 or 60)
    elseif op == 'play' then
        if (t.phase ~= 'play' and t.phase ~= 'free') or i ~= t.turn then
            return fail('尚未轮到你出牌')
        end
        if #cards == 0 or #cards > 27 then
            return fail('请先选择手牌')
        end
        local have, chosen = {}, {};
        for _, c in ipairs(me.hand) do
            have[c] = true
        end
        for _, c in ipairs(cards) do
            if chosen[c] or not have[c] then
                return fail('所选牌不在你的手中')
            end;
            chosen[c] = true
        end
        local shape
        if t.phase == 'play' then
            local err;
            shape, err = M.classify(cards, t.shape);
            if not shape then
                return fail(err)
            end
        end
        local hand = {};
        for _, c in ipairs(me.hand) do
            if not chosen[c] then
                hand[#hand + 1] = c
            end
        end;
        me.hand = hand;
        me.played = (me.played or 0) + 1
        for _, c in ipairs(cards) do
            t.used[#t.used + 1] = c
        end
        t.top = M.sorted(cards);
        t.topseat = i;
        t.shape = shape;
        t.passes = 0
        if shape and (shape.kind == 'bomb' or shape.kind == 'rocket') then
            t.multiplier = math.min(t.multiplier * 2, 32768)
        end
        if t.phase == 'play' and #hand == 0 then
            t.winner = i;
            t.phase = 'finished';
            t.note = i == t.landlord and '地主获胜' or '农民获胜';
            t.deadline = 0
            local spring = i ~= t.landlord and t.seats[t.landlord].played == 1
            if i == t.landlord then
                spring = true;
                for j, s in ipairs(t.seats) do
                    if j ~= i and (s.played or 0) > 0 then
                        spring = false
                    end
                end
            end
            if spring then
                t.multiplier = math.min(t.multiplier * 2, 32768);
                t.note = t.note .. (i == t.landlord and ' · 春天' or ' · 反春天')
            end
        elseif t.phase == 'free' then
            local any = false;
            for _, s in ipairs(t.seats) do
                if #s.hand > 0 then
                    any = true
                end
            end
            if not any then
                t.phase = 'finished';
                t.note = '本轮手牌已出完，规则与结果由玩家约定';
                t.deadline = 0
            else
                t.turn = nextseat(t, i);
                t.deadline = now + 60
            end
        else
            t.turn = nextseat(t, i);
            t.deadline = now + 60
        end
    elseif op == 'pass' then
        if (t.phase ~= 'play' and t.phase ~= 'free') or i ~= t.turn then
            return fail('尚未轮到你')
        end
        if t.phase == 'play' and not t.shape then
            return fail('本轮由你先出牌，不能不出')
        end
        t.passes = t.passes + 1;
        t.turn = nextseat(t, i);
        t.deadline = now + 60
        if t.phase == 'play' and t.passes == #t.seats - 1 then
            t.turn = t.topseat;
            t.shape = nil;
            t.top = {};
            t.topseat = 0;
            t.passes = 0;
            t.note = '其余玩家不出，重新领出'
        end
    elseif op == 'deal' then
        if t.mode ~= 'free' or t.phase ~= 'free' or t.host ~= key then
            return fail('仅自由牌桌庄家可顺序补发')
        end
        if #t.deck == 0 then
            return fail('剩余牌已发完')
        end
        for _, s in ipairs(t.seats) do
            if #s.hand >= 27 then
                return fail('手牌上限27张，请先出牌')
            end
        end
        for _, s in ipairs(t.seats) do
            if #t.deck > 0 then
                s.hand[#s.hand + 1] = table.remove(t.deck);
                s.hand = M.sorted(s.hand)
            end
        end
        t.note = '按座次补发一轮'
    else
        return fail('无效操作')
    end
    bump(t);
    return true
end
function M.timeout(t, now, rng)
    if t.deadline <= 0 or now < t.deadline then
        return false
    end
    if t.phase == 'bid' then
        return M.act(t, t.seats[t.turn].key, 'bid', 0, nil, now, rng)
    end
    if t.phase == 'play' then
        local key = t.seats[t.turn].key
        if t.shape then
            return M.act(t, key, 'pass', nil, nil, now, rng)
        end
        return M.act(t, key, 'play', nil, {t.seats[t.turn].hand[1]}, now, rng)
    end
    -- Free tables impose no automatic plays or result. Timers are informational.
    return false
end
function M.view(t, key, now)
    local v = {
        id = t.id,
        rev = t.rev,
        round = t.round,
        mode = t.mode,
        phase = t.phase,
        host = index(t, t.host) or 0,
        self = index(t, key) or 0,
        turn = t.turn,
        landlord = t.landlord,
        bid = t.bid,
        multiplier = t.multiplier,
        top = copy(t.top),
        topseat = t.topseat,
        kitty = {},
        hand = {},
        seats = {},
        note = t.note,
        remaining = math.max(0, math.ceil(t.deadline - (now or 0))),
        deck = #t.deck,
        dealCount = t.dealCount,
        winner = t.winner or 0
    }
    if t.shape then
        v.shape = {kind = t.shape.kind, main = t.shape.main, len = t.shape.len, n = t.shape.n}
    end
    if t.phase == 'play' or t.phase == 'finished' then
        v.kitty = copy(t.kitty)
    end
    for i, s in ipairs(t.seats) do
        v.seats[i] = {name = s.name, count = #s.hand, ready = s.ready};
        if s.key == key then
            v.hand = copy(s.hand)
        end
    end
    return v
end
return M
