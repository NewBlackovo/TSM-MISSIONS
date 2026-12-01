-- Pure Lua reload state machine. No world scan, timers, item creation or ammo mutation.
local M = {}
local extras = {normal = 0, extended = 0.2, drum = 0.4}
local function split(s)
    local a = {}
    for token in (s or ''):gmatch('[^,]+') do
        a[#a + 1] = token:match('^%s*(.-)%s*$')
    end
    return a
end
local function contains(t, token)
    if not t then
        return false
    end
    if t.id == token then
        return true
    end
    return t.tags and t.tags[token] == true
end
local function compare(value, expr)
    local op, operand = tostring(expr):match('^(%a+)%s+(.+)$')
    if not op then
        op = 'eq';
        operand = expr
    end
    if operand == 'true' then
        operand = true
    elseif operand == 'false' then
        operand = false
    else
        operand = tonumber(operand) or operand
    end
    if op == 'eq' then
        return value == operand
    elseif op == 'neq' or op == 'ne' then
        return value ~= operand
    end
    if type(value) ~= 'number' or type(operand) ~= 'number' then
        return false
    end
    if op == 'lt' then
        return value < operand
    elseif op == 'lte' then
        return value <= operand
    elseif op == 'gt' then
        return value > operand
    elseif op == 'gte' then
        return value >= operand
    end
    error('Unsupported comparison ' .. op)
end
function M.matches(conditions, ctx)
    for _, c in ipairs(conditions or {}) do
        local a = c.attrs
        if c.kind == 'requireditem' or c.kind == 'requireditems' then
            local slot = tonumber(a.targetslot)
            local candidates = {}
            if slot and slot >= 0 then
                candidates[1] = ctx.slots[slot]
            else
                for _, i in pairs(ctx.slots) do
                    candidates[#candidates + 1] = i
                end
            end
            local empty = next(candidates) == nil
            if a.requireempty == 'true' then
                if not empty then
                    return false
                end
            elseif not (empty and a.matchonempty == 'true') then
                local found = false
                for _, i in pairs(candidates) do
                    for _, token in ipairs(split(a.items)) do
                        if contains(i, token) then
                            found = true
                        end
                    end
                end
                if not found then
                    return false
                end
            end
        else
            for key, expr in pairs(a) do
                if key ~= 'skillrequirement' and key ~= 'maxchargetime' and key ~= 'isactive' then
                    local value = a.skillrequirement == 'true' and (ctx.skills[key] or 0) or (ctx.afflictions[key] or 0)
                    if not compare(value, expr) then
                        return false
                    end
                end
            end
        end
    end
    return true
end
local function completion(events, ctx)
    local t = nil
    for _, e in ipairs(events) do
        if e.finish and M.matches(e.conditions, ctx) then
            t = math.min(t or math.huge, e.time)
        end
    end
    return t
end
function M.plan(cfg, ammoId, ctx, slotGroup)
    local mag = cfg.ammo[ammoId]
    if not mag then
        return nil, 'incompatible'
    end
    local groupId = slotGroup or mag.group
    local group = cfg.groups[groupId]
    if not group then
        return nil, 'unknown_slot'
    end
    local original = completion(group.events, ctx)
    local baseline = completion(group.independent and group.events or cfg.baseline, ctx)
    if not baseline or not original or baseline <= 0 or original <= 0 then
        return nil, 'no_matching_profile'
    end
    local duration = baseline + (group.loose and 0 or extras[mag.kind])
    if duration > 30 then
        return nil, 'duration_limit'
    end
    local events = {}
    for ei, e in ipairs(group.events) do
        if e.time <= original + 0.0001 and M.matches(e.conditions, ctx) then
            local ev = {
                sourceIndex = ei,
                group = groupId,
                time = e.time / original * duration,
                pose = e.pose,
                sounds = {},
                condition = e.condition,
                set = e.set,
                particles = e.particles,
                finish = e.finish
            }
            for _, sound in ipairs(e.sounds or {}) do
                local s = {}
                for k, v in pairs(sound) do
                    s[k] = v
                end
                local remaining = duration - ev.time
                if remaining > 0.01 then
                    s.duration = remaining;
                    ev.sounds[#ev.sounds + 1] = s
                end
            end
            events[#events + 1] = ev
        end
    end
    table.sort(events, function(a, b)
        return a.time < b.time
    end)
    return {
        duration = duration,
        events = events,
        kind = mag.kind,
        original = original,
        baseline = baseline
    }
end
-- SoundChannel accepts frequency multipliers from 0.25 to 4.
function M.playbackRate(sound)
    if not sound.seconds or not sound.duration or sound.duration <= 0 then
        return 1
    end
    return math.min(4, math.max(0.25, sound.seconds / sound.duration))
end
function M.new(backend)
    local self = {states = {}, count = 0, backend = backend, maxActive = 128}
    function self:begin(key, plan, token)
        local old = self.states[key]
        if old and old.token == token then
            return false, 'duplicate'
        end
        if not old and self.count >= self.maxActive then
            return false, 'capacity'
        end
        if old then
            self:stop(key, 'replaced')
        end
        local s = {key = key, plan = plan, token = token, elapsed = 0, next = 1, paused = false}
        self.states[key] = s;
        self.count = self.count + 1
        self.backend.start(s)
        return true
    end
    function self:append(key, plan, token)
        local s = self.states[key]
        if not s then
            return self:begin(key, plan, token)
        end
        s.seen = s.seen or {[s.token] = true}
        if s.seen[token] then
            return false, 'duplicate'
        end
        if #s.plan.events + #plan.events > 256 or s.plan.duration + plan.duration > 30 then
            return false, 'queue_limit'
        end
        s.seen[token] = true
        local offset = s.plan.duration
        for _, ev in ipairs(plan.events) do
            ev.time = ev.time + offset;
            s.plan.events[#s.plan.events + 1] = ev
        end
        s.plan.duration = s.plan.duration + plan.duration
        return true
    end
    function self:stop(key, reason)
        local s = self.states[key];
        if not s then
            return
        end
        self.states[key] = nil;
        self.count = self.count - 1;
        self.backend.finish(s, reason)
    end
    function self:step(dt)
        assert(type(dt) == 'number' and dt >= 0 and dt < math.huge, 'invalid dt')
        for key, s in pairs(self.states) do
            local status = self.backend.status(s)
            if status == 'removed' then
                self:stop(key, 'removed')
            elseif status == 'stunned' then
                -- 受击眩晕：进度冻结，不重置、不中断，眩晕结束后接着走
            elseif status ~= 'held' then
                if not s.paused then
                    s.paused = true;
                    self.backend.pause(s)
                end
            else
                if s.paused then
                    s.paused = false;
                    self.backend.resume(s)
                end
                local targetTime = s.elapsed + dt
                s.elapsed = math.min(targetTime, s.plan.duration)
                while s.next <= #s.plan.events and s.plan.events[s.next].time <= s.elapsed + 0.000001 do
                    local ev = s.plan.events[s.next];
                    s.next = s.next + 1;
                    self.backend.event(s, ev)
                end
                self.backend.animate(s)
                if s.elapsed >= s.plan.duration then
                    if s.shell then
                        s.overrun = math.min(dt, targetTime - s.plan.duration)
                    end
                    self:stop(key, 'complete')
                end
            end
        end
    end
    function self:clear()
        local keys = {}
        for k in pairs(self.states) do
            keys[#keys + 1] = k
        end
        for _, k in ipairs(keys) do
            self:stop(k, 'round_end')
        end
    end
    return self
end
M.compare = compare
return M
