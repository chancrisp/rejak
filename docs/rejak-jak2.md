# Jak II on Windows

Choose **Jak II** at the top of the launcher. The first time, select **Browse** and choose an ISO of your own Jak II PS2 disc. Pick **Reimagined** for the new lighting, wet streets, moving vehicle lights, free camera and time trials, or **Original** for the original edition. Each edition has its own campaign saves, controls and trophies.

Choose **Play** for the campaign. Press Enter at the title screen, then click **New Game** or **Load Game**. You can also use the arrow keys and Enter. Right-click to go back.

![Jak II home screen with Reimagined selected](img/rejak/launcher-jak2.png)

## Reimagined

### Time Trials

Press **F3** in the launcher, then choose **Time Trials** → **Prison Catwalk** or **Slums Circuit** → **Launch**. Pass through all the rings in order. Prison has eight gates and an 11-second gold target. The Slums has eleven gates and a 19-second gold target. Press **P** or mouse button 4 to use the loaned Jet-Board in the Slums.

Use **.** or click the right stick, then select **ReJak** → **Retry spot** to race your best route with split times. **Travel** ends the trial. The launcher reads your best time and medal from the debug profile when you return.

### Photo mode

Press **F6** while on foot during normal gameplay. If F6 is bound to an action, that action takes priority. In Debug Mode you can also use **ReJak** → **Photo mode**. Trials, mission replays, cutscenes and vehicles keep control of their own cameras.

| Action | Default controls |
| --- | --- |
| Orbit and move | Mouse or I J K L to orbit, W A S D to move |
| Height and lens | Up / Down for height, Left / Right for lens |
| Cycle focus | E or right-click for Off, Portrait and Macro |
| Hide controls or reset camera | R to hide, F to reset |
| Save a clean PNG | Space or Cross |
| Return to play | F6, period or right stick click |

Find photos under `OpenGOAL\jak2\screenshots` in the active profile. In Debug Mode use **ReJak** → **Time of day** to select a time, freeze the clock or open **Weather**. **Clean view** hides the HUD.

## Try the Jet-Board in Haven City

1. Open **Debug Mode** with F3. Select **Haven City** → **Slums** → **Launch**.
2. Once Jak is on the street, press **.** (period) or click the right stick to open the debug menu.
3. Select **ReJak** → **Equip all gear** with the arrows and Space. Press **.** again to close the menu.
4. Press **P** or mouse button 4. Jak should be riding the Jet-Board. Wait a second, then press it again to get off.

**Debug Mode** starts separately from your campaign. It has its own settings and controls, and disables trophies and the compiler listener. Quit back to the launcher and select **Play** to resume the campaign.

## Default controls

| Action | Keyboard | Mouse |
| --- | --- | --- |
| Move | W A S D | |
| Camera | I J K L | Move |
| Jump | Space | |
| Roll or crouch | Q | |
| Spin | E | Right button |
| Punch | F | Middle button |
| Interact | R | |
| Fire the Morph Gun | O | Left button |
| Jet-Board | P | Button 4 |
| Dark Jak | 1 | Button 5 |
| Look around in the campaign | . | |
| Pause | Enter or Esc | |

After unlocking the weapons, press **Up** for the Scatter Gun, **Down** for the Blaster, **Left** for Vulcan Fury or **Right** for the Peace Maker. Swapping R1 and R2 in the game swaps the fire and board bindings.

Click a section of the pause ring to open it. Use the wheel to move between sections or scroll the city map, and right-click to go back. Enter confirms and Esc backs out of menus.

## Launcher shortcuts

- **F1 · Settings** changes frame rate, anti-aliasing, VSync, stick deadzone, smooth movement, camera direction and distance, subtitles and saturation. New profiles start with a 120 FPS target, VSync off and **Camera X** set to **Modern**.
- **F2 · Trophies** shows 41 local awards with original names and artwork. The goals follow the [PS3 trophy list](https://www.truetrophies.com/game/Jak-2/trophies). Select a trophy to read its requirement. Reopen the list after play to see new awards.
- **F3 · Debug Mode** opens the checkpoint picker.
- **F4 · Controls** lets you rebind keys, mouse buttons and controller inputs. Adjust **Mouse camera** and **Mouse speed** here, then choose **Save**.
- **F5 · Atlas** and **F6 · Replay** open the [map and mission list](rejak-windows.md#atlas-and-replay). In gameplay, F6 opens Photo mode in Reimagined.
- **F7 · The Last Seed** opens the [chapter menu](rejak-windows.md#the-last-seed).

On an Xbox controller, use the left stick or D-pad to navigate, **A** to confirm and **B** to go back. From the launcher home screen, **X** opens Settings, **Y** opens Trophies and **View** opens Debug Mode.

## In-game debug menu

Use arrows or W A S D to move, Space or Cross to confirm, and F or Square to go back. Hold confirm on **Health**, **Orbs** or **Skull Gems** and tap Up or Down for one, Right or Left for ten. Release confirm to move to another row.

**Equip all gear** enables the Jet-Board, Dark Jak, Dark powers, all four guns and their upgrades, then refills ammo and Eco. Use **Morph Gun**, **Dark powers** and **City passes** for individual switches. Security passes and missions stay unchanged when you equip everything.

**Travel** uses the same 115 destinations across 23 areas as the launcher. **Retry spot** returns to the last destination you picked, even after the game changes its own checkpoint. Neither action counts as a death.

Jumping to a later area leaves earlier missions unfinished. Some events need story progress to run. The three **Stadium** tracks drop Jak onto the course on foot. They don't start a race.

## Saves

The original campaign uses `.rejak-jak2-player` and Reimagined uses `.rejak-jak2-reimagined`. Each stores its settings, saves and trophy markers under `OpenGOAL\jak2`. The launcher checks for changed save data before and after **Play** and keeps verified copies under `backups\jak2-saves-*` in that profile. Identical backups are skipped. Debug files live under `.rejak-jak2-debug`, with records and ghost paths in `OpenGOAL\jak2\trials`. [Player data](rejak-windows.md#player-data) shows where to find these folders.

## Local build

With the [Windows build tools](setup/system/windows.md) and .NET 10 SDK installed, run these commands from the project root in x64 Developer PowerShell.

```powershell
.\scripts\rejak\Build-Jak2.ps1 -Part Native
.\scripts\rejak\Build-Jak2.ps1 -Part Launcher
& '.\Play Jak II.cmd'
```

[Play Jak II.cmd](../Play%20Jak%20II.cmd) opens the original edition. [Play Jak II Reimagined.cmd](../Play%20Jak%20II%20Reimagined.cmd) opens Reimagined.

Choose **Browse** and select an ISO of your own Jak II PS2 disc. Setup keeps the extracted files in `out\rejak-jak2\disc\jak2` and the compiled game in `out\jak2`. Once setup finishes, [prepare Jak II’s menu art and Atlas maps](rejak-windows.md#menu-art-and-atlas-maps) with `--game 2`.

## Faster builds

Close Jak II before rebuilding game files. For repeated GOAL edits, double-click [Edit Jak II.cmd](../Edit%20Jak%20II.cmd) or run `.\scripts\rejak\Build-Jak2.ps1 -Part Edit` from PowerShell. The first build loads the game definitions. Leave that window open, save a source file and press **Enter** to rebuild. Wait for the prompt before playing. Type **reset** for a fresh compiler or **q** to close it and release its memory. Nothing runs after you quit.

For a single build, run `.\scripts\rejak\Build-Jak2.ps1 -Part Game` from the project root. Replace `Game` with the part you changed.

| Part | When to use it |
| --- | --- |
| `Game` | Compile GOAL and repack affected archives once. |
| `Runtime` | Build the Windows game after editing C++. Restart the game for shader-only changes. |
| `Tools` | Build the extractor and its GOAL compiler. |
| `Native` | Build the runtime, tools and focused test executables together. |
| `Launcher` | Close the launcher, then rebuild its WPF project. |
| `Check` | Check the required files and run available texture and trial checks. |

Edit mode needs Python 3, an imported disc and the local tools. If needed, run **Tools** then **Game** first. The build script can load the installed Visual Studio x64 toolchain automatically. For repeated native builds, an x64 Developer PowerShell avoids that startup cost. Use `-Jobs 4` to set the worker count. Close the edit loop before rebuilding the runtime or tools.

Game builds track file names, sizes and high-resolution modification times. If a restore preserved timestamps or you suspect stale results, use `-Part Game -Rebuild`. The latest compile log is `out\rejak-jak2\build-game.log`.
