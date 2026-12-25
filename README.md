![ReJak](docs/img/rejak/cover.png)

**ReJak** brings *Jak and Daxter: The Precursor Legacy* to Windows with two ways to play the original campaign. Each edition keeps its own settings and saves.

## <img src="docs/img/rejak/island.svg" width="40" align="absmiddle" alt=""> Choose an edition

**Faithful** keeps the original look, missions and movement. New profiles target 120 FPS. The launcher backs up changed saves before and after you play.

**Reimagined** is a graphics preview. Walk down to the wooden platforms on Geyser Rock and compare the grain of the planks and the grass along the path. The new filter brings out detail up close and fades with distance.

## <img src="docs/img/rejak/pad.svg" width="40" align="absmiddle" alt=""> At the controls

Pick an edition and press **F1** on the keyboard or **X** on an Xbox controller to open Settings.

- **Camera X** — Push right to look right in Modern, or switch to Original to reverse it.
- **Camera distance** — Start at Original, pull back 15% with Far or 30% with Farther.
- **Smooth movement** — Turn this on for finer control when walking just outside the stick deadzone.

In the pause menu, **Quit Game** takes you back to the launcher. **Return to Title** keeps the game open.

## <img src="docs/img/rejak/tools.svg" width="40" align="absmiddle" alt=""> Build on Windows

You’ll need your own PS2 copy of the game. The disc data and compiled game aren’t included.

1. Set up the [Windows build tools](docs/setup/system/windows.md) and the .NET 10 SDK.
2. [Follow the ReJak build guide](docs/rejak-windows.md#building-the-windows-launcher). When you reach [disc extraction](OPENGOAL.md#extract-assets), choose the version that matches your copy.
3. Once the game compiles, open `out/build/Release/bin/ReJak.exe` without arguments.

[Windows controls and saves](docs/rejak-windows.md) · [OpenGOAL developer guide](OPENGOAL.md) · [ISC license](LICENSE)

ReJak builds on [OpenGOAL](https://opengoal.dev), the open-source project that ports the original Jak trilogy to PC.
