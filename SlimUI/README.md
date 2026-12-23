# SlimUI

A lightweight ElvUI-style UI for World of Warcraft (Interface 12.x). It adds unit frames, an action bar skin, chat, minimap and tooltip cleanup, and a matching Edit Mode layout. It never touches nameplates, so Plater and similar addons keep working.

## Install
Copy this `SlimUI` folder into `World of Warcraft\_retail_\Interface\AddOns\` and enable it on the character select screen. [Details](https://www.curseforge.com/wow/addons/details) is supported but optional.

## Commands
| Command | Does |
|---|---|
| `/slim install` | Applies the **SlimUI** Edit Mode layout and docks Details |
| `/slim move` | Unlocks the frames so you can drag them (again to lock). The green box is the quest list: drag it to move, drag its corner to resize, right-click for the default spot |
| `/slim reset` | Puts the frames back where they started |
| `/slim details` | Docks the Details windows in the right panel again |
| `/slim macro`, `/slim fade` | Toggle macro names on buttons and the micro menu/bag fade |

## Files
| File | Does |
|---|---|
| `Core.lua` | Settings (`SlimUIDB`), frame movers, slash commands |
| `Units.lua` | Player, target, target-of-target, focus, focus-target and pet frames, placed where Edit Mode puts Blizzard's |
| `ActionBars.lua` | Skins the Blizzard action bars |
| `Chat.lua` | Chat frame cleanup |
| `Minimap.lua` | Square minimap |
| `Skins.lua` | Tooltip and aura skins |
| `Layout.lua` | Creates and applies the **SlimUI** Edit Mode layout; quest list mover (spot and length go into your Edit Mode layout, size is a scale) |

The `SlimUI-dev` folder next door holds the offline test harness used while building it: copies of Blizzard's Edit Mode preset files and a small Lua harness that runs the layout code outside the game.

## Checking it in the game
The offline tests cannot see everything the live client refuses. After any change, log in, then `/reload`, and read `debug` in `WTF\Account\<account>\SavedVariables\SlimUI.lua`: `errors` lists anything SlimUI caught, `hide` says how each Blizzard unit frame was put away, `frames` gives where things are. SlimUI also prints each new error once in chat in red.
