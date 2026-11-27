-- Bounded per-viewer snapshots. No opponent hand or unrevealed kitty is sent.
local kinds = {
    'single',
    'pair',
    'triple',
    'triple_single',
    'triple_pair',
    'straight',
    'pairs',
    'plane',
    'plane_singles',
    'plane_pairs',
    'four_singles',
    'four_pairs',
    'bomb',
    'rocket'
}
local M = {};
local phases = {'lobby', 'bid', 'play', 'free', 'finished'}
local function text(v)
    return type(v) == 'string' and v or tostring(v.Value or v)
end
function M.write(m, v)
    m.WriteByte(1);
    m.WriteUInt16(v.id);
    m.WriteUInt32(v.epoch);
    m.WriteUInt32(v.rev);
    m.WriteUInt32(v.round)
    local phase = 1;
    for i, n in ipairs(phases) do
        if n == v.phase then
            phase = i
        end
    end
    m.WriteByte(phase);
    m.WriteByte(v.mode == 'free' and 2 or 1)
    for _, k in ipairs({'self', 'host', 'turn', 'landlord', 'bid', 'topseat', 'winner', 'dealCount', 'deck'}) do
        m.WriteByte(v[k])
    end
    local kind = 0;
    if v.shape then
        for i, n in ipairs(kinds) do
            if n == v.shape.kind then
                kind = i
            end
        end
    end
    m.WriteByte(kind);
    if kind > 0 then
        m.WriteByte(v.shape.main);
        m.WriteByte(v.shape.len);
        m.WriteByte(v.shape.n)
    end
    m.WriteUInt16(v.multiplier);
    m.WriteUInt16(math.min(v.remaining, 65535));
    m.WriteString(v.note);
    m.WriteString(v.notice)
    m.WriteByte(#v.seats);
    for _, s in ipairs(v.seats) do
        m.WriteString(s.name);
        m.WriteByte(s.count);
        m.WriteBoolean(s.ready)
    end
    for _, k in ipairs({'top', 'kitty', 'hand'}) do
        m.WriteByte(#v[k]);
        for _, c in ipairs(v[k]) do
            m.WriteByte(c)
        end
    end
end
function M.read(m)
    if m.ReadByte() ~= 1 then
        return
    end
    local v = {
        id = m.ReadUInt16(),
        epoch = m.ReadUInt32(),
        rev = m.ReadUInt32(),
        round = m.ReadUInt32(),
        phase = phases[m.ReadByte()],
        mode = m.ReadByte() == 2 and 'free' or 'ddz',
        seats = {}
    }
    if not v.phase then
        return
    end
    for _, k in ipairs({'self', 'host', 'turn', 'landlord', 'bid', 'topseat', 'winner', 'dealCount', 'deck'}) do
        v[k] = m.ReadByte()
    end
    local k = m.ReadByte();
    if k > 0 then
        if not kinds[k] then
            return
        end;
        v.shape = {kind = kinds[k], main = m.ReadByte(), len = m.ReadByte(), n = m.ReadByte()}
    end
    v.multiplier = m.ReadUInt16();
    v.remaining = m.ReadUInt16();
    v.note = text(m.ReadString());
    v.notice = text(m.ReadString())
    local n = m.ReadByte();
    if n > 6 then
        return
    end
    for i = 1, n do
        local name = text(m.ReadString());
        local count = m.ReadByte();
        local ready = m.ReadBoolean();
        if #name > 256 or count > 27 then
            return
        end;
        v.seats[i] = {name = name, count = count, ready = ready}
    end
    for _, k in ipairs({'top', 'kitty', 'hand'}) do
        local count = m.ReadByte();
        if count > 27 then
            return
        end;
        v[k] = {};
        for i = 1, count do
            local c = m.ReadByte();
            if c < 1 or c > 54 then
                return
            end;
            v[k][i] = c
        end
    end
    return v
end
return M
