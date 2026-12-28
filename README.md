![ReJak](docs/img/rejak/cover.png)

**ReJak** is a Windows port of *Jak and Daxter: The Precursor Legacy* based on [OpenGOAL](https://opengoal.dev).

**[Download ReJak for Windows](https://github.com/chancrisp/rejak/releases/latest/download/ReJak.zip)** · [Release notes](https://github.com/chancrisp/rejak/releases/latest)

[![Watch the ReJak trailer](docs/img/rejak/trailer.jpg)](https://github.com/chancrisp/rejak/releases/download/v0.1/ReJak-Trailer-720p.mp4)

**[Trailer in 1080p60](https://github.com/chancrisp/rejak/releases/download/v0.1/ReJak-Trailer-1080p60.mp4)**

Extract the entire ZIP, open `ReJak.exe`, and select an ISO from your own PS2 disc. To update, close ReJak and copy the new `ReJak` folder’s contents over your existing installation. Keep the `data` folder so the launcher can reuse your disc files.

## <img src="docs/img/rejak/island.svg" width="40" align="absmiddle" alt=""> Game modes

**Faithful** keeps the original gameplay and graphics. New profiles default to 120 FPS.

**Reimagined** is coming soon. It will add new gameplay mechanics and graphical changes, with its own saves and settings.

The launcher backs up your Faithful saves before and after each session.

## <img src="docs/img/rejak/pad.svg" width="40" align="absmiddle" alt=""> Controls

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

You’ll need your own PS2 copy of the game. The disc data and compiled game aren’t included.

1. Set up the [Windows build tools](docs/setup/system/windows.md) and the .NET 10 SDK.
2. Follow the [build guide](docs/rejak-windows.md#building-the-windows-launcher).
3. Run `out/build/Release/bin/ReJak.exe` and choose your Jak 1 ISO.

[Windows controls and saves](docs/rejak-windows.md) · [OpenGOAL developer guide](OPENGOAL.md) · [ISC license](LICENSE)
