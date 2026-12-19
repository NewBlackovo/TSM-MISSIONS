-- Every Autorun entry may arrive first. One registry per LuaCs session.
if TSM_Runtime then return TSM_Runtime end
local runtime = { modules = {}, active = true }
local order, current = {}, nil

local function log(id, err)
    print('[TSM Lua] ' .. id .. ' / ' .. tostring(err))
end

local function dispose(record)
    record.live = false
    for index = #record.cleanup, 1, -1 do
        local ok, err = pcall(record.cleanup[index])
        if not ok then log(record.id .. '.stop', err) end
    end
    record.cleanup = {}
end

function runtime.onStop(fn)
    assert(current and current.live, 'register cleanup during module startup')
    current.cleanup[#current.cleanup + 1] = fn
end

function runtime.hook(event, key, fn)
    Hook.Add(event, key, fn)
    runtime.onStop(function()
        if Hook.Remove then Hook.Remove(event, key) end
    end)
end

-- Match the registered overload exactly on teardown. Named patches allow a
-- failed module to remove its own callbacks without disturbing other mods.
function runtime.patch(id, className, method, signature, fn, phase)
    if type(signature) == 'function' then
        phase, fn, signature = fn, signature, nil
    end
    phase = phase or Hook.HookMethodType.Before
    if signature then
        Hook.Patch(id, className, method, signature, fn, phase)
    else
        Hook.Patch(id, className, method, fn, phase)
    end
    runtime.onStop(function()
        if signature then
            Hook.RemovePatch(id, className, method, signature, phase)
        else
            Hook.RemovePatch(id, className, method, phase)
        end
    end)
end

-- LuaCs owns the message table. Ignore callbacks from failed or stopped modules.
function runtime.receive(channel, fn)
    local owner = assert(current)
    Networking.Receive(channel, function(...)
        if owner.live then return fn(...) end
    end)
end

function runtime.load(root, id, file)
    if not runtime.active then return false end
    if runtime.root and runtime.root ~= root then
        log(id, '检测到另一份 TSM，跳过重复加载。')
        return false
    end
    runtime.root = root
    local previous = runtime.modules[id]
    if previous then return previous.state == 'ready' end

    local record = { id = id, state = 'loading', live = true, cleanup = {} }
    runtime.modules[id] = record
    order[#order + 1] = record
    local parent = current
    current = record
    local ok, err = pcall(dofile, root .. '/Lua/' .. file .. '.lua')
    current = parent
    if ok then
        record.state = 'ready'
    else
        record.state, record.error = 'failed', tostring(err)
        dispose(record)
        log(id .. ' (' .. file .. ')', err)
    end
    return ok
end

-- Client and server C# bridges can appear after Lua. Cache successful
-- lookups, rate-limit failures by type and retain the original Lua fallbacks.
local types, nextTry = {}, {}
local function bind(name)
    LuaUserData.RegisterType(name)
    return LuaUserData.CreateStatic(name)
end
function runtime.tryStatic(name)
    if types[name] then return types[name] end
    local now = Timer.GetTime()
    if nextTry[name] and now < nextTry[name] then return nil end
    local ok, result = pcall(bind, name)
    if ok and result then
        types[name], nextTry[name] = result, nil
        return result
    end
    nextTry[name] = now + 5
    return nil, result
end

local keyType = 'Barotrauma.TSM.TsmKeybinds'
local function isHit(keys, id) return keys.IsHit(id) end
function runtime.keyHit(id)
    if not CLIENT then return nil end
    local keys = runtime.tryStatic(keyType)
    if not keys then return nil end
    local ok, hit = pcall(isHit, keys, id)
    if ok then return hit end
    types[keyType], nextTry[keyType] = nil, Timer.GetTime() + 5
end

local function stop()
    if not runtime.active then return end
    runtime.active = false
    for i = #order, 1, -1 do
        if order[i].live then dispose(order[i]) end
    end
    if TSM_Runtime == runtime then TSM_Runtime = nil end
end
Hook.Add('stop', 'tsm_runtime_shutdown', stop)
TSM_Runtime = runtime
return runtime
