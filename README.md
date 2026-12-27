![ReJak](docs/img/rejak/cover.png)

**ReJak** is a Windows port of *Jak and Daxter: The Precursor Legacy* based on [OpenGOAL](https://opengoal.dev).

## <img src="docs/img/rejak/island.svg" width="40" align="absmiddle" alt=""> Game modes

**Faithful** keeps the original gameplay and graphics. New profiles default to 120 FPS.

**Reimagined** is an experimental mode for new gameplay mechanics and graphical changes.

Each mode has separate saves and settings. The launcher backs up Faithful saves before and after each session.

## <img src="docs/img/rejak/pad.svg" width="40" align="absmiddle" alt=""> Settings

Select a mode and press **F1** on the keyboard or **X** on an Xbox controller.

- **Camera X** inverts horizontal camera movement when set to Original.
- **Camera distance** moves the camera back by 15% on Far or 30% on Farther.
- **Smooth movement** gives you finer control over walking speed.
- **Saturation** adjusts color intensity. Choose **PS2** for softer colors at 75% or set it to 100% for the default colors.

In the pause menu, **Quit Game** takes you back to the launcher. **Return to Title** keeps the game open.

## <img src="docs/img/rejak/tools.svg" width="40" align="absmiddle" alt=""> Build on Windows

You’ll need your own PS2 copy of the game. The disc data and compiled game aren’t included.

1. Set up the [Windows build tools](docs/setup/system/windows.md) and the .NET 10 SDK.
2. Follow the [build guide](docs/rejak-windows.md#building-the-windows-launcher) and [extract your disc](OPENGOAL.md#extract-assets).
3. Run `out/build/Release/bin/ReJak.exe`.

[Windows controls and saves](docs/rejak-windows.md) · [OpenGOAL developer guide](OPENGOAL.md) · [ISC license](LICENSE)
