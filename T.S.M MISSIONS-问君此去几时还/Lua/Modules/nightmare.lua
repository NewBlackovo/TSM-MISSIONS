LuaUserData.MakePropertyAccessible(Descriptors["Barotrauma.SinglePlayerCampaign"], "SlideshowPlayer")
LuaUserData.MakePropertyAccessible(Descriptors["Barotrauma.MultiPlayerCampaign"], "SlideshowPlayer")
LuaUserData.MakePropertyAccessible(Descriptors["Barotrauma.CampaignMode"], "SlideshowPlayer")
LuaUserData.RegisterType("Barotrauma.SlideshowPrefab")
local SlideshowPrefab = LuaUserData.CreateStatic("Barotrauma.SlideshowPrefab")

TSM_Runtime.hook('tsm_nightmare', 'tsm_nightmare', function(effect, deltaTime, item, targets)
    local campaign = Game.GameSession and Game.GameSession.Campaign
    if not campaign or not targets or not Character.Controlled then return end
    for target in targets do
        if Character.Controlled == target then
            local slideshow = SlideshowPrefab.Prefabs['tsm_nightmare']
            if slideshow then
                campaign.SlideshowPlayer = GUI.SlideshowPlayer(GUI.Canvas.Instance, slideshow)
            end
            break
        end
    end
end)
