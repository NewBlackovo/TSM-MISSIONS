-- Order matters when multiple buffs apply. Preserve both original multipliers.
local rules = {
    { 'tsm_beowulf_jia_buff', 0.2 },
    { 'tsm_beowulf_yi_buff', 0.4 },
    { 'tsm_beowulf_bing_buff', 0.5 },
    { 'tsm_occupation_jia_buff', 0.2 },
    { 'tsm_occupation_yi_buff', 0.3 },
    { 'tsm_occupation_bing_buff', 0.5 },
    { 'tsm_qrf_jia_buff', 0.35 },
    { 'tsm_qrf_yi_buff', 0.45 },
    { 'tsm_qrf_bing_buff', 0.65 },
    { 'tsm_crosstalk_jia_buff', 0.15 },
    { 'tsm_yehuo_jia_buff', 0.2 },
    { 'tsm_yehuo_yi_buff', 0.4 },
    { 'tsm_yehuo_bing_buff', 0.4 },
    { 'tsm_anonymous_jia_buff', 0.3 },
    { 'tsm_anonymous_yi_buff', 0.55 },
    { 'tsm_jz_buff', 0.4 },
    { 'tsm_advanced_buff', 0.3 },
    { 'tsm_pt_buff', 0.65 },
    { 'tsm_ma_buff', 0.1 },
    { 'tsm_sec_buff', 0.35 },
    { 'tsm_ai_stun_3', 0.1 },
    { 'tsm_nz_buff', 0.5 },
    { 'tsm_outpostenhanced_police', 0.5 },
    { 'tsm_outpostenhanced_sunset', 0.2 },
    { 'tsm_outpostenhanced_advanced', 0.0 },
    { 'tsm_outpostenhanced_nujiang', 0.0 },
}
local active, hooks = true, nil
local function update(character)
    if not active or not HF or not NTC or not HF.HasAffliction or not NTC.SetMultiplier then return end
    for _, rule in ipairs(rules) do
        if HF.HasAffliction(character, rule[1]) then
            NTC.SetMultiplier(character, 'dislocationchance', rule[2])
            NTC.SetMultiplier(character, 'anyfracturechance', rule[2])
        end
    end
end

local function register(attempt)
    if not active then return end
    if NT and NTC and NTC.HumanUpdateHooks then
        hooks = NTC.HumanUpdateHooks
        table.insert(hooks, update)
    elseif attempt < 5 then
        Timer.Wait(function() register(attempt + 1) end, 1000)
    end
end
TSM_Runtime.onStop(function()
    active = false
    if not hooks then return end
    for i = #hooks, 1, -1 do
        if hooks[i] == update then table.remove(hooks, i) end
    end
end)
Timer.Wait(function() register(1) end, 100)
