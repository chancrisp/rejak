**ReJak** brings the Jak and Daxter trilogy to Windows with [OpenGOAL](https://opengoal.dev). You’ll need an ISO from your own PS2 disc for each game you play.

**[Download v0.1 for Windows · Jak 1 Faithful](https://github.com/chancrisp/rejak/releases/download/v0.1/ReJak.zip)** · [Release notes](https://github.com/chancrisp/rejak/releases/tag/v0.1) · [Build the trilogy from source](#build-on-windows)

The v0.1 download plays *Jak and Daxter: The Precursor Legacy* in **Faithful**. Extract the entire ZIP, open `ReJak.exe`, and select your Jak 1 ISO. To update an existing download, close ReJak and copy the new `ReJak` folder’s contents over your installation. Keep the `data` folder so the launcher can reuse your disc files.

For **Reimagined**, **Jak II**, **Jak 3**, **Atlas**, **Replay** and **The Last Seed**, [build the current source](#build-on-windows).

![ReJak source launcher with Jak 1 Reimagined selected and tabs for Jak II and Jak 3](docs/img/rejak/launcher-jak1.png)

## <img src="docs/img/rejak/island.svg" width="40" align="absmiddle" alt=""> Game modes

| Game | What to try in the source build |
| --- | --- |
| [Jak 1](docs/rejak-windows.md#jak-1-editions) | **Faithful** keeps the original gameplay and graphics. In **Reimagined**, follow the Blue Eco platforms on Geyser Rock or take the warp pad outside Samos’s hut in Sandover Village to **Sunspire Aqueduct**. |
| [Jak II](docs/rejak-jak2.md) | Choose **Original** or **Reimagined**. In Reimagined, try the **Slums Circuit** on a Jet-Board, race your best run or use **Photo mode** in Haven City. |
| [Jak 3](docs/rejak-jak3.md) | Play the campaign, or jump straight into a drive with **Debug Mode → Wasteland vehicles → Turtle → Launch**. |

From the launcher home screen, open [**Atlas** (F5)](docs/rejak-windows.md#atlas-and-replay) to find missing collectibles or **Replay** (F6) to revisit missions and boss fights. Each edition keeps its own campaign saves.

**[The Last Seed](docs/rejak-windows.md#the-last-seed)** (F7) starts in Sandover Village. Choose sun or rain, follow the tree into Jak II and turn the key in Jak 3. You can replay the other path without losing your first ending. Chapter progress is separate from your campaign.

## Jak 1 Faithful trailer

https://github.com/user-attachments/assets/0fbc0409-11e8-428e-b018-af665ba979f2

**[Trailer in 1080p60](https://github.com/chancrisp/rejak/releases/download/v0.1/ReJak-Trailer-1080p60.mp4)**

## <img src="docs/img/rejak/pad.svg" width="40" align="absmiddle" alt=""> Jak 1 controls

[Jak II controls](docs/rejak-jak2.md#default-controls) · [Jak 3 controls](docs/rejak-jak3.md#default-controls) · [Driving and mounted guns](docs/rejak-jak3.md#driving-and-mounted-guns)

| Action | Keyboard and mouse | Xbox | PlayStation |
| --- | --- | --- | --- |
| Move | W A S D | Left stick | Left stick |
| Camera | Mouse or I J K L | Right stick | Right stick |
| Jump | Space | A | Cross |
| Spin | E or left click | B | Circle |
| Punch | F or right click | X | Square |
| Crouch or roll | Q or O | LB or RB | L1 or R1 |
| Look around | R | Y | Triangle |
| Show items | 1 or P | LT or RT | L2 or R2 |
| Start or pause | Enter or Esc | Menu or Start | Options or Start |
| Select a menu row | Mouse wheel, W/S or Up/Down | Left stick or D-pad | Left stick or D-pad |
| Adjust a value or choose yes/no | A/D or Left/Right | Left stick or D-pad | Left stick or D-pad |
| Select or confirm | Left click or Enter | A | Cross |
| Back out or cancel an edit | Right click or Esc | X | Square |
| Open Options from pause | Enter | B | Circle |
| Resume from pause | Esc | Menu or Start | Options or Start |
| Fullscreen | Alt + Enter | | |

Space still confirms in lists. The game shows the buttons of whatever you used last. Pick up a controller or go back to the keyboard at any time and the prompts change with you.

To change them, select **Controls** in the launcher or press **F4**. Pick a control, then press the new key, mouse button or controller button.

## <img src="docs/img/rejak/sliders.svg" width="40" align="absmiddle" alt=""> Settings

In the launcher, press **F1** on the keyboard or **X** on an Xbox controller.

- **Camera X** inverts horizontal camera movement when set to Original.
- **Camera distance** moves the camera back by 15% on Far or 30% on Farther.
- **Smooth movement** gives you finer control over walking speed.
- **Saturation** adjusts color intensity. Choose **PS2** for softer colors at 75% or set it to 100% for the default colors.

In the pause menu, **Quit Game** takes you back to the launcher. **Return to Title** keeps the game open.

## <img src="docs/img/rejak/tools.svg" width="40" align="absmiddle" alt=""> Build on Windows

Start with a source checkout, the [Windows build tools](docs/setup/system/windows.md) and the .NET 10 SDK. Use x64 Developer PowerShell from the project root.

1. Follow the [Windows build guide](docs/rejak-windows.md#building-the-windows-launcher) for the shared tools and Jak 1 launcher.
2. For [Jak II](docs/rejak-jak2.md#local-build) or [Jak 3](docs/rejak-jak3.md#local-builds), build that game’s runtime and launcher, then open its launch script and choose your ISO.
3. [Prepare the menu lettering and Atlas maps](docs/rejak-windows.md#menu-art-and-atlas-maps) from the extracted files. Your disc data stays local.

[Windows controls and saves](docs/rejak-windows.md) · [OpenGOAL developer guide](OPENGOAL.md) · [ISC license](LICENSE)
