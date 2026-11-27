local function lerp(a, b, t)
    --定义函数
    return a * (1 - t) + b * t --啊吧啊吧啊吧
end

Hook.Patch("Barotrauma.Character", "ControlLocalPlayer", function(instance, ptable)
    --补Hook
    local character = instance --变量

    if not character then
        return
    end
    if Game.GameSession.IsTabMenuOpen then
        return
    end
    if GUI.GUI.PauseMenuOpen then
        return
    end
    if GUI.KeyboardDispatcher.Subscriber then
        return
    end
    -- 瞄具缩放由 CSharp/Client/AttachmentVisuals.cs 处理。

    if PlayerInput.SecondaryMouseButtonHeld() and (character.HasEquippedItem("tsm_farsight", true, 2) or character.HasEquippedItem("tsm_farsight", true, 4)) and not character.SelectedItem then
        Screen.Selected.Cam.OffsetAmount = math.min(lerp(Screen.Selected.Cam.OffsetAmount, 0, -0.72)
        , 415)
    end
    if PlayerInput.SecondaryMouseButtonHeld() and (character.HasEquippedItem("tsm_mid_farsight", true, 2) or character.HasEquippedItem("tsm_mid_farsight", true, 4)) and not character.SelectedItem then
        Screen.Selected.Cam.OffsetAmount = math.min(lerp(Screen.Selected.Cam.OffsetAmount, 0, -0.68)
        , 395)
    end
    if PlayerInput.SecondaryMouseButtonHeld() and (character.HasEquippedItem("tsm_short_farsight", true, 2) or character.HasEquippedItem("tsm_mid_farsight", true, 4)) and not character.SelectedItem then
        Screen.Selected.Cam.OffsetAmount = math.min(lerp(Screen.Selected.Cam.OffsetAmount, 0, -0.62)
        , 385)
    end

end, Hook.HookMethodType.After)
