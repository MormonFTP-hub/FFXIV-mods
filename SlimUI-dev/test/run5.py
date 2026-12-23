# 1.2: the live-game failure (locked frames), the cooldown sweep and the quest list box.
# First the shipped 1.1 code must FAIL here the same way it did in the game, otherwise
# the mock proves nothing; then the current code must build every frame.
import os, sys
from run import run

REAL = open(os.path.join(os.path.dirname(__file__), "real_layouts.lua"), encoding="utf-8").read() + "\nUSER_LAYOUTS = REAL_LAYOUTS\n"
OLD = sys.argv[1] if len(sys.argv) > 1 else None

BOOT = r'''
SlimUIDB = { installed = true, layoutVersion = 2, pos = {}, macroText = false, fadeMenus = true }
Fire("ADDON_LOADED", "SlimUI"); Fire("PLAYER_LOGIN"); Fire("PLAYER_ENTERING_WORLD")
local built = {}
for _, u in ipairs({ "player", "target", "focus", "pet", "targettarget", "focustarget" }) do
  if SlimUI.unitFrames[u] then built[#built + 1] = u end
end
print("frames built: " .. (#built > 0 and table.concat(built, ", ") or "NONE"))
'''

NEW = BOOT + r'''
assert(#built == 6, "every unit frame must be built")
for _, name in ipairs({ "PlayerFrame", "TargetFrame", "FocusFrame", "PetFrame" }) do print("hide " .. name .. ": " .. tostring(SlimUI.hideLog[name])) end
assert(PlayerFrame.__state.roleset == "alwaysBlocked" and not PlayerFrame.__state.shown, "player frame not put away")
-- cooldown sweep covers the icon
local sweep = ActionButton1.cooldown.__state.points
assert(#sweep == 1 and sweep[1][1] == ActionButton1.icon, "cooldown should be set to cover the icon")
print("cooldown sweep covers icon: yes")
-- quest list box
local tracker = ObjectiveTrackerFrame
SlashCmdList.SLIMUI("move")
local box = SlimUI_QuestBox
assert(box and box.__state.shown, "quest box should show")
print(string.format("box opens at left=%.0f top=%.0f size=%.0fx%.0f | %s", box:GetLeft(), box:GetTop(), box:GetWidth(), box:GetHeight(), (box.label:GetText():gsub("\n", " / "))))
-- drag it to the left side and make it smaller
box:ClearAllPoints(); box:SetPoint("TOPLEFT", UIParent, "BOTTOMLEFT", 40, 600); box:SetSize(182, 250)
RunScript(box, "OnDragStop")
print(string.format("after resize: size=%.0fx%.0f | %s", box:GetWidth(), box:GetHeight(), (box.label:GetText():gsub("\n", " / "))))
SlashCmdList.SLIMUI("move")
assert(SAVED_LAYOUTS, "quest list change not saved to Edit Mode")
local L = SAVED_LAYOUTS.layouts[SAVED_LAYOUTS.activeLayout]
local info
for _, s in ipairs(L.systems) do if s.system == Enum.EditModeSystem.ObjectiveTracker then info = s end end
local a = info.anchorInfo
print(string.format("saved in layout '%s': default=%s %s %s %s %.1f %.1f height setting=%s scale=%.2f", L.layoutName, tostring(info.isInDefaultPosition), a.point, a.relativeTo, a.relativePoint, a.offsetX, a.offsetY, tostring(SlimUI.SettingValue(info, Enum.EditModeObjectiveTrackerSetting.Height)), SlimUIDB.questScale))
assert(info.isInDefaultPosition == false and a.point == "TOPLEFT" and a.offsetX == 40)
assert(math.abs(tracker.__state.scale - 0.7) < 0.01, "tracker scale not applied")
local p = tracker.__state.points[1]
print(string.format("tracker placed: %s %.1f %.1f at scale %.2f (screen offset %.1f, %.1f)", p[1], p[4], p[5], tracker.__state.scale, p[4] * tracker.__state.scale, p[5] * tracker.__state.scale))
local rp = rawget(_G, "SlimUI_ReloadPrompt"); print("reload prompt shown: " .. tostring(rp ~= nil and rp.__state.shown))
-- other layouts untouched
for _, l in ipairs(SAVED_LAYOUTS.layouts) do
  if l ~= L and l.layoutName ~= "Modern" and l.layoutName ~= "Classic" then
    for _, s in ipairs(l.systems) do if s.system == Enum.EditModeSystem.ObjectiveTracker then assert(s.isInDefaultPosition ~= false or l.layoutName == "SlimUI", l.layoutName .. " was changed") end end
  end
end
-- right-click = back to default
SAVED_LAYOUTS = nil
SlashCmdList.SLIMUI("move"); RunScript(SlimUI_QuestBox, "OnMouseUp", "RightButton"); SlashCmdList.SLIMUI("move")
for _, s in ipairs(SAVED_LAYOUTS.layouts[SAVED_LAYOUTS.activeLayout].systems) do if s.system == Enum.EditModeSystem.ObjectiveTracker then info = s end end
print("after right-click reset: default=" .. tostring(info.isInDefaultPosition) .. " scale=" .. tostring(SlimUIDB.questScale) .. " tracker scale=" .. tostring(tracker.__state.scale))
assert(info.isInDefaultPosition == true and SlimUIDB.questScale == nil)
-- combat closes the box without saving
SAVED_LAYOUTS = nil
SlashCmdList.SLIMUI("move"); box:SetSize(200, 300); RunScript(box, "OnDragStop"); Fire("PLAYER_REGEN_DISABLED")
assert(SAVED_LAYOUTS == nil and not box.__state.shown, "combat must close the box without saving")
print("combat closes box without saving: yes")
Fire("PLAYER_LOGOUT")
print("snapshot: errors=" .. #SlimUIDB.debug.errors .. " layout=" .. tostring(SlimUIDB.debug.layout) .. " game=" .. tostring(SlimUIDB.debug.game))
print("snapshot player frame: " .. tostring(SlimUIDB.debug.frames.SlimUI_player))
'''

PRESET = BOOT + r'''
SlashCmdList.SLIMUI("move"); SlimUI_QuestBox:SetSize(200, 300); RunScript(SlimUI_QuestBox, "OnDragStop"); SlashCmdList.SLIMUI("move")
assert(SAVED_LAYOUTS == nil, "a Blizzard preset must never be written to")
'''

EVENT = BOOT + r'''
local set = C_EditMode.SetActiveLayout
C_EditMode.SetActiveLayout = function(i) set(i); Fire("EDIT_MODE_LAYOUTS_UPDATED") end
SlashCmdList.SLIMUI("move"); SlimUI_QuestBox:SetSize(200, 300); RunScript(SlimUI_QuestBox, "OnDragStop"); SlashCmdList.SLIMUI("move")
assert(SAVED_LAYOUTS and not rawget(_G, "SlimUI_ReloadPrompt"), "no reload prompt when the game re-reads its layouts")
'''

if OLD:
    run("SHIPPED 1.1 on the corrected mock (must fail like the game did)", user_layouts=REAL, active=3, script=BOOT, addon=OLD,
        files=["Core.lua", "Units.lua", "ActionBars.lua", "Chat.lua", "Minimap.lua", "Skins.lua", "Layout.lua"])
run("1.2 on the user's dps layout", user_layouts=REAL, active=3, script=NEW)
run("1.2 secret values, mage", secret=True, cls="MAGE", user_layouts=REAL, active=3, script=NEW)
run("1.2 on a Blizzard preset", script=PRESET)
run("1.2 when the game re-reads layouts itself", user_layouts=REAL, active=3, script=EVENT)
