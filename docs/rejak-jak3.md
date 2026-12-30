# Jak 3 on Windows

Choose **Jak 3** at the top of the launcher. The first time you choose **Play**, select **Browse** and choose an ISO of your own Jak 3 PS2 disc.

![Jak 3 home screen with Play, Replay and The Last Seed](img/rejak/launcher-jak3.png)

## Play

1. Choose **Play** and press **Enter** at startup. Press **Esc** or right-click to skip the intro once skipping is available.
2. At **Press ENTER**, press **Enter** to open the title menu.
3. Click **New Game** or **Load Game**. Move with **W A S D** and move the mouse to turn the camera.

## Launcher shortcuts

| Key | Page | What you can change or view |
| --- | --- | --- |
| F1 | Settings | New profiles target 120 FPS with VSync off and **Camera X** set to **Modern**. |
| F2 | Trophies | Select any of the 47 local awards to see its requirement. |
| F3 | Debug Mode | Choose an area and a starting point, then select **Launch**. |
| F4 | Controls | Rebind keys and buttons or adjust **Mouse camera** and **Mouse speed**. Choose **Save** to apply. |
| F5 | [Atlas](rejak-windows.md#atlas-and-replay) | Check your map and mission progress. |
| F6 | [Replay](rejak-windows.md#atlas-and-replay) | Replay missions or boss fights in a separate profile. |
| F7 | [The Last Seed](rejak-windows.md#the-last-seed) | Choose a chapter or see what unlocks it. |

## Default controls

| Action | Keyboard | Mouse |
| --- | --- | --- |
| Move | W A S D | |
| Camera | I J K L | Move |
| Jump | Space | |
| Crouch or roll | Q | |
| Spin | E | Right button |
| Punch | F | Middle button |
| Interact | R | |
| Fire | O | Left button |
| Jet-Board | P | Button 4 |
| Dark or Light Jak | 1 | Button 5 |
| Pause | Enter or Esc | |
| Look around in the campaign | Period | |

The arrow keys select the red (↑), yellow (↓), blue (←) and dark (→) weapon groups as you unlock them.

In menus, use the arrows and **Enter** or click a choice. **Esc** or right-click goes back. Click a section of the pause ring to open it. Use the wheel to move through choices.

## Driving and mounted guns

| Action | Default controls |
| --- | --- |
| Accelerate | W or Space |
| Brake, then reverse | Hold S, F or the middle mouse button |
| Steer | A and D |
| Handbrake | E or right-click |
| Hop | Q |
| Boost | P or mouse button 4 |
| Aim a mounted gun | Move the mouse |
| Fire | Left-click or O |

Gas, brake and steering follow your movement keys in **F4 → Controls**. The controller keeps its original pedals and stick controls. Hop, boost and weapons depend on the vehicle and mission.

For a quick drive, open **F3 → Wasteland vehicles → Turtle → Launch**. Choose **Mounted gun** in the same list to aim and fire.

## Debug Mode

1. Press **F3** and choose **Spargus → City gate → Launch**.
2. In Spargus, press **.** (period) or click the right stick. Choose **ReJak → Equip all gear**.
3. Press **.** again to close the menu. Press **P** to deploy the Jet-Board and hold **W** to ride forward.

In the debug menu, you can also use the arrows or W A S D to move, **Space** to select and **F** to go back. **Travel** lists the same 183 destinations across 24 areas as the launcher. **Retry spot** returns to the last destination you selected.

Some events require story progress. **Wasteland vehicles** → **Mounted gun** starts the required battle in the debug profile. **Catacombs** → **Rail exit** opens on the platform used in the cinematic.

To edit **Health**, **Orbs** or **Skull Gems**, hold **Space** on the row. Press **↑** or **↓** to change the value by one, or **→** or **←** to change it by ten. Release **Space** to navigate again.

Debug Mode keeps separate saves and settings under `.rejak-jak3-debug` and disables trophies. **Play** uses `.rejak-jak3-player\OpenGOAL\jak3`. The launcher keeps copies of changed campaign saves under `.rejak-jak3-player\backups`. [Player data](rejak-windows.md#player-data) shows where to find these folders.

## Local builds

With the [Windows build tools](setup/system/windows.md) and .NET 10 SDK installed, run these commands from the project root in x64 Developer PowerShell.

```powershell
.\scripts\rejak\Build-Jak3.ps1 -Part Native
.\scripts\rejak\Build-Jak3.ps1 -Part Launcher
& '.\out\launcher-jak3\ReJak.Launcher.exe' --jak3
```

Choose **Play → Browse** and select your Jak 3 PS2 ISO. **Back** cancels setup. After validation, setup keeps the extracted disc files in `out\rejak-jak3\disc\jak3`. If the build stops after that step, **Try again** reuses those files. Once setup finishes, [prepare Jak 3’s menu art and Atlas maps](rejak-windows.md#menu-art-and-atlas-maps) with `--game 3`.

Close the game and launcher first. From the project root, run `.\scripts\rejak\Build-Jak3.ps1 -Part Launcher` for the launcher or use `-Part Game` after importing the disc. Use x64 Developer PowerShell for Visual Studio for `-Part Native`. Run `-Part Check` to check required files without starting the game.
